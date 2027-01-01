using System.IO;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using CustomItems.Shared.Models;
using CustomItems.Shared.Validation;

namespace CustomItems.Editor;

public sealed record ThirdPartyImportSummary(
    int TotalFilesScanned,
    int ImportedCount,
    int SkippedCount,
    List<string> ImportedNames,
    List<string> Warnings,
    List<string> Errors);

/// <summary>
/// Converts third-party SPT item JSON files (e.g. tkf-SuperMod old/new formats, generic clone-item JSONs)
/// into native CustomItemsFramework independent item definitions with deterministic 24-hex MongoIds
/// and automatic cross-reference rewriting for multi-item sets (weapon + mag + ammo).
/// </summary>
public sealed class ThirdPartyItemImporter
{
    private static readonly JsonDocumentOptions DocOpts = new()
    {
        AllowTrailingCommas = true,
        CommentHandling = JsonCommentHandling.Skip
    };

    private static readonly Dictionary<string, string> NumericDamageEffectMap = new(StringComparer.OrdinalIgnoreCase)
    {
        ["0"] = "LightBleeding",
        ["1"] = "Fracture",
        ["2"] = "HeavyBleeding",
        ["3"] = "Pain",
        ["4"] = "Contusion",
        ["5"] = "Intoxication",
        ["6"] = "RadExposure",
        ["8"] = "DestroyedPart"
    };

    private sealed class RawEntry
    {
        public string SourceFile { get; init; } = string.Empty;
        public string RawId { get; init; } = string.Empty;
        public string ResolvedId { get; set; } = string.Empty;
        public string CloneFromTpl { get; init; } = string.Empty;
        public JsonElement Root { get; init; }
        public JsonElement? ItemsNode { get; init; }
        public JsonElement? PropsNode { get; init; }
    }

    private readonly OfflineCatalog _catalog;

    public ThirdPartyItemImporter(OfflineCatalog catalog)
    {
        _catalog = catalog;
    }

    /// <summary>
    /// Detects whether a JSON text looks like a third-party item config (rather than native CustomItemsFramework).
    /// </summary>
    public static bool IsThirdPartyItemJson(string json)
    {
        try
        {
            using var doc = JsonDocument.Parse(json.TrimStart('\uFEFF'), DocOpts);
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object) return false;

            // Native CustomItemsFramework item always has SchemaVersion + CloneFromTpl
            if (HasPropCI(root, "SchemaVersion") && HasPropCI(root, "CloneFromTpl"))
                return false;

            // Format A: { "tpl": "...", "items": { ... } }
            if (HasPropCI(root, "tpl") && HasPropCI(root, "items"))
                return true;

            // Format B: { "items": { "cloneId": "...", "newId": "..." } }
            if (TryGetPropCI(root, "items", out var itemsEl) && itemsEl.ValueKind == JsonValueKind.Object &&
                (HasPropCI(itemsEl, "cloneId") || HasPropCI(itemsEl, "_props")))
                return true;

            // Format C: generic clone format { "itemTplToClone" | "cloneId" | "CloneFromTpl" }
            if (HasPropCI(root, "itemTplToClone") || HasPropCI(root, "cloneId"))
                return true;

            return false;
        }
        catch
        {
            return false;
        }
    }

    /// <summary>
    /// Parses one or more third-party JSON files and converts them into CustomItemDefinition objects.
    /// Does NOT write to disk — caller decides whether to save via LocalModStore.
    /// </summary>
    public (List<CustomItemDefinition> Definitions, ThirdPartyImportSummary Summary) ConvertFiles(
        IEnumerable<string> jsonFilePaths,
        ISet<string>? reservedIds = null,
        bool addToAkameKagaTrader = true)
    {
        var files = jsonFilePaths.Where(File.Exists).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        var warnings = new List<string>();
        var errors = new List<string>();
        var docs = new List<JsonDocument>();
        var rawEntries = new List<RawEntry>();

        try
        {
            // Pass 1: Parse all files and collect raw IDs
            foreach (var file in files)
            {
                try
                {
                    var text = File.ReadAllText(file, Encoding.UTF8).TrimStart('\uFEFF');
                    var doc = JsonDocument.Parse(text, DocOpts);
                    docs.Add(doc);

                    var extracted = ExtractRawEntries(doc.RootElement, file);
                    if (extracted.Count == 0)
                    {
                        warnings.Add($"{Path.GetFileName(file)}: 未识别为受支持的第三方物品格式，已跳过。");
                        continue;
                    }
                    rawEntries.AddRange(extracted);
                }
                catch (Exception ex)
                {
                    errors.Add($"{Path.GetFileName(file)}: JSON 解析失败 ({ex.Message})");
                }
            }

            // Build deterministic RawId -> 24-hex MongoId map so cross-references (weapon/mag/ammo) stay linked
            var idMap = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            var usedIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            if (reservedIds != null)
            {
                foreach (var r in reservedIds) usedIds.Add(r);
            }
            usedIds.Add(SchemaConstants.AkameKagaTraderId);

            foreach (var entry in rawEntries)
            {
                string resolved = ResolveStableMongoId(entry.RawId, entry.SourceFile, usedIds);
                entry.ResolvedId = resolved;
                usedIds.Add(resolved);
                if (!string.IsNullOrWhiteSpace(entry.RawId))
                    idMap[entry.RawId] = resolved;
            }

            // Pass 2: Convert each RawEntry into a CustomItemDefinition
            var defs = new List<CustomItemDefinition>();
            var importedNames = new List<string>();

            foreach (var entry in rawEntries)
            {
                try
                {
                    var def = ConvertEntry(entry, idMap, addToAkameKagaTrader, warnings);
                    if (def != null)
                    {
                        defs.Add(def);
                        var displayName = def.Locales.TryGetValue("ch", out var ch) && !string.IsNullOrWhiteSpace(ch.Name)
                            ? ch.Name
                            : def.InternalName;
                        importedNames.Add(displayName);
                    }
                }
                catch (Exception ex)
                {
                    errors.Add($"{Path.GetFileName(entry.SourceFile)}: 转换失败 ({ex.Message})");
                }
            }

            var summary = new ThirdPartyImportSummary(
                TotalFilesScanned: files.Count,
                ImportedCount: defs.Count,
                SkippedCount: Math.Max(0, files.Count - defs.Count),
                ImportedNames: importedNames,
                Warnings: warnings,
                Errors: errors);

            return (defs, summary);
        }
        finally
        {
            foreach (var d in docs) d.Dispose();
        }
    }

    private static List<RawEntry> ExtractRawEntries(JsonElement root, string sourceFile)
    {
        var list = new List<RawEntry>();
        if (root.ValueKind == JsonValueKind.Array)
        {
            foreach (var el in root.EnumerateArray())
            {
                if (el.ValueKind == JsonValueKind.Object)
                    TryAddSingleEntry(el, sourceFile, list);
            }
            return list;
        }

        if (root.ValueKind != JsonValueKind.Object)
            return list;

        if (TryAddSingleEntry(root, sourceFile, list))
            return list;

        // Dictionary of multiple items: { "key": { "itemTplToClone" | "tpl" | "cloneId": ... } }
        foreach (var prop in root.EnumerateObject())
        {
            if (prop.Value.ValueKind == JsonValueKind.Object)
                TryAddSingleEntry(prop.Value, sourceFile, list, prop.Name);
        }
        return list;
    }

    private static bool TryAddSingleEntry(JsonElement obj, string sourceFile, List<RawEntry> target, string? fallbackKey = null)
    {
        TryGetPropCI(obj, "items", out var itemsEl);
        bool hasItemsObj = itemsEl.ValueKind == JsonValueKind.Object;

        // Resolve CloneFromTpl
        string? cloneTpl =
            GetStringCI(obj, "tpl") ??
            GetStringCI(obj, "itemTplToClone") ??
            GetStringCI(obj, "cloneId") ??
            GetStringCI(obj, "CloneFromTpl") ??
            (hasItemsObj ? (GetStringCI(itemsEl, "cloneId") ?? GetStringCI(itemsEl, "tpl") ?? GetStringCI(itemsEl, "itemTplToClone")) : null);

        if (string.IsNullOrWhiteSpace(cloneTpl) || !ItemValidator.IsValidMongoId(cloneTpl))
            return false;

        // Resolve RawId
        string rawId =
            (hasItemsObj ? (GetStringCI(itemsEl, "_id") ?? GetStringCI(itemsEl, "newId") ?? GetStringCI(itemsEl, "id")) : null) ??
            GetStringCI(obj, "newId") ??
            GetStringCI(obj, "_id") ??
            GetStringCI(obj, "id") ??
            fallbackKey ??
            Path.GetFileNameWithoutExtension(sourceFile);

        // Resolve Props node
        JsonElement? propsNode = null;
        if (hasItemsObj && TryGetPropCI(itemsEl, "_props", out var p1) && p1.ValueKind == JsonValueKind.Object)
            propsNode = p1;
        else if (TryGetPropCI(obj, "overrideProperties", out var p2) && p2.ValueKind == JsonValueKind.Object)
            propsNode = p2;
        else if (TryGetPropCI(obj, "_props", out var p3) && p3.ValueKind == JsonValueKind.Object)
            propsNode = p3;
        else if (TryGetPropCI(obj, "props", out var p4) && p4.ValueKind == JsonValueKind.Object)
            propsNode = p4;

        target.Add(new RawEntry
        {
            SourceFile = sourceFile,
            RawId = rawId.Trim(),
            CloneFromTpl = cloneTpl.Trim().ToLowerInvariant(),
            Root = obj,
            ItemsNode = hasItemsObj ? itemsEl : null,
            PropsNode = propsNode
        });
        return true;
    }

    private static string ResolveStableMongoId(string rawId, string sourceFile, HashSet<string> usedIds)
    {
        if (ItemValidator.IsValidMongoId(rawId))
        {
            var norm = rawId.Trim().ToLowerInvariant();
            if (!usedIds.Contains(norm))
                return norm;
        }

        string seed = string.IsNullOrWhiteSpace(rawId) ? Path.GetFileNameWithoutExtension(sourceFile) : rawId.Trim();
        for (int attempt = 0; attempt < 32; attempt++)
        {
            var key = attempt == 0 ? $"cif_tp_{seed}" : $"cif_tp_{seed}_{attempt}";
            var candidate = ItemValidator.ComputeSha256Hex(key)[..24];
            if (!usedIds.Contains(candidate))
                return candidate;
        }
        return ItemValidator.GenerateUniqueMongoId(usedIds);
    }

    private CustomItemDefinition? ConvertEntry(
        RawEntry entry,
        Dictionary<string, string> idMap,
        bool addToAkameKagaTrader,
        List<string> warnings)
    {
        var vanilla = _catalog.GetItemById(entry.CloneFromTpl);
        var root = entry.Root;
        var itemsNode = entry.ItemsNode;
        var props = entry.PropsNode;

        // 1. Names & descriptions (support description.{name,shortName,description}, items.description, _props.{Name,ShortName,Description|description}, locales)
        var (name, shortName, desc) = ExtractLocaleText(root, itemsNode, props, Path.GetFileNameWithoutExtension(entry.SourceFile));

        // 2. HandbookParentId & Price
        string handbookParentId =
            GetStringCI(root, "HandbookId") ??
            GetStringCI(root, "handbookParentId") ??
            (TryGetPropCI(root, "handbook", out var hb) && hb.ValueKind == JsonValueKind.Object ? GetStringCI(hb, "ParentId") : null) ??
            string.Empty;
        if (!ItemValidator.IsValidMongoId(handbookParentId))
            handbookParentId = string.Empty;

        double price =
            GetDoubleCI(root, "price") ??
            (itemsNode.HasValue ? GetDoubleCI(itemsNode.Value, "price") : null) ??
            (TryGetPropCI(root, "handbook", out var hb2) && hb2.ValueKind == JsonValueKind.Object ? GetDoubleCI(hb2, "Price") : null) ??
            GetDoubleCI(root, "handbookPriceRoubles") ??
            GetDoubleCI(root, "fleaPriceRoubles") ??
            (props.HasValue ? GetDoubleCI(props.Value, "CreditsPrice") : null) ??
            15000;
        if (price <= 0) price = 15000;

        // 3. Category detection from vanilla clone source + handbook/props hints
        string category = DetectCategory(vanilla, props, handbookParentId, root);

        // 4. BackgroundColor
        string bgColor = (props.HasValue ? GetStringCI(props.Value, "BackgroundColor") : null) ?? "blue";

        // 5. Build CustomItemDefinition
        var def = new CustomItemDefinition
        {
            SchemaVersion = SchemaConstants.CurrentSchemaVersion,
            Enabled = true,
            Id = entry.ResolvedId,
            InternalName = SanitizeInternalName(entry.RawId, name, entry.ResolvedId),
            CloneFromTpl = entry.CloneFromTpl,
            ParentId = string.Empty,
            Category = category,
            HandbookParentId = handbookParentId,
            BackgroundColor = bgColor,
            Locales = new Dictionary<string, ItemLocaleText>
            {
                ["ch"] = new ItemLocaleText { Name = name, ShortName = shortName, Description = desc },
                ["en"] = new ItemLocaleText { Name = name, ShortName = shortName, Description = desc }
            }
        };

        // 6. Common Properties (inherit vanilla defaults when third-party JSON omits them)
        var p = def.Properties;
        p.Weight = (props.HasValue ? GetDoubleCI(props.Value, "Weight") : null) ?? vanilla?.Weight ?? 0.4;
        p.Width = (props.HasValue ? GetIntCI(props.Value, "Width") : null) ?? vanilla?.Width ?? 1;
        p.Height = (props.HasValue ? GetIntCI(props.Value, "Height") : null) ?? vanilla?.Height ?? 1;
        p.StackMaxSize = (props.HasValue ? GetIntCI(props.Value, "StackMaxSize") : null) ?? vanilla?.StackMaxSize ?? 1;
        if (category == "ammo" && p.StackMaxSize > SchemaConstants.MaxAmmoStackSize)
            p.StackMaxSize = SchemaConstants.MaxAmmoStackSize;
        p.HandbookPrice = price;
        p.FleaPrice = price;

        if (props.HasValue)
        {
            var pr = props.Value;
            p.ItemSound = GetStringCI(pr, "ItemSound") ?? string.Empty;
            p.MedUseTime = GetDoubleCI(pr, "medUseTime");
            p.FoodUseTime = GetDoubleCI(pr, "foodUseTime");
            p.MaxHpResource = GetDoubleCI(pr, "MaxHpResource");
            p.HpResourceRate = GetDoubleCI(pr, "hpResourceRate");
            p.MaxResource = GetDoubleCI(pr, "MaxResource");
            p.MaxDurability = GetDoubleCI(pr, "MaxDurability") ?? GetDoubleCI(pr, "Durability");

            // Weapon Mods & Magazines
            p.Ergonomics = GetDoubleCI(pr, "Ergonomics");
            p.Recoil = GetDoubleCI(pr, "Recoil");
            p.Accuracy = GetDoubleCI(pr, "Accuracy");
            p.Velocity = GetDoubleCI(pr, "Velocity");
            p.Loudness = GetDoubleCI(pr, "Loudness");
            p.LoadUnloadModifier = GetDoubleCI(pr, "LoadUnloadModifier");
            p.CheckTimeModifier = GetDoubleCI(pr, "CheckTimeModifier");
            p.DurabilityBurnModificator = GetDoubleCI(pr, "DurabilityBurnModificator");
            p.HeatFactor = GetDoubleCI(pr, "HeatFactor");
            p.CoolFactor = GetDoubleCI(pr, "CoolFactor");

            // Ammo
            p.ProjectileCount = GetIntCI(pr, "ProjectileCount") ?? GetIntCI(pr, "buckshotBullets");
            p.AmmoDamage = GetIntCI(pr, "Damage");
            p.PenetrationPower = GetIntCI(pr, "PenetrationPower");
            p.ArmorDamage = GetIntCI(pr, "ArmorDamage");
            p.InitialSpeed = GetDoubleCI(pr, "InitialSpeed");
            p.AmmoRecoil = GetDoubleCI(pr, "ammoRec");
            p.AmmoAccuracy = GetDoubleCI(pr, "ammoAccr");
            p.LightBleedingDelta = GetDoubleCI(pr, "LightBleedingDelta");
            p.HeavyBleedingDelta = GetDoubleCI(pr, "HeavyBleedingDelta");
            p.StaminaBurnPerDamage = GetDoubleCI(pr, "StaminaBurnPerDamage");

            // Armor
            p.ArmorClass = GetIntCI(pr, "armorClass");
            p.ArmorMaterial = GetStringCI(pr, "ArmorMaterial") ?? string.Empty;
            p.BluntThroughput = GetDoubleCI(pr, "BluntThroughput");
            p.SpeedPenaltyPercent = GetDoubleCI(pr, "speedPenaltyPercent");
            p.MousePenalty = GetDoubleCI(pr, "mousePenalty");
            p.WeaponErgonomicPenalty = GetDoubleCI(pr, "weaponErgonomicPenalty");
            p.BlindnessProtection = GetDoubleCI(pr, "BlindnessProtection");
            p.DeafStrength = GetStringCI(pr, "DeafStrength") ?? string.Empty;

            // Weapons
            p.FireRate = GetIntCI(pr, "bFirerate");
            p.RecoilForceUp = GetDoubleCI(pr, "RecoilForceUp");
            p.RecoilForceBack = GetDoubleCI(pr, "RecoilForceBack");
            p.AmmoCaliber = GetStringCI(pr, "ammoCaliber") ?? string.Empty;
            var defAmmoRaw = GetStringCI(pr, "defAmmo");
            if (!string.IsNullOrWhiteSpace(defAmmoRaw))
                p.DefaultAmmoTpl = RewriteId(defAmmoRaw, idMap);

            // Containers (Grids: internal cellsH/cellsV + filter mode + nesting)
            if (TryGetPropCI(pr, "Grids", out var gridsEl) && gridsEl.ValueKind == JsonValueKind.Array)
            {
                int gridCount = gridsEl.GetArrayLength();
                if (gridCount > 0)
                {
                    var firstGrid = gridsEl[0];
                    if (TryGetPropCI(firstGrid, "_props", out var gp) && gp.ValueKind == JsonValueKind.Object)
                    {
                        var ch = GetIntCI(gp, "cellsH");
                        var cv = GetIntCI(gp, "cellsV");
                        if (ch.HasValue && ch.Value > 0) p.ContainerCellsH = ch.Value;
                        if (cv.HasValue && cv.Value > 0) p.ContainerCellsV = cv.Value;
                        if (gridCount == 1) p.ContainerMergeSingleGrid = true;

                        if (TryGetPropCI(gp, "filters", out var gfArr) && gfArr.ValueKind == JsonValueKind.Array && gfArr.GetArrayLength() > 0)
                        {
                            var gf = gfArr[0];
                            if (TryGetPropCI(gf, "Filter", out var allowArr) && allowArr.ValueKind == JsonValueKind.Array)
                            {
                                var allowIds = new List<string>();
                                foreach (var el in allowArr.EnumerateArray())
                                {
                                    if (el.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(el.GetString()))
                                        allowIds.Add(el.GetString()!.Trim());
                                }
                                if (allowIds.Count == 0 || allowIds.Any(id => id.Equals("54009119af1c881c07000029", StringComparison.OrdinalIgnoreCase)))
                                {
                                    p.ContainerFilterMode = "Unrestricted";
                                }
                                else
                                {
                                    var valid = allowIds.Where(ItemValidator.IsValidMongoId).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
                                    if (valid.Count > 0)
                                    {
                                        p.ContainerFilterMode = "Custom";
                                        p.ContainerAllowedParents = valid;
                                    }
                                }
                            }
                            if (TryGetPropCI(gf, "ExcludedFilter", out var exclArr) && exclArr.ValueKind == JsonValueKind.Array && exclArr.GetArrayLength() == 0)
                            {
                                p.ContainerAllowNesting = true;
                            }
                        }
                    }
                }
            }

            // Cartridges (Magazines: capacity + custom ammo filter)
            if (TryGetPropCI(pr, "Cartridges", out var cartsEl) && cartsEl.ValueKind == JsonValueKind.Array)
            {
                foreach (var cart in cartsEl.EnumerateArray())
                {
                    var maxCnt = GetIntCI(cart, "_max_count") ?? GetIntCI(cart, "MaxCount");
                    if (maxCnt.HasValue && maxCnt.Value > 0)
                        p.MagazineCapacity = maxCnt.Value;

                    var filterIds = ExtractSlotFilterIds(cart, idMap);
                    if (filterIds.Count > 0)
                        p.CartridgeAllowedAmmoTpls = filterIds;
                    break;
                }
            }

            // Chambers (Weapons: custom chamber ammo filter)
            if (TryGetPropCI(pr, "Chambers", out var chambersEl) && chambersEl.ValueKind == JsonValueKind.Array)
            {
                foreach (var chm in chambersEl.EnumerateArray())
                {
                    var filterIds = ExtractSlotFilterIds(chm, idMap);
                    if (filterIds.Count > 0)
                        p.ChamberAllowedAmmoTpls = filterIds;
                    break;
                }
            }

            // Slots (Only import slot filter overrides that reference custom imported IDs or custom magazine slots)
            if (TryGetPropCI(pr, "Slots", out var slotsEl) && slotsEl.ValueKind == JsonValueKind.Array)
            {
                foreach (var slot in slotsEl.EnumerateArray())
                {
                    var slotName = GetStringCI(slot, "_name") ?? GetStringCI(slot, "Name");
                    if (string.IsNullOrWhiteSpace(slotName)) continue;

                    var rawFilterIds = ExtractRawSlotFilterIds(slot);
                    if (rawFilterIds.Count == 0) continue;

                    // Only override if this slot references a newly imported custom item (e.g. AR545 mod_magazine)
                    // so we don't accidentally restrict vanilla slots with outdated Tarkov 0.12/0.13 filter lists!
                    bool referencesCustom = rawFilterIds.Any(r => idMap.ContainsKey(r));
                    if (!referencesCustom) continue;

                    // Guard against known typo in AR545 mod_pistol_grip putting ammo ID into pistol grip slot
                    if (slotName.Equals("mod_pistol_grip", StringComparison.OrdinalIgnoreCase))
                        continue;

                    var rewritten = rawFilterIds
                        .Select(r => RewriteId(r, idMap))
                        .Where(ItemValidator.IsValidMongoId)
                        .Distinct(StringComparer.OrdinalIgnoreCase)
                        .ToList();
                    if (rewritten.Count > 0)
                        p.SlotFilterOverrides[slotName] = rewritten;
                }
            }

            // Prefab / UsePrefab override (only if different from clone source's vanilla bundle)
            if (TryGetPropCI(pr, "Prefab", out var prefabEl) && prefabEl.ValueKind == JsonValueKind.Object)
            {
                var path = GetStringCI(prefabEl, "path");
                if (!string.IsNullOrWhiteSpace(path) &&
                    !string.Equals(path, vanilla?.PrefabPath, StringComparison.OrdinalIgnoreCase))
                {
                    def.Models.NativePrefabBundlePath = path;
                }
            }
            if (TryGetPropCI(pr, "UsePrefab", out var usePrefabEl) && usePrefabEl.ValueKind == JsonValueKind.Object)
            {
                var path = GetStringCI(usePrefabEl, "path");
                if (!string.IsNullOrWhiteSpace(path) &&
                    !string.Equals(path, vanilla?.UsePrefabPath, StringComparison.OrdinalIgnoreCase))
                {
                    def.Models.NativeUsePrefabBundlePath = path;
                }
            }

            // Effects (effects_damage / effects_health / StimulatorBuffs)
            ParseEffectsAndBuffs(root, pr, def);

            // Ragfair flags
            if (GetBoolCI(pr, "CanSellOnRagfair") is bool canSell)
                def.Acquisition.CanSellOnRagfair = canSell;
            if (GetBoolCI(pr, "CanRequireOnRagfair") is bool canReq)
                def.Acquisition.CanRequireOnRagfair = canReq;
        }
        else
        {
            ParseBuffsOnly(root, def);
        }

        // 7. Default Trader Offer (AkameKaga LL1 at original JSON price)
        if (addToAkameKagaTrader)
        {
            string currency = GetStringCI(root, "currency") ?? "5449016a4bdc2d6f028b456f";
            if (!ItemValidator.IsValidMongoId(currency))
                currency = "5449016a4bdc2d6f028b456f";

            int ll = Math.Clamp(GetIntCI(root, "loyal_level") ?? 1, 1, 4);
            def.Acquisition.TraderOffers.Add(new TraderOfferConfig
            {
                Enabled = true,
                TraderId = SchemaConstants.AkameKagaTraderId,
                LoyaltyLevel = ll,
                Price = Math.Max(1, price),
                CurrencyTpl = currency,
                StockCount = 20,
                UnlimitedCount = false,
                BuyRestrictionMax = 0
            });
        }

        if (!ItemValidator.IsValidMongoId(entry.RawId))
        {
            warnings.Add($"{name}: 原 ID「{entry.RawId}」非 24 位十六进制，已自动映射为 {def.Id}。");
        }

        return def;
    }

    private static void ParseEffectsAndBuffs(JsonElement root, JsonElement props, CustomItemDefinition def)
    {
        var eff = def.Effects;

        // effects_damage
        if (TryGetPropCI(props, "effects_damage", out var dmgEl) && dmgEl.ValueKind == JsonValueKind.Object)
        {
            foreach (var kv in dmgEl.EnumerateObject())
            {
                if (kv.Value.ValueKind != JsonValueKind.Object) continue;
                var key = NumericDamageEffectMap.TryGetValue(kv.Name, out var mapped) ? mapped : kv.Name;
                eff.DamageEffects[key] = new DamageEffectEntry
                {
                    Enabled = true,
                    Delay = GetDoubleCI(kv.Value, "delay") ?? 0,
                    Duration = GetDoubleCI(kv.Value, "duration") ?? 0,
                    FadeOut = GetDoubleCI(kv.Value, "fadeOut") ?? 0,
                    Cost = GetDoubleCI(kv.Value, "cost"),
                    HealthPenaltyMin = GetDoubleCI(kv.Value, "healthPenaltyMin"),
                    HealthPenaltyMax = GetDoubleCI(kv.Value, "healthPenaltyMax")
                };
            }
            if (eff.DamageEffects.Count > 0)
                eff.OverrideEffects = true;
        }

        // effects_health
        if (TryGetPropCI(props, "effects_health", out var hpEl) && hpEl.ValueKind == JsonValueKind.Object)
        {
            if (TryGetPropCI(hpEl, "Energy", out var en) && en.ValueKind == JsonValueKind.Object)
                eff.EnergyDelta = GetDoubleCI(en, "value");
            if (TryGetPropCI(hpEl, "Hydration", out var hy) && hy.ValueKind == JsonValueKind.Object)
                eff.HydrationDelta = GetDoubleCI(hy, "value");
            if (eff.EnergyDelta.HasValue || eff.HydrationDelta.HasValue)
                eff.OverrideEffects = true;
        }

        var stimGroup = GetStringCI(props, "StimulatorBuffs");
        if (!string.IsNullOrWhiteSpace(stimGroup))
            eff.StimulatorBuffGroup = stimGroup.Trim();

        ParseBuffsOnly(root, def);
    }

    private static void ParseBuffsOnly(JsonElement root, CustomItemDefinition def)
    {
        if (!TryGetPropCI(root, "Buffs", out var buffsEl) || buffsEl.ValueKind != JsonValueKind.Object)
            return;

        foreach (var groupProp in buffsEl.EnumerateObject())
        {
            if (groupProp.Value.ValueKind != JsonValueKind.Array) continue;
            if (string.IsNullOrWhiteSpace(def.Effects.StimulatorBuffGroup))
                def.Effects.StimulatorBuffGroup = groupProp.Name;

            foreach (var b in groupProp.Value.EnumerateArray())
            {
                if (b.ValueKind != JsonValueKind.Object) continue;
                var buffType = GetStringCI(b, "BuffType");
                if (string.IsNullOrWhiteSpace(buffType)) continue;

                def.Effects.CustomBuffs.Add(new CustomStimBuffEntry
                {
                    BuffType = buffType.Trim(),
                    Value = GetDoubleCI(b, "Value") ?? 0,
                    Delay = Math.Max(0, GetDoubleCI(b, "Delay") ?? 0),
                    Duration = Math.Max(0, GetDoubleCI(b, "Duration") ?? 60),
                    Chance = Math.Clamp(GetDoubleCI(b, "Chance") ?? 1.0, 0, 1),
                    AbsoluteValue = GetBoolCI(b, "AbsoluteValue") ?? true,
                    SkillName = GetStringCI(b, "SkillName") ?? string.Empty
                });
            }
            break;
        }
    }

    private static (string Name, string ShortName, string Description) ExtractLocaleText(
        JsonElement root, JsonElement? itemsNode, JsonElement? props, string fallbackName)
    {
        string? name = null, shortName = null, desc = null;

        // Priority 1: root.description or items.description object
        if (TryGetPropCI(root, "description", out var d1) && d1.ValueKind == JsonValueKind.Object)
        {
            name ??= GetStringCI(d1, "name");
            shortName ??= GetStringCI(d1, "shortName");
            desc ??= GetStringCI(d1, "description");
        }
        if (itemsNode.HasValue && TryGetPropCI(itemsNode.Value, "description", out var d2) && d2.ValueKind == JsonValueKind.Object)
        {
            name ??= GetStringCI(d2, "name");
            shortName ??= GetStringCI(d2, "shortName");
            desc ??= GetStringCI(d2, "description");
        }

        // Priority 2: root.locales (e.g. ch / en)
        if (TryGetPropCI(root, "locales", out var loc) && loc.ValueKind == JsonValueKind.Object)
        {
            if (TryGetPropCI(loc, "ch", out var chLoc) && chLoc.ValueKind == JsonValueKind.Object)
            {
                name ??= GetStringCI(chLoc, "name");
                shortName ??= GetStringCI(chLoc, "shortName");
                desc ??= GetStringCI(chLoc, "description");
            }
            else if (TryGetPropCI(loc, "en", out var enLoc) && enLoc.ValueKind == JsonValueKind.Object)
            {
                name ??= GetStringCI(enLoc, "name");
                shortName ??= GetStringCI(enLoc, "shortName");
                desc ??= GetStringCI(enLoc, "description");
            }
        }

        // Priority 3: _props.{Name, ShortName, Description/description}
        if (props.HasValue)
        {
            name ??= GetStringCI(props.Value, "Name");
            shortName ??= GetStringCI(props.Value, "ShortName");
            desc ??= GetStringCI(props.Value, "Description");
        }

        // Priority 4: items._name
        if (itemsNode.HasValue)
            name ??= GetStringCI(itemsNode.Value, "_name");

        name = string.IsNullOrWhiteSpace(name) ? fallbackName : name.Trim();
        shortName = string.IsNullOrWhiteSpace(shortName) ? name : shortName.Trim();
        desc = string.IsNullOrWhiteSpace(desc) ? name : desc.Trim();
        return (name, shortName, desc);
    }

    private static string DetectCategory(OfflineVanillaItem? vanilla, JsonElement? props, string handbookParentId, JsonElement root)
    {
        if (vanilla != null)
        {
            if (vanilla.GroupKey == "medical")
            {
                // Refine into injectors / surgery / medical
                if (props.HasValue && !string.IsNullOrWhiteSpace(GetStringCI(props.Value, "StimulatorBuffs")))
                    return "injectors";
                if (TryGetPropCI(root, "Buffs", out var b) && b.ValueKind == JsonValueKind.Object && b.EnumerateObject().Any())
                    return "injectors";
                if (handbookParentId.Equals("5b47574386f77428ca22b33a", StringComparison.OrdinalIgnoreCase))
                    return "injectors";
                if (handbookParentId.Equals("5b47574386f77428ca22b339", StringComparison.OrdinalIgnoreCase))
                    return "surgery";
                if (props.HasValue && TryGetPropCI(props.Value, "effects_damage", out var de) && de.ValueKind == JsonValueKind.Object &&
                    (HasPropCI(de, "DestroyedPart") || HasPropCI(de, "8")))
                    return "surgery";
                return "medical";
            }
            if (!string.IsNullOrWhiteSpace(vanilla.GroupKey))
                return vanilla.GroupKey;
        }

        if (props.HasValue)
        {
            if (GetIntCI(props.Value, "Damage").HasValue || GetIntCI(props.Value, "PenetrationPower").HasValue)
                return "ammo";
            if (GetIntCI(props.Value, "armorClass").HasValue)
                return "armor";
            if (GetDoubleCI(props.Value, "Ergonomics").HasValue || GetDoubleCI(props.Value, "Recoil").HasValue)
                return "weapon_mods";
        }
        return "other";
    }

    private static List<string> ExtractRawSlotFilterIds(JsonElement slot)
    {
        var result = new List<string>();
        if (!TryGetPropCI(slot, "_props", out var sp) || sp.ValueKind != JsonValueKind.Object)
            return result;
        if (!TryGetPropCI(sp, "filters", out var filters) || filters.ValueKind != JsonValueKind.Array)
            return result;

        foreach (var f in filters.EnumerateArray())
        {
            if (TryGetPropCI(f, "Filter", out var arr) && arr.ValueKind == JsonValueKind.Array)
            {
                foreach (var item in arr.EnumerateArray())
                {
                    if (item.ValueKind == JsonValueKind.String)
                    {
                        var s = item.GetString();
                        if (!string.IsNullOrWhiteSpace(s)) result.Add(s.Trim());
                    }
                }
            }
        }
        return result;
    }

    private static List<string> ExtractSlotFilterIds(JsonElement slot, Dictionary<string, string> idMap) =>
        ExtractRawSlotFilterIds(slot)
            .Select(r => RewriteId(r, idMap))
            .Where(ItemValidator.IsValidMongoId)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

    private static string RewriteId(string raw, Dictionary<string, string> idMap)
    {
        var trimmed = raw.Trim();
        if (idMap.TryGetValue(trimmed, out var mapped)) return mapped;
        return ItemValidator.IsValidMongoId(trimmed) ? trimmed.ToLowerInvariant() : trimmed;
    }

    private static string SanitizeInternalName(string rawId, string displayName, string resolvedId)
    {
        var cleaned = Regex.Replace(rawId ?? string.Empty, @"[^a-zA-Z0-9_\-]+", "_").Trim('_');
        if (string.IsNullOrWhiteSpace(cleaned) || cleaned.Length < 3)
            cleaned = $"tp_item_{resolvedId[..8]}";
        return $"tp_{cleaned}".ToLowerInvariant();
    }

    private static bool HasPropCI(JsonElement obj, string name) => TryGetPropCI(obj, name, out _);

    private static bool TryGetPropCI(JsonElement obj, string name, out JsonElement value)
    {
        if (obj.ValueKind == JsonValueKind.Object)
        {
            foreach (var p in obj.EnumerateObject())
            {
                if (p.Name.Equals(name, StringComparison.OrdinalIgnoreCase))
                {
                    value = p.Value;
                    return true;
                }
            }
        }
        value = default;
        return false;
    }

    private static string? GetStringCI(JsonElement obj, string name)
    {
        if (!TryGetPropCI(obj, name, out var v)) return null;
        return v.ValueKind switch
        {
            JsonValueKind.String => v.GetString(),
            JsonValueKind.Number => v.GetRawText(),
            _ => null
        };
    }

    private static double? GetDoubleCI(JsonElement obj, string name)
    {
        if (!TryGetPropCI(obj, name, out var v)) return null;
        if (v.ValueKind == JsonValueKind.Number && v.TryGetDouble(out var d)) return d;
        if (v.ValueKind == JsonValueKind.String && double.TryParse(v.GetString(), out var ds)) return ds;
        return null;
    }

    private static int? GetIntCI(JsonElement obj, string name)
    {
        if (!TryGetPropCI(obj, name, out var v)) return null;
        if (v.ValueKind == JsonValueKind.Number)
        {
            if (v.TryGetInt32(out var i)) return i;
            if (v.TryGetDouble(out var d)) return (int)Math.Round(d);
        }
        if (v.ValueKind == JsonValueKind.String && double.TryParse(v.GetString(), out var ds))
            return (int)Math.Round(ds);
        return null;
    }

    private static bool? GetBoolCI(JsonElement obj, string name)
    {
        if (!TryGetPropCI(obj, name, out var v)) return null;
        if (v.ValueKind == JsonValueKind.True) return true;
        if (v.ValueKind == JsonValueKind.False) return false;
        if (v.ValueKind == JsonValueKind.String && bool.TryParse(v.GetString(), out var b)) return b;
        return null;
    }
}

using System.Reflection;
using CustomItems.Shared.Models;
using CustomItems.Shared.Validation;
using SPTarkov.Common.Models.Logging;
using SPTarkov.DI.Annotations;
using SPTarkov.Server.Core.DI;
using SPTarkov.Server.Core.Models.Common;
using SPTarkov.Server.Core.Models.Eft.Common;
using SPTarkov.Server.Core.Models.Eft.Common.Tables;
using SPTarkov.Server.Core.Models.Enums;
using SPTarkov.Server.Core.Models.Spt.Mod;
using SPTarkov.Server.Core.Models.Spt.Tables;
using SPTarkov.Server.Core.Models.Spt.Tables.Globals;
using SPTarkov.Server.Core.Models.Utils;
using SPTarkov.Server.Core.Services.Modding.Custom;

namespace CustomItems.Server.Services;

// Stage 1: MUST run as Singleton at OnLoadOrder.Preload (before profiles load) so CustomItemService.CreateItemFromClone succeeds!
[Injectable(InjectionType.Singleton, TypePriority = OnLoadOrder.Preload)]
public sealed class CustomItemRegistrar : IOnLoad
{
    private readonly ISptLogger<CustomItemRegistrar> _logger;
    private readonly ItemRepository _repo;
    private readonly CustomItemService _customItemService;
    private readonly TemplateTable _templateTable;
    private readonly GlobalTable _globalTable;
    private readonly LocaleTable _localeTable;

    public HashSet<string> ActiveRegisteredIds { get; } = new(StringComparer.OrdinalIgnoreCase);
    public List<CustomItemDefinition> RegisteredDefinitions { get; } = new();
    public List<string> StartupWarnings { get; } = new();
    /// <summary>Maps parent custom armor/helmet ID -> list of (slotName, clonedOrDefaultPlateTplId) for trader assort attachment.</summary>
    public Dictionary<string, List<(string SlotName, string PlateTplId)>> ClonedArmorChildren { get; } = new(StringComparer.OrdinalIgnoreCase);

    public CustomItemRegistrar(
        ISptLogger<CustomItemRegistrar> logger,
        ItemRepository repo,
        CustomItemService customItemService,
        TemplateTable templateTable,
        GlobalTable globalTable,
        LocaleTable localeTable)
    {
        _logger = logger;
        _repo = repo;
        _customItemService = customItemService;
        _templateTable = templateTable;
        _globalTable = globalTable;
        _localeTable = localeTable;
    }

    public Task OnLoadAsync(CancellationToken cancellationToken = default)
    {
        var items = _repo.LoadAllItems();
        if (items.Count == 0)
        {
            _logger.Info("[CustomItems] 未检测到任何物品配置。请运行 Mod 目录下的「独立物品制作器.exe」创建独立物品。");
            return Task.CompletedTask;
        }

        int registered = 0;
        var seenIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var def in items)
        {
            if (!def.Enabled) continue;

            var issues = ItemValidator.Validate(def, _repo.AssetExists, seenIds);
            foreach (var issue in issues)
            {
                var msg = $"[{def.Id}/{def.InternalName}] {issue.Severity} ({issue.Field}): {issue.Message}";
                if (issue.Severity == "Error")
                {
                    _logger.Error($"[CustomItems] {msg}");
                    StartupWarnings.Add(msg);
                }
                else
                {
                    _logger.Warning($"[CustomItems] {msg}");
                    StartupWarnings.Add(msg);
                }
            }

            if (issues.Any(i => i.Severity == "Error"))
                continue;

            var newMongoId = new MongoId(def.Id);
            if (_templateTable.Items.ContainsKey(newMongoId))
            {
                var msg = $"物品 ID {def.Id} 与原版或其他 Mod 物品冲突，已跳过注册。";
                _logger.Error($"[CustomItems] {msg}");
                StartupWarnings.Add(msg);
                continue;
            }

            var cloneMongoId = new MongoId(def.CloneFromTpl);
            if (!_templateTable.Items.TryGetValue(cloneMongoId, out var cloneTpl))
            {
                var msg = $"物品 {def.Id} 的克隆源 {def.CloneFromTpl} 不存在于数据库，已跳过。";
                _logger.Error($"[CustomItems] {msg}");
                StartupWarnings.Add(msg);
                continue;
            }

            try
            {
                RegisterItem(def, cloneTpl);
                seenIds.Add(def.Id);
                ActiveRegisteredIds.Add(def.Id);
                RegisteredDefinitions.Add(def);
                registered++;
            }
            catch (Exception ex)
            {
                var msg = $"注册物品 {def.Id} ({def.InternalName}) 失败: {ex.Message}";
                _logger.Error($"[CustomItems] {msg}");
                StartupWarnings.Add(msg);
            }
        }

        _logger.Success($"[CustomItems] Custom Items Framework 已加载：成功注册 {registered}/{items.Count} 个独立物品。");
        return Task.CompletedTask;
    }

    private void RegisterItem(CustomItemDefinition def, TemplateItem cloneTpl)
    {
        var parentId = !string.IsNullOrWhiteSpace(def.ParentId) && ItemValidator.IsValidMongoId(def.ParentId)
            ? new MongoId(def.ParentId)
            : cloneTpl.Parent;

        var handbookParent = !string.IsNullOrWhiteSpace(def.HandbookParentId)
            ? def.HandbookParentId
            : FindHandbookParent(def.CloneFromTpl);

        // Register custom stimulator buff group if configured (NEVER overwrite an existing vanilla buff group!)
        string? stimBuffGroup = def.Effects.StimulatorBuffGroup;
        if (def.Effects.CustomBuffs is { Count: > 0 })
        {
            var existingBuffs = _globalTable.Configuration?.Health?.Effects?.Stimulator?.Buffs;
            var groupKey = string.IsNullOrWhiteSpace(stimBuffGroup) ||
                           (existingBuffs != null && existingBuffs.ContainsKey(stimBuffGroup))
                ? $"CustomBuffs_{def.Id}"
                : stimBuffGroup;
            RegisterCustomBuffGroup(groupKey, def.Effects.CustomBuffs);
            stimBuffGroup = groupKey;
        }

        // Resolve animation reference UsePrefab / Prefab
        Prefab? resolvedUsePrefab = null;
        Prefab? resolvedPrefab = null;

        if (!string.IsNullOrWhiteSpace(def.Models.NativeUsePrefabBundlePath))
        {
            resolvedUsePrefab = new Prefab { Path = def.Models.NativeUsePrefabBundlePath, Rcid = "" };
        }
        else if (!string.IsNullOrWhiteSpace(def.Models.AnimationReferenceTpl) &&
                 ItemValidator.IsValidMongoId(def.Models.AnimationReferenceTpl) &&
                 _templateTable.Items.TryGetValue(new MongoId(def.Models.AnimationReferenceTpl), out var animRefTpl) &&
                 animRefTpl.Properties?.UsePrefab != null)
        {
            resolvedUsePrefab = new Prefab
            {
                Path = animRefTpl.Properties.UsePrefab.Path,
                Rcid = animRefTpl.Properties.UsePrefab.Rcid
            };
        }

        if (!string.IsNullOrWhiteSpace(def.Models.NativePrefabBundlePath))
        {
            resolvedPrefab = new Prefab { Path = def.Models.NativePrefabBundlePath, Rcid = "" };
        }
        else if (!string.IsNullOrWhiteSpace(def.Models.VisualModelReferenceTpl) &&
                 ItemValidator.IsValidMongoId(def.Models.VisualModelReferenceTpl) &&
                 _templateTable.Items.TryGetValue(new MongoId(def.Models.VisualModelReferenceTpl), out var visRefTpl) &&
                 visRefTpl.Properties?.Prefab != null)
        {
            resolvedPrefab = new Prefab
            {
                Path = visRefTpl.Properties.Prefab.Path,
                Rcid = visRefTpl.Properties.Prefab.Rcid
            };
        }

        bool isAmmo = IsAmmoTemplate(parentId, def);
        int effectiveStackMax = isAmmo
            ? Math.Clamp(def.Properties.StackMaxSize, 1, SchemaConstants.MaxAmmoStackSize)
            : Math.Max(1, def.Properties.StackMaxSize);

        // Build OverrideProperties
        var overrides = new TemplateItemProperties
        {
            Weight = def.Properties.Weight,
            Width = def.Properties.Width,
            Height = def.Properties.Height,
            StackMaxSize = effectiveStackMax,
            BackgroundColor = string.IsNullOrWhiteSpace(def.BackgroundColor) ? cloneTpl.Properties?.BackgroundColor : def.BackgroundColor,
            CanSellOnRagfair = def.Acquisition.CanSellOnRagfair,
            CanRequireOnRagfair = def.Acquisition.CanRequireOnRagfair
        };

        if (def.Properties.MedUseTime.HasValue) overrides.MedUseTime = def.Properties.MedUseTime.Value;
        if (def.Properties.FoodUseTime.HasValue) overrides.FoodUseTime = def.Properties.FoodUseTime.Value;
        if (def.Properties.MaxHpResource.HasValue) overrides.MaxHpResource = (int)Math.Round(def.Properties.MaxHpResource.Value);
        if (def.Properties.HpResourceRate.HasValue) overrides.HpResourceRate = (int)Math.Round(def.Properties.HpResourceRate.Value);
        if (def.Properties.MaxResource.HasValue) overrides.MaxResource = (int)Math.Round(def.Properties.MaxResource.Value);
        if (def.Properties.MaxDurability.HasValue)
        {
            overrides.MaxDurability = (int)Math.Round(def.Properties.MaxDurability.Value);
            overrides.Durability = (int)Math.Round(def.Properties.MaxDurability.Value);
        }
        if (!string.IsNullOrWhiteSpace(def.Properties.ItemSound))
            overrides.ItemSound = def.Properties.ItemSound;

        // Weapon mod / magazine properties
        if (def.Properties.Ergonomics.HasValue) overrides.Ergonomics = def.Properties.Ergonomics.Value;
        if (def.Properties.Recoil.HasValue) overrides.Recoil = def.Properties.Recoil.Value;
        if (def.Properties.Accuracy.HasValue) overrides.Accuracy = def.Properties.Accuracy.Value;
        if (def.Properties.Velocity.HasValue) overrides.Velocity = def.Properties.Velocity.Value;
        if (def.Properties.Loudness.HasValue) overrides.Loudness = def.Properties.Loudness.Value;
        if (def.Properties.LoadUnloadModifier.HasValue) overrides.LoadUnloadModifier = def.Properties.LoadUnloadModifier.Value;
        if (def.Properties.CheckTimeModifier.HasValue) overrides.CheckTimeModifier = def.Properties.CheckTimeModifier.Value;
        if (def.Properties.DurabilityBurnModificator.HasValue) overrides.DurabilityBurnModificator = def.Properties.DurabilityBurnModificator.Value;
        if (def.Properties.HeatFactor.HasValue) overrides.HeatFactor = def.Properties.HeatFactor.Value;
        if (def.Properties.CoolFactor.HasValue) overrides.CoolFactor = def.Properties.CoolFactor.Value;

        // Ammo properties
        if (def.Properties.ProjectileCount.HasValue)
        {
            int proj = Math.Clamp(def.Properties.ProjectileCount.Value, 1, SchemaConstants.MaxProjectileCount);
            overrides.ProjectileCount = proj;
            overrides.BuckshotBullets = proj > 1 ? proj : 0;
            if (!string.Equals(cloneTpl.Properties?.AmmoType, "grenade", StringComparison.OrdinalIgnoreCase))
                overrides.AmmoType = proj > 1 ? "buckshot" : "bullet";
        }
        if (def.Properties.AmmoDamage.HasValue) overrides.Damage = def.Properties.AmmoDamage.Value;
        if (def.Properties.PenetrationPower.HasValue) overrides.PenetrationPower = def.Properties.PenetrationPower.Value;
        if (def.Properties.ArmorDamage.HasValue) overrides.ArmorDamage = def.Properties.ArmorDamage.Value;
        if (def.Properties.InitialSpeed.HasValue) overrides.InitialSpeed = def.Properties.InitialSpeed.Value;
        if (def.Properties.AmmoRecoil.HasValue) overrides.AmmoRec = def.Properties.AmmoRecoil.Value;
        if (def.Properties.AmmoAccuracy.HasValue) overrides.AmmoAccr = def.Properties.AmmoAccuracy.Value;
        if (def.Properties.LightBleedingDelta.HasValue) overrides.LightBleedingDelta = def.Properties.LightBleedingDelta.Value;
        if (def.Properties.HeavyBleedingDelta.HasValue) overrides.HeavyBleedingDelta = def.Properties.HeavyBleedingDelta.Value;
        if (def.Properties.StaminaBurnPerDamage.HasValue) overrides.StaminaBurnPerDamage = def.Properties.StaminaBurnPerDamage.Value;

        // Weapon properties (used by imported third-party weapons & custom calibers)
        if (def.Properties.FireRate.HasValue && def.Properties.FireRate.Value > 0)
            overrides.BFirerate = def.Properties.FireRate.Value;
        if (def.Properties.RecoilForceUp.HasValue)
            overrides.RecoilForceUp = def.Properties.RecoilForceUp.Value;
        if (def.Properties.RecoilForceBack.HasValue)
            overrides.RecoilForceBack = def.Properties.RecoilForceBack.Value;
        if (!string.IsNullOrWhiteSpace(def.Properties.AmmoCaliber))
            overrides.AmmoCaliber = def.Properties.AmmoCaliber.Trim();
        if (!string.IsNullOrWhiteSpace(def.Properties.DefaultAmmoTpl) &&
            ItemValidator.IsValidMongoId(def.Properties.DefaultAmmoTpl))
            overrides.DefAmmo = new MongoId(def.Properties.DefaultAmmoTpl.Trim());

        if (resolvedPrefab != null) overrides.Prefab = resolvedPrefab;
        if (resolvedUsePrefab != null) overrides.UsePrefab = resolvedUsePrefab;

        if (!string.IsNullOrWhiteSpace(stimBuffGroup))
            overrides.StimulatorBuffs = stimBuffGroup;

        // Build locales for all languages in LocaleTable
        var locales = BuildLocaleMap(def);

        var cloneDetails = new NewItemFromCloneDetails
        {
            ItemTplToClone = new MongoId(def.CloneFromTpl),
            NewId = new MongoId(def.Id),
            ParentId = parentId,
            NewItemName = string.IsNullOrWhiteSpace(def.InternalName) ? $"custom_item_{def.Id}" : def.InternalName,
            OverrideProperties = overrides,
            HandbookParentId = handbookParent,
            HandbookPriceRoubles = Math.Max(1, def.Properties.HandbookPrice),
            FleaPriceRoubles = def.Properties.FleaPrice > 0 ? def.Properties.FleaPrice : Math.Max(1, def.Properties.HandbookPrice),
            AddToHandbook = true,
            AddToFleaPriceDb = def.Properties.FleaPrice > 0 && def.Acquisition.CanSellOnRagfair,
            Locales = locales
        };

        var result = _customItemService.CreateItemFromClone(cloneDetails, Assembly.GetExecutingAssembly());
        if (result == null || !result.Success)
        {
            throw new InvalidOperationException($"CustomItemService.CreateItemFromClone 失败: {string.Join("; ", result?.Errors ?? new List<string>())}");
        }

        // Apply EffectsHealth / EffectsDamage & magazine capacity directly on the newly created independent TemplateItem
        if (_templateTable.Items.TryGetValue(new MongoId(def.Id), out var createdTpl) && createdTpl.Properties != null)
        {
            if (createdTpl.Properties.StackMaxRandom.HasValue && createdTpl.Properties.StackMaxRandom.Value > effectiveStackMax)
                createdTpl.Properties.StackMaxRandom = effectiveStackMax;
            if (createdTpl.Properties.StackMinRandom.HasValue && createdTpl.Properties.StackMinRandom.Value > effectiveStackMax)
                createdTpl.Properties.StackMinRandom = effectiveStackMax;

            if (def.Effects.OverrideEffects)
                ApplyEffectsOverrides(createdTpl.Properties, def.Effects);

            if (def.Properties.MagazineCapacity.HasValue && def.Properties.MagazineCapacity.Value > 0 && createdTpl.Properties.Cartridges != null)
            {
                var firstCart = createdTpl.Properties.Cartridges.FirstOrDefault();
                if (firstCart != null)
                    firstCart.MaxCount = def.Properties.MagazineCapacity.Value;
            }

            ApplyContainerOverrides(createdTpl.Properties, def.Properties);
            ApplyWeaponAndFilterOverrides(createdTpl.Properties, def.Properties);
            ApplyArmorOverrides(def, createdTpl.Properties);
        }
    }

    private static void ApplyWeaponAndFilterOverrides(TemplateItemProperties props, ItemPropertiesConfig cfg)
    {
        // Chamber ammo filter override (e.g. custom caliber weapon)
        if (cfg.ChamberAllowedAmmoTpls is { Count: > 0 } && props.Chambers != null)
        {
            var allowed = cfg.ChamberAllowedAmmoTpls
                .Where(ItemValidator.IsValidMongoId)
                .Select(id => new MongoId(id.Trim()))
                .ToHashSet();
            if (allowed.Count > 0)
            {
                foreach (var chamber in props.Chambers)
                {
                    var f = chamber?.Properties?.Filters?.FirstOrDefault();
                    if (f != null) f.Filter = new HashSet<MongoId>(allowed);
                }
            }
        }

        // Cartridge ammo filter override (e.g. custom caliber magazine / drum)
        if (cfg.CartridgeAllowedAmmoTpls is { Count: > 0 } && props.Cartridges != null)
        {
            var allowed = cfg.CartridgeAllowedAmmoTpls
                .Where(ItemValidator.IsValidMongoId)
                .Select(id => new MongoId(id.Trim()))
                .ToHashSet();
            if (allowed.Count > 0)
            {
                foreach (var cart in props.Cartridges)
                {
                    var f = cart?.Properties?.Filters?.FirstOrDefault();
                    if (f != null) f.Filter = new HashSet<MongoId>(allowed);
                }
            }
        }

        // Per-slot filter overrides (e.g. custom mod_magazine list on custom weapon)
        if (cfg.SlotFilterOverrides is { Count: > 0 } && props.Slots != null)
        {
            foreach (var slot in props.Slots)
            {
                if (string.IsNullOrWhiteSpace(slot?.Name)) continue;
                var matchKey = cfg.SlotFilterOverrides.Keys.FirstOrDefault(k =>
                    string.Equals(k, slot.Name, StringComparison.OrdinalIgnoreCase));
                if (matchKey == null) continue;

                var rawList = cfg.SlotFilterOverrides[matchKey];
                if (rawList == null || rawList.Count == 0) continue;

                var allowed = rawList
                    .Where(ItemValidator.IsValidMongoId)
                    .Select(id => new MongoId(id.Trim()))
                    .ToHashSet();
                if (allowed.Count == 0) continue;

                var f = slot.Properties?.Filters?.FirstOrDefault();
                if (f != null) f.Filter = new HashSet<MongoId>(allowed);
            }
        }
    }

    private static string NormalizeArmorMaterialName(string raw) =>
        raw.Trim().Equals("ArmouredSteel", StringComparison.OrdinalIgnoreCase) ? "ArmoredSteel" : raw.Trim();

    private void ApplyArmorOverrides(CustomItemDefinition def, TemplateItemProperties props)
    {
        var cfg = def.Properties;

        if (cfg.ArmorClass.HasValue)
            props.ArmorClass = cfg.ArmorClass.Value;
        if (!string.IsNullOrWhiteSpace(cfg.ArmorMaterial) &&
            Enum.TryParse<ArmorMaterial>(NormalizeArmorMaterialName(cfg.ArmorMaterial), ignoreCase: true, out var mat))
            props.ArmorMaterial = mat;
        if (cfg.BluntThroughput.HasValue)
            props.BluntThroughput = cfg.BluntThroughput.Value;
        if (cfg.SpeedPenaltyPercent.HasValue)
            props.SpeedPenaltyPercent = cfg.SpeedPenaltyPercent.Value;
        if (cfg.MousePenalty.HasValue)
            props.MousePenalty = cfg.MousePenalty.Value;
        if (cfg.WeaponErgonomicPenalty.HasValue)
            props.WeaponErgonomicPenalty = cfg.WeaponErgonomicPenalty.Value;
        if (cfg.BlindnessProtection.HasValue)
            props.BlindnessProtection = cfg.BlindnessProtection.Value;
        if (!string.IsNullOrWhiteSpace(cfg.DeafStrength))
            props.DeafStrength = cfg.DeafStrength;
        if (cfg.ArmorColliders is { Count: > 0 })
        {
            var validZones = cfg.ArmorColliders
                .Where(z => !string.IsNullOrWhiteSpace(z))
                .Select(z => z.Trim())
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToHashSet(StringComparer.OrdinalIgnoreCase);
            if (validZones.Count > 0)
                props.ArmorColliders = validZones;
        }

        // Safety guard: when turning a non-armored cap/mask/eyewear (ArmorType="None") into armored gear,
        // ensure ArmorType, Durability, and ArmorMaterial are valid so the EFT client never hangs on profile load.
        if (props.ArmorClass is > 0)
        {
            if (string.IsNullOrWhiteSpace(props.ArmorType) ||
                props.ArmorType.Equals("None", StringComparison.OrdinalIgnoreCase))
            {
                props.ArmorType = "Light";
            }
            if ((props.MaxDurability ?? 0) <= 0)
            {
                props.MaxDurability = 100;
                props.Durability = 100;
            }
            else if ((props.Durability ?? 0) <= 0)
            {
                props.Durability = props.MaxDurability;
            }
            props.ArmorMaterial ??= ArmorMaterial.UHMWPE;
        }

        // Auto-clone locked built-in soft armor inserts so editing insert armorClass/durability/material
        // NEVER mutates vanilla armor or helmets!
        if (props.Slots == null) return;
        var slots = props.Slots.ToList();
        if (slots.Count == 0) return;

        var perSlotMap = new Dictionary<string, ArmorInsertOverride>(StringComparer.OrdinalIgnoreCase);
        foreach (var ov in cfg.ArmorInserts ?? new List<ArmorInsertOverride>())
        {
            if (!string.IsNullOrWhiteSpace(ov.SlotName))
                perSlotMap[ov.SlotName.Trim()] = ov;
        }

        bool hasAnyInsertOverride =
            cfg.InsertUniformArmorClass.HasValue ||
            cfg.InsertUniformMaxDurability.HasValue ||
            !string.IsNullOrWhiteSpace(cfg.InsertUniformMaterial) ||
            perSlotMap.Values.Any(v => v.ArmorClass.HasValue || v.MaxDurability.HasValue || !string.IsNullOrWhiteSpace(v.ArmorMaterial));

        var childList = new List<(string SlotName, string PlateTplId)>();

        // Lookup fallback default plates from vanilla ItemPresets for slots whose template Filter.Plate is empty
        var vanillaPresetSlots = FindDefaultPresetChildren(def.CloneFromTpl);

        foreach (var slot in slots)
        {
            var slotName = slot.Name ?? string.Empty;
            var firstFilter = slot.Properties?.Filters?.FirstOrDefault();
            if (firstFilter == null) continue;

            var plateTplStr = firstFilter.Plate?.ToString();
            if (string.IsNullOrWhiteSpace(plateTplStr) || !ItemValidator.IsValidMongoId(plateTplStr))
            {
                if (!vanillaPresetSlots.TryGetValue(slotName, out plateTplStr) || !ItemValidator.IsValidMongoId(plateTplStr))
                    continue;
            }

            bool isLocked = firstFilter.Locked == true;
            if (!isLocked)
            {
                // Keep default removable plate attached when buying from trader
                childList.Add((slotName, plateTplStr));
                continue;
            }

            perSlotMap.TryGetValue(slotName, out var slotOv);
            int? effClass = slotOv?.ArmorClass ?? cfg.InsertUniformArmorClass;
            int? effDur = slotOv?.MaxDurability ?? cfg.InsertUniformMaxDurability;
            string? effMat = !string.IsNullOrWhiteSpace(slotOv?.ArmorMaterial)
                ? slotOv.ArmorMaterial
                : (!string.IsNullOrWhiteSpace(cfg.InsertUniformMaterial) ? cfg.InsertUniformMaterial : null);

            bool slotHasOverride = effClass.HasValue || effDur.HasValue || !string.IsNullOrWhiteSpace(effMat);
            if (!hasAnyInsertOverride || !slotHasOverride)
            {
                // Keep vanilla built-in insert untouched when this specific slot has no override
                childList.Add((slotName, plateTplStr));
                continue;
            }

            // Generate deterministic independent ID for this derived built-in insert
            var derivedInsertHex = ItemValidator.ComputeDerivedInsertId(def.Id, slotName);
            var derivedInsertId = new MongoId(derivedInsertHex);
            var origInsertId = new MongoId(plateTplStr);

            if (!_templateTable.Items.ContainsKey(derivedInsertId) &&
                _templateTable.Items.TryGetValue(origInsertId, out var origInsertTpl))
            {
                var insertOverrides = new TemplateItemProperties();
                if (effClass.HasValue) insertOverrides.ArmorClass = effClass.Value;
                if (effDur.HasValue && effDur.Value > 0)
                {
                    insertOverrides.MaxDurability = effDur.Value;
                    insertOverrides.Durability = effDur.Value;
                }
                if (!string.IsNullOrWhiteSpace(effMat) &&
                    Enum.TryParse<ArmorMaterial>(NormalizeArmorMaterialName(effMat), ignoreCase: true, out var insMat))
                {
                    insertOverrides.ArmorMaterial = insMat;
                }

                var insertDetails = new NewItemFromCloneDetails
                {
                    ItemTplToClone = origInsertId,
                    NewId = derivedInsertId,
                    ParentId = origInsertTpl.Parent,
                    NewItemName = $"{def.InternalName}_{slotName}_insert",
                    OverrideProperties = insertOverrides,
                    AddToHandbook = false,
                    AddToFleaPriceDb = false,
                    Locales = BuildInsertLocaleMap(plateTplStr, slotName, def)
                };

                var insResult = _customItemService.CreateItemFromClone(insertDetails, Assembly.GetExecutingAssembly());
                if (insResult != null && insResult.Success)
                {
                    firstFilter.Filter = new HashSet<MongoId> { derivedInsertId };
                    firstFilter.Plate = derivedInsertId;
                    childList.Add((slotName, derivedInsertHex));
                }
                else
                {
                    childList.Add((slotName, plateTplStr));
                }
            }
            else if (_templateTable.Items.ContainsKey(derivedInsertId))
            {
                firstFilter.Filter = new HashSet<MongoId> { derivedInsertId };
                firstFilter.Plate = derivedInsertId;
                childList.Add((slotName, derivedInsertHex));
            }
        }

        if (childList.Count > 0)
        {
            ClonedArmorChildren[def.Id] = childList;
            RegisterDefaultArmorPreset(def, childList);
        }
    }

    private Dictionary<string, string> FindDefaultPresetChildren(string cloneTplId)
    {
        var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var presets = _globalTable.ItemPresets;
        if (presets == null) return map;

        var preset = presets.Values.FirstOrDefault(p =>
            p?.Items != null &&
            string.Equals(p.Encyclopedia, cloneTplId, StringComparison.OrdinalIgnoreCase));
        if (preset?.Items == null) return map;

        foreach (var it in preset.Items)
        {
            if (it == null || string.IsNullOrWhiteSpace(it.SlotId) || string.IsNullOrWhiteSpace(it.ParentId)) continue;
            if (string.Equals(it.ParentId, preset.Parent.ToString(), StringComparison.OrdinalIgnoreCase))
                map[it.SlotId] = it.Template.ToString();
        }
        return map;
    }

    private Dictionary<string, LocaleDetails> BuildInsertLocaleMap(string origInsertTplId, string slotName, CustomItemDefinition parentDef)
    {
        var parentLocales = BuildLocaleMap(parentDef);
        var result = new Dictionary<string, LocaleDetails>();
        foreach (var (lang, lazy) in _localeTable.Global)
        {
            Dictionary<string, string>? dict = null;
            try { dict = lazy.Value; } catch { }

            string? origName = null, origShort = null, origDesc = null;
            if (dict != null)
            {
                dict.TryGetValue($"{origInsertTplId} Name", out origName);
                dict.TryGetValue($"{origInsertTplId} ShortName", out origShort);
                dict.TryGetValue($"{origInsertTplId} Description", out origDesc);
            }

            parentLocales.TryGetValue(lang, out var pLoc);
            var fallbackName = $"{pLoc?.Name ?? parentDef.InternalName} ({slotName})";
            result[lang] = new LocaleDetails
            {
                Name = !string.IsNullOrWhiteSpace(origName) ? origName : fallbackName,
                ShortName = !string.IsNullOrWhiteSpace(origShort) ? origShort : slotName,
                Description = !string.IsNullOrWhiteSpace(origDesc) ? origDesc : (pLoc?.Description ?? string.Empty)
            };
        }
        return result;
    }

    /// <summary>
    /// Registers a default ItemPreset in GlobalTable.ItemPresets so Flea Market (Ragfair) listings
    /// for custom armor/helmets include all built-in soft armor inserts and default plates.
    /// </summary>
    private void RegisterDefaultArmorPreset(CustomItemDefinition def, List<(string SlotName, string PlateTplId)> children)
    {
        var presets = _globalTable.ItemPresets;
        if (presets == null) return;

        var presetHex = ItemValidator.ComputeSha256Hex($"preset_{def.Id}")[..24];
        var presetId = new MongoId(presetHex);
        if (presets.ContainsKey(presetId)) return;

        var rootItemHex = ItemValidator.ComputeSha256Hex($"preset_root_{def.Id}")[..24];
        var rootItemId = new MongoId(rootItemHex);

        var items = new List<Item>
        {
            new()
            {
                Id = rootItemId,
                Template = new MongoId(def.Id)
            }
        };

        foreach (var (slotName, plateTplId) in children)
        {
            if (!ItemValidator.IsValidMongoId(plateTplId)) continue;
            var childHex = ItemValidator.ComputeSha256Hex($"preset_child_{def.Id}_{slotName}_{plateTplId}")[..24];
            items.Add(new Item
            {
                Id = new MongoId(childHex),
                Template = new MongoId(plateTplId),
                ParentId = rootItemId,
                SlotId = slotName
            });
        }

        presets[presetId] = new Preset
        {
            Id = presetId,
            Type = "Preset",
            ChangeWeaponName = false,
            Name = $"{def.InternalName}_default",
            Parent = rootItemId,
            Encyclopedia = def.Id,
            Items = items
        };
    }

    private static void ApplyContainerOverrides(TemplateItemProperties props, ItemPropertiesConfig cfg)
    {
        if (props.Grids == null) return;
        var grids = props.Grids.ToList();
        if (grids.Count == 0) return;

        bool hasSizeOverride = (cfg.ContainerCellsH.HasValue && cfg.ContainerCellsH.Value > 0) ||
                               (cfg.ContainerCellsV.HasValue && cfg.ContainerCellsV.Value > 0);
        string mode = string.IsNullOrWhiteSpace(cfg.ContainerFilterMode) ? "Inherit" : cfg.ContainerFilterMode;

        if (!hasSizeOverride && !cfg.ContainerMergeSingleGrid && !cfg.ContainerAllowNesting &&
            mode.Equals("Inherit", StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        if (cfg.ContainerMergeSingleGrid && grids.Count > 1)
        {
            grids = new List<Grid> { grids[0] };
            props.Grids = grids;
        }

        var firstGridProps = grids[0].Properties;
        if (firstGridProps != null)
        {
            if (cfg.ContainerCellsH.HasValue && cfg.ContainerCellsH.Value > 0)
                firstGridProps.CellsH = cfg.ContainerCellsH.Value;
            if (cfg.ContainerCellsV.HasValue && cfg.ContainerCellsV.Value > 0)
                firstGridProps.CellsV = cfg.ContainerCellsV.Value;
        }

        foreach (var grid in grids)
        {
            if (grid.Properties == null) continue;

            if (mode.Equals("Unrestricted", StringComparison.OrdinalIgnoreCase))
            {
                if (cfg.ContainerAllowNesting)
                {
                    // In EFT, an empty Filters list (filters: []) means NO restrictions (same as Stash & Sorting Table).
                    // A GridFilter with an empty Filter HashSet means "whitelist empty = allow NOTHING"!
                    grid.Properties.Filters = new List<GridFilter>();
                }
                else
                {
                    var excluded = new HashSet<MongoId>();
                    if (grid.Properties.Filters != null)
                    {
                        foreach (var f in grid.Properties.Filters)
                        {
                            if (f.ExcludedFilter == null) continue;
                            foreach (var ex in f.ExcludedFilter) excluded.Add(ex);
                        }
                    }

                    grid.Properties.Filters = new List<GridFilter>
                    {
                        new()
                        {
                            Filter = new HashSet<MongoId> { new MongoId("54009119af1c881c07000029") }, // Root Item base class
                            ExcludedFilter = excluded
                        }
                    };
                }
            }
            else if (mode.Equals("Custom", StringComparison.OrdinalIgnoreCase))
            {
                var allowed = new HashSet<MongoId>();
                foreach (var pid in cfg.ContainerAllowedParents ?? new List<string>())
                {
                    if (ItemValidator.IsValidMongoId(pid))
                        allowed.Add(new MongoId(pid));
                }

                var excluded = new HashSet<MongoId>();
                if (!cfg.ContainerAllowNesting && grid.Properties.Filters != null)
                {
                    foreach (var f in grid.Properties.Filters)
                    {
                        if (f.ExcludedFilter == null) continue;
                        foreach (var ex in f.ExcludedFilter) excluded.Add(ex);
                    }
                }

                if (allowed.Count == 0 && !cfg.ContainerAllowNesting)
                {
                    // Guard against empty whitelist rejecting every item: inherit vanilla filter instead
                    continue;
                }

                grid.Properties.Filters = allowed.Count == 0 && cfg.ContainerAllowNesting
                    ? new List<GridFilter>()
                    : new List<GridFilter>
                    {
                        new()
                        {
                            Filter = allowed,
                            ExcludedFilter = excluded
                        }
                    };
            }
            else if (cfg.ContainerAllowNesting && grid.Properties.Filters != null)
            {
                foreach (var f in grid.Properties.Filters)
                    f.ExcludedFilter = new HashSet<MongoId>();
            }
        }
    }

    private void RegisterCustomBuffGroup(string groupKey, List<CustomStimBuffEntry> entries)
    {
        var buffsDict = _globalTable.Configuration?.Health?.Effects?.Stimulator?.Buffs;
        if (buffsDict == null) return;

        var list = entries.Select(e => new StimulatorBuff
        {
            BuffType = e.BuffType,
            Value = e.Value,
            Delay = e.Delay,
            Duration = e.Duration,
            Chance = e.Chance,
            AbsoluteValue = e.AbsoluteValue,
            SkillName = e.SkillName ?? string.Empty
        }).ToList();

        buffsDict[groupKey] = list;
    }

    private static void ApplyEffectsOverrides(TemplateItemProperties props, ItemEffectsConfig effects)
    {
        var healthMap = new Dictionary<HealthFactor, EffectsHealthProperties>();
        if (effects.EnergyDelta.HasValue && Math.Abs(effects.EnergyDelta.Value) > 0.0001)
            healthMap[HealthFactor.Energy] = new EffectsHealthProperties { Value = effects.EnergyDelta.Value };
        if (effects.HydrationDelta.HasValue && Math.Abs(effects.HydrationDelta.Value) > 0.0001)
            healthMap[HealthFactor.Hydration] = new EffectsHealthProperties { Value = effects.HydrationDelta.Value };
        props.EffectsHealth = healthMap;

        var damageMap = new Dictionary<DamageEffectType, EffectsDamageProperties>();
        foreach (var (key, entry) in effects.DamageEffects)
        {
            if (!entry.Enabled) continue;
            if (!Enum.TryParse<DamageEffectType>(key, ignoreCase: true, out var dmgType)) continue;
            damageMap[dmgType] = new EffectsDamageProperties
            {
                Delay = entry.Delay,
                Duration = entry.Duration,
                FadeOut = entry.FadeOut,
                Cost = entry.Cost,
                HealthPenaltyMin = entry.HealthPenaltyMin,
                HealthPenaltyMax = entry.HealthPenaltyMax
            };
        }
        props.EffectsDamage = damageMap;
    }

    private bool IsAmmoTemplate(MongoId parentId, CustomItemDefinition def)
    {
        if (ItemValidator.IsAmmoItem(def))
            return true;

        var cur = parentId;
        for (int depth = 0; depth < 10; depth++)
        {
            if (string.Equals(cur.ToString(), "5485a8684bdc2da71d8b4567", StringComparison.OrdinalIgnoreCase))
                return true;
            if (!_templateTable.Items.TryGetValue(cur, out var tpl) || string.IsNullOrWhiteSpace(tpl.Parent.ToString()))
                break;
            cur = tpl.Parent;
        }
        return false;
    }

    private string FindHandbookParent(string cloneTpl)
    {
        var items = _templateTable.Handbook?.Items;
        if (items != null)
        {
            var match = items.FirstOrDefault(h => h.Id.ToString().Equals(cloneTpl, StringComparison.OrdinalIgnoreCase));
            if (match != null && !string.IsNullOrWhiteSpace(match.ParentId))
                return match.ParentId;
        }
        return "5b47574386f77428ca22b338"; // Medical supplies default
    }

    private Dictionary<string, LocaleDetails> BuildLocaleMap(CustomItemDefinition def)
    {
        var fallback = def.Locales.TryGetValue("ch", out var ch) && !string.IsNullOrWhiteSpace(ch.Name)
            ? ch
            : def.Locales.Values.FirstOrDefault(v => !string.IsNullOrWhiteSpace(v.Name)) ?? new ItemLocaleText { Name = def.InternalName, ShortName = def.InternalName };

        var enFallback = def.Locales.TryGetValue("en", out var en) && !string.IsNullOrWhiteSpace(en.Name) ? en : fallback;

        var map = new Dictionary<string, LocaleDetails>();
        foreach (var lang in _localeTable.Global.Keys)
        {
            var src = def.Locales.TryGetValue(lang, out var exact) && !string.IsNullOrWhiteSpace(exact.Name)
                ? exact
                : (lang.Equals("ch", StringComparison.OrdinalIgnoreCase) ? fallback : enFallback);

            map[lang] = new LocaleDetails
            {
                Name = src.Name,
                ShortName = string.IsNullOrWhiteSpace(src.ShortName) ? src.Name : src.ShortName,
                Description = src.Description ?? string.Empty
            };
        }

        return map;
    }
}

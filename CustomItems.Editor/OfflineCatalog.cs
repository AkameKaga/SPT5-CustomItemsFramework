using System.IO;
using System.Text.Json;

namespace CustomItems.Editor;

public sealed record VanillaArmorInsertInfo(string SlotName, string PlateTpl, int ArmorClass, int MaxDurability, string ArmorMaterial);

public sealed record OfflineVanillaItem(
    string Id,
    string NameCh,
    string NameEn,
    string ShortNameCh,
    string ShortNameEn,
    string ParentId,
    string GroupKey, // medical | food | drinks | weapon_mods | ammo | containers | armor_plates | armor | other
    string PrefabPath,
    string UsePrefabPath,
    double Weight = 0.4,
    int Width = 1,
    int Height = 1,
    int StackMaxSize = 1,
    int? ProjectileCount = null,
    int? ArmorClass = null,
    int? MaxDurability = null,
    string ArmorMaterial = "",
    double? BluntThroughput = null,
    double? SpeedPenalty = null,
    double? MousePenalty = null,
    double? ErgoPenalty = null,
    bool IsMuzzleDevice = false);

public sealed record OfflineTrader(string Id, string Nickname);

/// <summary>
/// Loads vanilla items, Chinese/English locales, traders, and stimulator buffs
/// directly from SPT_Runtime/SPT_Data/database/ offline.
/// </summary>
public sealed class OfflineCatalog
{
    // EFT Base Node Parent IDs for accurate recursive classification
    private const string NodeMeds = "543be5664bdc2dd4348b4569";
    private const string NodeFoodDrink = "543be6674bdc2df1348b4569";
    private const string NodeFood = "5448e8d04bdc2ddf718b4569";
    private const string NodeDrink = "5448e8d64bdc2dce718b4568";
    private const string NodeMod = "5448fe124bdc2da5018b4567";
    private const string NodeMuzzleBase = "5448fe7a4bdc2d6f028b456b";
    private const string NodeSilencer = "550aa4cd4bdc2dd8348b456c";
    private const string NodeFlashHider = "550aa4bf4bdc2dd6348b456b";
    private const string NodeMuzzleCombo = "550aa4dd4bdc2dc9348b4569";
    private const string NodeAmmo = "5485a8684bdc2da71d8b4567";
    private const string NodeSimpleContainer = "5795f317245977243854e041";
    private const string NodeMobContainer = "5448bf274bdc2dfc2f8b456a";
    private const string NodeLockableContainer = "5671435f4bdc2d96058b4569";
    private const string NodeBackpack = "5448e53e4bdc2d60728b4567";
    private const string NodeVest = "5448e5284bdc2dcb718b4567";
    private const string NodeArmor = "5448e54d4bdc2dcc718b4568";
    private const string NodeHeadwear = "5a341c4086f77401f2541505";
    private const string NodeFaceCover = "5a341c4686f77469e155819e";
    private const string NodeVisors = "5448e5724bdc2ddf718b4568";
    private const string NodeHelmetGear = "6ae87504d7d0b1a8d6032d4b";
    private const string NodeArmorPlate = "644120aa86ffbe10ee032b6f";
    private const string NodeArmorPlateLegacy = "644120aa86f7745785564044";
    private const string NodeBuiltInInserts = "65649eb40bf0ed77b8044453";

    private readonly string _sptRoot;
    private string _sptDataDir;
    private readonly object _loadLock = new();
    private bool _loaded;

    public string ResolvedDatabaseDir => _sptDataDir;
    public string LastError { get; private set; } = string.Empty;
    public int TotalItemCount { get { EnsureLoaded(); return _items.Count; } }

    private List<OfflineVanillaItem> _items = new();
    private Dictionary<string, OfflineVanillaItem> _itemsById = new(StringComparer.OrdinalIgnoreCase);
    private Dictionary<string, List<VanillaArmorInsertInfo>> _lockedInsertsByItem = new(StringComparer.OrdinalIgnoreCase);
    private List<OfflineTrader> _traders = new();
    private List<string> _buffs = new();
    private List<string> _buffTypes = new();

    public List<VanillaArmorInsertInfo> GetLockedArmorInserts(string? tplId)
    {
        if (string.IsNullOrWhiteSpace(tplId)) return new();
        EnsureLoaded();
        return _lockedInsertsByItem.TryGetValue(tplId.Trim(), out var list) ? list : new();
    }

    private static readonly JsonDocumentOptions DocOpts = new()
    {
        AllowTrailingCommas = true,
        CommentHandling = JsonCommentHandling.Skip
    };

    private static readonly JsonSerializerOptions DictOpts = new()
    {
        AllowTrailingCommas = true,
        ReadCommentHandling = JsonCommentHandling.Skip
    };

    public OfflineCatalog(string sptRoot)
    {
        _sptRoot = sptRoot;
        _sptDataDir = ResolveDatabaseDir(sptRoot);
    }

    private static string ResolveDatabaseDir(string sptRoot)
    {
        string[] candidates =
        {
            Path.Combine(sptRoot, "SPT_Runtime", "SPT_Data", "database"),
            Path.Combine(sptRoot, "SPT", "SPT_Data", "database"),
            Path.Combine(sptRoot, "SPT_Data", "database")
        };
        foreach (var c in candidates)
        {
            if (File.Exists(Path.Combine(c, "templates", "items.json")))
                return c;
        }
        return candidates[0];
    }

    private static string ReadTextShared(string path)
    {
        using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        using var sr = new StreamReader(fs, System.Text.Encoding.UTF8, detectEncodingFromByteOrderMarks: true);
        return sr.ReadToEnd();
    }

    public void EnsureLoaded()
    {
        if (_loaded) return;
        lock (_loadLock)
        {
            if (_loaded) return;
            try
            {
                _sptDataDir = ResolveDatabaseDir(_sptRoot);
                LastError = string.Empty;
                LoadTraders();
                LoadBuffs();
                LoadItems();
            }
            catch (Exception ex)
            {
                LastError = $"{ex.GetType().Name}: {ex.Message}";
            }
            _loaded = true;
        }
    }

    public List<OfflineTrader> GetTraders() { EnsureLoaded(); return _traders; }
    public List<string> GetBuffs() { EnsureLoaded(); return _buffs; }
    public List<string> GetBuffTypes() { EnsureLoaded(); return _buffTypes; }
    public HashSet<string> GetAllVanillaItemIds()
    {
        EnsureLoaded();
        return new HashSet<string>(_itemsById.Keys, StringComparer.OrdinalIgnoreCase);
    }

    public OfflineVanillaItem? GetItemById(string? tplId)
    {
        if (string.IsNullOrWhiteSpace(tplId)) return null;
        EnsureLoaded();
        return _itemsById.TryGetValue(tplId.Trim(), out var item) ? item : null;
    }

    public List<OfflineVanillaItem> SearchItems(string? query, string groupFilter = "supported", bool usableOnly = false, int limit = 0)
    {
        EnsureLoaded();
        var q = (query ?? string.Empty).Trim();
        var results = new List<OfflineVanillaItem>(limit > 0 ? Math.Min(limit, 128) : 512);

        foreach (var it in _items)
        {
            if (usableOnly && string.IsNullOrWhiteSpace(it.UsePrefabPath)) continue;

            if (groupFilter == "supported")
            {
                if (it.GroupKey == "other") continue;
            }
            else if (groupFilter.Equals("muzzles", StringComparison.OrdinalIgnoreCase))
            {
                if (!it.IsMuzzleDevice) continue;
            }
            else if (groupFilter.Equals("armor", StringComparison.OrdinalIgnoreCase))
            {
                if (!it.GroupKey.Equals("armor", StringComparison.OrdinalIgnoreCase) &&
                    !it.GroupKey.Equals("armor_plates", StringComparison.OrdinalIgnoreCase))
                    continue;
            }
            else if (!string.IsNullOrEmpty(groupFilter) && groupFilter != "all")
            {
                if (!it.GroupKey.Equals(groupFilter, StringComparison.OrdinalIgnoreCase)) continue;
            }

            if (!string.IsNullOrEmpty(q) &&
                !it.Id.Contains(q, StringComparison.OrdinalIgnoreCase) &&
                !it.NameCh.Contains(q, StringComparison.OrdinalIgnoreCase) &&
                !it.NameEn.Contains(q, StringComparison.OrdinalIgnoreCase) &&
                !it.ShortNameCh.Contains(q, StringComparison.OrdinalIgnoreCase) &&
                !it.ShortNameEn.Contains(q, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            results.Add(it);
            if (limit > 0 && results.Count >= limit) break;
        }
        return results;
    }

    private void LoadTraders()
    {
        var list = new List<OfflineTrader> { new("696900000000000000000001", "AkameKaga (独立商人)") };

        var tradersDir = Path.Combine(_sptDataDir, "traders");
        if (Directory.Exists(tradersDir))
        {
            foreach (var dir in Directory.EnumerateDirectories(tradersDir))
            {
                var baseFile = Path.Combine(dir, "base.json");
                if (!File.Exists(baseFile)) continue;
                try
                {
                    using var doc = JsonDocument.Parse(File.ReadAllText(baseFile));
                    var root = doc.RootElement;
                    var id = root.TryGetProperty("_id", out var idEl) ? idEl.GetString() : null;
                    var nick = root.TryGetProperty("nickname", out var nEl) ? nEl.GetString() : id;
                    if (!string.IsNullOrWhiteSpace(id) && !string.Equals(nick, "ragfair", StringComparison.OrdinalIgnoreCase))
                        list.Add(new OfflineTrader(id, nick ?? id));
                }
                catch { }
            }
        }

        _traders = list
            .OrderByDescending(t => t.Id == "696900000000000000000001")
            .ThenBy(t => t.Nickname)
            .ToList();
    }

    private void LoadBuffs()
    {
        var path = Path.Combine(_sptDataDir, "globals.json");
        if (!File.Exists(path)) return;
        try
        {
            using var doc = JsonDocument.Parse(ReadTextShared(path), DocOpts);
            if (doc.RootElement.TryGetProperty("config", out var cfg) &&
                cfg.TryGetProperty("Health", out var health) &&
                health.TryGetProperty("Effects", out var eff) &&
                eff.TryGetProperty("Stimulator", out var stim) &&
                stim.TryGetProperty("Buffs", out var buffs) &&
                buffs.ValueKind == JsonValueKind.Object)
            {
                _buffs = buffs.EnumerateObject().Select(p => p.Name).OrderBy(x => x).ToList();
                var discoveredTypes = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach (var grp in buffs.EnumerateObject())
                {
                    if (grp.Value.ValueKind != JsonValueKind.Array) continue;
                    foreach (var el in grp.Value.EnumerateArray())
                    {
                        if (el.TryGetProperty("BuffType", out var bt) && bt.ValueKind == JsonValueKind.String)
                        {
                            var s = bt.GetString();
                            if (!string.IsNullOrWhiteSpace(s)) discoveredTypes.Add(s);
                        }
                    }
                }
                _buffTypes = discoveredTypes.OrderBy(x => x).ToList();
            }
        }
        catch (Exception ex) { LastError = $"globals.json: {ex.Message}"; }
    }

    private void LoadItems()
    {
        var itemsPath = Path.Combine(_sptDataDir, "templates", "items.json");
        if (!File.Exists(itemsPath))
        {
            LastError = $"未找到原版物品库文件: {itemsPath}";
            return;
        }

        var chMap = LoadLocaleMap(Path.Combine(_sptDataDir, "locales", "global", "ch.json"));
        var enMap = LoadLocaleMap(Path.Combine(_sptDataDir, "locales", "global", "en.json"));

        var parentOf = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var armorStats = new Dictionary<string, (int cls, int dur, string mat)>(StringComparer.OrdinalIgnoreCase);
        var rawLockedSlots = new Dictionary<string, List<(string slotName, string plateTpl)>>(StringComparer.OrdinalIgnoreCase);
        var rawItems = new List<(string id, string parent, string name, string prefab, string usePrefab, double weight, int width, int height, int stackMax, int? projCount, int aCls, int aDur, string aMat, double? blunt, double? spdPen, double? msePen, double? ergPen, bool hasPlateColliders)>(4096);

        try
        {
            using var doc = JsonDocument.Parse(ReadTextShared(itemsPath), DocOpts);
            foreach (var prop in doc.RootElement.EnumerateObject())
            {
                var obj = prop.Value;
                var id = prop.Name;
                var parent = obj.TryGetProperty("_parent", out var parEl) ? parEl.GetString() ?? "" : "";
                if (!string.IsNullOrEmpty(parent)) parentOf[id] = parent;

                if (!obj.TryGetProperty("_type", out var tEl) || tEl.GetString() != "Item") continue;
                if (!obj.TryGetProperty("_props", out var props) || props.ValueKind != JsonValueKind.Object) continue;

                var fallbackName = obj.TryGetProperty("_name", out var nEl) ? nEl.GetString() ?? id : id;
                var prefabPath = GetNestedString(props, "Prefab", "path");
                var usePrefabPath = GetNestedString(props, "UsePrefab", "path");
                double weight = props.TryGetProperty("Weight", out var wEl) && wEl.ValueKind == JsonValueKind.Number ? wEl.GetDouble() : 0.4;
                int width = props.TryGetProperty("Width", out var wdEl) && wdEl.ValueKind == JsonValueKind.Number ? Math.Max(1, wdEl.GetInt32()) : 1;
                int height = props.TryGetProperty("Height", out var htEl) && htEl.ValueKind == JsonValueKind.Number ? Math.Max(1, htEl.GetInt32()) : 1;
                int stackMax = props.TryGetProperty("StackMaxSize", out var stEl) && stEl.ValueKind == JsonValueKind.Number ? Math.Max(1, stEl.GetInt32()) : 1;
                int? projCount = props.TryGetProperty("ProjectileCount", out var pcEl) && pcEl.ValueKind == JsonValueKind.Number ? pcEl.GetInt32() : null;

                // Capture armorClass (stored as JSON String e.g. "4" in EFT items.json!) / MaxDurability / ArmorMaterial
                int aCls = 0;
                if (props.TryGetProperty("armorClass", out var acEl))
                {
                    if (acEl.ValueKind == JsonValueKind.Number) aCls = acEl.GetInt32();
                    else if (acEl.ValueKind == JsonValueKind.String && int.TryParse(acEl.GetString(), out var parsedCls)) aCls = parsedCls;
                }
                int aDur = props.TryGetProperty("MaxDurability", out var adEl) && adEl.ValueKind == JsonValueKind.Number ? (int)Math.Round(adEl.GetDouble()) : 0;
                string aMat = props.TryGetProperty("ArmorMaterial", out var amEl) && amEl.ValueKind == JsonValueKind.String ? amEl.GetString() ?? "" : "";
                double? blunt = props.TryGetProperty("BluntThroughput", out var btEl) && btEl.ValueKind == JsonValueKind.Number ? btEl.GetDouble() : null;
                double? spdPen = props.TryGetProperty("speedPenaltyPercent", out var spEl) && spEl.ValueKind == JsonValueKind.Number ? spEl.GetDouble() : null;
                double? msePen = props.TryGetProperty("mousePenalty", out var mpEl) && mpEl.ValueKind == JsonValueKind.Number ? mpEl.GetDouble() : null;
                double? ergPen = props.TryGetProperty("weaponErgonomicPenalty", out var epEl) && epEl.ValueKind == JsonValueKind.Number ? epEl.GetDouble() : null;
                bool hasPlateColliders = props.TryGetProperty("armorPlateColliders", out var colEl) && colEl.ValueKind == JsonValueKind.Array && colEl.GetArrayLength() > 0;

                rawItems.Add((id, parent, fallbackName, prefabPath, usePrefabPath, weight, width, height, stackMax, projCount, aCls, aDur, aMat, blunt, spdPen, msePen, ergPen, hasPlateColliders));

                if (aCls > 0 || aDur > 0 || !string.IsNullOrEmpty(aMat))
                    armorStats[id] = (aCls, aDur, aMat);

                // Capture locked built-in soft armor insert slots (Soft_armor_*, Collar, Groin, Helmet_top, etc.)
                if (props.TryGetProperty("Slots", out var slotsEl) && slotsEl.ValueKind == JsonValueKind.Array)
                {
                    List<(string, string)>? slotList = null;
                    foreach (var s in slotsEl.EnumerateArray())
                    {
                        var sName = s.TryGetProperty("_name", out var snEl) ? snEl.GetString() ?? "" : "";
                        if (string.IsNullOrEmpty(sName)) continue;
                        if (!s.TryGetProperty("_props", out var sp) || !sp.TryGetProperty("filters", out var flArr) || flArr.ValueKind != JsonValueKind.Array)
                            continue;
                        foreach (var f in flArr.EnumerateArray())
                        {
                            bool locked = f.TryGetProperty("locked", out var lkEl) && lkEl.ValueKind == JsonValueKind.True;
                            string plate = f.TryGetProperty("Plate", out var plEl) && plEl.ValueKind == JsonValueKind.String ? plEl.GetString() ?? "" : "";
                            if (locked && !string.IsNullOrEmpty(plate))
                            {
                                slotList ??= new();
                                slotList.Add((sName, plate));
                            }
                            break;
                        }
                    }
                    if (slotList != null && slotList.Count > 0)
                        rawLockedSlots[id] = slotList;
                }
            }
        }
        catch (Exception ex)
        {
            LastError = $"解析 items.json 失败 ({itemsPath}): {ex.GetType().Name}: {ex.Message}";
        }

        // Resolve locked insert stats
        var resolvedInserts = new Dictionary<string, List<VanillaArmorInsertInfo>>(rawLockedSlots.Count, StringComparer.OrdinalIgnoreCase);
        foreach (var (ownerId, sList) in rawLockedSlots)
        {
            var infos = new List<VanillaArmorInsertInfo>(sList.Count);
            foreach (var (sName, plateTpl) in sList)
            {
                armorStats.TryGetValue(plateTpl, out var st);
                infos.Add(new VanillaArmorInsertInfo(sName, plateTpl, st.cls, st.dur, st.mat ?? ""));
            }
            resolvedInserts[ownerId] = infos;
        }
        _lockedInsertsByItem = resolvedInserts;

        string Classify(string parentId, bool hasPlateColliders)
        {
            var cur = parentId;
            for (int depth = 0; depth < 12 && !string.IsNullOrEmpty(cur); depth++)
            {
                // Internal locked soft-armor liners are auto-cloned via parent armor/helmet, not standalone picker items
                if (cur == NodeBuiltInInserts) return "other";
                if (cur == NodeArmorPlate || cur == NodeArmorPlateLegacy)
                    return hasPlateColliders ? "armor_plates" : "other";
                if (cur == NodeDrink) return "drinks";
                if (cur == NodeFood) return "food";
                if (cur == NodeFoodDrink) return "food";
                if (cur == NodeMeds) return "medical";
                if (cur == NodeMod) return "weapon_mods";
                if (cur == NodeAmmo) return "ammo";
                if (cur == NodeArmor || cur == NodeHeadwear || cur == NodeFaceCover || cur == NodeVisors || cur == NodeHelmetGear) return "armor";
                if (cur == NodeSimpleContainer || cur == NodeMobContainer || cur == NodeLockableContainer ||
                    cur == NodeBackpack || cur == NodeVest) return "containers";
                if (!parentOf.TryGetValue(cur, out cur!)) break;
            }
            return "other";
        }

        bool IsMuzzle(string parentId)
        {
            var cur = parentId;
            for (int depth = 0; depth < 8 && !string.IsNullOrEmpty(cur); depth++)
            {
                if (cur == NodeMuzzleBase || cur == NodeSilencer || cur == NodeFlashHider || cur == NodeMuzzleCombo)
                    return true;
                if (!parentOf.TryGetValue(cur, out cur!)) break;
            }
            return false;
        }

        var list = new List<OfflineVanillaItem>(rawItems.Count);
        var dict = new Dictionary<string, OfflineVanillaItem>(rawItems.Count, StringComparer.OrdinalIgnoreCase);

        foreach (var (id, parent, fallback, prefab, usePrefab, weight, width, height, stackMax, projCount, aCls, aDur, aMat, blunt, spdPen, msePen, ergPen, hasPlateColliders) in rawItems)
        {
            var nameCh = Lookup(chMap, enMap, $"{id} Name") ?? fallback;
            var nameEn = Lookup(enMap, chMap, $"{id} Name") ?? fallback;
            var shortCh = Lookup(chMap, enMap, $"{id} ShortName") ?? nameCh;
            var shortEn = Lookup(enMap, chMap, $"{id} ShortName") ?? nameEn;
            var group = Classify(parent, hasPlateColliders);
            bool isMuzzle = IsMuzzle(parent);

            var entry = new OfflineVanillaItem(
                id, nameCh, nameEn, shortCh, shortEn, parent, group, prefab, usePrefab,
                weight, width, height, stackMax, projCount,
                aCls > 0 ? aCls : null,
                aDur > 0 ? aDur : null,
                aMat, blunt, spdPen, msePen, ergPen, isMuzzle);
            list.Add(entry);
            dict[id] = entry;
        }

        _items = list;
        _itemsById = dict;
    }

    private static Dictionary<string, string> LoadLocaleMap(string path)
    {
        if (!File.Exists(path)) return new();
        try { return JsonSerializer.Deserialize<Dictionary<string, string>>(ReadTextShared(path), DictOpts) ?? new(); }
        catch { return new(); }
    }

    private static string? Lookup(Dictionary<string, string> primary, Dictionary<string, string> fallback, string key)
    {
        if (primary.TryGetValue(key, out var v) && !string.IsNullOrWhiteSpace(v)) return v;
        if (fallback.TryGetValue(key, out var fb) && !string.IsNullOrWhiteSpace(fb)) return fb;
        return null;
    }

    private static string GetNestedString(JsonElement parent, string propName, string childName)
    {
        if (parent.TryGetProperty(propName, out var sub) &&
            sub.ValueKind == JsonValueKind.Object &&
            sub.TryGetProperty(childName, out var val))
        {
            return val.GetString() ?? string.Empty;
        }
        return string.Empty;
    }
}

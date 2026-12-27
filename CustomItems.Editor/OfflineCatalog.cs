using System.IO;
using System.Text.Json;

namespace CustomItems.Editor;

public sealed record OfflineVanillaItem(
    string Id,
    string NameCh,
    string NameEn,
    string ShortNameCh,
    string ShortNameEn,
    string ParentId,
    string GroupKey, // medical | food | drinks | weapon_mods | ammo | other
    string PrefabPath,
    string UsePrefabPath);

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
    private const string NodeAmmo = "5485a8684bdc2da71d8b4567";
    private const string NodeSimpleContainer = "5795f317245977243854e041";
    private const string NodeMobContainer = "5448bf274bdc2dfc2f8b456a";
    private const string NodeLockableContainer = "5671435f4bdc2d96058b4569";
    private const string NodeBackpack = "5448e53e4bdc2d60728b4567";
    private const string NodeVest = "5448e5284bdc2dcb718b4567";

    private readonly string _sptDataDir;
    private readonly object _loadLock = new();
    private bool _loaded;

    private List<OfflineVanillaItem> _items = new();
    private Dictionary<string, OfflineVanillaItem> _itemsById = new(StringComparer.OrdinalIgnoreCase);
    private List<OfflineTrader> _traders = new();
    private List<string> _buffs = new();

    public OfflineCatalog(string sptRoot)
    {
        _sptDataDir = Path.Combine(sptRoot, "SPT_Runtime", "SPT_Data", "database");
    }

    public void EnsureLoaded()
    {
        if (_loaded) return;
        lock (_loadLock)
        {
            if (_loaded) return;
            LoadTraders();
            LoadBuffs();
            LoadItems();
            _loaded = true;
        }
    }

    public List<OfflineTrader> GetTraders() { EnsureLoaded(); return _traders; }
    public List<string> GetBuffs() { EnsureLoaded(); return _buffs; }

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
            using var doc = JsonDocument.Parse(File.ReadAllText(path));
            if (doc.RootElement.TryGetProperty("config", out var cfg) &&
                cfg.TryGetProperty("Health", out var health) &&
                health.TryGetProperty("Effects", out var eff) &&
                eff.TryGetProperty("Stimulator", out var stim) &&
                stim.TryGetProperty("Buffs", out var buffs) &&
                buffs.ValueKind == JsonValueKind.Object)
            {
                _buffs = buffs.EnumerateObject().Select(p => p.Name).OrderBy(x => x).ToList();
            }
        }
        catch { }
    }

    private void LoadItems()
    {
        var itemsPath = Path.Combine(_sptDataDir, "templates", "items.json");
        if (!File.Exists(itemsPath)) return;

        var chMap = LoadLocaleMap(Path.Combine(_sptDataDir, "locales", "global", "ch.json"));
        var enMap = LoadLocaleMap(Path.Combine(_sptDataDir, "locales", "global", "en.json"));

        var parentOf = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var rawItems = new List<(string id, string parent, string name, string prefab, string usePrefab)>(4096);

        try
        {
            using var doc = JsonDocument.Parse(File.ReadAllText(itemsPath));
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
                rawItems.Add((id, parent, fallbackName, prefabPath, usePrefabPath));
            }
        }
        catch { }

        string Classify(string parentId)
        {
            var cur = parentId;
            for (int depth = 0; depth < 12 && !string.IsNullOrEmpty(cur); depth++)
            {
                if (cur == NodeDrink) return "drinks";
                if (cur == NodeFood) return "food";
                if (cur == NodeFoodDrink) return "food";
                if (cur == NodeMeds) return "medical";
                if (cur == NodeMod) return "weapon_mods";
                if (cur == NodeAmmo) return "ammo";
                if (cur == NodeSimpleContainer || cur == NodeMobContainer || cur == NodeLockableContainer ||
                    cur == NodeBackpack || cur == NodeVest) return "containers";
                if (!parentOf.TryGetValue(cur, out cur!)) break;
            }
            return "other";
        }

        var list = new List<OfflineVanillaItem>(rawItems.Count);
        var dict = new Dictionary<string, OfflineVanillaItem>(rawItems.Count, StringComparer.OrdinalIgnoreCase);

        foreach (var (id, parent, fallback, prefab, usePrefab) in rawItems)
        {
            var nameCh = Lookup(chMap, enMap, $"{id} Name") ?? fallback;
            var nameEn = Lookup(enMap, chMap, $"{id} Name") ?? fallback;
            var shortCh = Lookup(chMap, enMap, $"{id} ShortName") ?? nameCh;
            var shortEn = Lookup(enMap, chMap, $"{id} ShortName") ?? nameEn;
            var group = Classify(parent);

            var entry = new OfflineVanillaItem(id, nameCh, nameEn, shortCh, shortEn, parent, group, prefab, usePrefab);
            list.Add(entry);
            dict[id] = entry;
        }

        _items = list;
        _itemsById = dict;
    }

    private static Dictionary<string, string> LoadLocaleMap(string path)
    {
        if (!File.Exists(path)) return new();
        try { return JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(path)) ?? new(); }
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

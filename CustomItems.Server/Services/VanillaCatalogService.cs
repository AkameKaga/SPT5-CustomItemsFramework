using SPTarkov.DI.Annotations;
using SPTarkov.Server.Core.Models.Spt.Tables;

namespace CustomItems.Server.Services;

public sealed record VanillaItemSummary(
    string Id,
    string Name,
    string ShortName,
    string ParentId,
    string PrefabPath,
    string UsePrefabPath,
    double Weight,
    int Width,
    int Height,
    string ItemSound,
    string StimulatorBuffs);

public sealed record TraderSummary(string Id, string Nickname);

[Injectable(InjectionType.Singleton)]
public sealed class VanillaCatalogService
{
    private readonly TemplateTable _templateTable;
    private readonly LocaleTable _localeTable;
    private readonly TradersTable _tradersTable;
    private readonly GlobalTable _globalTable;

    public VanillaCatalogService(
        TemplateTable templateTable,
        LocaleTable localeTable,
        TradersTable tradersTable,
        GlobalTable globalTable)
    {
        _templateTable = templateTable;
        _localeTable = localeTable;
        _tradersTable = tradersTable;
        _globalTable = globalTable;
    }

    public List<VanillaItemSummary> SearchItems(string? query, bool usableOnly = false, int limit = 60)
    {
        var chLocale = GetLocaleDict("ch");
        var enLocale = GetLocaleDict("en");
        var q = (query ?? string.Empty).Trim();

        var list = new List<VanillaItemSummary>();
        foreach (var (id, tpl) in _templateTable.Items)
        {
            if (tpl.Type != "Item" || tpl.Properties == null) continue;
            var usePath = tpl.Properties.UsePrefab?.Path ?? string.Empty;
            if (usableOnly && string.IsNullOrWhiteSpace(usePath)) continue;

            var idStr = id.ToString();
            var name = LookupLocale(chLocale, enLocale, $"{idStr} Name") ?? tpl.Name ?? idStr;
            var shortName = LookupLocale(chLocale, enLocale, $"{idStr} ShortName") ?? name;

            if (!string.IsNullOrEmpty(q))
            {
                if (!idStr.Contains(q, StringComparison.OrdinalIgnoreCase) &&
                    !name.Contains(q, StringComparison.OrdinalIgnoreCase) &&
                    !shortName.Contains(q, StringComparison.OrdinalIgnoreCase) &&
                    !(tpl.Name?.Contains(q, StringComparison.OrdinalIgnoreCase) ?? false))
                {
                    continue;
                }
            }

            list.Add(new VanillaItemSummary(
                idStr,
                name,
                shortName,
                tpl.Parent.ToString(),
                tpl.Properties.Prefab?.Path ?? string.Empty,
                usePath,
                tpl.Properties.Weight,
                tpl.Properties.Width,
                tpl.Properties.Height,
                tpl.Properties.ItemSound ?? string.Empty,
                tpl.Properties.StimulatorBuffs ?? string.Empty));

            if (list.Count >= limit) break;
        }

        return list;
    }

    public List<TraderSummary> GetTraders()
    {
        var list = new List<TraderSummary>();
        foreach (var (id, trader) in _tradersTable)
        {
            if (trader?.Base == null) continue;
            var nick = trader.Base.Nickname ?? id.ToString();
            if (nick.Equals("ragfair", StringComparison.OrdinalIgnoreCase)) continue;
            list.Add(new TraderSummary(id.ToString(), nick));
        }
        return list
            .OrderByDescending(t => t.Id.Equals(AkameKagaTraderRegistrar.AkameKagaTraderId, StringComparison.OrdinalIgnoreCase))
            .ThenBy(t => t.Nickname)
            .ToList();
    }

    public List<string> GetStimulatorBuffGroups()
    {
        var buffs = _globalTable.Configuration?.Health?.Effects?.Stimulator?.Buffs;
        if (buffs == null) return new();
        return buffs.Keys.OrderBy(k => k).ToList();
    }

    private Dictionary<string, string>? GetLocaleDict(string lang)
    {
        if (_localeTable.Global.TryGetValue(lang, out var lazy))
        {
            try { return lazy.Value; } catch { }
        }
        return null;
    }

    private static string? LookupLocale(Dictionary<string, string>? primary, Dictionary<string, string>? fallback, string key)
    {
        if (primary != null && primary.TryGetValue(key, out var val) && !string.IsNullOrWhiteSpace(val)) return val;
        if (fallback != null && fallback.TryGetValue(key, out var fb) && !string.IsNullOrWhiteSpace(fb)) return fb;
        return null;
    }
}

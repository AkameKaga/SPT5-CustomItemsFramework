using CustomItems.Shared.Models;
using CustomItems.Shared.Validation;
using SPTarkov.Common.Models.Logging;
using SPTarkov.DI.Annotations;
using SPTarkov.Server.Core.DI;
using SPTarkov.Server.Core.Models.Common;
using SPTarkov.Server.Core.Models.Eft.Common;
using SPTarkov.Server.Core.Models.Eft.Common.Tables;
using SPTarkov.Server.Core.Models.Spt.Config;
using SPTarkov.Server.Core.Models.Spt.Tables;

namespace CustomItems.Server.Services;

/// <summary>
/// Stage 2A (OnLoadOrder.TraderRegistration + 10): Runs right AFTER AkameKagaTraderRegistrar
/// and BEFORE RagfairCallbacks, so AkameKaga's assort is populated before Flea Market offers generate.
/// </summary>
[Injectable(InjectionType.Singleton, TypePriority = OnLoadOrder.TraderRegistration + 1)]
public sealed class CustomItemTraderAssortLoader : IOnLoad
{
    private readonly ISptLogger<CustomItemTraderAssortLoader> _logger;
    private readonly CustomItemRegistrar _registrar;
    private readonly TradersTable _tradersTable;
    private readonly RagfairConfig _ragfairConfig;

    public CustomItemTraderAssortLoader(
        ISptLogger<CustomItemTraderAssortLoader> logger,
        CustomItemRegistrar registrar,
        TradersTable tradersTable,
        RagfairConfig ragfairConfig)
    {
        _logger = logger;
        _registrar = registrar;
        _tradersTable = tradersTable;
        _ragfairConfig = ragfairConfig;
    }

    public Task OnLoadAsync(CancellationToken cancellationToken = default)
    {
        int totalOffersAdded = RegisterPendingOffers();

        // Prevent SPT RagfairOfferGenerator from spamming "no assort found" for custom trader AkameKaga.
        // Items with CanSellOnRagfair=true still appear on Flea Market via dynamic offers and in AkameKaga's shop directly.
        var akameId = new MongoId(AkameKagaTraderRegistrar.AkameKagaTraderId);
        _ragfairConfig.Traders ??= new Dictionary<MongoId, bool>();
        _ragfairConfig.Traders[akameId] = false;
        if (_tradersTable.TryGetValue(akameId, out var akame) && akame.Base != null)
            akame.Base.RefreshTraderRagfairOffers = false;

        _logger.Success($"[CustomItems] 商人上架完成：已为独立商人 AkameKaga 及原版商人上架 {totalOffersAdded} 条商品。");
        return Task.CompletedTask;
    }

    /// <summary>
    /// Idempotent offer registration — called both at TraderRegistration+1 and PostLoad+50
    /// so custom traders added by third-party mods also receive their stock.
    /// </summary>
    public int RegisterPendingOffers()
    {
        int added = 0;
        foreach (var def in _registrar.RegisteredDefinitions)
        {
            int offerIdx = 0;
            foreach (var offer in def.Acquisition.TraderOffers.Where(o => o.Enabled))
            {
                if (RegisterTraderOffer(def.Id, offer, offerIdx))
                    added++;
                offerIdx++;
            }
        }
        return added;
    }

    private bool RegisterTraderOffer(string itemId, TraderOfferConfig offer, int offerIdx)
    {
        if (!ItemValidator.IsValidMongoId(offer.TraderId)) return false;
        var traderId = new MongoId(offer.TraderId);
        if (!_tradersTable.TryGetValue(traderId, out var trader) || trader.Assort == null) return false;

        var assortHex = ItemValidator.ComputeSha256Hex($"{itemId}_{offer.TraderId}_{offer.LoyaltyLevel}_{offerIdx}")[..24];
        var assortId = new MongoId(assortHex);

        trader.Assort.Items ??= new List<Item>();
        trader.Assort.BarterScheme ??= new Dictionary<MongoId, List<List<BarterScheme>>>();
        trader.Assort.LoyalLevelItems ??= new Dictionary<MongoId, int>();

        if (trader.Assort.Items.Any(i => i.Id == assortId)) return false;

        trader.Assort.Items.Add(new Item
        {
            Id = assortId,
            Template = new MongoId(itemId),
            ParentId = "hideout",
            SlotId = "hideout",
            Upd = new Upd
            {
                UnlimitedCount = offer.UnlimitedCount,
                StackObjectsCount = offer.UnlimitedCount ? 999999 : Math.Max(1, offer.StockCount),
                BuyRestrictionMax = offer.BuyRestrictionMax > 0 ? offer.BuyRestrictionMax : null,
                BuyRestrictionCurrent = offer.BuyRestrictionMax > 0 ? 0 : null
            }
        });

        // Attach cloned built-in armor inserts & default plates as child items so traders sell complete armor/helmets
        if (_registrar.ClonedArmorChildren.TryGetValue(itemId, out var children))
        {
            foreach (var (slotName, plateTplId) in children)
            {
                if (!ItemValidator.IsValidMongoId(plateTplId)) continue;
                var childHex = ItemValidator.ComputeSha256Hex($"{assortHex}_{slotName}_{plateTplId}")[..24];
                trader.Assort.Items.Add(new Item
                {
                    Id = new MongoId(childHex),
                    Template = new MongoId(plateTplId),
                    ParentId = assortId,
                    SlotId = slotName
                });
            }
        }

        var currencyTpl = ItemValidator.IsValidMongoId(offer.CurrencyTpl)
            ? new MongoId(offer.CurrencyTpl)
            : new MongoId("5449016a4bdc2d6f028b456f");

        trader.Assort.BarterScheme[assortId] = new List<List<BarterScheme>>
        {
            new()
            {
                new BarterScheme
                {
                    Count = Math.Max(1, offer.Price),
                    Template = currencyTpl
                }
            }
        };

        trader.Assort.LoyalLevelItems[assortId] = Math.Clamp(offer.LoyaltyLevel, 1, 4);

        if (!string.IsNullOrWhiteSpace(offer.UnlockQuestId) &&
            ItemValidator.IsValidMongoId(offer.UnlockQuestId) &&
            trader.QuestAssort != null)
        {
            if (!trader.QuestAssort.TryGetValue("success", out var successMap))
            {
                successMap = new Dictionary<MongoId, MongoId>();
                trader.QuestAssort["success"] = successMap;
            }
            successMap[assortId] = new MongoId(offer.UnlockQuestId);
        }

        return true;
    }
}

/// <summary>
/// Stage 2B (OnLoadOrder.PostLoad + 50): Runs AFTER all third-party mods (EpicsAIO, WTT, COTI, etc.)
/// have finished loading, wiring cross-mod slot/cartridge/chamber compatibility and static container loot spawns.
/// </summary>
[Injectable(TypePriority = OnLoadOrder.PostLoad + 50)]
public sealed class CustomItemPostLoadCompat : IOnLoad
{
    private readonly ISptLogger<CustomItemPostLoadCompat> _logger;
    private readonly CustomItemRegistrar _registrar;
    private readonly CustomItemTraderAssortLoader _assortLoader;
    private readonly TemplateTable _templateTable;
    private readonly LocationTable _locationTable;

    public CustomItemPostLoadCompat(
        ISptLogger<CustomItemPostLoadCompat> logger,
        CustomItemRegistrar registrar,
        CustomItemTraderAssortLoader assortLoader,
        TemplateTable templateTable,
        LocationTable locationTable)
    {
        _logger = logger;
        _registrar = registrar;
        _assortLoader = assortLoader;
        _templateTable = templateTable;
        _locationTable = locationTable;
    }

    public Task OnLoadAsync(CancellationToken cancellationToken = default)
    {
        int lateOffers = _assortLoader.RegisterPendingOffers();
        if (lateOffers > 0)
            _logger.Success($"[CustomItems] PostLoad 补充上架：已为第三方 Mod 自定义商人上架 {lateOffers} 条商品。");

        int totalSlotsInjected = 0;

        foreach (var def in _registrar.RegisteredDefinitions)
        {
            var newId = new MongoId(def.Id);
            totalSlotsInjected += InjectSlotCompatibility(newId, new MongoId(def.CloneFromTpl));

            if (def.Properties.ExtraCompatibleTpls is { Count: > 0 })
            {
                foreach (var extraTpl in def.Properties.ExtraCompatibleTpls.Distinct(StringComparer.OrdinalIgnoreCase))
                {
                    if (ItemValidator.IsValidMongoId(extraTpl) &&
                        !extraTpl.Equals(def.CloneFromTpl, StringComparison.OrdinalIgnoreCase))
                    {
                        totalSlotsInjected += InjectSlotCompatibility(newId, new MongoId(extraTpl));
                    }
                }
            }

            if (def.Acquisition.LootSpawn.Enabled && def.Acquisition.LootSpawn.RelativeProbability > 0)
            {
                RegisterLootSpawns(def.Id, def.CloneFromTpl, def.Acquisition.LootSpawn);
            }
        }

        _logger.Success($"[CustomItems] PostLoad 兼容完成：已为 {_registrar.RegisteredDefinitions.Count} 个独立物品注入 {totalSlotsInjected} 处原版及第三方 Mod（含 EpicsAIO）插槽兼容性。");
        return Task.CompletedTask;
    }

    private int InjectSlotCompatibility(MongoId newId, MongoId cloneId)
    {
        int injected = 0;
        foreach (var tpl in _templateTable.Items.Values)
        {
            var props = tpl.Properties;
            if (props == null) continue;

            injected += AddToSlotCollection(props.Slots, cloneId, newId);
            injected += AddToSlotCollection(props.Cartridges, cloneId, newId);
            injected += AddToSlotCollection(props.Chambers, cloneId, newId);
            injected += AddToStackSlotCollection(props.StackSlots, cloneId, newId);

            if (props.ConflictingItems != null && props.ConflictingItems.Contains(cloneId))
                props.ConflictingItems.Add(newId);
        }
        return injected;
    }

    private static int AddToSlotCollection(IEnumerable<Slot>? slots, MongoId cloneId, MongoId newId)
    {
        if (slots == null) return 0;
        int added = 0;
        foreach (var slot in slots)
        {
            var filters = slot?.Properties?.Filters;
            if (filters == null) continue;
            foreach (var f in filters)
            {
                if (f?.Filter != null && f.Filter.Contains(cloneId) && f.Filter.Add(newId))
                    added++;
            }
        }
        return added;
    }

    private static int AddToStackSlotCollection(IEnumerable<StackSlot>? slots, MongoId cloneId, MongoId newId)
    {
        if (slots == null) return 0;
        int added = 0;
        foreach (var slot in slots)
        {
            var filters = slot?.Properties?.Filters;
            if (filters == null) continue;
            foreach (var f in filters)
            {
                if (f?.Filter != null && f.Filter.Contains(cloneId) && f.Filter.Add(newId))
                    added++;
            }
        }
        return added;
    }

    private void RegisterLootSpawns(string itemId, string cloneFromTpl, LootSpawnConfig cfg)
    {
        var locations = _locationTable.GetDictionary();
        HashSet<string>? targetMaps = null;
        if (cfg.Maps is { Count: > 0 })
        {
            targetMaps = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var rawMap in cfg.Maps)
            {
                if (string.IsNullOrWhiteSpace(rawMap)) continue;
                var mapped = _locationTable.GetMappedKey(rawMap);
                targetMaps.Add(mapped);
                targetMaps.Add(rawMap);
                targetMaps.Add(rawMap.Replace("_", ""));
            }
        }

        var newMongo = new MongoId(itemId);
        var cloneMongo = new MongoId(cloneFromTpl);

        foreach (var (mapName, location) in locations)
        {
            if (targetMaps != null && !targetMaps.Contains(mapName) && !targetMaps.Contains(mapName.Replace("_", ""))) continue;
            if (location?.StaticLoot == null) continue;

            var relProb = cfg.RelativeProbability;
            location.StaticLoot.AddTransformer(staticLoot =>
            {
                if (staticLoot == null) return staticLoot;
                foreach (var container in staticLoot.Values)
                {
                    if (container?.ItemDistribution == null) continue;
                    var cloneEntry = container.ItemDistribution.FirstOrDefault(d => d.Tpl == cloneMongo);
                    if (cloneEntry == null) continue;
                    if (container.ItemDistribution.Any(d => d.Tpl == newMongo)) continue;

                    var prob = Math.Max(1, (int)Math.Round((cloneEntry.RelativeProbability ?? 1) * relProb));
                    var updated = container.ItemDistribution.ToList();
                    updated.Add(new ItemDistribution
                    {
                        Tpl = newMongo,
                        RelativeProbability = prob
                    });
                    container.ItemDistribution = updated;
                }
                return staticLoot;
            });
        }
    }
}

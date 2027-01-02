using CustomItems.Shared.Models;
using SPTarkov.Common.Models.Logging;
using SPTarkov.DI.Annotations;
using SPTarkov.Server.Core.Callbacks;
using SPTarkov.Server.Core.DI.Routing;
using SPTarkov.Server.Core.Models.Common;
using SPTarkov.Server.Core.Models.Eft.Common;
using SPTarkov.Server.Core.Models.Eft.Common.Tables;
using SPTarkov.Server.Core.Models.Eft.ItemEvent;
using SPTarkov.Server.Core.Models.Eft.Repair;
using SPTarkov.Server.Core.Models.Enums;
using SPTarkov.Server.Core.Models.Spt.Tables;

namespace CustomItems.Server.Services;

/// <summary>
/// Intercepts TraderRepair only when repairing through AkameKaga (696900000000000000000001),
/// delegating standard durability/cost handling to SPT's RepairCallbacks and then applying
/// a guaranteed Rare repair enhancement (WeaponSpread / MalfunctionProtections / DamageReduction).
/// Vanilla traders (Prapor, Skier, Mechanic) are completely untouched.
/// </summary>
[Injectable(InjectionType.Transient, TypePriority = 399999)]
public sealed class AkameKagaRepairEnhancementRouter : ItemEventRouter
{
    private static readonly MongoId AkameKagaId = new(SchemaConstants.AkameKagaTraderId);

    private static readonly HashSet<string> WeaponBaseIds = new(StringComparer.OrdinalIgnoreCase)
    {
        "5422acb9af1c889c16000029" // Weapon
    };

    private static readonly HashSet<string> ArmorBaseIds = new(StringComparer.OrdinalIgnoreCase)
    {
        "5448e54d4bdc2dcc718b4568", // Armor
        "5448e5284bdc2dcb718b4567", // Vest / Armored Rig
        "5a341c4086f77401f2541505", // Headwear
        "5a341c4686f77469e155819e", // FaceCover
        "5448e5724bdc2ddf718b4568", // Visors / Eyewear
        "6ae87504d7d0b1a8d6032d4b", // HelmetGear / FaceShields
        "644120aa86ffbe10ee032b6f", // ArmorPlate
        "65649eb40bf0ed77b8044453"  // BuiltInInserts
    };

    public AkameKagaRepairEnhancementRouter(
        RepairCallbacks repairCallbacks,
        TemplateTable templateTable,
        ItemRepository repo,
        ISptLogger<AkameKagaRepairEnhancementRouter> logger)
        : base(BuildRoutes(repairCallbacks, templateTable, repo, logger))
    {
    }

    private static IEnumerable<ItemRouteAction> BuildRoutes(
        RepairCallbacks repairCallbacks,
        TemplateTable templateTable,
        ItemRepository repo,
        ISptLogger<AkameKagaRepairEnhancementRouter> logger)
    {
        return new ItemRouteAction[]
        {
            new ItemRouteAction<TraderRepairActionDataRequest>(
                ItemEventActions.TRADER_REPAIR,
                async (_, pmcData, body, sessionID, _, _) =>
                {
                    var result = await repairCallbacks.TraderRepair(pmcData, body, sessionID);

                    if (body.TraderId == AkameKagaId && body.RepairItems is { Count: > 0 })
                    {
                        var cfg = repo.LoadTraderConfig();
                        if (cfg.EnableRepair && cfg.EnableRepairEnchantment)
                        {
                            ApplyAkameKagaRareEnchantments(pmcData, body, result, sessionID, templateTable, logger);
                        }
                    }

                    return result;
                })
        };
    }

    private static void ApplyAkameKagaRareEnchantments(
        PmcData pmcData,
        TraderRepairActionDataRequest body,
        ItemEventRouterResponse result,
        MongoId sessionID,
        TemplateTable templateTable,
        ISptLogger<AkameKagaRepairEnhancementRouter> logger)
    {
        var invItems = pmcData.Inventory?.Items;
        if (invItems == null) return;

        var rng = Random.Shared;
        foreach (var reqItem in body.RepairItems!)
        {
            var item = invItems.FirstOrDefault(i => i.Id == reqItem.Id);
            if (item == null) continue;

            var kind = ClassifyRepairableItem(item.Template, templateTable);
            if (kind == RepairCategory.Other) continue;

            double curDur = item.Upd?.Repairable?.Durability ?? 100.0;
            double activePct = 0.75 + rng.NextDouble() * 0.15; // 75% ~ 90%
            double threshold = Math.Round(Math.Max(1.0, curDur * activePct), 2);

            UpdBuff buff;
            if (kind == RepairCategory.Weapon)
            {
                bool pickSpread = rng.Next(2) == 0;
                if (pickSpread)
                {
                    // Rare WeaponSpread: 0.80 ~ 0.90 (10% ~ 20% spread reduction)
                    double val = Math.Round(0.80 + rng.NextDouble() * 0.10, 4);
                    buff = new UpdBuff
                    {
                        Rarity = "Rare",
                        BuffType = RepairBuffType.WeaponSpread,
                        Value = val,
                        ThresholdDurability = threshold
                    };
                }
                else
                {
                    // Rare MalfunctionProtections: 0.75 ~ 0.90 (10% ~ 25% malfunction reduction)
                    double val = Math.Round(0.75 + rng.NextDouble() * 0.15, 4);
                    buff = new UpdBuff
                    {
                        Rarity = "Rare",
                        BuffType = RepairBuffType.MalfunctionProtections,
                        Value = val,
                        ThresholdDurability = threshold
                    };
                }
            }
            else
            {
                // Rare DamageReduction: 0.80 ~ 0.90 (10% ~ 20% damage reduction)
                double val = Math.Round(0.80 + rng.NextDouble() * 0.10, 4);
                buff = new UpdBuff
                {
                    Rarity = "Rare",
                    BuffType = RepairBuffType.DamageReduction,
                    Value = val,
                    ThresholdDurability = threshold
                };
            }

            item.Upd ??= new Upd();
            item.Upd.Buff = buff;

            // Ensure the response's ChangedItems also reflects the newly attached Buff
            if (result.ProfileChanges != null &&
                result.ProfileChanges.TryGetValue(sessionID, out var changes) &&
                changes?.Items?.ChangedItems != null)
            {
                var respItem = changes.Items.ChangedItems.FirstOrDefault(ci => ci.Id == item.Id);
                if (respItem != null)
                {
                    respItem.Upd ??= new Upd();
                    respItem.Upd.Buff = buff;
                }
                else
                {
                    changes.Items.ChangedItems.Add(item);
                }
            }

            logger.Info($"[CustomItems] AkameKaga 精修附魔：{item.Template} -> {buff.Rarity} {buff.BuffType} ({buff.Value}, 阈值耐久 {buff.ThresholdDurability})");
        }
    }

    private enum RepairCategory { Other, Weapon, Armor }

    private static RepairCategory ClassifyRepairableItem(MongoId tplId, TemplateTable templateTable)
    {
        var cur = tplId;
        for (int depth = 0; depth < 12; depth++)
        {
            var str = cur.ToString();
            if (WeaponBaseIds.Contains(str)) return RepairCategory.Weapon;
            if (ArmorBaseIds.Contains(str)) return RepairCategory.Armor;
            if (!templateTable.Items.TryGetValue(cur, out var tpl) || string.IsNullOrEmpty(tpl.Parent.ToString()))
                break;
            cur = tpl.Parent;
        }
        return RepairCategory.Other;
    }
}

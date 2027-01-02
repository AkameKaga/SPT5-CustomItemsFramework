using CustomItems.Shared.Models;
using SPTarkov.Common.Models.Logging;
using SPTarkov.DI.Annotations;
using SPTarkov.Server.Core.DI;
using SPTarkov.Server.Core.Models.Common;
using SPTarkov.Server.Core.Models.Eft.Common;
using SPTarkov.Server.Core.Models.Eft.Common.Tables;
using SPTarkov.Server.Core.Models.Enums;
using SPTarkov.Server.Core.Models.Spt.Config;
using SPTarkov.Server.Core.Models.Spt.Tables;
using SPTarkov.Server.Core.Routers;

namespace CustomItems.Server.Services;

/// <summary>
/// Built-in fixed independent custom trader: AkameKaga.
/// Completely independent of any vanilla trader and requires no external trader config file.
/// </summary>
[Injectable(TypePriority = OnLoadOrder.TraderRegistration)]
public sealed class AkameKagaTraderRegistrar : IOnLoad
{
    public const string AkameKagaTraderId = SchemaConstants.AkameKagaTraderId;

    private const string Nickname = "AkameKaga";
    private const string FullNameCh = "（不详）";
    private const string FullNameEn = "Unknown";
    private const string LocationCh = "广州";
    private const string LocationEn = "Guangzhou";
    private const string DescriptionCh = "什么叫你人在广州给诺文斯克地区供货？";
    private const string DescriptionEn = "What do you mean you're selling to the Norvinsk region from Guangzhou?!";
    private const string AvatarUrlWithoutExt = "/files/trader/avatar/696900000000000000000001";
    private const string AvatarUrlWithExt = "/files/trader/avatar/696900000000000000000001.png";

    private const string InsStartLocaleId = "696900000000000000000011";
    private const string InsFoundLocaleId = "696900000000000000000012";
    private const string InsFailedLocaleId = "696900000000000000000013";
    private const string InsExpiredLocaleId = "696900000000000000000014";
    private const string InsCompleteLocaleId = "696900000000000000000015";

    private readonly ISptLogger<AkameKagaTraderRegistrar> _logger;
    private readonly ItemRepository _repo;
    private readonly TradersTable _tradersTable;
    private readonly LocaleTable _localeTable;
    private readonly LocationTable _locationTable;
    private readonly ImageRouter _imageRouter;
    private readonly TraderConfig _traderConfig;
    private readonly RagfairConfig _ragfairConfig;
    private readonly InsuranceConfig _insuranceConfig;

    public AkameKagaTraderRegistrar(
        ISptLogger<AkameKagaTraderRegistrar> logger,
        ItemRepository repo,
        TradersTable tradersTable,
        LocaleTable localeTable,
        LocationTable locationTable,
        ImageRouter imageRouter,
        TraderConfig traderConfig,
        RagfairConfig ragfairConfig,
        InsuranceConfig insuranceConfig)
    {
        _logger = logger;
        _repo = repo;
        _tradersTable = tradersTable;
        _localeTable = localeTable;
        _locationTable = locationTable;
        _imageRouter = imageRouter;
        _traderConfig = traderConfig;
        _ragfairConfig = ragfairConfig;
        _insuranceConfig = insuranceConfig;
    }

    public Task OnLoadAsync(CancellationToken cancellationToken = default)
    {
        try
        {
            var cfg = _repo.LoadTraderConfig();
            if (!cfg.EnableTrader)
            {
                _logger.Info($"[CustomItems] 内置独立商人 {Nickname} 已在 config/trader_config.json 中关闭（EnableTrader=false），已跳过注册。");
                return Task.CompletedTask;
            }

            var traderId = new MongoId(AkameKagaTraderId);
            if (_tradersTable.ContainsKey(traderId))
                return Task.CompletedTask;

            // 1. Register fixed trader avatar
            var avatarFullPath = System.IO.Path.Combine(_repo.AssetsDir, "trader", "akamekaga_avatar.png");
            if (File.Exists(avatarFullPath))
            {
                _imageRouter.AddRoute(AvatarUrlWithoutExt, avatarFullPath);
            }

            double repairQuality = Math.Clamp(cfg.RepairQuality, 0.01, 2.0);
            int repairPriceCoef = Math.Clamp(cfg.RepairPriceCoefficient, 0, 2000);

            // 2. Build fixed independent TraderBase
            var nextResupply = (int)(DateTimeOffset.UtcNow.ToUnixTimeSeconds() + 3600);
            var traderBase = new TraderBase
            {
                Id = traderId,
                Name = FullNameEn,
                Surname = string.Empty,
                Nickname = Nickname,
                Location = LocationEn,
                Avatar = AvatarUrlWithExt,
                BalanceRub = 500_000_000,
                BalanceDollar = 0,
                BalanceEuro = 0,
                Currency = CurrencyType.RUB,
                UnlockedByDefault = true,
                AvailableInRaid = false,
                CustomizationSeller = false,
                BuyerUp = false,
                Discount = 0,
                DiscountEnd = 0,
                GridHeight = 120,
                Medic = false,
                NextResupply = nextResupply,
                RefreshTraderRagfairOffers = false,
                IsAvailableInPVE = true,
                ProhibitedItemsSellModifier = 0,
                Repair = new TraderRepair
                {
                    Availability = cfg.EnableRepair,
                    Quality = repairQuality,
                    Currency = "5449016a4bdc2d6f028b456f",
                    CurrencyCoefficient = 1.0,
                    ExcludedCategory = new List<MongoId>(),
                    ExcludedIdList = new List<string>()
                },
                Insurance = new TraderInsurance
                {
                    Availability = cfg.EnableInsurance,
                    MinPayment = 0,
                    MinReturnHour = 1,
                    MaxReturnHour = 2,
                    MaxStorageTime = 168,
                    ExcludedCategory = new List<MongoId>()
                },
                ItemsBuy = new ItemBuyData
                {
                    Category = new HashSet<MongoId> { new MongoId("54009119af1c881c07000029") },
                    IdList = new HashSet<MongoId>()
                },
                ItemsBuyProhibited = new ItemBuyData
                {
                    Category = new HashSet<MongoId> { new MongoId("543be5dd4bdc2deb348b4569") }, // 拒收货币 (Money)
                    IdList = new HashSet<MongoId>()
                },
                SellCategory = new List<string>
                {
                    "5b47574386f77428ca22b338",
                    "5b47574386f77428ca22b336",
                    "5b47574386f77428ca22b33e"
                },
                LoyaltyLevels = new List<TraderLoyaltyLevel>
                {
                    new() { MinLevel = 1, MinSalesSum = 0, MinStanding = 0.0, BuyPriceCoefficient = 20, RepairPriceCoefficient = repairPriceCoef, InsurancePriceCoefficient = 10, ExchangePriceCoefficient = 0, HealPriceCoefficient = 0 },
                    new() { MinLevel = 1, MinSalesSum = 0, MinStanding = 0.0, BuyPriceCoefficient = 20, RepairPriceCoefficient = repairPriceCoef, InsurancePriceCoefficient = 10, ExchangePriceCoefficient = 0, HealPriceCoefficient = 0 },
                    new() { MinLevel = 1, MinSalesSum = 0, MinStanding = 0.0, BuyPriceCoefficient = 20, RepairPriceCoefficient = repairPriceCoef, InsurancePriceCoefficient = 10, ExchangePriceCoefficient = 0, HealPriceCoefficient = 0 },
                    new() { MinLevel = 1, MinSalesSum = 0, MinStanding = 0.0, BuyPriceCoefficient = 20, RepairPriceCoefficient = repairPriceCoef, InsurancePriceCoefficient = 10, ExchangePriceCoefficient = 0, HealPriceCoefficient = 0 }
                }
            };

            _tradersTable[traderId] = new Trader
            {
                Base = traderBase,
                Assort = new TraderAssort
                {
                    NextResupply = nextResupply,
                    Items = new List<Item>(),
                    BarterScheme = new Dictionary<MongoId, List<List<BarterScheme>>>(),
                    LoyalLevelItems = new Dictionary<MongoId, int>()
                },
                QuestAssort = new Dictionary<string, Dictionary<MongoId, MongoId>>
                {
                    ["started"] = new(),
                    ["success"] = new(),
                    ["fail"] = new()
                },
                Dialogue = new Dictionary<string, List<string>?>
                {
                    ["insuranceStart"] = new List<string> { InsStartLocaleId },
                    ["insuranceFound"] = new List<string> { InsFoundLocaleId },
                    ["insuranceFailed"] = new List<string> { InsFailedLocaleId },
                    ["insuranceFailedLabs"] = new List<string> { InsFailedLocaleId },
                    ["insuranceExpired"] = new List<string> { InsExpiredLocaleId },
                    ["insuranceComplete"] = new List<string> { InsCompleteLocaleId }
                }
            };

            // Insurance return chance & all-map insurance controlled by config/trader_config.json
            if (cfg.EnableInsurance)
            {
                _insuranceConfig.ReturnChancePercent ??= new Dictionary<MongoId, double>();
                _insuranceConfig.ReturnChancePercent[traderId] = cfg.Insurance100Percent ? 100.0 : 85.0;
            }

            int enabledMaps = (cfg.EnableInsurance && cfg.EnableAllMapInsurance) ? EnableInsuranceOnAllMaps() : 0;

            _traderConfig.UpdateTime ??= new List<UpdateTime>();
            if (!_traderConfig.UpdateTime.Any(u => u.TraderId == traderId))
            {
                _traderConfig.UpdateTime.Add(new UpdateTime
                {
                    TraderId = traderId,
                    Name = Nickname,
                    Seconds = new MinMax<int> { Min = 3600, Max = 3600 }
                });
            }

            _ragfairConfig.Traders ??= new Dictionary<MongoId, bool>();
            _ragfairConfig.Traders[traderId] = false;

            foreach (var (lang, lazyLocale) in _localeTable.Global)
            {
                bool isCh = lang.Equals("ch", StringComparison.OrdinalIgnoreCase);
                lazyLocale.AddTransformer(dict =>
                {
                    if (dict == null) return dict;
                    dict[$"{AkameKagaTraderId} FullName"] = isCh ? FullNameCh : FullNameEn;
                    dict[$"{AkameKagaTraderId} FirstName"] = isCh ? FullNameCh : FullNameEn;
                    dict[$"{AkameKagaTraderId} Nickname"] = Nickname;
                    dict[$"{AkameKagaTraderId} Location"] = isCh ? LocationCh : LocationEn;
                    dict[$"{AkameKagaTraderId} Description"] = isCh ? DescriptionCh : DescriptionEn;
                    dict[InsStartLocaleId] = isCh
                        ? "又白给了？行吧，我这边已经在广州远程摇人去帮你收尸了，别急。"
                        : "Donated your kit again? Fine, I'm already making calls from Guangzhou to go scrape your gear off the floor. Hang tight.";
                    dict[InsFoundLocaleId] = isCh
                        ? "东西全给你扒回来了，一件没少。怎么从广州寄这么快？别问，问就是特种物流。"
                        : "Got every last piece of your kit back, not a scratch missing. How did it get here from Guangzhou so fast? Don't ask—trade secret.";
                    dict[InsFailedLocaleId] = isCh
                        ? "坏消息：你的包裹清关被扣了，人也被塔科夫老乡追了三条街，这次真没捞回来。"
                        : "Bad news: your parcel got held up at customs and the pickup crew got chased three blocks by Scavs. Nothing made it back this time.";
                    dict[InsExpiredLocaleId] = isCh
                        ? "丰巢快递柜超时七天没人取，已经被我挂闲鱼一元起拍了，下次手脚麻利点！"
                        : "Left in the parcel locker for 7 days straight—I already auctioned it off for 1 rouble. Pick up your stuff faster next time!";
                    dict[InsCompleteLocaleId] = isCh
                        ? "领完赶紧下一把，争取这回别让我半小时后又得给你收尸。"
                        : "All claimed. Now get back out there and try not to make me haul your corpse back again in thirty minutes.";
                    return dict;
                });
            }

            _logger.Success($"[CustomItems] 内置独立商人 {Nickname} 已注册（已开启精修+稀有附魔服务与 100% 全图投保服务，共 {enabledMaps} 张地图）。");
        }
        catch (Exception ex)
        {
            _logger.Error($"[CustomItems] 注册内置独立商人 AkameKaga 失败: {ex.Message}");
        }

        return Task.CompletedTask;
    }

    private int EnableInsuranceOnAllMaps()
    {
        int count = 0;
        var locationsDict = _locationTable.GetDictionary();
        if (locationsDict != null)
        {
            foreach (var loc in locationsDict.Values)
            {
                if (loc?.Base != null)
                {
                    loc.Base.Insurance = true;
                    count++;
                }
            }
        }

        if (_locationTable.Base?.Locations != null)
        {
            var locObj = _locationTable.Base.Locations;
            foreach (var prop in locObj.GetType().GetProperties())
            {
                if (prop.GetIndexParameters().Length == 0 && prop.GetValue(locObj) is LocationBase locBase)
                {
                    locBase.Insurance = true;
                }
            }
        }

        return count;
    }
}

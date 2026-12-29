using CustomItems.Shared.Models;
using SPTarkov.Common.Models.Logging;
using SPTarkov.DI.Annotations;
using SPTarkov.Server.Core.DI;
using SPTarkov.Server.Core.Models.Common;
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

    private readonly ISptLogger<AkameKagaTraderRegistrar> _logger;
    private readonly ItemRepository _repo;
    private readonly TradersTable _tradersTable;
    private readonly LocaleTable _localeTable;
    private readonly ImageRouter _imageRouter;
    private readonly TraderConfig _traderConfig;
    private readonly RagfairConfig _ragfairConfig;

    public AkameKagaTraderRegistrar(
        ISptLogger<AkameKagaTraderRegistrar> logger,
        ItemRepository repo,
        TradersTable tradersTable,
        LocaleTable localeTable,
        ImageRouter imageRouter,
        TraderConfig traderConfig,
        RagfairConfig ragfairConfig)
    {
        _logger = logger;
        _repo = repo;
        _tradersTable = tradersTable;
        _localeTable = localeTable;
        _imageRouter = imageRouter;
        _traderConfig = traderConfig;
        _ragfairConfig = ragfairConfig;
    }

    public Task OnLoadAsync(CancellationToken cancellationToken = default)
    {
        try
        {
            var traderId = new MongoId(AkameKagaTraderId);
            if (_tradersTable.ContainsKey(traderId))
                return Task.CompletedTask;

            // 1. Register fixed trader avatar
            var avatarFullPath = System.IO.Path.Combine(_repo.AssetsDir, "trader", "akamekaga_avatar.png");
            if (File.Exists(avatarFullPath))
            {
                _imageRouter.AddRoute(AvatarUrlWithoutExt, avatarFullPath);
            }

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
                    Availability = false,
                    Quality = 0,
                    Currency = "5449016a4bdc2d6f028b456f",
                    CurrencyCoefficient = 1.0,
                    ExcludedCategory = new List<MongoId>(),
                    ExcludedIdList = new List<string>()
                },
                Insurance = new TraderInsurance
                {
                    Availability = false,
                    MinPayment = 0,
                    MinReturnHour = 0,
                    MaxReturnHour = 0,
                    MaxStorageTime = 0,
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
                    new() { MinLevel = 1, MinSalesSum = 0, MinStanding = 0.0, BuyPriceCoefficient = 20, RepairPriceCoefficient = 0, InsurancePriceCoefficient = 0, ExchangePriceCoefficient = 0, HealPriceCoefficient = 0 },
                    new() { MinLevel = 1, MinSalesSum = 0, MinStanding = 0.0, BuyPriceCoefficient = 20, RepairPriceCoefficient = 0, InsurancePriceCoefficient = 0, ExchangePriceCoefficient = 0, HealPriceCoefficient = 0 },
                    new() { MinLevel = 1, MinSalesSum = 0, MinStanding = 0.0, BuyPriceCoefficient = 20, RepairPriceCoefficient = 0, InsurancePriceCoefficient = 0, ExchangePriceCoefficient = 0, HealPriceCoefficient = 0 },
                    new() { MinLevel = 1, MinSalesSum = 0, MinStanding = 0.0, BuyPriceCoefficient = 20, RepairPriceCoefficient = 0, InsurancePriceCoefficient = 0, ExchangePriceCoefficient = 0, HealPriceCoefficient = 0 }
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
                Dialogue = new Dictionary<string, List<string>?>()
            };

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
                    return dict;
                });
            }

            _logger.Success($"[CustomItems] 内置独立商人 {Nickname} 已注册。");
        }
        catch (Exception ex)
        {
            _logger.Error($"[CustomItems] 注册内置独立商人 AkameKaga 失败: {ex.Message}");
        }

        return Task.CompletedTask;
    }
}

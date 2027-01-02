namespace CustomItems.Shared.Models;

/// <summary>
/// Configurable switches &amp; parameters for the built-in independent trader AkameKaga.
/// Persisted at CustomItemsFramework/config/trader_config.json.
/// </summary>
public sealed class AkameKagaTraderConfig
{
    /// <summary>启用内置独立商人 AkameKaga（关闭后服务端跳过注册该商人）</summary>
    public bool EnableTrader { get; set; } = true;

    /// <summary>开启 AkameKaga 保险服务</summary>
    public bool EnableInsurance { get; set; } = true;

    /// <summary>开启 AkameKaga 100% 返还（关闭时按原版 85% 回保）</summary>
    public bool Insurance100Percent { get; set; } = true;

    /// <summary>开启全地图投保/回保（含实验室、迷宫、破冰船等原版禁保地图）</summary>
    public bool EnableAllMapInsurance { get; set; } = true;

    /// <summary>开启 AkameKaga 精修服务</summary>
    public bool EnableRepair { get; set; } = true;

    /// <summary>维修质量（越小掉的最大耐久越少，机械师为 0.7，推荐 0.1）</summary>
    public double RepairQuality { get; set; } = 0.1;

    /// <summary>维修价格系数（机械师为 320，推荐 500）</summary>
    public int RepairPriceCoefficient { get; set; } = 500;

    /// <summary>开启精修稀有附魔（仅对 AkameKaga 维修生效，100% 必出稀有附魔）</summary>
    public bool EnableRepairEnchantment { get; set; } = true;
}

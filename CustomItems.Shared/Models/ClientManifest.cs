namespace CustomItems.Shared.Models;

/// <summary>
/// Manifest served by CustomItems.Server and downloaded by CustomItems.Client.
/// Also used by CustomItems.Fika to verify host/client consistency via ManifestHash.
/// </summary>
public sealed class ClientManifest
{
    public int SchemaVersion { get; set; } = SchemaConstants.CurrentSchemaVersion;
    public string FrameworkVersion { get; set; } = SchemaConstants.FrameworkVersion;
    public string ManifestHash { get; set; } = string.Empty;
    public DateTime GeneratedAtUtc { get; set; } = DateTime.UtcNow;
    public List<ClientItemEntry> Items { get; set; } = new();
    public List<AssetFileEntry> Assets { get; set; } = new();
}

public sealed class ClientItemEntry
{
    public string Id { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public string Category { get; set; } = string.Empty;
    public string CloneFromTpl { get; set; } = string.Empty;
    public string AnimationReferenceTpl { get; set; } = string.Empty;
    public string CustomIconPath { get; set; } = string.Empty;
    /// <summary>Deterministic SHA-256 summary of server-registered gameplay/template fields (size, stack, container, armor inserts).</summary>
    public string GameplaySignature { get; set; } = string.Empty;
    public ItemModelConfig Models { get; set; } = new();
    public ItemAudioConfig Audio { get; set; } = new();
}

public sealed class AssetFileEntry
{
    /// <summary>Relative path under assets/, e.g. icons/my_item.png, audio/inject.wav, models/syringe.obj</summary>
    public string RelativePath { get; set; } = string.Empty;
    public long SizeBytes { get; set; }
    public string Sha256 { get; set; } = string.Empty;
}

public sealed class CategoryDefinition
{
    public string Key { get; set; } = string.Empty;
    public string DisplayName { get; set; } = string.Empty;
    public string DefaultCloneTpl { get; set; } = string.Empty;
    public string Description { get; set; } = string.Empty;

    public static List<CategoryDefinition> CreateDefaults() => new()
    {
        new() { Key = "medical", DisplayName = "医疗急救", DefaultCloneTpl = "60098ad7c2240c0fe85c570a", Description = "急救包、绷带、止血带、夹板等" },
        new() { Key = "surgery", DisplayName = "手术用品", DefaultCloneTpl = "5d02778e86f774203e7dedbe", Description = "CMS、Surv12 等手术包" },
        new() { Key = "injectors", DisplayName = "注射器 / 针剂", DefaultCloneTpl = "544fb3f34bdc2d03748b456a", Description = "吗啡、丙泊酚、各类战斗兴奋剂" },
        new() { Key = "drugs", DisplayName = "药品 / 止痛药", DefaultCloneTpl = "544fb37f4bdc2dee738b4567", Description = "止痛药、润唇膏、抗生素等口服药物" },
        new() { Key = "food", DisplayName = "食物", DefaultCloneTpl = "544fb62a4bdc2dfb738b4568", Description = "罐头、军粮、巧克力等固体食品" },
        new() { Key = "drinks", DisplayName = "饮料", DefaultCloneTpl = "5448fee04bdc2dbc018b4567", Description = "矿泉水、功能饮料、果汁等饮品" },
        new() { Key = "weapon_mods", DisplayName = "枪械配件", DefaultCloneTpl = "55d4887d4bdc2d962f8b4570", Description = "弹匣、握把、枪口、枪托、护木、瞄具等（自动兼容原版及第三方 Mod 枪械）" },
        new() { Key = "ammo", DisplayName = "弹药 / 子弹", DefaultCloneTpl = "54527a984bdc2d4e668b4567", Description = "各类步枪/手枪/霰弹弹药（自动兼容原版及第三方 Mod 弹匣与枪膛）" },
        new() { Key = "containers", DisplayName = "容器 / 箱子 / 背包", DefaultCloneTpl = "59fb042886f7746c5005a7b2", Description = "收纳箱、背包、胸挂、安全箱等" },
        new() { Key = "armor_plates", DisplayName = "可拆装防弹插板", DefaultCloneTpl = "656fad8c498d1b7e3e071da0", Description = "美标 III~IV 级 SAPI/ESAPI、俄标 Granit、侧板等可自由拆装插板（自动兼容全部同规格护甲与防弹胸挂）" },
        new() { Key = "armor", DisplayName = "头盔 / 护甲 / 防弹胸挂", DefaultCloneTpl = "5aa7e276e5b5b000171d0647", Description = "头盔、防弹衣、防弹胸挂、面罩等（支持锁定软甲内衬独立克隆）" }
    };
}

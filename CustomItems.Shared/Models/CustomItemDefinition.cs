using System.Text.Json.Serialization;

namespace CustomItems.Shared.Models;

/// <summary>
/// Schema version for forward-compatible config migration.
/// </summary>
public static class SchemaConstants
{
    public const int CurrentSchemaVersion = 1;
    public const string FrameworkVersion = "1.1.5-dev";
    public const string AkameKagaTraderId = "696900000000000000000001";
    public const int MaxAmmoStackSize = 1000;
    public const int MaxProjectileCount = 100;
}

public sealed class CustomItemDefinition
{
    public int SchemaVersion { get; set; } = SchemaConstants.CurrentSchemaVersion;
    public bool Enabled { get; set; } = true;

    // A. 基础信息
    /// <summary>唯一 24 位十六进制 MongoId（稳定且不与原版冲突）</summary>
    public string Id { get; set; } = string.Empty;

    /// <summary>内部名称（用于 TemplateItem.Name）</summary>
    public string InternalName { get; set; } = string.Empty;

    /// <summary>克隆的原版物品模板 ID（决定基础物品类与默认行为）</summary>
    public string CloneFromTpl { get; set; } = "5d02778e86f774203e7dedbe";

    /// <summary>物品基类 ParentId（留空则继承 CloneFromTpl 的 _parent）</summary>
    public string ParentId { get; set; } = string.Empty;

    /// <summary>物品分类键（可扩展，如 medical / surgery / injectors / food / drinks / tactical / other）</summary>
    public string Category { get; set; } = "medical";

    /// <summary>手册分类 ID（留空则继承原版物品所属手册分类）</summary>
    public string HandbookParentId { get; set; } = string.Empty;

    /// <summary>背景色（default / orange / blue / green / red / violet / yellow / black / grey）</summary>
    public string BackgroundColor { get; set; } = "orange";

    /// <summary>多语言文本（至少包含 ch 与 en，缺失语种自动回退）</summary>
    public Dictionary<string, ItemLocaleText> Locales { get; set; } = new()
    {
        ["ch"] = new ItemLocaleText(),
        ["en"] = new ItemLocaleText()
    };

    /// <summary>自定义图标相对路径（相对于 assets/icons/，如 my_cms.png；留空使用原生 3D 图标）</summary>
    public string CustomIconPath { get; set; } = string.Empty;

    // B. 物品属性
    public ItemPropertiesConfig Properties { get; set; } = new();

    // C. 使用效果
    public ItemEffectsConfig Effects { get; set; } = new();

    // D. 动画与模型替换配置
    public ItemModelConfig Models { get; set; } = new();

    // E. 独立音效配置
    public ItemAudioConfig Audio { get; set; } = new();

    // F. 商人及获取方式
    public ItemAcquisitionConfig Acquisition { get; set; } = new();

    public DateTime UpdatedAtUtc { get; set; } = DateTime.UtcNow;
}

public sealed class ItemLocaleText
{
    public string Name { get; set; } = string.Empty;
    public string ShortName { get; set; } = string.Empty;
    public string Description { get; set; } = string.Empty;
}

public sealed class ItemPropertiesConfig
{
    public double Weight { get; set; } = 0.4;
    public int Width { get; set; } = 1;
    public int Height { get; set; } = 1;
    public int StackMaxSize { get; set; } = 1;

    /// <summary>手册基准价格（卢布）</summary>
    public double HandbookPrice { get; set; } = 35000;

    /// <summary>跳蚤市场基准价格（卢布）</summary>
    public double FleaPrice { get; set; } = 45000;

    /// <summary>医疗/药物/手术/注射器使用时间（秒）；null 表示保持克隆源默认值</summary>
    public double? MedUseTime { get; set; }

    /// <summary>食物/饮料使用时间（秒）；null 表示保持克隆源默认值</summary>
    public double? FoodUseTime { get; set; }

    /// <summary>医疗/手术最大耐久或使用次数（MaxHpResource）</summary>
    public double? MaxHpResource { get; set; }

    /// <summary>单次治疗最大恢复血量（hpResourceRate，急救包类有效）</summary>
    public double? HpResourceRate { get; set; }

    /// <summary>食物/饮料最大资源量（MaxResource）</summary>
    public double? MaxResource { get; set; }

    /// <summary>通用物品耐久（Durability / MaxDurability）</summary>
    public double? MaxDurability { get; set; }

    /// <summary>仓库拖动/交互基础音效名（如 med_medkit / med_stimulator / food_bottle / generic）</summary>
    public string ItemSound { get; set; } = string.Empty;

    // 枪械配件专属属性 (Weapon Mods / Magazines)
    /// <summary>人机工效加成 (Ergonomics)</summary>
    public double? Ergonomics { get; set; }
    /// <summary>后坐力修正% (Recoil，负数为降低后坐力)</summary>
    public double? Recoil { get; set; }
    /// <summary>精度修正% (Accuracy)</summary>
    public double? Accuracy { get; set; }
    /// <summary>初速修正% (Velocity)</summary>
    public double? Velocity { get; set; }
    /// <summary>声音响度修正 (Loudness，消音器为负数)</summary>
    public double? Loudness { get; set; }
    /// <summary>弹匣装卸弹速度修正% (LoadUnloadModifier)</summary>
    public double? LoadUnloadModifier { get; set; }
    /// <summary>弹匣检查速度修正% (CheckTimeModifier)</summary>
    public double? CheckTimeModifier { get; set; }
    /// <summary>弹匣容量覆写 (Cartridges[0].MaxCount)</summary>
    public int? MagazineCapacity { get; set; }
    /// <summary>耐久损耗倍率 (DurabilityBurnModificator，配件与弹药通用；1.0=原版、0.5=减半、0=零损耗；null=继承原版)</summary>
    public double? DurabilityBurnModificator { get; set; }
    /// <summary>发热系数 (HeatFactor，配件与弹药通用；越大升温越快；null=继承原版)</summary>
    public double? HeatFactor { get; set; }
    /// <summary>冷却系数 (CoolFactor，枪械配件有效；越大散热越快；null=继承原版)</summary>
    public double? CoolFactor { get; set; }
    /// <summary>枪口配件额外兼容参考模板 ID 列表（如克隆 .45 消音器后再添加 9mm 消音器，即可同时装到 .45 和 9mm 枪口上）</summary>
    public List<string> ExtraCompatibleTpls { get; set; } = new();

    // 弹药 / 子弹专属属性 (Ammo)
    /// <summary>单发弹丸数量 / 霰弹弹片数（ProjectileCount &amp; buckshotBullets，如独头弹=1、鹿弹=8；null 表示沿用克隆源）</summary>
    public int? ProjectileCount { get; set; }
    /// <summary>肉伤 (Damage)</summary>
    public int? AmmoDamage { get; set; }
    /// <summary>穿甲值 (PenetrationPower)</summary>
    public int? PenetrationPower { get; set; }
    /// <summary>护甲伤害% (ArmorDamage)</summary>
    public int? ArmorDamage { get; set; }
    /// <summary>子弹初速 m/s (InitialSpeed)</summary>
    public double? InitialSpeed { get; set; }
    /// <summary>子弹后坐力修正 (AmmoRec)</summary>
    public double? AmmoRecoil { get; set; }
    /// <summary>子弹精度修正 (AmmoAccr)</summary>
    public double? AmmoAccuracy { get; set; }
    /// <summary>轻度出血概率增量 (LightBleedingDelta, 0-1)</summary>
    public double? LightBleedingDelta { get; set; }
    /// <summary>重度出血概率增量 (HeavyBleedingDelta, 0-1)</summary>
    public double? HeavyBleedingDelta { get; set; }
    /// <summary>命中体力消耗系数 (StaminaBurnPerDamage)</summary>
    public double? StaminaBurnPerDamage { get; set; }

    // 枪械 / 第三方导入高级覆写属性 (Weapons & Custom Filters)
    /// <summary>射速 RPM (bFirerate)；null 表示沿用克隆源</summary>
    public int? FireRate { get; set; }
    /// <summary>垂直后坐力 (RecoilForceUp)；null 表示沿用克隆源</summary>
    public double? RecoilForceUp { get; set; }
    /// <summary>水平/后向后坐力 (RecoilForceBack)；null 表示沿用克隆源</summary>
    public double? RecoilForceBack { get; set; }
    /// <summary>武器口径 (ammoCaliber，如 Caliber545x39)；留空沿用克隆源</summary>
    public string AmmoCaliber { get; set; } = string.Empty;
    /// <summary>默认弹药模板 ID (defAmmo)；留空沿用克隆源</summary>
    public string DefaultAmmoTpl { get; set; } = string.Empty;
    /// <summary>弹膛允许装填弹药列表覆写 (Chambers[0] Filter)；留空沿用克隆源</summary>
    public List<string> ChamberAllowedAmmoTpls { get; set; } = new();
    /// <summary>弹匣允许装填弹药列表覆写 (Cartridges[0] Filter)；留空沿用克隆源</summary>
    public List<string> CartridgeAllowedAmmoTpls { get; set; } = new();
    /// <summary>按槽位名覆写配件过滤列表 (Slots[name] Filter，如 mod_magazine)；留空沿用克隆源</summary>
    public Dictionary<string, List<string>> SlotFilterOverrides { get; set; } = new();

    // 容器专属属性 (Containers / Backpacks / Cases / Secure Containers)
    /// <summary>自定义内部格子宽度（列数 CellsH）；null 表示沿用克隆源</summary>
    public int? ContainerCellsH { get; set; }
    /// <summary>自定义内部格子高度（行数 CellsV）；null 表示沿用克隆源</summary>
    public int? ContainerCellsV { get; set; }
    /// <summary>是否将多格容器合并为单一主格</summary>
    public bool ContainerMergeSingleGrid { get; set; } = false;
    /// <summary>容器过滤模式：Inherit（沿用原版）/ Unrestricted（无限制）/ Custom（自定义勾选分类）</summary>
    public string ContainerFilterMode { get; set; } = "Inherit";
    /// <summary>Custom 模式下允许放入的物品基类 ParentId 列表</summary>
    public List<string> ContainerAllowedParents { get; set; } = new();
    /// <summary>是否允许套娃（清除 ExcludedFilter 限制）</summary>
    public bool ContainerAllowNesting { get; set; } = false;

    // 护甲 / 头盔 / 防弹插板专属属性 (Armor / Helmets / Face Covers / Plates)
    /// <summary>护甲或插板防弹等级 (0-10)；null 表示沿用克隆源</summary>
    public int? ArmorClass { get; set; }
    /// <summary>防弹材质 (Aramid / UHMWPE / Combined / Titan / Aluminium / Ceramic / ArmoredSteel / Glass)</summary>
    public string ArmorMaterial { get; set; } = string.Empty;
    /// <summary>钝伤穿透系数 (BluntThroughput, 0.0 - 1.0，越小未击穿时受到的钝伤越低)；null 表示沿用克隆源</summary>
    public double? BluntThroughput { get; set; }
    /// <summary>移速惩罚% (speedPenaltyPercent，如 -2)</summary>
    public double? SpeedPenaltyPercent { get; set; }
    /// <summary>转向速度惩罚% (mousePenalty，如 -4)</summary>
    public double? MousePenalty { get; set; }
    /// <summary>人机工效惩罚 (weaponErgonomicPenalty，如 -4)</summary>
    public double? WeaponErgonomicPenalty { get; set; }
    /// <summary>防致盲 / 闪光保护 (BlindnessProtection, 0-1)</summary>
    public double? BlindnessProtection { get; set; }
    /// <summary>隔音强度 (DeafStrength: None / Low / High；留空沿用克隆源)</summary>
    public string DeafStrength { get; set; } = string.Empty;
    /// <summary>自定义防护范围 (armorColliders，如 ParietalHead / Eyes / Jaw / RibcageUp / SpineTop / NeckFront 等；留空则沿用克隆源原版防护范围)</summary>
    public List<string> ArmorColliders { get; set; } = new();

    /// <summary>内置软甲内衬统一等级（简单模式，未单独覆写的部位会使用此值）</summary>
    public int? InsertUniformArmorClass { get; set; }
    /// <summary>内置软甲内衬统一最大耐久（简单模式）</summary>
    public int? InsertUniformMaxDurability { get; set; }
    /// <summary>内置软甲内衬统一防弹材质（简单模式）</summary>
    public string InsertUniformMaterial { get; set; } = string.Empty;

    /// <summary>逐部位独立覆写的内置软甲内衬列表</summary>
    public List<ArmorInsertOverride> ArmorInserts { get; set; } = new();
}

public sealed class ArmorInsertOverride
{
    /// <summary>槽位名，如 Soft_armor_front, Collar, Groin, Helmet_top, Helmet_back, Helmet_ears</summary>
    public string SlotName { get; set; } = string.Empty;
    /// <summary>该部位内衬护甲等级 (0-10)；null 表示使用统一值或继承原版</summary>
    public int? ArmorClass { get; set; }
    /// <summary>该部位内衬最大耐久；null 表示使用统一值或继承原版</summary>
    public int? MaxDurability { get; set; }
    /// <summary>该部位内衬材质；留空表示使用统一值或继承原版</summary>
    public string ArmorMaterial { get; set; } = string.Empty;
}

public sealed class ItemEffectsConfig
{
    /// <summary>是否覆盖克隆源的 Health/Damage 效果（false 则继承克隆源）</summary>
    public bool OverrideEffects { get; set; } = false;

    /// <summary>能量变化（正为恢复，负为消耗）</summary>
    public double? EnergyDelta { get; set; }

    /// <summary>水分变化（正为恢复，负为消耗）</summary>
    public double? HydrationDelta { get; set; }

    /// <summary>负面状态清除 / 治疗效果列表（LightBleeding, HeavyBleeding, Fracture, Pain, Contusion, DestroyedPart, Intoxication, RadExposure）</summary>
    public Dictionary<string, DamageEffectEntry> DamageEffects { get; set; } = new();

    /// <summary>复用原版或自定义的注射器 Buff 组名（如 BuffsPropital 或自定义键）</summary>
    public string StimulatorBuffGroup { get; set; } = string.Empty;

    /// <summary>自定义注射器 Buff 列表（若非空，服务端自动注册到 globals.json 的 Stimulator.Buffs）</summary>
    public List<CustomStimBuffEntry> CustomBuffs { get; set; } = new();
}

public sealed class DamageEffectEntry
{
    public bool Enabled { get; set; } = true;
    public double Delay { get; set; } = 0;
    public double Duration { get; set; } = 0;
    public double FadeOut { get; set; } = 0;
    public double? Cost { get; set; }
    public double? HealthPenaltyMin { get; set; }
    public double? HealthPenaltyMax { get; set; }
}

public sealed class CustomStimBuffEntry
{
    /// <summary>如 HealthRate, EnergyRate, HydrationRate, MaxStamina, StaminaRate, HandsTremor, QuantumTunnelling, Pain, SkillRate, WeightLimit, DamageModifier</summary>
    public string BuffType { get; set; } = "HealthRate";
    public double Value { get; set; } = 1.0;
    public double Delay { get; set; } = 1.0;
    public double Duration { get; set; } = 60.0;
    public double Chance { get; set; } = 1.0;
    public bool AbsoluteValue { get; set; } = true;
    public string SkillName { get; set; } = string.Empty;
}

public sealed class ItemModelConfig
{
    /// <summary>原版 3D 外观模型参考物品 Tpl（覆写 Prefab；留空则沿用 CloneFromTpl 的原版模型，例如克隆 9mm 消音器并套用 .45 消音器的 3D 模型）</summary>
    public string VisualModelReferenceTpl { get; set; } = string.Empty;

    /// <summary>动画与动作参考的原版物品 Tpl（覆写 UsePrefab；留空则使用 CloneFromTpl）</summary>
    public string AnimationReferenceTpl { get; set; } = string.Empty;

    /// <summary>原生 AssetBundle 覆写（可选：若提供完整 Unity 6 Prefab Bundle 路径则直接替换 Prefab）</summary>
    public string NativePrefabBundlePath { get; set; } = string.Empty;

    /// <summary>原生 UsePrefab AssetBundle 覆写（可选：高级用法，若留空则复用 AnimationReferenceTpl 的原版 UsePrefab 以保留全部原版动画）</summary>
    public string NativeUsePrefabBundlePath { get; set; } = string.Empty;

    /// <summary>仓库预览 / 检视自定义模型配置</summary>
    public ModelSlotConfig StashModel { get; set; } = new();

    /// <summary>第一人称手持使用自定义模型配置（保留原版手部动作与动画）</summary>
    public ModelSlotConfig FirstPersonModel { get; set; } = new();

    /// <summary>第三人称手持使用自定义模型配置（留空自动回退到 FirstPersonModel）</summary>
    public ModelSlotConfig ThirdPersonModel { get; set; } = new();

    /// <summary>地面掉落 / 战局拾取自定义模型配置（留空自动回退到 StashModel）</summary>
    public ModelSlotConfig DroppedModel { get; set; } = new();
}

public sealed class ModelSlotConfig
{
    /// <summary>None / Obj / AssetBundle</summary>
    public string SourceType { get; set; } = "None";

    /// <summary>模型文件相对路径（相对于 assets/models/，如 custom_syringe.obj 或 custom_syringe.bundle）</summary>
    public string ModelPath { get; set; } = string.Empty;

    /// <summary>AssetBundle 内的 Prefab 资产名（仅 SourceType=AssetBundle 时有效，留空取首个 GameObject）</summary>
    public string PrefabAssetName { get; set; } = string.Empty;

    /// <summary>贴图文件相对路径（相对于 assets/textures/，可选，用于 OBJ 材质）</summary>
    public string TexturePath { get; set; } = string.Empty;

    /// <summary>主颜色 HEX（无贴图时生效，如 #22C55E）</summary>
    public string TintHex { get; set; } = "#FFFFFF";

    /// <summary>目标挂点骨骼名称（留空则自动匹配原版物品视觉根节点，如 weapon / item / syringe）</summary>
    public string AttachBoneName { get; set; } = string.Empty;

    /// <summary>是否隐藏原版物品网格（保留手部与骨骼动画）</summary>
    public bool HideVanillaItemMesh { get; set; } = true;

    public Vec3 PositionOffset { get; set; } = new();
    public Vec3 RotationOffset { get; set; } = new();
    public Vec3 Scale { get; set; } = new(1f, 1f, 1f);
}

public sealed class Vec3
{
    public float X { get; set; }
    public float Y { get; set; }
    public float Z { get; set; }

    public Vec3() { }
    public Vec3(float x, float y, float z) { X = x; Y = y; Z = z; }
}

public sealed class ItemAudioConfig
{
    /// <summary>Vanilla（沿用原版）/ Custom（使用自定义音效）/ Silent（静默不播额外音效）</summary>
    public string Mode { get; set; } = "Vanilla";

    /// <summary>Custom 模式下是否静音原版使用音效</summary>
    public bool MuteVanillaUseSound { get; set; } = true;

    /// <summary>多阶段音效事件列表</summary>
    public List<AudioStageClip> Clips { get; set; } = new();
}

public sealed class AudioStageClip
{
    /// <summary>Start（开始使用）/ Action（执行注射或治疗动作）/ End（使用结束）</summary>
    public string Stage { get; set; } = "Start";

    /// <summary>音频文件相对路径（相对于 assets/audio/，支持 .wav / .ogg）</summary>
    public string AudioPath { get; set; } = string.Empty;

    /// <summary>触发延迟（秒）</summary>
    public float DelaySeconds { get; set; } = 0f;

    /// <summary>音量 (0.0 - 2.0)</summary>
    public float Volume { get; set; } = 1.0f;

    /// <summary>3D 声音最大衰减距离（米，用于 Fika 联机他人的空间音效）</summary>
    public float MaxDistance { get; set; } = 15f;
}

public sealed class ItemAcquisitionConfig
{
    public bool CanSellOnRagfair { get; set; } = true;
    public bool CanRequireOnRagfair { get; set; } = true;
    public List<TraderOfferConfig> TraderOffers { get; set; } = new();
    public LootSpawnConfig LootSpawn { get; set; } = new();
}

public sealed class TraderOfferConfig
{
    public bool Enabled { get; set; } = true;

    /// <summary>商人 ID（默认独立商人 AkameKaga: 696900000000000000000001）</summary>
    public string TraderId { get; set; } = "696900000000000000000001";

    /// <summary>忠诚等级 (1-4)</summary>
    public int LoyaltyLevel { get; set; } = 1;

    /// <summary>价格</summary>
    public double Price { get; set; } = 35000;

    /// <summary>货币模板 ID（RUB: 5449016a4bdc2d6f028b456f, USD: 5696686a4bdc2da3298b456a, EUR: 569668774bdc2da2298b4568）</summary>
    public string CurrencyTpl { get; set; } = "5449016a4bdc2d6f028b456f";

    /// <summary>库存数量</summary>
    public int StockCount { get; set; } = 10;

    /// <summary>是否无限库存</summary>
    public bool UnlimitedCount { get; set; } = false;

    /// <summary>每次补货单玩家限购数量（0 表示不限购）</summary>
    public int BuyRestrictionMax { get; set; } = 0;

    /// <summary>前置解锁任务 ID（可选）</summary>
    public string UnlockQuestId { get; set; } = string.Empty;
}

public sealed class LootSpawnConfig
{
    public bool Enabled { get; set; } = false;

    /// <summary>相对权重（1.0 = 跟随原版克隆物品的生成概率）</summary>
    public double RelativeProbability { get; set; } = 1.0;

    /// <summary>目标地图列表（留空表示全部主地图：bigmap, woods, shoreline, interchange, rezervbase, lighthouse, tarkovstreets, laboratory, factory4_day, sandbox）</summary>
    public List<string> Maps { get; set; } = new();
}

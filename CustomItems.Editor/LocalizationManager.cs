using System.IO;
using System.Text.Json;

namespace CustomItems.Editor;

public sealed record LocalePackInfo(string Code, string DisplayName, string FilePath);

/// <summary>
/// External JSON localization manager.
/// Loads all *.json files from CustomItemsFramework/locales/ so community users can drop in
/// new language packs (e.g. ja-JP.json, ru-RU.json, zh-TW.json) and select them from the dropdown.
/// </summary>
public sealed class LocalizationManager
{
    private static readonly JsonSerializerOptions JsonOpts = new()
    {
        WriteIndented = true,
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    };

    private readonly string _localesDir;
    private readonly string _settingsPath;
    private Dictionary<string, string> _current = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, string> _fallbackEn;

    public List<LocalePackInfo> AvailablePacks { get; private set; } = new();
    public string CurrentCode { get; private set; } = "zh-CN";
    public bool IsChinese => CurrentCode.StartsWith("zh", StringComparison.OrdinalIgnoreCase);

    public LocalizationManager(string modRoot)
    {
        _localesDir = Path.Combine(modRoot, "locales");
        _settingsPath = Path.Combine(modRoot, "config", "editor_settings.json");
        Directory.CreateDirectory(_localesDir);
        Directory.CreateDirectory(Path.GetDirectoryName(_settingsPath)!);

        _fallbackEn = BuildEnglishDefaults();
        EnsureDefaultPacks();
        ScanPacks();

        var saved = LoadSavedLanguage();
        LoadPack(saved);
    }

    public string T(string key)
    {
        if (_current.TryGetValue(key, out var val) && !string.IsNullOrEmpty(val)) return val;
        if (_fallbackEn.TryGetValue(key, out var fb)) return fb;
        return key;
    }

    public void LoadPack(string code)
    {
        var pack = AvailablePacks.FirstOrDefault(p => p.Code.Equals(code, StringComparison.OrdinalIgnoreCase))
                   ?? AvailablePacks.FirstOrDefault();
        if (pack == null) return;

        try
        {
            var dict = JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(pack.FilePath));
            if (dict != null)
            {
                _current = new Dictionary<string, string>(dict, StringComparer.OrdinalIgnoreCase);
                CurrentCode = pack.Code;
                SaveLanguage(pack.Code);
            }
        }
        catch { }
    }

    public void ScanPacks()
    {
        var list = new List<LocalePackInfo>();
        foreach (var file in Directory.EnumerateFiles(_localesDir, "*.json").OrderBy(f => f))
        {
            try
            {
                var dict = JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(file));
                if (dict == null) continue;
                var code = Path.GetFileNameWithoutExtension(file);
                var name = dict.TryGetValue("_displayName", out var dn) && !string.IsNullOrWhiteSpace(dn) ? dn : code;
                list.Add(new LocalePackInfo(code, name, file));
            }
            catch { }
        }
        AvailablePacks = list;
    }

    private void EnsureDefaultPacks()
    {
        WriteIfMissingOrUpdateKeys(Path.Combine(_localesDir, "zh-CN.json"), BuildChineseDefaults());
        WriteIfMissingOrUpdateKeys(Path.Combine(_localesDir, "en-US.json"), BuildEnglishDefaults());
    }

    private const string BuiltinPackVersion = "1.1.5-dev3";

    private static void WriteIfMissingOrUpdateKeys(string path, Dictionary<string, string> defaults)
    {
        defaults["_packVersion"] = BuiltinPackVersion;
        if (!File.Exists(path))
        {
            File.WriteAllText(path, JsonSerializer.Serialize(defaults, JsonOpts));
            return;
        }
        try
        {
            var existing = JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(path)) ?? new();
            if (!existing.TryGetValue("_packVersion", out var ver) || ver != BuiltinPackVersion)
            {
                File.WriteAllText(path, JsonSerializer.Serialize(defaults, JsonOpts));
                return;
            }
            bool changed = false;
            foreach (var (k, v) in defaults)
            {
                if (!existing.ContainsKey(k)) { existing[k] = v; changed = true; }
            }
            if (changed) File.WriteAllText(path, JsonSerializer.Serialize(existing, JsonOpts));
        }
        catch { }
    }

    private string LoadSavedLanguage()
    {
        if (!File.Exists(_settingsPath)) return "zh-CN";
        try
        {
            var dict = JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(_settingsPath));
            if (dict != null && dict.TryGetValue("language", out var lang) && !string.IsNullOrWhiteSpace(lang))
                return lang;
        }
        catch { }
        return "zh-CN";
    }

    private void SaveLanguage(string code)
    {
        try
        {
            Dictionary<string, string> dict = new();
            if (File.Exists(_settingsPath))
                dict = JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(_settingsPath)) ?? new();
            dict["language"] = code;
            File.WriteAllText(_settingsPath, JsonSerializer.Serialize(dict, JsonOpts));
        }
        catch { }
    }

    private static Dictionary<string, string> BuildChineseDefaults() => new()
    {
        ["_displayName"] = "简体中文",
        ["win_title"] = "独立物品制作器 — SPT 5.0",
        ["app_subtitle"] = "  ·  SPT 5.0 独立物品制作器",
        ["btn_trader_settings"] = "商人设置",
        ["btn_logs"] = "日志 / 诊断",
        ["btn_open_mod"] = "打开 Mod 目录",
        ["btn_reload"] = "刷新数据",
        ["btn_create"] = "+ 新建物品",
        ["btn_duplicate"] = "复制",
        ["btn_import"] = "导入",
        ["btn_import_tp_json"] = "导入第三方 JSON",
        ["btn_export_all"] = "导出全部",
        ["btn_add_cat"] = "+ 分类",
        ["btn_export_cur"] = "导出物品包 (.zip)",
        ["btn_delete"] = "删除物品",
        ["btn_save"] = "保存当前物品",
        ["tab_a"] = "A. 基础信息",
        ["tab_b"] = "B. 物品属性",
        ["tab_c"] = "C. 使用效果",
        ["tab_d"] = "D. 原版模型与动画",
        ["tab_e"] = "E. 商人及获取",
        ["tab_f"] = "F. 高级设置（外部导入）",
        ["sec_basic_id"] = "基础标识与原版克隆源",
        ["chk_enabled"] = "启用此物品",
        ["lbl_clone_hint"] = "克隆源原版物品（自动继承兼容插槽、原版图标与基础行为）",
        ["btn_pick_vanilla"] = "选择原版物品...",
        ["lbl_category"] = "物品分类（决定属性面板与归档目录）",
        ["lbl_bgcolor"] = "仓库背景色",
        ["lbl_item_id"] = "唯一物品 ID（自动生成，无需手动填写）",
        ["btn_gen_id"] = "重新生成",
        ["lbl_internal_name"] = "内部标识符（英文）",
        ["sec_name_desc"] = "物品名称与描述",
        ["lbl_name"] = "物品名称",
        ["lbl_short"] = "物品简称（格子显示）",
        ["lbl_desc"] = "物品描述",
        ["sec_custom_icon"] = "自定义图标（可选，PNG / JPG；留空使用游戏原生 3D 图标）",
        ["btn_imp_icon"] = "导入图标(.png/.jpg)",
        ["btn_clear_icon"] = "恢复原版3D图标",
        ["sec_common_props"] = "通用属性（尺寸、重量、价格与堆叠）",
        ["lbl_weight"] = "重量 (kg)",
        ["lbl_width"] = "宽度 (格)",
        ["lbl_height"] = "高度 (格)",
        ["lbl_stack"] = "堆叠上限",
        ["lbl_hb_price"] = "手册基准价 (₽)",
        ["lbl_flea_price"] = "跳蚤基准价 (₽)",
        ["lbl_item_sound"] = "仓库交互音效",
        ["lbl_max_dur"] = "通用耐久上限 (可选)",
        ["sec_med_props"] = "医疗 / 手术 / 针剂专属属性（留空沿用原版）",
        ["lbl_med_time"] = "使用时间 (秒)",
        ["lbl_max_hp"] = "最大耐久 / 使用次数",
        ["lbl_hp_rate"] = "单次最大治疗量",
        ["sec_food_props"] = "食物 / 饮料专属属性（留空沿用原版）",
        ["lbl_food_time"] = "进食 / 饮用时间 (秒)",
        ["lbl_max_res"] = "最大资源量",
        ["sec_mod_props"] = "枪械配件 / 弹匣专属属性（留空沿用原版；自动兼容原版及第三方 Mod 枪械）",
        ["lbl_ergo"] = "人机工效",
        ["lbl_recoil"] = "后坐力修正%（负数为减后坐）",
        ["lbl_acc"] = "精度修正%",
        ["lbl_vel"] = "初速修正%",
        ["lbl_loud"] = "声音响度（负数为消音）",
        ["lbl_load_unload"] = "装卸弹速度修正%",
        ["lbl_check_time"] = "检视速度修正%",
        ["lbl_mag_cap"] = "弹匣容量（仅弹匣有效）",
        ["lbl_dur_burn"] = "耐久损耗倍率（越大损耗越快，0=零损耗）",
        ["lbl_heat_factor"] = "发热系数（越大升温越快）",
        ["lbl_cool_factor"] = "冷却系数（越大散热越快）",
        ["sec_extra_muzzle_compat"] = "枪口 / 消音器跨口径额外兼容（可选，仅枪口配件）",
        ["btn_add_compat_muzzle"] = "+ 添加兼容枪口 / 消音器...",
        ["lbl_extra_muzzle_hint"] = "例如：克隆了 .45 消音器，在此添加一根 9mm 消音器作为兼容参考，保存重启后该消音器即可同时装到 .45 和 9mm 枪械上。",
        ["lbl_visual_cur"] = "原版 3D 外观模型参考（留空跟随克隆源；如 9mm 消音器套用 .45 消音器外观）",
        ["btn_pick_visual"] = "选择原版外观模型...",
        ["sec_ammo_props"] = "弹药 / 子弹专属属性（子弹堆叠上限 1000；留空沿用原版，自动兼容原版及第三方 Mod 弹匣与枪膛）",
        ["lbl_ammo_stack"] = "子弹堆叠数量（1 ~ 1000）",
        ["lbl_proj_count"] = "单发弹丸数 / 霰弹弹片数（如独头=1、鹿弹=8）",
        ["lbl_dmg"] = "单颗弹丸肉伤",
        ["lbl_pen"] = "穿甲值",
        ["lbl_armor_dmg"] = "护甲伤害%",
        ["lbl_init_spd"] = "子弹初速 (m/s)",
        ["lbl_ammo_rec"] = "后坐力修正（负数为减后坐）",
        ["lbl_ammo_acc"] = "精度修正（正数为更准）",
        ["lbl_lbleed"] = "轻出血概率增量（0~1）",
        ["lbl_hbleed"] = "重出血概率增量（0~1）",
        ["sec_container_props"] = "容器 / 箱子 / 背包专属属性（留空则沿用克隆源）",
        ["lbl_cont_h"] = "内部宽度 / 列数",
        ["lbl_cont_v"] = "内部高度 / 行数",
        ["chk_cont_merge"] = "合并为单一主格（清除原版多格拆分）",
        ["chk_cont_nesting"] = "允许套娃（取消禁止放入容器限制）",
        ["lbl_cont_mode"] = "可存放物品限制模式",
        ["lbl_cont_allowed"] = "勾选允许放入该容器的物品类别（多选）",
        ["btn_select_all"] = "全选",
        ["btn_select_none"] = "全不选",
        ["sec_armor_props"] = "可拆装防弹插板 / 头盔 / 护甲专属属性（留空沿用原版；插板自动兼容同规格护甲与胸挂）",
        ["lbl_armor_cls"] = "插板 / 本体防弹等级（0 ~ 10）",
        ["lbl_armor_dur"] = "插板 / 本体最大耐久",
        ["lbl_armor_mat"] = "防弹材质",
        ["lbl_blunt"] = "钝伤穿透系数（0~1，越小钝伤越低）",
        ["lbl_blindness"] = "防致盲保护（0~1）",
        ["lbl_deaf"] = "隔音强度",
        ["lbl_speed_pen"] = "移速惩罚%（如 -2）",
        ["lbl_mouse_pen"] = "转向惩罚%（如 -4）",
        ["lbl_ergo_pen"] = "人机惩罚（如 -4）",
        ["sec_armor_zones"] = "防护范围（全不勾选 = 沿用原版；勾选后覆盖或扩展该插板/头甲的防护部位）",
        ["btn_zone_head"] = "全头防护",
        ["btn_zone_torso"] = "躯干+颈臂",
        ["btn_zone_all"] = "全身防弹",
        ["btn_zone_clear"] = "恢复原版(清空)",
        ["sec_armor_inserts"] = "内置软甲内衬（自动派生独立克隆，绝不污染原版头甲）",
        ["btn_apply_uniform_insert"] = "一键应用统一值到全部部位",
        ["lbl_insert_hint"] = "提示：新版塔科夫头盔/护甲本体等级为 0，真实防弹在下列锁定的内置内衬上。留空则继承原版；填写后会为每个部位自动克隆独立内衬。",
        ["lbl_ins_uni_cls"] = "统一内衬等级（0 ~ 10）",
        ["lbl_ins_uni_dur"] = "统一内衬耐久",
        ["lbl_ins_uni_mat"] = "统一内衬材质",
        ["sec_effects"] = "基础恢复与「治疗 / 消除」负面状态（勾选 = 治好该状态，不是施加负面效果）",
        ["chk_override_eff"] = "覆盖克隆源效果",
        ["lbl_energy"] = "能量变化（负数为消耗）",
        ["lbl_hydration"] = "水分变化（负数为消耗）",
        ["sec_buffs"] = "增益 Buff 与持续效果（持续回血 / 体力 / 负重 / 减伤 / 技能加成等）",
        ["btn_add_buff"] = "+ 添加自定义 Buff",
        ["lbl_buff_group"] = "选择原版 Buff 组或填写自定义组名（添加自定义 Buff 后将自动注册到 globals.json）",
        ["sec_vanilla_anim"] = "复用原版物品的模型与使用动画（推荐普通用户使用）",
        ["lbl_vanilla_anim_desc"] = "直接选择任意原版物品，新物品将复用它的手部动作与使用动画，默认沿用原版图标与音效。",
        ["lbl_anim_cur"] = "当前动画与外观参考物品（留空自动跟随克隆源）",
        ["btn_reset_default"] = "恢复默认",
        ["lbl_adv_tip"] = "提示：如需导入外部自定义 3D 模型 (.obj / .bundle) 或外部自定义音效 (.wav / .ogg)，请前往「F. 高级设置（外部导入）」。",
        ["sec_flea_loot"] = "跳蚤市场与战局容器生成",
        ["chk_flea_sell"] = "允许跳蚤市场出售",
        ["chk_flea_req"] = "允许跳蚤市场求购",
        ["chk_loot_en"] = "允许战局容器生成",
        ["lbl_loot_prob"] = "掉落概率倍率（1.0 = 跟随原版）",
        ["lbl_loot_maps"] = "允许生成的地图（全不勾选 = 在所有主地图生成）",
        ["sec_traders"] = "商人出售配置（默认独立商人 AkameKaga）",
        ["btn_add_trader"] = "+ 添加商人出售",
        ["banner_adv"] = "高级区域：此处仅用于导入外部 3D 模型 (.obj / Unity 6 AssetBundle) 与外部自定义多阶段音频 (.wav / .ogg)。普通玩家复用原版模型与音效时保持默认即可。",
        ["sec_ext_model"] = "外部 3D 模型替换（保留原版手部动画，仅替换物品外观）",
        ["lbl_slot_3d"] = "模型槽位（按住左侧 3D 窗口可拖拽旋转预览）",
        ["btn_imp_model"] = "导入模型(.obj/.bundle)",
        ["btn_imp_tex"] = "导入贴图(.png)",
        ["lbl_mod_src"] = "模型来源",
        ["lbl_mod_file"] = "模型文件",
        ["lbl_tex_file"] = "贴图文件",
        ["lbl_bone"] = "挂点骨骼名（留空自动）",
        ["lbl_tint"] = "主色 HEX (如 #22C55E)",
        ["lbl_bundle_asset"] = "Bundle内Prefab名(可选)",
        ["chk_hide_vanilla"] = "隐藏原版物体网格（完整保留原版手部与骨骼动画）",
        ["lbl_pos"] = "位置偏移 Position (X / Y / Z)",
        ["lbl_rot"] = "旋转角度 Rotation (X / Y / Z)",
        ["lbl_scale"] = "缩放比例 Scale (X / Y / Z)",
        ["lbl_native_bundle"] = "原生 Unity 6 Prefab Bundle 路径覆写（可选，留空走实例级替换）",
        ["sec_ext_audio"] = "外部自定义多阶段音效（导入后可直接点击 ▶ 试听）",
        ["btn_imp_audio"] = "导入音频(.wav/.ogg)",
        ["btn_add_audio"] = "+ 添加音效阶段",
        ["lbl_audio_mode"] = "音效模式",
        ["chk_mute_vanilla"] = "自定义音效模式下静音原版使用音效（防重叠）",
        ["footer_ready"] = "就绪（离线桌面模式，保存后重启 SPT.Server.exe 生效）",
        ["all_items"] = "全部物品",
        ["status_loaded"] = "已加载 {0} 个独立物品"
    };

    private static Dictionary<string, string> BuildEnglishDefaults() => new()
    {
        ["_displayName"] = "English",
        ["win_title"] = "Custom Items Maker — SPT 5.0",
        ["app_subtitle"] = "  ·  SPT 5.0 Custom Items Maker",
        ["btn_trader_settings"] = "Trader Settings",
        ["btn_logs"] = "Logs / Diag",
        ["btn_open_mod"] = "Open Mod Dir",
        ["btn_reload"] = "Reload",
        ["btn_create"] = "+ New Item",
        ["btn_duplicate"] = "Duplicate",
        ["btn_import"] = "Import",
        ["btn_import_tp_json"] = "Import 3rd-Party JSON",
        ["btn_export_all"] = "Export All",
        ["btn_add_cat"] = "+ Cat",
        ["btn_export_cur"] = "Export Package (.zip)",
        ["btn_delete"] = "Delete",
        ["btn_save"] = "Save Item",
        ["tab_a"] = "A. Basic Info",
        ["tab_b"] = "B. Properties",
        ["tab_c"] = "C. Effects",
        ["tab_d"] = "D. Vanilla Model",
        ["tab_e"] = "E. Traders & Loot",
        ["tab_f"] = "F. Advanced (External)",
        ["sec_basic_id"] = "Identity & Vanilla Clone Template",
        ["chk_enabled"] = "Enable Item",
        ["lbl_clone_hint"] = "Vanilla Item to Clone (auto-inherits slot compatibility, native icon & base behavior)",
        ["btn_pick_vanilla"] = "Select Vanilla Item...",
        ["lbl_category"] = "Item Category (controls property panels & folder)",
        ["lbl_bgcolor"] = "Stash Background Color",
        ["lbl_item_id"] = "Unique Item ID (auto-generated MongoId)",
        ["btn_gen_id"] = "Generate",
        ["lbl_internal_name"] = "Internal Identifier",
        ["sec_name_desc"] = "Item Name & Description",
        ["lbl_name"] = "Item Name",
        ["lbl_short"] = "Short Name (Grid)",
        ["lbl_desc"] = "Description",
        ["sec_custom_icon"] = "Custom Icon (Optional PNG / JPG; blank uses native 3D icon)",
        ["btn_imp_icon"] = "Import Icon (.png/.jpg)",
        ["btn_clear_icon"] = "Use Native 3D Icon",
        ["sec_common_props"] = "General Properties (Size, Weight, Price & Stack)",
        ["lbl_weight"] = "Weight (kg)",
        ["lbl_width"] = "Width (cells)",
        ["lbl_height"] = "Height (cells)",
        ["lbl_stack"] = "Max Stack",
        ["lbl_hb_price"] = "Handbook Price (₽)",
        ["lbl_flea_price"] = "Flea Price (₽)",
        ["lbl_item_sound"] = "Inventory Sound",
        ["lbl_max_dur"] = "Max Durability (optional)",
        ["sec_med_props"] = "Medical / Surgery / Injector Properties (blank = inherit vanilla)",
        ["lbl_med_time"] = "Use Time (s)",
        ["lbl_max_hp"] = "Max HP / Uses (MaxHpResource)",
        ["lbl_hp_rate"] = "Heal Per Use (hpResourceRate)",
        ["sec_food_props"] = "Food / Drink Properties (blank = inherit vanilla)",
        ["lbl_food_time"] = "Consume Time (s)",
        ["lbl_max_res"] = "Max Resource (MaxResource)",
        ["sec_mod_props"] = "Weapon Mod / Magazine Properties (auto-compatible with vanilla & 3rd-party mods)",
        ["lbl_ergo"] = "Ergonomics",
        ["lbl_recoil"] = "Recoil % (negative = less recoil)",
        ["lbl_acc"] = "Accuracy %",
        ["lbl_vel"] = "Velocity %",
        ["lbl_loud"] = "Loudness",
        ["lbl_load_unload"] = "Load/Unload Speed %",
        ["lbl_check_time"] = "Check Speed %",
        ["lbl_mag_cap"] = "Mag Capacity (mags only)",
        ["lbl_dur_burn"] = "Durability Burn (e.g. 0.5 / 1.5)",
        ["lbl_heat_factor"] = "Heat Factor (higher = heats faster)",
        ["lbl_cool_factor"] = "Cool Factor (higher = cools faster)",
        ["sec_extra_muzzle_compat"] = "Muzzle / Silencer Cross-Caliber Compatibility (Optional)",
        ["btn_add_compat_muzzle"] = "+ Add Compatible Muzzle...",
        ["lbl_extra_muzzle_hint"] = "Example: Cloned a .45 silencer? Add a 9mm silencer here so this silencer can mount onto both .45 and 9mm barrels.",
        ["lbl_visual_cur"] = "Vanilla 3D Visual Model Override (Prefab; blank = follow clone source, e.g. 9mm silencer using .45 silencer mesh)",
        ["btn_pick_visual"] = "Select Visual Model...",
        ["sec_ammo_props"] = "Ammo Properties (Max Ammo Stack 1000; auto-compatible with vanilla & modded mags/chambers)",
        ["lbl_ammo_stack"] = "Ammo Stack Size (1 - 1000)",
        ["lbl_proj_count"] = "Projectiles / Pellets per Shot (e.g. Slug=1, Buckshot=8; blank=inherit)",
        ["lbl_dmg"] = "Damage per Projectile",
        ["lbl_pen"] = "Penetration Power",
        ["lbl_armor_dmg"] = "Armor Damage %",
        ["lbl_init_spd"] = "Muzzle Velocity (m/s)",
        ["lbl_ammo_rec"] = "Recoil Modifier (AmmoRec)",
        ["lbl_ammo_acc"] = "Accuracy Modifier (AmmoAccr)",
        ["lbl_lbleed"] = "Light Bleed Chance (0-1)",
        ["lbl_hbleed"] = "Heavy Bleed Chance (0-1)",
        ["sec_container_props"] = "Container / Case / Backpack Properties (blank = inherit vanilla)",
        ["lbl_cont_h"] = "Inner Width / Cols (CellsH)",
        ["lbl_cont_v"] = "Inner Height / Rows (CellsV)",
        ["chk_cont_merge"] = "Merge into single main grid",
        ["chk_cont_nesting"] = "Allow nesting (clear ExcludedFilter)",
        ["lbl_cont_mode"] = "Allowed Items Filter Mode",
        ["lbl_cont_allowed"] = "Check item categories allowed inside this container",
        ["btn_select_all"] = "Select All",
        ["btn_select_none"] = "Clear All",
        ["sec_armor_props"] = "Removable Ballistic Plate / Armor / Helmet Properties (auto-compatible with all matching plate carriers)",
        ["lbl_armor_cls"] = "Plate / Base Armor Class (0-10)",
        ["lbl_armor_dur"] = "Plate / Base Max Durability",
        ["lbl_armor_mat"] = "Armor Material",
        ["lbl_blunt"] = "Blunt Throughput (0-1, lower = less blunt dmg)",
        ["lbl_blindness"] = "Flash Protection (0-1)",
        ["lbl_deaf"] = "Deaf Strength",
        ["lbl_speed_pen"] = "Move Speed % (e.g. -2)",
        ["lbl_mouse_pen"] = "Turn Speed % (e.g. -4)",
        ["lbl_ergo_pen"] = "Ergo Penalty (e.g. -4)",
        ["sec_armor_zones"] = "Protection Zones (none checked = inherit vanilla coverage; check zones to override/expand coverage)",
        ["btn_zone_head"] = "Full Head",
        ["btn_zone_torso"] = "Torso+Neck+Arms",
        ["btn_zone_all"] = "Full Body",
        ["btn_zone_clear"] = "Inherit (Clear)",
        ["sec_armor_inserts"] = "Built-in Soft Armor Inserts (auto-cloned, never mutates vanilla)",
        ["btn_apply_uniform_insert"] = "Apply Uniform to All Slots",
        ["lbl_insert_hint"] = "Tip: Modern EFT vests/helmets have armorClass=0 on the shell; protection lives on locked built-in inserts below. Leave blank to inherit vanilla.",
        ["lbl_ins_uni_cls"] = "Uniform Insert Class",
        ["lbl_ins_uni_dur"] = "Uniform Insert Durability",
        ["lbl_ins_uni_mat"] = "Uniform Insert Material",
        ["sec_effects"] = "Restoration & Cure / Remove Negative Effects (checked = cures condition)",
        ["chk_override_eff"] = "Override Clone Effects",
        ["lbl_energy"] = "Energy Delta (negative = drain)",
        ["lbl_hydration"] = "Hydration Delta (negative = drain)",
        ["sec_buffs"] = "Positive Buffs & Over-Time Effects (Health, Stamina, Weight, Skills, etc.)",
        ["btn_add_buff"] = "+ Add Custom Buff",
        ["lbl_buff_group"] = "Vanilla or Custom Buff Group (custom buffs auto-register in globals.json)",
        ["sec_vanilla_anim"] = "Reuse Vanilla Model & Animations (Recommended)",
        ["lbl_vanilla_anim_desc"] = "Select any vanilla item to reuse its hand actions and use animations with native icons & audio.",
        ["lbl_anim_cur"] = "Animation & Visual Reference (blank = follow clone source)",
        ["btn_reset_default"] = "Reset Default",
        ["lbl_adv_tip"] = "Tip: To import external 3D models (.obj / .bundle) or custom audio (.wav / .ogg), open 'F. Advanced (External)'.",
        ["sec_flea_loot"] = "Flea Market & Raid Container Loot",
        ["chk_flea_sell"] = "Can Sell on Flea",
        ["chk_flea_req"] = "Can Require on Flea",
        ["chk_loot_en"] = "Enable Raid Loot Spawn",
        ["lbl_loot_prob"] = "Loot Spawn Rate (1.0 = Vanilla)",
        ["lbl_loot_maps"] = "Allowed Maps (none checked = all main maps)",
        ["sec_traders"] = "Trader Offers (Defaults to independent trader AkameKaga)",
        ["btn_add_trader"] = "+ Add Trader Offer",
        ["banner_adv"] = "Advanced: Only needed for importing external 3D models (.obj / Unity 6 AssetBundle) or custom multi-stage audio (.wav / .ogg). Leave defaults to reuse vanilla assets.",
        ["sec_ext_model"] = "External 3D Model Swap (preserves vanilla hand animations)",
        ["lbl_slot_3d"] = "Model Slot (drag left 3D viewport to orbit)",
        ["btn_imp_model"] = "Import Model (.obj/.bundle)",
        ["btn_imp_tex"] = "Import Texture (.png)",
        ["lbl_mod_src"] = "Source Type",
        ["lbl_mod_file"] = "Model File",
        ["lbl_tex_file"] = "Texture File",
        ["lbl_bone"] = "Attach Bone (blank = auto)",
        ["lbl_tint"] = "Tint HEX (e.g. #22C55E)",
        ["lbl_bundle_asset"] = "Bundle Prefab Name (opt)",
        ["chk_hide_vanilla"] = "Hide Vanilla Item Mesh (keep vanilla hands & bone animations)",
        ["lbl_pos"] = "Position Offset (X / Y / Z)",
        ["lbl_rot"] = "Rotation Offset (X / Y / Z)",
        ["lbl_scale"] = "Scale (X / Y / Z)",
        ["lbl_native_bundle"] = "Native Unity 6 Prefab Bundle Override (optional)",
        ["sec_ext_audio"] = "External Multi-Stage Custom Audio (click ▶ Play to preview)",
        ["btn_imp_audio"] = "Import Audio (.wav/.ogg)",
        ["btn_add_audio"] = "+ Add Audio Stage",
        ["lbl_audio_mode"] = "Audio Mode",
        ["chk_mute_vanilla"] = "Mute Vanilla Use Sound in Custom Mode",
        ["footer_ready"] = "Ready (Offline mode — restart SPT.Server.exe after saving)",
        ["all_items"] = "All Items",
        ["status_loaded"] = "Loaded {0} custom items"
    };
}

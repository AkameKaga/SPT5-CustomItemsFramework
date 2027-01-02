using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Media;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Media.Media3D;
using CustomItems.Shared.Models;
using CustomItems.Shared.Validation;
using Microsoft.Win32;

namespace CustomItems.Editor;

public sealed class SidebarItemVm : INotifyPropertyChanged
{
    private ImageSource? _thumbnail;
    public CustomItemDefinition Item { get; init; } = null!;
    public string DisplayTitle { get; init; } = string.Empty;
    public string Subtitle { get; init; } = string.Empty;
    public ImageSource? Thumbnail
    {
        get => _thumbnail;
        set { _thumbnail = value; PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Thumbnail))); }
    }
    public event PropertyChangedEventHandler? PropertyChanged;
}

public sealed record LabeledOption(string Key, string LabelCh, string LabelEn)
{
    public string GetLabel(bool isEn) => isEn ? LabelEn : LabelCh;
}

public partial class MainWindow : Window
{
    private static readonly (string Key, string LabelCh, string LabelEn)[] DamageTypes =
    {
        ("LightBleeding", "治疗轻度出血 (LightBleeding)", "Cure Light Bleeding"),
        ("HeavyBleeding", "治疗重度出血 (HeavyBleeding)", "Cure Heavy Bleeding"),
        ("Fracture", "修复骨折 (Fracture)", "Cure Fracture"),
        ("Pain", "止痛 / 消除疼痛 (Pain)", "Painkiller / Remove Pain"),
        ("Contusion", "消除震荡/耳鸣 (Contusion)", "Remove Contusion"),
        ("DestroyedPart", "手术修复黑肢 (DestroyedPart)", "Surgery (Destroyed Part)"),
        ("Intoxication", "解除中毒 (Intoxication)", "Cure Intoxication"),
        ("RadExposure", "消除辐射 (RadExposure)", "Cure Radiation")
    };

    private static readonly LabeledOption[] BgColors =
    {
        new("orange", "橙色", "Orange"),
        new("blue", "蓝色", "Blue"),
        new("green", "绿色", "Green"),
        new("violet", "紫色", "Violet"),
        new("yellow", "黄色", "Yellow"),
        new("red", "红色", "Red"),
        new("grey", "灰色", "Grey"),
        new("black", "黑色", "Black"),
        new("default", "默认", "Default")
    };

    private static readonly LabeledOption[] AudioModes =
    {
        new("Vanilla", "沿用原版音效 (Vanilla)", "Vanilla Sound"),
        new("Custom", "使用外部自定义音效 (Custom)", "Custom Audio"),
        new("Silent", "静默不播放额外音效 (Silent)", "Silent")
    };

    private static readonly LabeledOption[] ItemSounds =
    {
        new("", "继承原版默认", "Inherit Vanilla"),
        new("med_medkit", "医疗包音效", "Medkit"),
        new("med_stimulator", "注射器音效", "Stimulator"),
        new("med_pills", "药片音效", "Pills"),
        new("med_bandage", "绷带音效", "Bandage"),
        new("food_bottle", "水瓶音效", "Bottle"),
        new("food_tin_can", "罐头音效", "Tin Can"),
        new("food_soft", "软包装食品音效", "Soft Food"),
        new("mag_metal", "金属弹匣音效", "Metal Magazine"),
        new("mag_plastic", "塑料弹匣音效", "Plastic Magazine"),
        new("mod", "枪械配件音效", "Weapon Mod"),
        new("ammo_singleround", "子弹音效", "Ammo"),
        new("gear_armor", "护甲 / 防弹插板音效", "Armor / Ballistic Plate"),
        new("generic", "通用物品音效", "Generic")
    };

    private static readonly LabeledOption[] MapsList =
    {
        new("bigmap", "海关 (Customs)", "Customs"),
        new("woods", "森林 (Woods)", "Woods"),
        new("shoreline", "海岸线 (Shoreline)", "Shoreline"),
        new("interchange", "立交桥 (Interchange)", "Interchange"),
        new("rezervbase", "储备站 (Reserve)", "Reserve"),
        new("lighthouse", "灯塔 (Lighthouse)", "Lighthouse"),
        new("tarkovstreets", "塔科夫街区 (Streets)", "Streets"),
        new("laboratory", "实验室 (Labs)", "Labs"),
        new("factory4_day", "工厂-白昼 (Factory Day)", "Factory (Day)"),
        new("factory4_night", "工厂-夜间 (Factory Night)", "Factory (Night)"),
        new("sandbox", "中心区 (Ground Zero)", "Ground Zero"),
        new("sandbox_high", "中心区 21+ (Ground Zero 21+)", "Ground Zero (21+)")
    };

    private static readonly (string Type, string LabelCh, string LabelEn)[] BuffTypeOptions =
    {
        ("HealthRate", "持续回血 (HealthRate)", "Health Regen"),
        ("StaminaRate", "体力恢复速度 (StaminaRate)", "Stamina Regen"),
        ("MaxStamina", "最大体力上限 (MaxStamina)", "Max Stamina"),
        ("EnergyRate", "能量恢复速度 (EnergyRate)", "Energy Rate"),
        ("HydrationRate", "水分恢复速度 (HydrationRate)", "Hydration Rate"),
        ("WeightLimit", "负重上限倍率 (WeightLimit)", "Weight Limit"),
        ("DamageModifier", "受伤减免/增伤 (DamageModifier)", "Damage Modifier"),
        ("SkillRate", "技能等级加成 (SkillRate)", "Skill Boost"),
        ("RemoveAllBloodLosses", "清除/免疫流血 (RemoveAllBloodLosses)", "Remove All Bleeding"),
        ("Antidote", "解毒/抗毒 (Antidote)", "Antidote"),
        ("BodyTemperature", "体温调节 (BodyTemperature)", "Body Temperature"),
        ("StomachBloodloss", "胃部出血/止血 (StomachBloodloss)", "Stomach Bloodloss"),
        ("HandsTremor", "手部颤抖副作用 (HandsTremor)", "Hands Tremor"),
        ("QuantumTunnelling", "视野隧道副作用 (TunnelVision)", "Tunnel Vision"),
        ("Contusion", "耳鸣震荡副作用 (Contusion)", "Contusion"),
        ("Pain", "疼痛副作用 (Pain)", "Pain")
    };

    private static readonly string[] SkillNameOptions =
    {
        "", "Strength", "Endurance", "Vitality", "Health", "StressResistance",
        "Metabolism", "Immunity", "Perception", "Intellect", "Attention",
        "Charisma", "Memory", "Surgery", "RecoilControl", "AimDrills",
        "Search", "MagDrills", "CovertMovement", "TroubleShooting", "WeaponTreatment"
    };

    private static readonly (string Id, string LabelCh, string LabelEn)[] Currencies =
    {
        ("5449016a4bdc2d6f028b456f", "卢布 (RUB ₽)", "Roubles (RUB)"),
        ("5696686a4bdc2da3298b456a", "美元 (USD $)", "Dollars (USD)"),
        ("569668774bdc2da2298b4568", "欧元 (EUR €)", "Euros (EUR)")
    };

    private static readonly LabeledOption[] ContainerFilterModes =
    {
        new("Inherit", "沿用克隆源原版限制", "Inherit Vanilla Filter"),
        new("Unrestricted", "无限制（允许放入任意物品）", "Unrestricted (Any Item)"),
        new("Custom", "自定义勾选兼容物品类别", "Custom Allowed Categories")
    };

    private static readonly LabeledOption[] ArmorMaterials =
    {
        new("", "继承原版默认", "Inherit Vanilla"),
        new("Aramid", "芳纶", "Aramid"),
        new("UHMWPE", "超高分子聚乙烯", "UHMWPE"),
        new("Combined", "复合材料", "Combined"),
        new("Titan", "钛合金", "Titan"),
        new("Aluminium", "铝合金", "Aluminium"),
        new("Ceramic", "陶瓷", "Ceramic"),
        new("ArmoredSteel", "装甲钢", "ArmoredSteel"),
        new("Glass", "防弹玻璃", "Glass")
    };

    private static int FindArmorMaterialIndex(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return 0;
        var norm = raw.Trim().Equals("ArmouredSteel", StringComparison.OrdinalIgnoreCase) ? "ArmoredSteel" : raw.Trim();
        int idx = Array.FindIndex(ArmorMaterials, m => m.Key.Equals(norm, StringComparison.OrdinalIgnoreCase));
        return idx >= 0 ? idx : 0;
    }

    private static readonly LabeledOption[] DeafStrengthOptions =
    {
        new("", "继承原版默认", "Inherit Vanilla"),
        new("None", "无隔音", "None"),
        new("Low", "轻度隔音", "Low"),
        new("High", "重度闷音", "High")
    };

    private static readonly LabeledOption[] ArmorZoneOptions =
    {
        new("ParietalHead", "头顶", "Top of Head"),
        new("BackHead", "后脑", "Nape"),
        new("Ears", "耳部", "Ears"),
        new("Eyes", "眼部", "Eyes"),
        new("Jaw", "下颌", "Jaws"),
        new("HeadCommon", "头部通用", "Head Common"),
        new("NeckFront", "喉部 / 前颈", "Throat / Front Neck"),
        new("NeckBack", "后颈", "Back Neck"),
        new("RibcageUp", "上胸", "Upper Chest"),
        new("RibcageLow", "腹部 / 下胸", "Lower Chest / Stomach"),
        new("SpineTop", "上背", "Upper Back"),
        new("SpineDown", "下背", "Lower Back"),
        new("LeftSideChestUp", "左上侧胸", "Left Upper Side"),
        new("RightSideChestUp", "右上侧胸", "Right Upper Side"),
        new("LeftSideChestDown", "左下侧腹", "Left Lower Side"),
        new("RightSideChestDown", "右下侧腹", "Right Lower Side"),
        new("Pelvis", "前护裆", "Groin / Pelvis"),
        new("PelvisBack", "后护裆 / 臀部", "Buttocks"),
        new("LeftUpperArm", "左上臂", "Left Upper Arm"),
        new("RightUpperArm", "右上臂", "Right Upper Arm"),
        new("LeftForearm", "左前臂", "Left Forearm"),
        new("RightForearm", "右前臂", "Right Forearm"),
        new("LeftThigh", "左大腿", "Left Thigh"),
        new("RightThigh", "右大腿", "Right Thigh"),
        new("LeftCalf", "左小腿", "Left Calf"),
        new("RightCalf", "右小腿", "Right Calf")
    };

    private static string TranslateArmorSlot(string slotName, bool isEn)
    {
        var k = slotName.ToLowerInvariant();
        if (isEn) return slotName;
        return k switch
        {
            "soft_armor_front" => $"前胸软甲 ({slotName})",
            "soft_armor_back" => $"后背软甲 ({slotName})",
            "soft_armor_left" => $"左侧软甲 ({slotName})",
            "soft_armor_right" => $"右侧软甲 ({slotName})",
            "collar" => $"护颈 ({slotName})",
            "groin" => $"前护裆 ({slotName})",
            "groin_back" => $"后护裆 ({slotName})",
            "shoulder_l" => $"左护肩 ({slotName})",
            "shoulder_r" => $"右护肩 ({slotName})",
            "helmet_top" => $"头顶 ({slotName})",
            "helmet_back" => $"后脑 ({slotName})",
            "helmet_ears" => $"护耳 ({slotName})",
            "helmet_jaw" => $"下颌 ({slotName})",
            "helmet_eyes" => $"眼部 ({slotName})",
            "helmet_nape" => $"颈后 ({slotName})",
            _ => slotName
        };
    }

    private static readonly LabeledOption[] ContainerAllowedCategories =
    {
        new("5422acb9af1c889c16000029", "武器 (Weapons)", "Weapons"),
        new("5448fe124bdc2da5018b4567", "枪械配件 (Mods)", "Weapon Mods"),
        new("5448bc234bdc2d3c308b4569", "弹匣 (Magazines)", "Magazines"),
        new("5485a8684bdc2da71d8b4567", "弹药 / 子弹 (Ammo)", "Ammo"),
        new("543be5cb4bdc2deb348b4568", "弹药盒 (Ammo Boxes)", "Ammo Boxes"),
        new("543be5664bdc2dd4348b4569", "医疗用品 (Meds)", "Medical"),
        new("5448f3a64bdc2d60728b456a", "注射器 / 针剂 (Stimulators)", "Stimulators"),
        new("543be6674bdc2df1348b4569", "食物与饮料 (Food & Drink)", "Food & Drink"),
        new("543be5e94bdc2df1348b4568", "钥匙与门卡 (Keys & Cards)", "Keys & Cards"),
        new("543be5dd4bdc2deb348b4569", "货币 (Money)", "Money"),
        new("5448eb774bdc2d0a728b4567", "贵重物 / 杂物 (Barter)", "Barter / Valuables"),
        new("543be5f84bdc2dd4348b456a", "装备 (护甲/头盔/胸挂/耳机)", "Gear (Armor/Helmets/Rigs)"),
        new("543be6564bdc2df4348b4568", "投掷物 (Throwables)", "Throwables"),
        new("5795f317245977243854e041", "收纳箱 / 容器 (Cases)", "Cases / Containers"),
        new("5448e53e4bdc2d60728b4567", "背包 (Backpacks)", "Backpacks"),
        new("59f32bb586f774757e1e8442", "BEAR 狗牌 (BEAR Dogtag)", "BEAR Dogtag"),
        new("59f32c3b86f77472a31742f0", "USEC 狗牌 (USEC Dogtag)", "USEC Dogtag"),
        new("5448ecbe4bdc2d60728b4568", "情报 / 信息物品 (Info)", "Info Items"),
        new("5447e0e74bdc2d3c308b4567", "特殊装备 (Special)", "Special Equipment")
    };

    private readonly LocalModStore _store;
    private readonly OfflineCatalog _catalog;
    private readonly VanillaIconCache _iconCache;
    private readonly LocalizationManager _loc;
    private readonly MediaPlayer _mediaPlayer = new();
    private SoundPlayer? _wavPlayer;

    private bool _isEnglish => !_loc.IsChinese;
    private bool _suppressLangEvent;
    private List<CategoryDefinition> _categories = new();
    private List<CustomItemDefinition> _allItems = new();
    private List<OfflineTrader> _traders = new();
    private CustomItemDefinition? _current;
    private string _originalItemId = string.Empty;
    private string _savedSnapshotJson = string.Empty;
    private bool _isNew;
    private bool _userEdited;
    private bool _suppressDirtyTracking;
    private bool _suppressSlotEvents;
    private bool _suppressListSelect;

    private void MarkUserEdited()
    {
        if (!_suppressDirtyTracking && _current != null)
            _userEdited = true;
    }

    private string _selectedCloneTpl = "5d02778e86f774203e7dedbe";
    private string _selectedVisualRefTpl = string.Empty;
    private string _selectedAnimRefTpl = string.Empty;

    private readonly Dictionary<string, (CheckBox En, TextBox Dur, TextBox Cost, TextBox PMin, TextBox PMax)> _dmgControls = new();
    private readonly Dictionary<string, CheckBox> _mapCheckboxes = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, CheckBox> _containerCatCheckboxes = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, CheckBox> _armorZoneCheckboxes = new(StringComparer.OrdinalIgnoreCase);
    private readonly List<(string SlotName, TextBox ClsBox, TextBox DurBox, ComboBox MatBox)> _armorInsertControls = new();

    // 3D Viewport orbit state
    private bool _dragging3D;
    private Point _lastMouse3D;
    private double _angleY = 30;
    private double _angleX = 15;
    private readonly AxisAngleRotation3D _rotY = new(new Vector3D(0, 1, 0), 30);
    private readonly AxisAngleRotation3D _rotX = new(new Vector3D(1, 0, 0), 15);

    public MainWindow()
    {
        InitializeComponent();

        var sptRoot = ResolveSptRoot();
        _store = new LocalModStore(sptRoot);
        _catalog = new OfflineCatalog(sptRoot);
        _iconCache = new VanillaIconCache(_store.ModRoot);
        _loc = new LocalizationManager(_store.ModRoot);

        try
        {
            var savedTheme = ThemeManager.LoadSavedTheme(_store.ModRoot);
            ThemeManager.ApplyTheme(savedTheme);
            InitLanguageDropdown();
            InitThemeDropdown();
            InitStaticDropdowns();
            BuildDamageEffectRows();
            BuildMapCheckboxes();
            BuildContainerCategoryCheckboxes();
            BuildArmorZoneCheckboxes();
            ApplyLocalizationToAll();
            ApplyTraderSettingsLocale();

            // Track ONLY genuine user interactions (must be visible AND have keyboard focus or mouse over;
            // prevents WPF async TabItem / PART_EditableTextBox template initialization from tripping dirty state!)
            bool IsRealUserInput(object src) =>
                src is UIElement el && el.IsVisible && (el.IsKeyboardFocusWithin || el.IsMouseOver);

            MainTabs.AddHandler(System.Windows.Controls.Primitives.TextBoxBase.TextChangedEvent,
                new TextChangedEventHandler((_, e) =>
                {
                    if (IsRealUserInput(e.OriginalSource)) MarkUserEdited();
                }));
            MainTabs.AddHandler(System.Windows.Controls.Primitives.ToggleButton.CheckedEvent,
                new RoutedEventHandler((_, e) =>
                {
                    if (IsRealUserInput(e.OriginalSource)) MarkUserEdited();
                }));
            MainTabs.AddHandler(System.Windows.Controls.Primitives.ToggleButton.UncheckedEvent,
                new RoutedEventHandler((_, e) =>
                {
                    if (IsRealUserInput(e.OriginalSource)) MarkUserEdited();
                }));
            MainTabs.AddHandler(System.Windows.Controls.Primitives.Selector.SelectionChangedEvent,
                new SelectionChangedEventHandler((_, e) =>
                {
                    if (e.OriginalSource is ComboBox cb && (cb.IsDropDownOpen || IsRealUserInput(cb)))
                        MarkUserEdited();
                }));

            var tg = new Transform3DGroup();
            tg.Children.Add(new RotateTransform3D(_rotY));
            tg.Children.Add(new RotateTransform3D(_rotX));
            ObjModelVisual.Transform = tg;

            ReloadAll();
        }
        catch (Exception ex)
        {
            try
            {
                File.AppendAllText(Path.Combine(AppContext.BaseDirectory, "editor_error.log"),
                    $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] CTOR {ex}\n\n");
            }
            catch { }
            MessageBox.Show($"初始化失败:\n{ex.GetType().Name}: {ex.Message}", "Error", MessageBoxButton.OK, MessageBoxImage.Error);
        }

        Task.Run(() =>
        {
            _catalog.EnsureLoaded();
            Dispatcher.Invoke(() =>
            {
                bool wasClean = !HasUnsavedChanges();
                _suppressDirtyTracking = true;
                try
                {
                    var prevStimBuffText = CmbStimBuffGroup.Text;
                    _traders = _catalog.GetTraders();
                    CmbStimBuffGroup.ItemsSource = _catalog.GetBuffs();
                    CmbStimBuffGroup.Text = prevStimBuffText;
                    if (_current != null)
                    {
                        RefreshCloneAndAnimCards();
                        RebuildTraderOffersPanel();
                        RebuildCustomBuffsPanel();
                        if (wasClean)
                        {
                            CaptureSavedSnapshot();
                            _userEdited = false;
                        }
                    }
                }
                finally { _suppressDirtyTracking = false; }

                if (_catalog.TotalItemCount == 0 || !string.IsNullOrEmpty(_catalog.LastError) || _store.LastLoadErrors.Count > 0)
                {
                    BtnDiagLogs.BorderBrush = Brushes.IndianRed;
                    BtnDiagLogs.Foreground = Brushes.LightSalmon;
                }
                else
                {
                    BtnDiagLogs.ClearValue(BorderBrushProperty);
                    BtnDiagLogs.ClearValue(ForegroundProperty);
                }
            });
        });
    }

    private static string ResolveSptRoot()
    {
        foreach (var start in new[] { AppContext.BaseDirectory, Environment.CurrentDirectory })
        {
            if (string.IsNullOrWhiteSpace(start)) continue;
            var dir = start.TrimEnd('\\', '/');
            var cur = new DirectoryInfo(dir);
            while (cur != null)
            {
                if (Directory.Exists(Path.Combine(cur.FullName, "SPT_Runtime", "SPT_Data", "database")) ||
                    Directory.Exists(Path.Combine(cur.FullName, "SPT", "SPT_Data", "database")))
                {
                    return cur.FullName;
                }
                if (Directory.Exists(Path.Combine(cur.FullName, "SPT_Data", "database")))
                {
                    // If this folder is literally named SPT_Runtime or SPT, return its parent!
                    if (cur.Name.Equals("SPT_Runtime", StringComparison.OrdinalIgnoreCase) ||
                        cur.Name.Equals("SPT", StringComparison.OrdinalIgnoreCase))
                    {
                        return cur.Parent?.FullName ?? cur.FullName;
                    }
                    return cur.FullName;
                }
                cur = cur.Parent;
            }
        }
        var envRoot = Environment.GetEnvironmentVariable("SPT_ROOT");
        if (!string.IsNullOrWhiteSpace(envRoot) && Directory.Exists(envRoot))
            return envRoot.TrimEnd('\\', '/');
        return AppContext.BaseDirectory.TrimEnd('\\', '/');
    }

    private void InitStaticDropdowns()
    {
        CmbBgColor.ItemsSource = BgColors.Select(c => c.GetLabel(_isEnglish)).ToList();
        CmbItemSound.ItemsSource = ItemSounds.Select(s => s.GetLabel(_isEnglish)).ToList();
        CmbAudioMode.ItemsSource = AudioModes.Select(a => a.GetLabel(_isEnglish)).ToList();
        CmbContainerFilterMode.ItemsSource = ContainerFilterModes.Select(m => m.GetLabel(_isEnglish)).ToList();
        if (CmbContainerFilterMode.SelectedIndex < 0) CmbContainerFilterMode.SelectedIndex = 0;
        CmbArmorMaterial.ItemsSource = ArmorMaterials.Select(m => m.GetLabel(_isEnglish)).ToList();
        CmbInsUniMaterial.ItemsSource = ArmorMaterials.Select(m => m.GetLabel(_isEnglish)).ToList();
        CmbDeafStrength.ItemsSource = DeafStrengthOptions.Select(d => d.GetLabel(_isEnglish)).ToList();
        CmbModelSlotSelect.ItemsSource = new[]
        {
            _isEnglish ? "First-Person Hands Model" : "第一人称手持模型 (FirstPerson)",
            _isEnglish ? "Third-Person Hands Model" : "第三人称手持模型 (ThirdPerson)",
            _isEnglish ? "Stash / Inspector Model" : "仓库预览 / 检视模型 (Stash)",
            _isEnglish ? "Dropped / Loot Model" : "地面掉落 / 拾取模型 (Dropped)"
        };
        if (CmbModelSlotSelect.SelectedIndex < 0) CmbModelSlotSelect.SelectedIndex = 0;
        CmbSlotSource.ItemsSource = new[] { "None", "Obj", "AssetBundle" };
    }

    private void BuildMapCheckboxes()
    {
        MapCheckboxesPanel.Children.Clear();
        _mapCheckboxes.Clear();
        foreach (var m in MapsList)
        {
            var chk = new CheckBox
            {
                Content = m.GetLabel(_isEnglish),
                Margin = new Thickness(0, 0, 16, 8)
            };
            MapCheckboxesPanel.Children.Add(chk);
            _mapCheckboxes[m.Key] = chk;
        }
    }

    private void BuildContainerCategoryCheckboxes()
    {
        ContainerAllowedPanel.Children.Clear();
        _containerCatCheckboxes.Clear();
        foreach (var cat in ContainerAllowedCategories)
        {
            var chk = new CheckBox
            {
                Content = cat.GetLabel(_isEnglish),
                Width = 215,
                Margin = new Thickness(0, 0, 10, 8)
            };
            ContainerAllowedPanel.Children.Add(chk);
            _containerCatCheckboxes[cat.Key] = chk;
        }
    }

    private void BuildArmorZoneCheckboxes()
    {
        var prevChecked = new HashSet<string>(
            _armorZoneCheckboxes.Where(kv => kv.Value.IsChecked == true).Select(kv => kv.Key),
            StringComparer.OrdinalIgnoreCase);
        ArmorZonesPanel.Children.Clear();
        _armorZoneCheckboxes.Clear();
        foreach (var z in ArmorZoneOptions)
        {
            var chk = new CheckBox
            {
                Content = z.GetLabel(_isEnglish),
                IsChecked = prevChecked.Contains(z.Key),
                Width = 164,
                Margin = new Thickness(0, 0, 8, 6)
            };
            ArmorZonesPanel.Children.Add(chk);
            _armorZoneCheckboxes[z.Key] = chk;
        }
    }

    private void ArmorZonePresetHead_Click(object sender, RoutedEventArgs e)
    {
        var head = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "ParietalHead", "BackHead", "Ears", "Eyes", "Jaw", "HeadCommon" };
        foreach (var (k, chk) in _armorZoneCheckboxes) chk.IsChecked = head.Contains(k);
    }

    private void ArmorZonePresetTorso_Click(object sender, RoutedEventArgs e)
    {
        var torso = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "NeckFront", "NeckBack", "RibcageUp", "RibcageLow", "SpineTop", "SpineDown",
            "LeftSideChestDown", "RightSideChestDown", "Pelvis", "PelvisBack", "LeftUpperArm", "RightUpperArm"
        };
        foreach (var (k, chk) in _armorZoneCheckboxes) chk.IsChecked = torso.Contains(k);
    }

    private void ArmorZonePresetAll_Click(object sender, RoutedEventArgs e)
    {
        foreach (var chk in _armorZoneCheckboxes.Values) chk.IsChecked = true;
    }

    private void ArmorZonePresetClear_Click(object sender, RoutedEventArgs e)
    {
        foreach (var chk in _armorZoneCheckboxes.Values) chk.IsChecked = false;
    }

    private void BuildDamageEffectRows()
    {
        DamageEffectsPanel.Children.Clear();
        _dmgControls.Clear();
        foreach (var (key, labelCh, labelEn) in DamageTypes)
        {
            var border = new Border
            {
                Background = new SolidColorBrush(Color.FromRgb(15, 19, 24)),
                BorderBrush = (Brush)FindResource("BorderBrushDark"),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(6),
                Padding = new Thickness(8),
                Margin = new Thickness(0, 0, 0, 6)
            };
            var grid = new Grid();
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(240) });
            for (int c = 0; c < 4; c++) grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

            var chk = new CheckBox { Content = _isEnglish ? labelEn : labelCh, VerticalAlignment = VerticalAlignment.Center };
            var tbDur = new TextBox { Margin = new Thickness(6, 0, 0, 0) };
            var tbCost = new TextBox { Margin = new Thickness(6, 0, 0, 0) };
            var tbMin = new TextBox { Margin = new Thickness(6, 0, 0, 0) };
            var tbMax = new TextBox { Margin = new Thickness(6, 0, 0, 0) };

            var w1 = WrapMini(_isEnglish ? "Dur(s)" : "持续(s)", tbDur);
            var w2 = WrapMini(_isEnglish ? "Cost" : "耗耐久", tbCost);
            var w3 = WrapMini(_isEnglish ? "PenMin%" : "惩罚Min%", tbMin);
            var w4 = WrapMini(_isEnglish ? "PenMax%" : "惩罚Max%", tbMax);

            Grid.SetColumn(chk, 0); Grid.SetColumn(w1, 1); Grid.SetColumn(w2, 2); Grid.SetColumn(w3, 3); Grid.SetColumn(w4, 4);
            grid.Children.Add(chk); grid.Children.Add(w1); grid.Children.Add(w2); grid.Children.Add(w3); grid.Children.Add(w4);

            border.Child = grid;
            DamageEffectsPanel.Children.Add(border);
            _dmgControls[key] = (chk, tbDur, tbCost, tbMin, tbMax);
        }
    }

    private static StackPanel WrapMini(string title, UIElement input)
    {
        var sp = new StackPanel { Margin = new Thickness(4, 0, 0, 0) };
        sp.Children.Add(new TextBlock { Text = title, FontSize = 10.5, Foreground = new SolidColorBrush(Color.FromRgb(139, 148, 158)) });
        sp.Children.Add(input);
        return sp;
    }

    private string CategoryLabel(CategoryDefinition c) => _isEnglish ? c.Key : c.DisplayName;

    private string CategoryLabelByKey(string key)
    {
        var match = _categories.FirstOrDefault(c => c.Key.Equals(key, StringComparison.OrdinalIgnoreCase));
        return match != null ? CategoryLabel(match) : key;
    }

    private void ReloadAll()
    {
        _suppressDirtyTracking = true;
        try
        {
            _categories = _store.LoadCategories();
            _allItems = _store.LoadAllItems();
            if (_traders.Count == 0)
                _traders = new List<OfflineTrader> { new("696900000000000000000001", "AkameKaga (独立商人)") };

            var filterList = new List<string> { _loc.T("all_items") };
            filterList.AddRange(_categories.Select(CategoryLabel));
            int prevFilter = CategoryFilterBox.SelectedIndex;
            CategoryFilterBox.ItemsSource = filterList;
            CategoryFilterBox.SelectedIndex = prevFilter >= 0 && prevFilter < filterList.Count ? prevFilter : 0;

            CmbCategory.ItemsSource = _categories.Select(CategoryLabel).ToList();
            if (_current != null)
            {
                int catIdx = _categories.FindIndex(x => x.Key.Equals(_current.Category, StringComparison.OrdinalIgnoreCase));
                if (catIdx >= 0) CmbCategory.SelectedIndex = catIdx;
            }
            RefreshAssetDropdowns();
            RefreshItemList();

            HeaderStatusText.Text = string.Format(_loc.T("status_loaded"), _allItems.Count);
        }
        finally { _suppressDirtyTracking = false; }
    }

    private void RefreshAssetDropdowns()
    {
        var models = new List<string> { "" };
        models.AddRange(_store.ListAssets("models"));
        CmbSlotModel.ItemsSource = models;

        var texs = new List<string> { "" };
        texs.AddRange(_store.ListAssets("textures"));
        CmbSlotTex.ItemsSource = texs;
    }

    private void RefreshItemList()
    {
        var q = (SearchBox.Text ?? "").Trim().ToLowerInvariant();
        string? catFilter = null;
        if (CategoryFilterBox.SelectedIndex > 0 && CategoryFilterBox.SelectedIndex - 1 < _categories.Count)
            catFilter = _categories[CategoryFilterBox.SelectedIndex - 1].Key;

        var filtered = _allItems.Where(i =>
        {
            if (catFilter != null && !i.Category.Equals(catFilter, StringComparison.OrdinalIgnoreCase)) return false;
            if (string.IsNullOrEmpty(q)) return true;
            var ch = i.Locales.TryGetValue("ch", out var c) ? c.Name : "";
            var en = i.Locales.TryGetValue("en", out var e) ? e.Name : "";
            return i.Id.Contains(q, StringComparison.OrdinalIgnoreCase) ||
                   ch.Contains(q, StringComparison.OrdinalIgnoreCase) ||
                   en.Contains(q, StringComparison.OrdinalIgnoreCase) ||
                   i.InternalName.Contains(q, StringComparison.OrdinalIgnoreCase);
        }).Select(i =>
        {
            var chName = i.Locales.TryGetValue("ch", out var c) && !string.IsNullOrWhiteSpace(c.Name) ? c.Name : i.InternalName;
            var enName = i.Locales.TryGetValue("en", out var e) && !string.IsNullOrWhiteSpace(e.Name) ? e.Name : chName;
            var title = _isEnglish ? enName : chName;
            var status = i.Enabled ? "●" : "○";

            ImageSource? thumb = _iconCache.GetCachedImmediate(i.CloneFromTpl);

            var vm = new SidebarItemVm
            {
                Item = i,
                DisplayTitle = $"{status} {title}",
                Subtitle = CategoryLabelByKey(i.Category),
                Thumbnail = thumb
            };
            if (vm.Thumbnail == null && !string.IsNullOrWhiteSpace(i.CloneFromTpl))
                _iconCache.RequestIconAsync(i.CloneFromTpl, img => { if (img != null) vm.Thumbnail = img; });
            return vm;
        }).ToList();

        var prevId = _current?.Id;
        _suppressListSelect = true;
        try
        {
            ItemListBox.ItemsSource = filtered;
            if (prevId != null)
            {
                var match = filtered.FirstOrDefault(v => v.Item.Id.Equals(prevId, StringComparison.OrdinalIgnoreCase));
                if (match != null) ItemListBox.SelectedItem = match;
            }
            else if (filtered.Count > 0)
            {
                ItemListBox.SelectedIndex = 0;
            }
        }
        finally
        {
            _suppressListSelect = false;
        }

        if (_current == null && ItemListBox.SelectedItem is SidebarItemVm firstVm)
        {
            _current = CloneJson(firstVm.Item);
            _originalItemId = _current.Id;
            _isNew = false;
            BindCurrentToForm();
        }
    }

    private void ItemListBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_suppressListSelect) return;
        if (TraderSettingsView.Visibility == Visibility.Visible)
            ShowTraderSettingsView(false);
        if (ItemListBox.SelectedItem is SidebarItemVm vm)
        {
            if (_current != null && !_isNew && vm.Item.Id.Equals(_current.Id, StringComparison.OrdinalIgnoreCase))
                return;

            if (!ConfirmDiscardUnsavedChanges())
            {
                // Revert sidebar selection back to current item
                _suppressListSelect = true;
                try
                {
                    if (_current != null && ItemListBox.ItemsSource is IEnumerable<SidebarItemVm> list)
                        ItemListBox.SelectedItem = list.FirstOrDefault(x => x.Item.Id.Equals(_current.Id, StringComparison.OrdinalIgnoreCase));
                }
                finally { _suppressListSelect = false; }
                return;
            }

            _current = CloneJson(vm.Item);
            _originalItemId = _current.Id;
            _isNew = false;
            BindCurrentToForm();
        }
    }

    private void Window_Closing(object? sender, CancelEventArgs e)
    {
        if (!ConfirmDiscardUnsavedChanges())
            e.Cancel = true;
    }

    private bool HasUnsavedChanges()
    {
        if (_current == null || !_userEdited) return false;
        var clone = CloneJson(_current);
        var savedCur = _current;
        try
        {
            _current = clone;
            CollectFormToCurrent();
            clone.UpdatedAtUtc = default;
            var nowJson = JsonSerializer.Serialize(clone);
            return !string.Equals(nowJson, _savedSnapshotJson, StringComparison.Ordinal);
        }
        finally
        {
            _current = savedCur;
        }
    }

    private void CaptureSavedSnapshot()
    {
        if (_current == null) { _savedSnapshotJson = string.Empty; return; }
        var snap = CloneJson(_current);
        var savedCur = _current;
        try
        {
            _current = snap;
            CollectFormToCurrent();
            snap.UpdatedAtUtc = default;
            _savedSnapshotJson = JsonSerializer.Serialize(snap);
        }
        finally
        {
            _current = savedCur;
        }
    }

    private bool ConfirmDiscardUnsavedChanges()
    {
        if (!HasUnsavedChanges()) return true;
        var msg = _isEnglish
            ? "You have unsaved changes to the current item.\n\nYes = Save and continue\nNo = Discard changes\nCancel = Stay on current item"
            : "当前物品有尚未保存的修改。\n\n是 = 保存并继续\n否 = 放弃修改\n取消 = 留在当前物品";
        var res = MessageBox.Show(msg, _isEnglish ? "Unsaved Changes" : "未保存的修改", MessageBoxButton.YesNoCancel, MessageBoxImage.Question);
        if (res == MessageBoxResult.Cancel) return false;
        if (res == MessageBoxResult.Yes) return TrySaveCurrentInternal();
        return true;
    }

    private void BindCurrentToForm()
    {
        if (_current == null) return;
        _suppressDirtyTracking = true;
        try
        {
            BindCurrentToFormCore();
            CaptureSavedSnapshot();
            _userEdited = false;
        }
        finally { _suppressDirtyTracking = false; }
    }

    private void BindCurrentToFormCore()
    {
        if (_current == null) return;
        var c = _current;

        ChkEnabled.IsChecked = c.Enabled;
        TxtId.Text = c.Id;
        TxtInternalName.Text = c.InternalName;
        _selectedCloneTpl = c.CloneFromTpl;
        _selectedVisualRefTpl = c.Models.VisualModelReferenceTpl ?? "";
        _selectedAnimRefTpl = c.Models.AnimationReferenceTpl ?? "";

        int catIdx = _categories.FindIndex(x => x.Key.Equals(c.Category, StringComparison.OrdinalIgnoreCase));
        CmbCategory.SelectedIndex = catIdx >= 0 ? catIdx : 0;

        int bgIdx = Array.FindIndex(BgColors, b => b.Key.Equals(c.BackgroundColor, StringComparison.OrdinalIgnoreCase));
        CmbBgColor.SelectedIndex = bgIdx >= 0 ? bgIdx : 0;

        c.Locales.TryGetValue("ch", out var chLoc);
        c.Locales.TryGetValue("en", out var enLoc);
        var primaryLoc = _isEnglish
            ? (enLoc != null && !string.IsNullOrWhiteSpace(enLoc.Name) ? enLoc : chLoc)
            : (chLoc != null && !string.IsNullOrWhiteSpace(chLoc.Name) ? chLoc : enLoc);
        primaryLoc ??= c.Locales.Values.FirstOrDefault();
        TxtItemName.Text = primaryLoc?.Name ?? "";
        TxtItemShort.Text = primaryLoc?.ShortName ?? "";
        TxtItemDesc.Text = primaryLoc?.Description ?? "";

        RefreshCloneAndAnimCards();
        UpdateDynamicPropertyCards();

        var p = c.Properties;
        TxtWeight.Text = p.Weight.ToString(CultureInfo.InvariantCulture);
        TxtWidth.Text = p.Width.ToString();
        TxtHeight.Text = p.Height.ToString();
        SetSyncedStackText(p.StackMaxSize.ToString());
        TxtHandbookPrice.Text = p.HandbookPrice.ToString(CultureInfo.InvariantCulture);
        TxtFleaPrice.Text = p.FleaPrice.ToString(CultureInfo.InvariantCulture);
        SetSyncedDurabilityText(p.MaxDurability?.ToString(CultureInfo.InvariantCulture) ?? "");
        int sndIdx = Array.FindIndex(ItemSounds, s => s.Key.Equals(p.ItemSound ?? "", StringComparison.OrdinalIgnoreCase));
        CmbItemSound.SelectedIndex = sndIdx >= 0 ? sndIdx : 0;

        TxtMedUseTime.Text = p.MedUseTime?.ToString(CultureInfo.InvariantCulture) ?? "";
        TxtMaxHp.Text = p.MaxHpResource?.ToString(CultureInfo.InvariantCulture) ?? "";
        TxtHpRate.Text = p.HpResourceRate?.ToString(CultureInfo.InvariantCulture) ?? "";
        TxtFoodUseTime.Text = p.FoodUseTime?.ToString(CultureInfo.InvariantCulture) ?? "";
        TxtMaxResource.Text = p.MaxResource?.ToString(CultureInfo.InvariantCulture) ?? "";

        // Weapon Mod props
        TxtErgo.Text = p.Ergonomics?.ToString(CultureInfo.InvariantCulture) ?? "";
        TxtRecoil.Text = p.Recoil?.ToString(CultureInfo.InvariantCulture) ?? "";
        TxtAccuracy.Text = p.Accuracy?.ToString(CultureInfo.InvariantCulture) ?? "";
        TxtVelocity.Text = p.Velocity?.ToString(CultureInfo.InvariantCulture) ?? "";
        TxtLoudness.Text = p.Loudness?.ToString(CultureInfo.InvariantCulture) ?? "";
        TxtLoadUnload.Text = p.LoadUnloadModifier?.ToString(CultureInfo.InvariantCulture) ?? "";
        TxtCheckTime.Text = p.CheckTimeModifier?.ToString(CultureInfo.InvariantCulture) ?? "";
        TxtMagCap.Text = p.MagazineCapacity?.ToString() ?? "";
        SetSyncedDurBurnText(p.DurabilityBurnModificator?.ToString(CultureInfo.InvariantCulture) ?? "");
        SetSyncedHeatFactorText(p.HeatFactor?.ToString(CultureInfo.InvariantCulture) ?? "");
        TxtModCoolFactor.Text = p.CoolFactor?.ToString(CultureInfo.InvariantCulture) ?? "";
        RebuildExtraCompatMuzzlesPanel();

        // Ammo props
        TxtProjectileCount.Text = p.ProjectileCount?.ToString() ?? "";
        TxtAmmoDamage.Text = p.AmmoDamage?.ToString() ?? "";
        TxtPenetration.Text = p.PenetrationPower?.ToString() ?? "";
        TxtArmorDamage.Text = p.ArmorDamage?.ToString() ?? "";
        TxtInitSpeed.Text = p.InitialSpeed?.ToString(CultureInfo.InvariantCulture) ?? "";
        TxtAmmoRec.Text = p.AmmoRecoil?.ToString(CultureInfo.InvariantCulture) ?? "";
        TxtAmmoAccr.Text = p.AmmoAccuracy?.ToString(CultureInfo.InvariantCulture) ?? "";
        TxtLightBleedDelta.Text = p.LightBleedingDelta?.ToString(CultureInfo.InvariantCulture) ?? "";
        TxtHeavyBleedDelta.Text = p.HeavyBleedingDelta?.ToString(CultureInfo.InvariantCulture) ?? "";

        // Container props
        TxtContainerH.Text = p.ContainerCellsH?.ToString() ?? "";
        TxtContainerV.Text = p.ContainerCellsV?.ToString() ?? "";
        ChkContainerMerge.IsChecked = p.ContainerMergeSingleGrid;
        ChkContainerNesting.IsChecked = p.ContainerAllowNesting;
        int cfmIdx = Array.FindIndex(ContainerFilterModes, m => m.Key.Equals(p.ContainerFilterMode, StringComparison.OrdinalIgnoreCase));
        CmbContainerFilterMode.SelectedIndex = cfmIdx >= 0 ? cfmIdx : 0;
        var allowedSet = new HashSet<string>(p.ContainerAllowedParents ?? new(), StringComparer.OrdinalIgnoreCase);
        foreach (var (pid, chk) in _containerCatCheckboxes)
            chk.IsChecked = allowedSet.Contains(pid);
        UpdateContainerFilterBoxVisibility();

        // Armor / Helmet / Plate props
        TxtArmorClass.Text = p.ArmorClass?.ToString() ?? "";
        CmbArmorMaterial.SelectedIndex = FindArmorMaterialIndex(p.ArmorMaterial);
        TxtBluntThroughput.Text = p.BluntThroughput?.ToString(CultureInfo.InvariantCulture) ?? "";
        TxtBlindness.Text = p.BlindnessProtection?.ToString(CultureInfo.InvariantCulture) ?? "";
        int deafIdx = Array.FindIndex(DeafStrengthOptions, d => d.Key.Equals(p.DeafStrength, StringComparison.OrdinalIgnoreCase));
        CmbDeafStrength.SelectedIndex = deafIdx >= 0 ? deafIdx : 0;
        TxtSpeedPenalty.Text = p.SpeedPenaltyPercent?.ToString(CultureInfo.InvariantCulture) ?? "";
        TxtMousePenalty.Text = p.MousePenalty?.ToString(CultureInfo.InvariantCulture) ?? "";
        TxtErgoPenalty.Text = p.WeaponErgonomicPenalty?.ToString(CultureInfo.InvariantCulture) ?? "";
        TxtInsUniClass.Text = p.InsertUniformArmorClass?.ToString() ?? "";
        TxtInsUniDur.Text = p.InsertUniformMaxDurability?.ToString() ?? "";
        CmbInsUniMaterial.SelectedIndex = FindArmorMaterialIndex(p.InsertUniformMaterial);
        var zoneSet = new HashSet<string>(p.ArmorColliders ?? new(), StringComparer.OrdinalIgnoreCase);
        foreach (var (zk, chk) in _armorZoneCheckboxes)
            chk.IsChecked = zoneSet.Contains(zk);
        RebuildArmorInsertsPanel();

        ChkOverrideEffects.IsChecked = c.Effects.OverrideEffects;
        TxtEnergy.Text = c.Effects.EnergyDelta?.ToString(CultureInfo.InvariantCulture) ?? "";
        TxtHydration.Text = c.Effects.HydrationDelta?.ToString(CultureInfo.InvariantCulture) ?? "";
        CmbStimBuffGroup.Text = c.Effects.StimulatorBuffGroup ?? "";

        foreach (var (key, ctrls) in _dmgControls)
        {
            c.Effects.DamageEffects.TryGetValue(key, out var val);
            ctrls.En.IsChecked = val?.Enabled == true;
            ctrls.Dur.Text = val != null ? val.Duration.ToString(CultureInfo.InvariantCulture) : "0";
            ctrls.Cost.Text = val?.Cost?.ToString(CultureInfo.InvariantCulture) ?? "";
            ctrls.PMin.Text = val?.HealthPenaltyMin?.ToString(CultureInfo.InvariantCulture) ?? "";
            ctrls.PMax.Text = val?.HealthPenaltyMax?.ToString(CultureInfo.InvariantCulture) ?? "";
        }
        RebuildCustomBuffsPanel();

        TxtNativePrefab.Text = c.Models.NativePrefabBundlePath ?? "";
        BindSelectedModelSlot();

        int amIdx = Array.FindIndex(AudioModes, a => a.Key.Equals(c.Audio.Mode, StringComparison.OrdinalIgnoreCase));
        CmbAudioMode.SelectedIndex = amIdx >= 0 ? amIdx : 0;
        ChkMuteVanilla.IsChecked = c.Audio.MuteVanillaUseSound;
        RebuildAudioClipsPanel();

        ChkFleaSell.IsChecked = c.Acquisition.CanSellOnRagfair;
        ChkFleaReq.IsChecked = c.Acquisition.CanRequireOnRagfair;
        ChkLootEnable.IsChecked = c.Acquisition.LootSpawn.Enabled;
        TxtLootProb.Text = c.Acquisition.LootSpawn.RelativeProbability.ToString(CultureInfo.InvariantCulture);

        var selectedMaps = new HashSet<string>(c.Acquisition.LootSpawn.Maps ?? new(), StringComparer.OrdinalIgnoreCase);
        foreach (var (mapKey, chk) in _mapCheckboxes)
            chk.IsChecked = selectedMaps.Contains(mapKey);

        RebuildTraderOffersPanel();
    }

    private void RefreshCloneAndAnimCards()
    {
        var cloneItem = _catalog.GetItemById(_selectedCloneTpl);
        TxtCloneSourceName.Text = cloneItem != null
            ? (_isEnglish ? cloneItem.NameEn : cloneItem.NameCh)
            : (_isEnglish ? "Loading vanilla item..." : "正在加载原版物品信息...");
        TxtCloneSourceSub.Text = cloneItem != null
            ? (_isEnglish ? $"Short: {cloneItem.ShortNameEn}" : $"简称：{cloneItem.ShortNameCh}")
            : "";

        ImgCloneSourceIcon.Source = _iconCache.GetCachedImmediate(_selectedCloneTpl);
        if (ImgCloneSourceIcon.Source == null)
            _iconCache.RequestIconAsync(_selectedCloneTpl, img => { if (img != null) ImgCloneSourceIcon.Source = img; });

        var effectiveVisualTpl = string.IsNullOrWhiteSpace(_selectedVisualRefTpl) ? _selectedCloneTpl : _selectedVisualRefTpl;
        var visualItem = _catalog.GetItemById(effectiveVisualTpl);
        bool isVisualFollowingClone = string.IsNullOrWhiteSpace(_selectedVisualRefTpl);
        TxtVisualRefName.Text = visualItem != null
            ? (_isEnglish ? visualItem.NameEn : visualItem.NameCh) + (isVisualFollowingClone ? (_isEnglish ? " (Default)" : "（跟随克隆源）") : "")
            : (_isEnglish ? "Follow Clone Source" : "跟随克隆源物品");
        TxtVisualRefSub.Text = visualItem != null
            ? (_isEnglish ? $"Short: {visualItem.ShortNameEn}" : $"简称：{visualItem.ShortNameCh}")
            : "";

        ImgVisualRefIcon.Source = _iconCache.GetCachedImmediate(effectiveVisualTpl);
        if (ImgVisualRefIcon.Source == null)
            _iconCache.RequestIconAsync(effectiveVisualTpl, img => { if (img != null) ImgVisualRefIcon.Source = img; });

        var effectiveAnimTpl = string.IsNullOrWhiteSpace(_selectedAnimRefTpl) ? _selectedCloneTpl : _selectedAnimRefTpl;
        var animItem = _catalog.GetItemById(effectiveAnimTpl);
        bool isFollowingClone = string.IsNullOrWhiteSpace(_selectedAnimRefTpl);
        TxtAnimRefName.Text = animItem != null
            ? (_isEnglish ? animItem.NameEn : animItem.NameCh) + (isFollowingClone ? (_isEnglish ? " (Default)" : "（跟随克隆源）") : "")
            : (_isEnglish ? "Follow Clone Source" : "跟随克隆源物品");
        TxtAnimRefSub.Text = animItem != null
            ? (_isEnglish ? $"Short: {animItem.ShortNameEn}" : $"简称：{animItem.ShortNameCh}")
            : "";

        ImgAnimRefIcon.Source = _iconCache.GetCachedImmediate(effectiveAnimTpl);
        if (ImgAnimRefIcon.Source == null)
            _iconCache.RequestIconAsync(effectiveAnimTpl, img => { if (img != null) ImgAnimRefIcon.Source = img; });

        if (_current != null)
        {
            RebuildArmorInsertsPanel();
            RebuildExtraCompatMuzzlesPanel();
        }
    }

    private void RebuildExtraCompatMuzzlesPanel()
    {
        if (ExtraCompatMuzzlesPanel == null) return;
        ExtraCompatMuzzlesPanel.Children.Clear();
        if (_current == null) return;

        var list = _current.Properties.ExtraCompatibleTpls ?? new List<string>();
        if (list.Count == 0)
        {
            ExtraCompatMuzzlesPanel.Children.Add(new TextBlock
            {
                Text = _isEnglish
                    ? "No extra muzzle compatibility added (only inherits clone source's slots)."
                    : "暂未添加额外兼容枪口（当前仅继承克隆源本身的枪口兼容性）。",
                Foreground = (Brush)FindResource("MutedBrush"),
                FontSize = 11.5
            });
            return;
        }

        for (int i = 0; i < list.Count; i++)
        {
            int idx = i;
            var tplId = list[idx];
            var refItem = _catalog.GetItemById(tplId);
            var title = refItem != null
                ? $"{(_isEnglish ? refItem.NameEn : refItem.NameCh)}  ({tplId})"
                : tplId;

            var row = new DockPanel { Margin = new Thickness(0, 0, 0, 6) };
            var delBtn = new Button
            {
                Content = _isEnglish ? "Remove" : "移除",
                Style = (Style)FindResource("DangerBtn"),
                Padding = new Thickness(10, 3, 10, 3)
            };
            DockPanel.SetDock(delBtn, Dock.Right);
            delBtn.Click += (_, _) =>
            {
                if (_current?.Properties.ExtraCompatibleTpls != null && idx < _current.Properties.ExtraCompatibleTpls.Count)
                {
                    _current.Properties.ExtraCompatibleTpls.RemoveAt(idx);
                    RebuildExtraCompatMuzzlesPanel();
                }
            };

            var tb = new TextBlock
            {
                Text = "• " + title,
                Foreground = (Brush)FindResource("TextBrush"),
                FontSize = 12,
                VerticalAlignment = VerticalAlignment.Center,
                TextTrimming = TextTrimming.CharacterEllipsis
            };
            row.Children.Add(delBtn);
            row.Children.Add(tb);
            ExtraCompatMuzzlesPanel.Children.Add(row);
        }
    }

    private string GetSelectedCategoryKey()
    {
        if (CmbCategory.SelectedIndex >= 0 && CmbCategory.SelectedIndex < _categories.Count)
            return _categories[CmbCategory.SelectedIndex].Key;
        return "medical";
    }

    /// <summary>Shows only the relevant property cards for the selected item category.</summary>
    private void UpdateDynamicPropertyCards()
    {
        var cat = GetSelectedCategoryKey().ToLowerInvariant();
        bool isMed = cat is "medical" or "surgery" or "injectors" or "drugs";
        bool isFood = cat is "food" or "drinks";
        bool isWeaponMod = cat is "weapon_mods";
        bool isAmmo = cat is "ammo";
        bool isContainer = cat is "containers";
        bool isArmorPlate = cat is "armor_plates";
        bool isArmor = cat is "armor" or "armor_plates";

        CardMedProps.Visibility = isMed ? Visibility.Visible : Visibility.Collapsed;
        CardFoodProps.Visibility = isFood ? Visibility.Visible : Visibility.Collapsed;
        CardWeaponModProps.Visibility = isWeaponMod ? Visibility.Visible : Visibility.Collapsed;
        CardAmmoProps.Visibility = isAmmo ? Visibility.Visible : Visibility.Collapsed;
        CardContainerProps.Visibility = isContainer ? Visibility.Visible : Visibility.Collapsed;
        CardArmorProps.Visibility = isArmor ? Visibility.Visible : Visibility.Collapsed;
        BoxSoftArmorInserts.Visibility = isArmorPlate ? Visibility.Collapsed : Visibility.Visible;

        // Effects tab is mainly for meds/food/drinks
        bool isConsumable = isMed || isFood;
        TabEffects.Visibility = isConsumable ? Visibility.Visible : Visibility.Collapsed;
        if (TabEffects.Visibility == Visibility.Collapsed && MainTabs.SelectedItem == TabEffects)
            MainTabs.SelectedItem = TabProps;

        // Tab D (Vanilla Animation): only for consumables (meds/food/drinks) that have hand-use animations;
        // Vanilla 3D Visual Model override (BoxVisualRefCard) now lives in Tab F (Advanced).
        TabVanillaModel.Visibility = isConsumable ? Visibility.Visible : Visibility.Collapsed;
        BoxAnimRefCard.Visibility = isConsumable ? Visibility.Visible : Visibility.Collapsed;
        BoxVisualRefCard.Visibility = Visibility.Visible;
        if (TabVanillaModel.Visibility == Visibility.Collapsed && MainTabs.SelectedItem == TabVanillaModel)
            MainTabs.SelectedItem = TabProps;
    }

    private void RebuildArmorInsertsPanel()
    {
        ArmorInsertsPanel.Children.Clear();
        _armorInsertControls.Clear();
        if (_current == null) return;

        var lockedSlots = _catalog.GetLockedArmorInserts(_selectedCloneTpl);
        var savedMap = (_current.Properties.ArmorInserts ?? new())
            .Where(x => !string.IsNullOrWhiteSpace(x.SlotName))
            .ToDictionary(x => x.SlotName.Trim(), StringComparer.OrdinalIgnoreCase);

        if (lockedSlots.Count == 0 && savedMap.Count == 0)
        {
            ArmorInsertsPanel.Children.Add(new TextBlock
            {
                Text = _isEnglish
                    ? "No locked built-in inserts detected on this clone source (use Base Armor properties above)."
                    : "该克隆源没有锁定的内置软甲内衬（可能是独立插板或一体式护目镜，直接修改上方本体属性即可）。",
                Foreground = (Brush)FindResource("MutedBrush"),
                FontSize = 11.5,
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, 4, 0, 0)
            });
            return;
        }

        // Union of catalog locked slots + any saved overrides
        var orderedNames = new List<string>();
        var defaultsBySlot = new Dictionary<string, VanillaArmorInsertInfo>(StringComparer.OrdinalIgnoreCase);
        foreach (var info in lockedSlots)
        {
            orderedNames.Add(info.SlotName);
            defaultsBySlot[info.SlotName] = info;
        }
        foreach (var key in savedMap.Keys)
        {
            if (!defaultsBySlot.ContainsKey(key)) orderedNames.Add(key);
        }

        foreach (var slotName in orderedNames)
        {
            savedMap.TryGetValue(slotName, out var ov);
            defaultsBySlot.TryGetValue(slotName, out var defInfo);

            var grid = new Grid { Margin = new Thickness(0, 0, 0, 6) };
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(240) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(110) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(120) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

            var labelText = TranslateArmorSlot(slotName, _isEnglish);
            if (defInfo != null && defInfo.ArmorClass > 0)
                labelText += _isEnglish ? $" [Base: L{defInfo.ArmorClass}/{defInfo.MaxDurability}]" : $" [原版:{defInfo.ArmorClass}级/{defInfo.MaxDurability}]";

            var tbLabel = new TextBlock
            {
                Text = labelText,
                Foreground = (Brush)FindResource("TextBrush"),
                FontSize = 12,
                VerticalAlignment = VerticalAlignment.Center,
                TextTrimming = TextTrimming.CharacterEllipsis
            };
            Grid.SetColumn(tbLabel, 0);

            var clsBox = new TextBox
            {
                Text = ov?.ArmorClass?.ToString() ?? "",
                ToolTip = _isEnglish ? "Class (0-10)" : "护甲等级 (0-10，留空使用统一值或原版)",
                Margin = new Thickness(6, 0, 6, 0)
            };
            Grid.SetColumn(clsBox, 1);

            var durBox = new TextBox
            {
                Text = ov?.MaxDurability?.ToString() ?? "",
                ToolTip = _isEnglish ? "Max Durability" : "最大耐久（留空使用统一值或原版）",
                Margin = new Thickness(0, 0, 6, 0)
            };
            Grid.SetColumn(durBox, 2);

            var matBox = new ComboBox
            {
                ItemsSource = ArmorMaterials.Select(m => m.GetLabel(_isEnglish)).ToList()
            };
            int mIdx = FindArmorMaterialIndex(ov?.ArmorMaterial);
            matBox.SelectedIndex = mIdx;
            Grid.SetColumn(matBox, 3);

            grid.Children.Add(tbLabel);
            grid.Children.Add(clsBox);
            grid.Children.Add(durBox);
            grid.Children.Add(matBox);

            ArmorInsertsPanel.Children.Add(grid);
            _armorInsertControls.Add((slotName, clsBox, durBox, matBox));
        }
    }

    private void ApplyUniformInserts_Click(object sender, RoutedEventArgs e)
    {
        foreach (var (_, clsBox, durBox, matBox) in _armorInsertControls)
        {
            if (!string.IsNullOrWhiteSpace(TxtInsUniClass.Text)) clsBox.Text = TxtInsUniClass.Text.Trim();
            if (!string.IsNullOrWhiteSpace(TxtInsUniDur.Text)) durBox.Text = TxtInsUniDur.Text.Trim();
            if (CmbInsUniMaterial.SelectedIndex > 0) matBox.SelectedIndex = CmbInsUniMaterial.SelectedIndex;
        }
    }

    private void UpdateContainerFilterBoxVisibility()
    {
        bool isCustom = CmbContainerFilterMode.SelectedIndex >= 0 &&
                        CmbContainerFilterMode.SelectedIndex < ContainerFilterModes.Length &&
                        ContainerFilterModes[CmbContainerFilterMode.SelectedIndex].Key == "Custom";
        ContainerCustomFilterBox.Visibility = isCustom ? Visibility.Visible : Visibility.Collapsed;
    }

    private void CmbContainerFilterMode_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (IsLoaded) UpdateContainerFilterBoxVisibility();
    }

    private void ContainerSelectAll_Click(object sender, RoutedEventArgs e)
    {
        foreach (var chk in _containerCatCheckboxes.Values) chk.IsChecked = true;
    }

    private void ContainerSelectNone_Click(object sender, RoutedEventArgs e)
    {
        foreach (var chk in _containerCatCheckboxes.Values) chk.IsChecked = false;
    }

    private void CmbCategory_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (IsLoaded) UpdateDynamicPropertyCards();
    }

    private void InitLanguageDropdown()
    {
        _suppressLangEvent = true;
        CmbLanguage.ItemsSource = _loc.AvailablePacks.Select(p => p.DisplayName).ToList();
        int idx = _loc.AvailablePacks.FindIndex(p => p.Code.Equals(_loc.CurrentCode, StringComparison.OrdinalIgnoreCase));
        CmbLanguage.SelectedIndex = idx >= 0 ? idx : 0;
        _suppressLangEvent = false;
    }

    private void CmbLanguage_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_suppressLangEvent || CmbLanguage.SelectedIndex < 0 || CmbLanguage.SelectedIndex >= _loc.AvailablePacks.Count)
            return;
        _loc.LoadPack(_loc.AvailablePacks[CmbLanguage.SelectedIndex].Code);
        ApplyLanguage();
    }

    private void ApplyLocalizationToAll()
    {
        Title = _loc.T("win_title");
        FooterToast.Text = _loc.T("footer_ready");
        ApplyLocRecursive(RootGrid);
    }

    private void ApplyLocRecursive(DependencyObject obj)
    {
        if (obj is FrameworkElement fe && fe.Tag is string tag && tag.StartsWith("loc:", StringComparison.Ordinal))
        {
            var text = _loc.T(tag[4..]);
            switch (fe)
            {
                case TextBlock tb: tb.Text = text; break;
                case TabItem ti: ti.Header = text; break;
                case ContentControl cc: cc.Content = text; break;
            }
        }

        if (obj is TabControl tc)
        {
            foreach (var item in tc.Items)
            {
                if (item is TabItem ti)
                {
                    ApplyLocRecursive(ti);
                    if (ti.Content is DependencyObject contentDep)
                        ApplyLocRecursive(contentDep);
                }
            }
            return;
        }

        foreach (var child in LogicalTreeHelper.GetChildren(obj))
        {
            if (child is DependencyObject dep)
                ApplyLocRecursive(dep);
        }
    }

    private void ApplyLanguage()
    {
        bool wasEdited = _userEdited;
        _suppressDirtyTracking = true;
        try
        {
            ApplyLocalizationToAll();
            InitThemeDropdown();
            ApplyTraderSettingsLocale();
            InitStaticDropdowns();
            BuildDamageEffectRows();
            BuildMapCheckboxes();
            BuildContainerCategoryCheckboxes();
            BuildArmorZoneCheckboxes();
            ReloadAll();
            if (_current != null) BindCurrentToForm();
            _userEdited = wasEdited;
        }
        finally { _suppressDirtyTracking = false; }
    }

    private ModelSlotConfig? GetSelectedModelSlot()
    {
        if (_current == null) return null;
        return CmbModelSlotSelect.SelectedIndex switch
        {
            0 => _current.Models.FirstPersonModel,
            1 => _current.Models.ThirdPersonModel,
            2 => _current.Models.StashModel,
            3 => _current.Models.DroppedModel,
            _ => _current.Models.FirstPersonModel
        };
    }

    private void BindSelectedModelSlot()
    {
        var slot = GetSelectedModelSlot();
        if (slot == null) return;
        _suppressSlotEvents = true;
        CmbSlotSource.SelectedItem = string.IsNullOrWhiteSpace(slot.SourceType) ? "None" : slot.SourceType;
        CmbSlotModel.SelectedItem = slot.ModelPath ?? "";
        CmbSlotTex.SelectedItem = slot.TexturePath ?? "";
        TxtSlotBone.Text = slot.AttachBoneName ?? "";
        TxtSlotTint.Text = string.IsNullOrWhiteSpace(slot.TintHex) ? "#FFFFFF" : slot.TintHex;
        TxtSlotAssetName.Text = slot.PrefabAssetName ?? "";
        ChkSlotHideVanilla.IsChecked = slot.HideVanillaItemMesh;
        TxtPosX.Text = slot.PositionOffset.X.ToString(CultureInfo.InvariantCulture);
        TxtPosY.Text = slot.PositionOffset.Y.ToString(CultureInfo.InvariantCulture);
        TxtPosZ.Text = slot.PositionOffset.Z.ToString(CultureInfo.InvariantCulture);
        TxtRotX.Text = slot.RotationOffset.X.ToString(CultureInfo.InvariantCulture);
        TxtRotY.Text = slot.RotationOffset.Y.ToString(CultureInfo.InvariantCulture);
        TxtRotZ.Text = slot.RotationOffset.Z.ToString(CultureInfo.InvariantCulture);
        TxtScaleX.Text = slot.Scale.X.ToString(CultureInfo.InvariantCulture);
        TxtScaleY.Text = slot.Scale.Y.ToString(CultureInfo.InvariantCulture);
        TxtScaleZ.Text = slot.Scale.Z.ToString(CultureInfo.InvariantCulture);
        _suppressSlotEvents = false;
        Update3DPreview(slot);
    }

    private void SyncSelectedModelSlotFromUi()
    {
        if (_suppressSlotEvents) return;
        var slot = GetSelectedModelSlot();
        if (slot == null) return;
        slot.SourceType = CmbSlotSource.SelectedItem?.ToString() ?? "None";
        slot.ModelPath = CmbSlotModel.SelectedItem?.ToString() ?? "";
        slot.TexturePath = CmbSlotTex.SelectedItem?.ToString() ?? "";
        slot.AttachBoneName = TxtSlotBone.Text.Trim();
        slot.TintHex = TxtSlotTint.Text.Trim();
        slot.PrefabAssetName = TxtSlotAssetName.Text.Trim();
        slot.HideVanillaItemMesh = ChkSlotHideVanilla.IsChecked == true;
        slot.PositionOffset = new Vec3(ParseF(TxtPosX.Text, 0), ParseF(TxtPosY.Text, 0), ParseF(TxtPosZ.Text, 0));
        slot.RotationOffset = new Vec3(ParseF(TxtRotX.Text, 0), ParseF(TxtRotY.Text, 0), ParseF(TxtRotZ.Text, 0));
        slot.Scale = new Vec3(ParseF(TxtScaleX.Text, 1), ParseF(TxtScaleY.Text, 1), ParseF(TxtScaleZ.Text, 1));
        Update3DPreview(slot);
    }

    private void Update3DPreview(ModelSlotConfig slot)
    {
        if (!string.Equals(slot.SourceType, "Obj", StringComparison.OrdinalIgnoreCase) || string.IsNullOrWhiteSpace(slot.ModelPath))
        {
            ObjModelVisual.Content = null;
            return;
        }
        var full = _store.GetAssetFullPath($"models/{slot.ModelPath}");
        ObjModelVisual.Content = ObjViewportHelper.LoadObjModel(full, slot.TintHex);
    }

    private void RebuildCustomBuffsPanel()
    {
        CustomBuffsPanel.Children.Clear();
        if (_current == null) return;

        // Combine built-in options + any extra BuffTypes discovered from globals.json
        var options = BuffTypeOptions.ToList();
        foreach (var extra in _catalog.GetBuffTypes())
        {
            if (!options.Any(o => o.Type.Equals(extra, StringComparison.OrdinalIgnoreCase)))
                options.Add((extra, extra, extra));
        }

        for (int i = 0; i < _current.Effects.CustomBuffs.Count; i++)
        {
            int idx = i;
            var b = _current.Effects.CustomBuffs[idx];

            // Preserve any unknown custom BuffType verbatim instead of silently overwriting with index 0!
            var rowOptions = options.ToList();
            if (!string.IsNullOrWhiteSpace(b.BuffType) &&
                !rowOptions.Any(o => o.Type.Equals(b.BuffType, StringComparison.OrdinalIgnoreCase)))
            {
                rowOptions.Add((b.BuffType, b.BuffType, b.BuffType));
            }

            var row = new Grid { Margin = new Thickness(0, 0, 0, 6) };
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1.6, GridUnitType.Star) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1.1, GridUnitType.Star) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(0.65, GridUnitType.Star) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(0.6, GridUnitType.Star) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(0.6, GridUnitType.Star) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var cmbSkill = new ComboBox
            {
                ItemsSource = SkillNameOptions,
                IsEditable = true,
                Text = b.SkillName ?? "",
                IsEnabled = string.Equals(b.BuffType, "SkillRate", StringComparison.OrdinalIgnoreCase),
                ToolTip = _isEnglish ? "Skill name for SkillRate (e.g. Strength, Endurance)" : "仅 SkillRate 技能加成时需填写技能名",
                Margin = new Thickness(0, 0, 6, 0)
            };
            cmbSkill.SelectionChanged += (_, _) => { if (cmbSkill.SelectedItem is string s) b.SkillName = s; };
            cmbSkill.LostFocus += (_, _) => b.SkillName = cmbSkill.Text.Trim();

            var cmbType = new ComboBox
            {
                ItemsSource = rowOptions.Select(x => _isEnglish ? x.LabelEn : x.LabelCh).ToList(),
                SelectedIndex = Math.Max(0, rowOptions.FindIndex(x => x.Type.Equals(b.BuffType, StringComparison.OrdinalIgnoreCase))),
                Margin = new Thickness(0, 0, 6, 0)
            };
            cmbType.SelectionChanged += (_, _) =>
            {
                if (cmbType.SelectedIndex >= 0 && cmbType.SelectedIndex < rowOptions.Count)
                {
                    b.BuffType = rowOptions[cmbType.SelectedIndex].Type;
                    cmbSkill.IsEnabled = string.Equals(b.BuffType, "SkillRate", StringComparison.OrdinalIgnoreCase);
                }
            };

            var tbVal = new TextBox { Text = b.Value.ToString(CultureInfo.InvariantCulture), Margin = new Thickness(0, 0, 6, 0) };
            tbVal.TextChanged += (_, _) => b.Value = ParseD(tbVal.Text, 1);

            var chkAbs = new CheckBox
            {
                Content = _isEnglish ? "Abs" : "绝对值",
                IsChecked = b.AbsoluteValue,
                ToolTip = _isEnglish ? "Checked = Absolute value; Unchecked = Percentage (e.g. DamageModifier)" : "勾选 = 绝对数值；取消勾选 = 百分比模式（如受伤减免 DamageModifier）",
                VerticalAlignment = VerticalAlignment.Bottom,
                Margin = new Thickness(2, 0, 8, 5)
            };
            chkAbs.Checked += (_, _) => b.AbsoluteValue = true;
            chkAbs.Unchecked += (_, _) => b.AbsoluteValue = false;

            var tbDur = new TextBox { Text = b.Duration.ToString(CultureInfo.InvariantCulture), Margin = new Thickness(0, 0, 6, 0) };
            tbDur.TextChanged += (_, _) => b.Duration = ParseD(tbDur.Text, 60);

            var tbDel = new TextBox { Text = b.Delay.ToString(CultureInfo.InvariantCulture), Margin = new Thickness(0, 0, 6, 0) };
            tbDel.TextChanged += (_, _) => b.Delay = ParseD(tbDel.Text, 1);

            var delBtn = new Button { Content = "删", Style = (Style)FindResource("DangerBtn"), VerticalAlignment = VerticalAlignment.Bottom };
            delBtn.Click += (_, _) => { _current.Effects.CustomBuffs.RemoveAt(idx); RebuildCustomBuffsPanel(); };

            var w0 = WrapMini("BuffType", cmbType);
            var wSkill = WrapMini(_isEnglish ? "Skill (SkillRate)" : "目标技能 (SkillRate)", cmbSkill);
            var w1 = WrapMini(_isEnglish ? "Value" : "数值", tbVal);
            var w2 = WrapMini(_isEnglish ? "Dur(s)" : "持续(s)", tbDur);
            var w3 = WrapMini(_isEnglish ? "Delay(s)" : "延迟(s)", tbDel);
            Grid.SetColumn(w0, 0); Grid.SetColumn(wSkill, 1); Grid.SetColumn(w1, 2); Grid.SetColumn(chkAbs, 3); Grid.SetColumn(w2, 4); Grid.SetColumn(w3, 5); Grid.SetColumn(delBtn, 6);
            row.Children.Add(w0); row.Children.Add(wSkill); row.Children.Add(w1); row.Children.Add(chkAbs); row.Children.Add(w2); row.Children.Add(w3); row.Children.Add(delBtn);
            CustomBuffsPanel.Children.Add(row);
        }
    }

    private void RebuildAudioClipsPanel()
    {
        AudioClipsPanel.Children.Clear();
        if (_current == null) return;
        var audioFiles = new List<string> { "" };
        audioFiles.AddRange(_store.ListAssets("audio"));

        for (int i = 0; i < _current.Audio.Clips.Count; i++)
        {
            int idx = i;
            var cl = _current.Audio.Clips[idx];
            var row = new Grid { Margin = new Thickness(0, 0, 0, 8) };
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(130) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(80) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(80) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var cmbStage = new ComboBox { ItemsSource = new[] { "Start", "Action", "End" }, SelectedItem = cl.Stage, Margin = new Thickness(0, 0, 6, 0) };
            cmbStage.SelectionChanged += (_, _) => cl.Stage = cmbStage.SelectedItem?.ToString() ?? "Start";

            var cmbFile = new ComboBox { ItemsSource = audioFiles, SelectedItem = cl.AudioPath, Margin = new Thickness(0, 0, 6, 0) };
            cmbFile.SelectionChanged += (_, _) => cl.AudioPath = cmbFile.SelectedItem?.ToString() ?? "";

            var tbDel = new TextBox { Text = cl.DelaySeconds.ToString(CultureInfo.InvariantCulture), Margin = new Thickness(0, 0, 6, 0) };
            tbDel.TextChanged += (_, _) => cl.DelaySeconds = ParseF(tbDel.Text, 0);

            var tbVol = new TextBox { Text = Math.Clamp(cl.Volume, 0f, 2f).ToString(CultureInfo.InvariantCulture), Margin = new Thickness(0, 0, 6, 0) };
            tbVol.TextChanged += (_, _) => cl.Volume = Math.Clamp(ParseF(tbVol.Text, 1f), 0f, 2f);

            var btns = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Bottom };
            var playBtn = new Button { Content = _isEnglish ? "▶ Play" : "▶ 试听", Margin = new Thickness(0, 0, 5, 0) };
            playBtn.Click += (_, _) => PlayAudioPreview(cl.AudioPath);
            var delBtn = new Button { Content = "删", Style = (Style)FindResource("DangerBtn") };
            delBtn.Click += (_, _) => { _current.Audio.Clips.RemoveAt(idx); RebuildAudioClipsPanel(); };
            btns.Children.Add(playBtn); btns.Children.Add(delBtn);

            var w0 = WrapMini(_isEnglish ? "Stage" : "触发阶段", cmbStage);
            var w1 = WrapMini(_isEnglish ? "Audio File" : "音频文件", cmbFile);
            var w2 = WrapMini(_isEnglish ? "Delay(s)" : "延迟(s)", tbDel);
            var w3 = WrapMini(_isEnglish ? "Vol (0-2)" : "音量(0-2)", tbVol);
            Grid.SetColumn(w0, 0); Grid.SetColumn(w1, 1); Grid.SetColumn(w2, 2); Grid.SetColumn(w3, 3); Grid.SetColumn(btns, 4);
            row.Children.Add(w0); row.Children.Add(w1); row.Children.Add(w2); row.Children.Add(w3); row.Children.Add(btns);
            AudioClipsPanel.Children.Add(row);
        }
    }

    private void PlayAudioPreview(string? relPath)
    {
        if (string.IsNullOrWhiteSpace(relPath)) return;
        var full = _store.GetAssetFullPath($"audio/{relPath}");
        if (!File.Exists(full)) { SetToast($"找不到音频文件: {relPath}", true); return; }

        try
        {
            _wavPlayer?.Stop();
            _mediaPlayer.Stop();
            if (Path.GetExtension(full).Equals(".wav", StringComparison.OrdinalIgnoreCase))
            {
                _wavPlayer = new SoundPlayer(full);
                _wavPlayer.Play();
            }
            else
            {
                _mediaPlayer.Open(new Uri(full));
                _mediaPlayer.Play();
            }
            SetToast($"正在试听: {relPath}", false);
        }
        catch (Exception ex) { SetToast($"试听失败: {ex.Message}", true); }
    }

    private void RebuildTraderOffersPanel()
    {
        TraderOffersPanel.Children.Clear();
        if (_current == null) return;

        for (int i = 0; i < _current.Acquisition.TraderOffers.Count; i++)
        {
            int idx = i;
            var o = _current.Acquisition.TraderOffers[idx];
            var card = new Border
            {
                Background = new SolidColorBrush(Color.FromRgb(15, 19, 24)),
                BorderBrush = (Brush)FindResource("BorderBrushDark"),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(6),
                Padding = new Thickness(10),
                Margin = new Thickness(0, 0, 0, 8)
            };

            var ug = new System.Windows.Controls.Primitives.UniformGrid { Columns = 4 };
            var cmbTrader = new ComboBox
            {
                ItemsSource = _traders,
                DisplayMemberPath = "Nickname",
                SelectedValuePath = "Id",
                IsEditable = true,
                ToolTip = _isEnglish ? "Select a trader or paste any 24-char custom trader ID from other mods" : "选择内置/原版商人，或直接粘贴第三方 Mod 商人的 24 位 ID",
                Margin = new Thickness(0, 0, 6, 6)
            };
            if (_traders.Any(t => t.Id.Equals(o.TraderId, StringComparison.OrdinalIgnoreCase)))
                cmbTrader.SelectedValue = o.TraderId;
            else
                cmbTrader.Text = o.TraderId ?? "";
            cmbTrader.SelectionChanged += (_, _) => { if (cmbTrader.SelectedValue is string id) o.TraderId = id; };
            cmbTrader.LostFocus += (_, _) =>
            {
                var raw = cmbTrader.Text?.Trim() ?? "";
                if (ItemValidator.IsValidMongoId(raw)) o.TraderId = raw.ToLowerInvariant();
            };

            var tbLL = new TextBox { Text = o.LoyaltyLevel.ToString(), Margin = new Thickness(0, 0, 6, 6) };
            tbLL.TextChanged += (_, _) => o.LoyaltyLevel = Math.Clamp((int)ParseD(tbLL.Text, 1), 1, 4);

            var tbPrice = new TextBox { Text = o.Price.ToString(CultureInfo.InvariantCulture), Margin = new Thickness(0, 0, 6, 6) };
            tbPrice.TextChanged += (_, _) => o.Price = ParseD(tbPrice.Text, 35000);

            var cmbCurr = new ComboBox { ItemsSource = Currencies.Select(c => _isEnglish ? c.LabelEn : c.LabelCh).ToList(), SelectedIndex = Math.Max(0, Array.FindIndex(Currencies, c => c.Id == o.CurrencyTpl)), Margin = new Thickness(0, 0, 0, 6) };
            cmbCurr.SelectionChanged += (_, _) => { if (cmbCurr.SelectedIndex >= 0) o.CurrencyTpl = Currencies[cmbCurr.SelectedIndex].Id; };

            var tbStock = new TextBox { Text = o.StockCount.ToString(), Margin = new Thickness(0, 0, 6, 0) };
            tbStock.TextChanged += (_, _) => o.StockCount = Math.Max(1, (int)ParseD(tbStock.Text, 10));

            var tbLimit = new TextBox { Text = o.BuyRestrictionMax.ToString(), Margin = new Thickness(0, 0, 6, 0) };
            tbLimit.TextChanged += (_, _) => o.BuyRestrictionMax = Math.Max(0, (int)ParseD(tbLimit.Text, 0));

            var tbQuest = new TextBox { Text = o.UnlockQuestId ?? "", Margin = new Thickness(0, 0, 6, 0) };
            tbQuest.TextChanged += (_, _) => o.UnlockQuestId = tbQuest.Text.Trim();

            var tail = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Bottom };
            var chkUnl = new CheckBox { Content = _isEnglish ? "Unlimited" : "无限", IsChecked = o.UnlimitedCount, Margin = new Thickness(0, 0, 8, 0) };
            chkUnl.Checked += (_, _) => o.UnlimitedCount = true;
            chkUnl.Unchecked += (_, _) => o.UnlimitedCount = false;
            var delBtn = new Button { Content = _isEnglish ? "Del" : "删除", Style = (Style)FindResource("DangerBtn") };
            delBtn.Click += (_, _) => { _current.Acquisition.TraderOffers.RemoveAt(idx); RebuildTraderOffersPanel(); };
            tail.Children.Add(chkUnl); tail.Children.Add(delBtn);

            ug.Children.Add(WrapMini(_isEnglish ? "Trader" : "商人", cmbTrader));
            ug.Children.Add(WrapMini(_isEnglish ? "Loyalty (1-4)" : "忠诚等级(1-4)", tbLL));
            ug.Children.Add(WrapMini(_isEnglish ? "Price" : "价格", tbPrice));
            ug.Children.Add(WrapMini(_isEnglish ? "Currency" : "货币", cmbCurr));
            ug.Children.Add(WrapMini(_isEnglish ? "Stock" : "库存", tbStock));
            ug.Children.Add(WrapMini(_isEnglish ? "Buy Limit" : "单次限购(0=不限)", tbLimit));
            ug.Children.Add(WrapMini(_isEnglish ? "Quest ID" : "解锁任务ID(可选)", tbQuest));
            ug.Children.Add(tail);

            card.Child = ug;
            TraderOffersPanel.Children.Add(card);
        }
    }

    private void CollectFormToCurrent()
    {
        if (_current == null) return;
        var c = _current;
        c.Enabled = ChkEnabled.IsChecked == true;
        c.Id = TxtId.Text.Trim();
        c.InternalName = TxtInternalName.Text.Trim();
        c.CloneFromTpl = _selectedCloneTpl;
        c.Category = GetSelectedCategoryKey();
        c.BackgroundColor = CmbBgColor.SelectedIndex >= 0 && CmbBgColor.SelectedIndex < BgColors.Length ? BgColors[CmbBgColor.SelectedIndex].Key : "orange";

        var locText = new ItemLocaleText
        {
            Name = TxtItemName.Text,
            ShortName = TxtItemShort.Text,
            Description = TxtItemDesc.Text
        };
        c.Locales["ch"] = locText;
        c.Locales["en"] = new ItemLocaleText
        {
            Name = locText.Name,
            ShortName = locText.ShortName,
            Description = locText.Description
        };

        c.Properties.Weight = ParseD(TxtWeight.Text, 0.4);
        c.Properties.Width = Math.Max(1, (int)ParseD(TxtWidth.Text, 1));
        c.Properties.Height = Math.Max(1, (int)ParseD(TxtHeight.Text, 1));
        c.Properties.StackMaxSize = Math.Max(1, (int)ParseD(TxtStack.Text, 1));
        c.Properties.HandbookPrice = ParseD(TxtHandbookPrice.Text, 35000);
        c.Properties.FleaPrice = ParseD(TxtFleaPrice.Text, 45000);
        c.Properties.ItemSound = CmbItemSound.SelectedIndex >= 0 && CmbItemSound.SelectedIndex < ItemSounds.Length
            ? ItemSounds[CmbItemSound.SelectedIndex].Key
            : "";
        c.Properties.MaxDurability = ParseNullableD(TxtMaxDurability.Text);

        c.Properties.MedUseTime = ParseNullableD(TxtMedUseTime.Text);
        c.Properties.MaxHpResource = ParseNullableD(TxtMaxHp.Text);
        c.Properties.HpResourceRate = ParseNullableD(TxtHpRate.Text);
        c.Properties.FoodUseTime = ParseNullableD(TxtFoodUseTime.Text);
        c.Properties.MaxResource = ParseNullableD(TxtMaxResource.Text);

        // Weapon Mod props
        c.Properties.Ergonomics = ParseNullableD(TxtErgo.Text);
        c.Properties.Recoil = ParseNullableD(TxtRecoil.Text);
        c.Properties.Accuracy = ParseNullableD(TxtAccuracy.Text);
        c.Properties.Velocity = ParseNullableD(TxtVelocity.Text);
        c.Properties.Loudness = ParseNullableD(TxtLoudness.Text);
        c.Properties.LoadUnloadModifier = ParseNullableD(TxtLoadUnload.Text);
        c.Properties.CheckTimeModifier = ParseNullableD(TxtCheckTime.Text);
        c.Properties.MagazineCapacity = ParseNullableInt(TxtMagCap.Text);
        c.Properties.DurabilityBurnModificator = ParseNullableD(TxtModDurBurn.Text);
        c.Properties.HeatFactor = ParseNullableD(TxtModHeatFactor.Text);
        c.Properties.CoolFactor = ParseNullableD(TxtModCoolFactor.Text);

        // Ammo props
        c.Properties.ProjectileCount = ParseNullableInt(TxtProjectileCount.Text);
        c.Properties.AmmoDamage = ParseNullableInt(TxtAmmoDamage.Text);
        c.Properties.PenetrationPower = ParseNullableInt(TxtPenetration.Text);
        c.Properties.ArmorDamage = ParseNullableInt(TxtArmorDamage.Text);
        c.Properties.InitialSpeed = ParseNullableD(TxtInitSpeed.Text);
        c.Properties.AmmoRecoil = ParseNullableD(TxtAmmoRec.Text);
        c.Properties.AmmoAccuracy = ParseNullableD(TxtAmmoAccr.Text);
        c.Properties.LightBleedingDelta = ParseNullableD(TxtLightBleedDelta.Text);
        c.Properties.HeavyBleedingDelta = ParseNullableD(TxtHeavyBleedDelta.Text);

        // Container props
        c.Properties.ContainerCellsH = ParseNullableInt(TxtContainerH.Text);
        c.Properties.ContainerCellsV = ParseNullableInt(TxtContainerV.Text);
        c.Properties.ContainerMergeSingleGrid = ChkContainerMerge.IsChecked == true;
        c.Properties.ContainerAllowNesting = ChkContainerNesting.IsChecked == true;
        c.Properties.ContainerFilterMode = CmbContainerFilterMode.SelectedIndex >= 0 && CmbContainerFilterMode.SelectedIndex < ContainerFilterModes.Length
            ? ContainerFilterModes[CmbContainerFilterMode.SelectedIndex].Key
            : "Inherit";
        c.Properties.ContainerAllowedParents = _containerCatCheckboxes.Where(kv => kv.Value.IsChecked == true).Select(kv => kv.Key).ToList();

        // Armor / Helmet / Plate props
        c.Properties.ArmorClass = ParseNullableInt(TxtArmorClass.Text);
        c.Properties.ArmorMaterial = CmbArmorMaterial.SelectedIndex >= 0 && CmbArmorMaterial.SelectedIndex < ArmorMaterials.Length
            ? ArmorMaterials[CmbArmorMaterial.SelectedIndex].Key
            : "";
        c.Properties.BluntThroughput = ParseNullableD(TxtBluntThroughput.Text);
        c.Properties.BlindnessProtection = ParseNullableD(TxtBlindness.Text);
        c.Properties.DeafStrength = CmbDeafStrength.SelectedIndex >= 0 && CmbDeafStrength.SelectedIndex < DeafStrengthOptions.Length
            ? DeafStrengthOptions[CmbDeafStrength.SelectedIndex].Key
            : "";
        c.Properties.SpeedPenaltyPercent = ParseNullableD(TxtSpeedPenalty.Text);
        c.Properties.MousePenalty = ParseNullableD(TxtMousePenalty.Text);
        c.Properties.WeaponErgonomicPenalty = ParseNullableD(TxtErgoPenalty.Text);
        c.Properties.InsertUniformArmorClass = ParseNullableInt(TxtInsUniClass.Text);
        c.Properties.InsertUniformMaxDurability = ParseNullableInt(TxtInsUniDur.Text);
        c.Properties.InsertUniformMaterial = CmbInsUniMaterial.SelectedIndex >= 0 && CmbInsUniMaterial.SelectedIndex < ArmorMaterials.Length
            ? ArmorMaterials[CmbInsUniMaterial.SelectedIndex].Key
            : "";
        c.Properties.ArmorColliders = _armorZoneCheckboxes.Where(kv => kv.Value.IsChecked == true).Select(kv => kv.Key).ToList();

        var list = new List<ArmorInsertOverride>();
        foreach (var (slotName, clsBox, durBox, matBox) in _armorInsertControls)
        {
            int? icls = ParseNullableInt(clsBox.Text);
            int? idur = ParseNullableInt(durBox.Text);
            string imat = matBox.SelectedIndex >= 0 && matBox.SelectedIndex < ArmorMaterials.Length
                ? ArmorMaterials[matBox.SelectedIndex].Key
                : "";
            if (icls.HasValue || idur.HasValue || !string.IsNullOrWhiteSpace(imat))
            {
                list.Add(new ArmorInsertOverride
                {
                    SlotName = slotName,
                    ArmorClass = icls,
                    MaxDurability = idur,
                    ArmorMaterial = imat
                });
            }
        }
        c.Properties.ArmorInserts = list;

        c.Effects.OverrideEffects = ChkOverrideEffects.IsChecked == true;
        c.Effects.EnergyDelta = ParseNullableD(TxtEnergy.Text);
        c.Effects.HydrationDelta = ParseNullableD(TxtHydration.Text);
        c.Effects.StimulatorBuffGroup = CmbStimBuffGroup.Text.Trim();
        var prevDamageEffects = new Dictionary<string, DamageEffectEntry>(c.Effects.DamageEffects, StringComparer.OrdinalIgnoreCase);
        c.Effects.DamageEffects.Clear();
        foreach (var (key, ctrls) in _dmgControls)
        {
            if (ctrls.En.IsChecked != true) continue;
            prevDamageEffects.TryGetValue(key, out var oldDmg);
            c.Effects.DamageEffects[key] = new DamageEffectEntry
            {
                Enabled = true,
                Delay = oldDmg?.Delay ?? 0,
                FadeOut = oldDmg?.FadeOut ?? 0,
                Duration = ParseD(ctrls.Dur.Text, 0),
                Cost = ParseNullableD(ctrls.Cost.Text),
                HealthPenaltyMin = ParseNullableD(ctrls.PMin.Text),
                HealthPenaltyMax = ParseNullableD(ctrls.PMax.Text)
            };
        }

        c.Models.VisualModelReferenceTpl = _selectedVisualRefTpl;
        c.Models.AnimationReferenceTpl = _selectedAnimRefTpl;
        c.Models.NativePrefabBundlePath = TxtNativePrefab.Text.Trim();
        SyncSelectedModelSlotFromUi();

        c.Audio.Mode = CmbAudioMode.SelectedIndex >= 0 && CmbAudioMode.SelectedIndex < AudioModes.Length ? AudioModes[CmbAudioMode.SelectedIndex].Key : "Vanilla";
        c.Audio.MuteVanillaUseSound = ChkMuteVanilla.IsChecked == true;

        c.Acquisition.CanSellOnRagfair = ChkFleaSell.IsChecked == true;
        c.Acquisition.CanRequireOnRagfair = ChkFleaReq.IsChecked == true;
        c.Acquisition.LootSpawn.Enabled = ChkLootEnable.IsChecked == true;
        c.Acquisition.LootSpawn.RelativeProbability = ParseD(TxtLootProb.Text, 1.0);
        c.Acquisition.LootSpawn.Maps = _mapCheckboxes.Where(kv => kv.Value.IsChecked == true).Select(kv => kv.Key).ToList();
    }

    // --- Event Handlers ---
    private void CreateNewItem_Click(object sender, RoutedEventArgs e)
    {
        if (!ConfirmDiscardUnsavedChanges()) return;
        var avoid = _catalog.GetAllVanillaItemIds();
        foreach (var it in _allItems) avoid.Add(it.Id);
        var id = ItemValidator.GenerateUniqueMongoId(avoid);
        string initCat = "surgery";
        string initClone = "5d02778e86f774203e7dedbe";
        if (CategoryFilterBox.SelectedIndex > 0 && CategoryFilterBox.SelectedIndex - 1 < _categories.Count)
        {
            var selCat = _categories[CategoryFilterBox.SelectedIndex - 1];
            initCat = selCat.Key;
            if (!string.IsNullOrWhiteSpace(selCat.DefaultCloneTpl))
                initClone = selCat.DefaultCloneTpl;
        }

        _current = new CustomItemDefinition
        {
            Id = id,
            InternalName = $"custom_item_{id[..6]}",
            CloneFromTpl = initClone,
            Category = initCat,
            Locales = new()
            {
                ["ch"] = new ItemLocaleText { Name = "新建独立物品", ShortName = "新物品", Description = "" },
                ["en"] = new ItemLocaleText { Name = "New Custom Item", ShortName = "NewItem", Description = "" }
            },
            Acquisition = new ItemAcquisitionConfig
            {
                TraderOffers = new() { new TraderOfferConfig { TraderId = "696900000000000000000001", LoyaltyLevel = 1, Price = 35000 } }
            }
        };
        var baseVanilla = _catalog.GetItemById(initClone);
        if (baseVanilla != null)
        {
            _current.Properties.Weight = baseVanilla.Weight;
            _current.Properties.Width = baseVanilla.Width;
            _current.Properties.Height = baseVanilla.Height;
            _current.Properties.StackMaxSize = string.Equals(initCat, "ammo", StringComparison.OrdinalIgnoreCase)
                ? Math.Clamp(baseVanilla.StackMaxSize, 1, SchemaConstants.MaxAmmoStackSize)
                : Math.Max(1, baseVanilla.StackMaxSize);
            if (baseVanilla.MaxDurability is > 0) _current.Properties.MaxDurability = baseVanilla.MaxDurability;
            if (baseVanilla.ArmorClass is > 0) _current.Properties.ArmorClass = baseVanilla.ArmorClass;
            if (!string.IsNullOrWhiteSpace(baseVanilla.ArmorMaterial)) _current.Properties.ArmorMaterial = baseVanilla.ArmorMaterial;
            if (baseVanilla.BluntThroughput.HasValue) _current.Properties.BluntThroughput = baseVanilla.BluntThroughput;
        }
        _originalItemId = string.Empty;
        _isNew = true;
        BindCurrentToForm();
        MainTabs.SelectedIndex = 0;
        SetToast("已创建新物品草稿，点击“选择原版物品”挑选模板并保存即可。", false);
    }

    private void DuplicateItem_Click(object sender, RoutedEventArgs e)
    {
        if (_current == null) return;
        CollectFormToCurrent();
        var copy = CloneJson(_current);
        var avoid = _catalog.GetAllVanillaItemIds();
        foreach (var it in _allItems) avoid.Add(it.Id);
        copy.Id = ItemValidator.GenerateUniqueMongoId(avoid);
        copy.InternalName += "_copy";
        if (copy.Locales.TryGetValue("ch", out var ch)) ch.Name += " (副本)";
        _current = copy;
        _originalItemId = string.Empty;
        _isNew = true;
        BindCurrentToForm();
        SetToast("已复制物品，点击“保存当前物品”生效。", false);
    }

    private void SaveCurrent_Click(object sender, RoutedEventArgs e) => TrySaveCurrentInternal();

    private bool TrySaveCurrentInternal()
    {
        if (_current == null) return true;
        CollectFormToCurrent();
        bool idChanged = !_isNew && !string.Equals(_current.Id, _originalItemId, StringComparison.OrdinalIgnoreCase);
        var reservedIds = _catalog.GetAllVanillaItemIds();
        var (ok, issues) = _store.SaveItem(_current, _isNew || idChanged, reservedIds);
        if (!ok)
        {
            var errMsg = string.Join("\n", issues.Select(i => $"[{i.Severity}] {i.Message}"));
            MessageBox.Show(errMsg, "保存校验失败", MessageBoxButton.OK, MessageBoxImage.Error);
            SetToast("保存失败，请检查校验错误。", true);
            return false;
        }
        _isNew = false;
        _originalItemId = _current.Id;
        CaptureSavedSnapshot();
        _userEdited = false;
        ReloadAll();
        var warns = issues.Where(i => i.Severity == "Warning").ToList();
        var saveTime = DateTime.Now.ToString("HH:mm:ss");
        ShowSaveSuccessBadge(saveTime, warns.Count);
        SetToast(warns.Count > 0
            ? (_isEnglish ? $"[{saveTime}] Saved with {warns.Count} warning(s): {warns[0].Message}" : $"[{saveTime}] 保存成功（有 {warns.Count} 条警告：{warns[0].Message}）")
            : (_isEnglish ? $"[{saveTime}] Saved & backed up! Restart SPT.Server.exe to apply." : $"[{saveTime}] 保存成功并已自动备份！重启 SPT.Server.exe 后生效。"), false);
        return true;
    }

    private void ShowSaveSuccessBadge(string timeText, int warningCount)
    {
        if (SaveStatusBadge == null || SaveStatusBadgeText == null) return;
        SaveStatusBadgeText.Text = warningCount > 0
            ? (_isEnglish ? $"✓ Saved ({warningCount} warn)  {timeText}" : $"✓ 保存成功（{warningCount} 警告） {timeText}")
            : (_isEnglish ? $"✓ Saved  {timeText}" : $"✓ 保存成功  {timeText}");
        SaveStatusBadge.Visibility = Visibility.Visible;
        var anim = new System.Windows.Media.Animation.DoubleAnimation(0.3, 1.0, TimeSpan.FromMilliseconds(220));
        SaveStatusBadge.BeginAnimation(UIElement.OpacityProperty, anim);
    }

    private void DeleteCurrent_Click(object sender, RoutedEventArgs e)
    {
        if (_current == null || _isNew) return;

        var derivedIds = (_current.Properties.ArmorInserts ?? new())
            .Where(x => !string.IsNullOrWhiteSpace(x.SlotName))
            .Select(x => ItemValidator.ComputeDerivedInsertId(_current.Id, x.SlotName))
            .ToList();
        var profileHits = _store.ScanProfilesHoldingItem(_current.Id, derivedIds);
        var hitInfo = profileHits.Count > 0
            ? "\n\n🔴 检测到本地玩家存档正持有此物品（含派生内衬）：\n" +
              string.Join("\n", profileHits.Select(h => $"  • {h.ProfileFile}: 共 {h.Count} 处引用"))
            : "\n\n🟢 本地存档只读扫描未发现直接引用。";

        var res = MessageBox.Show(
            $"⚠️ 删除物品前警告：\n\n如果已有存档的仓库或角色身上持有此物品，删除后可能导致存档加载异常！\n建议先在游戏中出售/丢弃，或仅取消勾选“启用此物品”。{hitInfo}\n\n确定仍要删除并备份该物品吗？",
            "确认删除物品", MessageBoxButton.YesNo, MessageBoxImage.Warning);
        if (res != MessageBoxResult.Yes) return;

        _store.DeleteItem(_current.Id);
        _current = null;
        _savedSnapshotJson = string.Empty;
        _userEdited = false;
        ReloadAll();
        SetToast("已删除物品（原配置已备份至 backups/ 目录）。", false);
    }

    private void ImportJson_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new OpenFileDialog
        {
            Multiselect = true,
            Filter = _isEnglish
                ? "Item Package / JSON (*.zip;*.json)|*.zip;*.json|ZIP Package (*.zip)|*.zip|JSON Files (*.json)|*.json"
                : "物品压缩包 / 第三方或本框架 JSON (*.zip;*.json)|*.zip;*.json|压缩包 (*.zip)|*.zip|JSON 文件 (*.json)|*.json"
        };
        if (dlg.ShowDialog() != true) return;

        try
        {
            var reserved = _catalog.GetAllVanillaItemIds();
            var selectedFiles = dlg.FileNames ?? new[] { dlg.FileName };

            if (selectedFiles.Length == 1 && selectedFiles[0].EndsWith(".zip", StringComparison.OrdinalIgnoreCase))
            {
                var (itemsN, assetsN) = _store.ImportPackageZip(selectedFiles[0], reserved);
                ReloadAll();
                SetToast(_isEnglish
                    ? $"Imported ZIP package: {itemsN} item(s), {assetsN} asset file(s)."
                    : $"已安全校验并导入物品包：{itemsN} 个物品，{assetsN} 个资源文件（重启服务端生效）。", itemsN == 0 && assetsN == 0);
                return;
            }

            var nativeFiles = new List<string>();
            var thirdPartyFiles = new List<string>();
            foreach (var f in selectedFiles)
            {
                if (f.EndsWith(".zip", StringComparison.OrdinalIgnoreCase))
                {
                    _store.ImportPackageZip(f, reserved);
                    continue;
                }
                var text = File.ReadAllText(f);
                if (ThirdPartyItemImporter.IsThirdPartyItemJson(text))
                    thirdPartyFiles.Add(f);
                else
                    nativeFiles.Add(f);
            }

            int nativeCount = 0;
            foreach (var nf in nativeFiles)
                nativeCount += _store.ImportItemsFromJson(File.ReadAllText(nf), reserved);

            if (thirdPartyFiles.Count > 0)
            {
                RunThirdPartyImport(thirdPartyFiles, reserved, nativeCount);
            }
            else
            {
                ReloadAll();
                SetToast(_isEnglish ? $"Imported {nativeCount} item(s)." : $"已导入 {nativeCount} 个物品配置。", nativeCount == 0);
            }
        }
        catch (Exception ex)
        {
            MessageBox.Show(ex.Message, _isEnglish ? "Import Failed" : "导入失败（原数据未受影响）", MessageBoxButton.OK, MessageBoxImage.Error);
            SetToast($"导入失败: {ex.Message}", true);
        }
    }

    private void ImportThirdPartyJson_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new OpenFileDialog
        {
            Multiselect = true,
            Title = _isEnglish
                ? "Select Third-Party Item JSON File(s)"
                : "选择第三方物品 JSON 文件（支持单选或 Ctrl/Shift 多选）",
            Filter = _isEnglish
                ? "Third-Party Item JSON (*.json)|*.json|All Files (*.*)|*.*"
                : "第三方物品 JSON (*.json)|*.json|所有文件 (*.*)|*.*"
        };
        if (dlg.ShowDialog() != true) return;

        try
        {
            var jsonFiles = (dlg.FileNames ?? new[] { dlg.FileName })
                .Where(f => !string.IsNullOrWhiteSpace(f) && File.Exists(f))
                .ToList();
            if (jsonFiles.Count == 0) return;

            var reserved = _catalog.GetAllVanillaItemIds();
            RunThirdPartyImport(jsonFiles, reserved, 0);
        }
        catch (Exception ex)
        {
            MessageBox.Show(ex.Message, _isEnglish ? "Import Failed" : "导入失败（原数据未受影响）", MessageBoxButton.OK, MessageBoxImage.Error);
            SetToast($"导入失败: {ex.Message}", true);
        }
    }

    private void RunThirdPartyImport(List<string> files, ISet<string> reserved, int extraNativeCount)
    {
        var importer = new ThirdPartyItemImporter(_catalog);
        var (defs, summary) = importer.ConvertFiles(files, reserved, addToAkameKagaTrader: true);

        int savedCount = 0;
        var saveErrors = new List<string>(summary.Errors);
        foreach (var def in defs)
        {
            var (ok, issues) = _store.SaveItem(def, isNew: false, reservedIds: reserved);
            if (ok)
            {
                savedCount++;
            }
            else
            {
                var name = def.Locales.TryGetValue("ch", out var ch) && !string.IsNullOrWhiteSpace(ch.Name) ? ch.Name : def.Id;
                var errTxt = string.Join("; ", issues.Where(i => i.Severity == "Error").Select(i => i.Message));
                saveErrors.Add($"{name}: {errTxt}");
            }
        }

        ReloadAll();

        int total = savedCount + extraNativeCount;
        SetToast(_isEnglish
            ? $"Imported {total} third-party item(s) (listed on AkameKaga LL1). Restart SPT.Server to apply."
            : $"已成功导入 {total} 个独立物品（默认挂至商人 AkameKaga 1 级出售，重启服务端生效）。", total == 0);

        var sb = new System.Text.StringBuilder();
        sb.AppendLine(_isEnglish
            ? $"Scanned: {summary.TotalFilesScanned} file(s)\nImported: {savedCount} third-party item(s)"
            : $"共扫描：{summary.TotalFilesScanned} 个 JSON 文件\n成功导入：{savedCount} 个独立物品（默认已挂到商人 AkameKaga 1 级按原价出售）");

        if (summary.ImportedNames.Count > 0)
        {
            sb.AppendLine();
            sb.AppendLine(_isEnglish ? "Items:" : "导入物品清单：");
            sb.AppendLine(string.Join("、", summary.ImportedNames.Take(25)));
            if (summary.ImportedNames.Count > 25)
                sb.AppendLine($"... (+{summary.ImportedNames.Count - 25})");
        }

        if (summary.Warnings.Count > 0)
        {
            sb.AppendLine();
            sb.AppendLine(_isEnglish ? $"Notes / Auto-mapped IDs ({summary.Warnings.Count}):" : $"自动兼容提示（{summary.Warnings.Count} 条）：");
            foreach (var w in summary.Warnings.Take(8)) sb.AppendLine($"• {w}");
            if (summary.Warnings.Count > 8) sb.AppendLine($"... (+{summary.Warnings.Count - 8})");
        }

        if (saveErrors.Count > 0)
        {
            sb.AppendLine();
            sb.AppendLine(_isEnglish ? $"Errors ({saveErrors.Count}):" : $"失败 / 跳过（{saveErrors.Count} 条）：");
            foreach (var err in saveErrors.Take(8)) sb.AppendLine($"• {err}");
        }

        MessageBox.Show(
            sb.ToString().TrimEnd(),
            _isEnglish ? "Third-Party Import Complete" : "第三方物品导入完成",
            MessageBoxButton.OK,
            saveErrors.Count > 0 && savedCount == 0 ? MessageBoxImage.Warning : MessageBoxImage.Information);
    }

    private void ExportAll_Click(object sender, RoutedEventArgs e) => SaveExportZip(_store.LoadAllItems(), "CustomItems_All_Package.zip");

    private void ExportCurrent_Click(object sender, RoutedEventArgs e)
    {
        if (_current == null) return;
        CollectFormToCurrent();
        var safeName = string.IsNullOrWhiteSpace(_current.InternalName) ? _current.Id : _current.InternalName;
        SaveExportZip(new[] { _current }, $"{safeName}_Package.zip");
    }

    private void SaveExportZip(IEnumerable<CustomItemDefinition> items, string defaultFileName)
    {
        var dlg = new SaveFileDialog
        {
            Filter = "物品分享压缩包 (*.zip)|*.zip",
            FileName = defaultFileName
        };
        if (dlg.ShowDialog() != true) return;
        try
        {
            var (itemN, assetN) = _store.ExportPackageZip(dlg.FileName, items);
            SetToast(_isEnglish
                ? $"Exported ZIP ({itemN} item(s), {assetN} asset(s)) -> {dlg.FileName}"
                : $"已导出分享压缩包（含 {itemN} 个物品、{assetN} 个模型/音效资源）→ {dlg.FileName}", false);
        }
        catch (Exception ex)
        {
            SetToast($"导出压缩包失败: {ex.Message}", true);
        }
    }

    private void GenId_Click(object sender, RoutedEventArgs e)
    {
        var avoid = _catalog.GetAllVanillaItemIds();
        foreach (var it in _allItems) avoid.Add(it.Id);
        TxtId.Text = ItemValidator.GenerateUniqueMongoId(avoid);
    }

    private bool _syncingStackText;

    private void SetSyncedStackText(string value)
    {
        _syncingStackText = true;
        TxtStack.Text = value;
        TxtAmmoStack.Text = value;
        _syncingStackText = false;
    }

    private void TxtStack_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (_syncingStackText || !IsLoaded || TxtAmmoStack == null) return;
        _syncingStackText = true;
        TxtAmmoStack.Text = TxtStack.Text;
        _syncingStackText = false;
    }

    private void TxtAmmoStack_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (_syncingStackText || !IsLoaded || TxtStack == null) return;
        _syncingStackText = true;
        TxtStack.Text = TxtAmmoStack.Text;
        _syncingStackText = false;
    }

    private bool _syncingDurBurnText;
    private bool _syncingHeatFactorText;

    private void SetSyncedDurBurnText(string value)
    {
        _syncingDurBurnText = true;
        TxtModDurBurn.Text = value;
        TxtAmmoDurBurn.Text = value;
        _syncingDurBurnText = false;
    }

    private void TxtModDurBurn_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (_syncingDurBurnText || !IsLoaded || TxtAmmoDurBurn == null) return;
        _syncingDurBurnText = true;
        TxtAmmoDurBurn.Text = TxtModDurBurn.Text;
        _syncingDurBurnText = false;
    }

    private void TxtAmmoDurBurn_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (_syncingDurBurnText || !IsLoaded || TxtModDurBurn == null) return;
        _syncingDurBurnText = true;
        TxtModDurBurn.Text = TxtAmmoDurBurn.Text;
        _syncingDurBurnText = false;
    }

    private void SetSyncedHeatFactorText(string value)
    {
        _syncingHeatFactorText = true;
        TxtModHeatFactor.Text = value;
        TxtAmmoHeatFactor.Text = value;
        _syncingHeatFactorText = false;
    }

    private void TxtModHeatFactor_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (_syncingHeatFactorText || !IsLoaded || TxtAmmoHeatFactor == null) return;
        _syncingHeatFactorText = true;
        TxtAmmoHeatFactor.Text = TxtModHeatFactor.Text;
        _syncingHeatFactorText = false;
    }

    private void TxtAmmoHeatFactor_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (_syncingHeatFactorText || !IsLoaded || TxtModHeatFactor == null) return;
        _syncingHeatFactorText = true;
        TxtModHeatFactor.Text = TxtAmmoHeatFactor.Text;
        _syncingHeatFactorText = false;
    }

    private bool _syncingDurabilityText;

    private void SetSyncedDurabilityText(string value)
    {
        _syncingDurabilityText = true;
        TxtMaxDurability.Text = value;
        TxtArmorDurability.Text = value;
        _syncingDurabilityText = false;
    }

    private void TxtMaxDurability_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (_syncingDurabilityText || !IsLoaded || TxtArmorDurability == null) return;
        _syncingDurabilityText = true;
        TxtArmorDurability.Text = TxtMaxDurability.Text;
        _syncingDurabilityText = false;
    }

    private void TxtArmorDurability_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (_syncingDurabilityText || !IsLoaded || TxtMaxDurability == null) return;
        _syncingDurabilityText = true;
        TxtMaxDurability.Text = TxtArmorDurability.Text;
        _syncingDurabilityText = false;
    }

    private void PickCloneTpl_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new VanillaPickerWindow(_catalog, _iconCache, usableOnly: false, _isEnglish, _isEnglish ? "Select Vanilla Item to Clone" : "选择克隆源原版物品（带图标预览）") { Owner = this };
        if (dlg.ShowDialog() == true && dlg.SelectedItem != null)
        {
            var sel = dlg.SelectedItem;
            _selectedCloneTpl = sel.Id;
            if (_current != null)
            {
                // Clear stale ParentId & HandbookParentId when switching clone source so the item inherits the new template's hierarchy
                _current.ParentId = string.Empty;
                _current.HandbookParentId = string.Empty;
            }
            var grp = sel.GroupKey;
            int idx = _categories.FindIndex(c => c.Key.Equals(grp, StringComparison.OrdinalIgnoreCase));
            if (idx >= 0) CmbCategory.SelectedIndex = idx;

            // Sync physical dimensions, weight, and vanilla stack size from the newly chosen clone source
            TxtWeight.Text = sel.Weight.ToString(CultureInfo.InvariantCulture);
            TxtWidth.Text = sel.Width.ToString();
            TxtHeight.Text = sel.Height.ToString();
            int defaultStack = string.Equals(grp, "ammo", StringComparison.OrdinalIgnoreCase)
                ? Math.Clamp(sel.StackMaxSize, 1, SchemaConstants.MaxAmmoStackSize)
                : Math.Max(1, sel.StackMaxSize);
            SetSyncedStackText(defaultStack.ToString());

            // Auto-populate plate / armor base stats so removable plates immediately show their real class, durability, material & blunt stats
            if (grp is "armor_plates" or "armor")
            {
                SetSyncedDurabilityText(sel.MaxDurability is > 0 ? sel.MaxDurability.Value.ToString() : "");
                TxtArmorClass.Text = sel.ArmorClass is > 0 ? sel.ArmorClass.Value.ToString() : "";
                CmbArmorMaterial.SelectedIndex = FindArmorMaterialIndex(sel.ArmorMaterial);
                TxtBluntThroughput.Text = sel.BluntThroughput?.ToString(CultureInfo.InvariantCulture) ?? "";
                TxtSpeedPenalty.Text = sel.SpeedPenalty?.ToString(CultureInfo.InvariantCulture) ?? "";
                TxtMousePenalty.Text = sel.MousePenalty?.ToString(CultureInfo.InvariantCulture) ?? "";
                TxtErgoPenalty.Text = sel.ErgoPenalty?.ToString(CultureInfo.InvariantCulture) ?? "";
            }

            RefreshCloneAndAnimCards();
            UpdateDynamicPropertyCards();
        }
    }

    private void PickVisualRef_Click(object sender, RoutedEventArgs e)
    {
        var cloneItem = _catalog.GetItemById(_selectedCloneTpl);
        string initGroup = cloneItem?.IsMuzzleDevice == true ? "muzzles" : "supported";
        var dlg = new VanillaPickerWindow(_catalog, _iconCache, usableOnly: false, _isEnglish,
            _isEnglish ? "Select Vanilla 3D Visual Model (Prefab)" : "选择原版 3D 外观模型（Prefab，如 .45 消音器外观）",
            initialGroupKey: initGroup) { Owner = this };
        if (dlg.ShowDialog() == true && dlg.SelectedItem != null)
        {
            _selectedVisualRefTpl = dlg.SelectedItem.Id;
            RefreshCloneAndAnimCards();
            MarkUserEdited();
        }
    }

    private void ClearVisualRef_Click(object sender, RoutedEventArgs e)
    {
        _selectedVisualRefTpl = string.Empty;
        RefreshCloneAndAnimCards();
        MarkUserEdited();
    }

    private void AddExtraCompatMuzzle_Click(object sender, RoutedEventArgs e)
    {
        if (_current == null) return;
        var dlg = new VanillaPickerWindow(_catalog, _iconCache, usableOnly: false, _isEnglish,
            _isEnglish ? "Select Muzzle / Silencer for Cross-Caliber Compatibility" : "选择要额外兼容的枪口 / 消音器（如 9mm 消音器）",
            initialGroupKey: "muzzles") { Owner = this };
        if (dlg.ShowDialog() == true && dlg.SelectedItem != null)
        {
            var id = dlg.SelectedItem.Id;
            _current.Properties.ExtraCompatibleTpls ??= new List<string>();
            if (!id.Equals(_selectedCloneTpl, StringComparison.OrdinalIgnoreCase) &&
                !_current.Properties.ExtraCompatibleTpls.Contains(id, StringComparer.OrdinalIgnoreCase))
            {
                _current.Properties.ExtraCompatibleTpls.Add(id);
                RebuildExtraCompatMuzzlesPanel();
                MarkUserEdited();
            }
        }
    }

    private void PickAnimRef_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new VanillaPickerWindow(_catalog, _iconCache, usableOnly: true, _isEnglish, _isEnglish ? "Select Vanilla Animation Reference" : "选择原版动画参考物品（带图标预览）") { Owner = this };
        if (dlg.ShowDialog() == true && dlg.SelectedItem != null)
        {
            _selectedAnimRefTpl = dlg.SelectedItem.Id;
            RefreshCloneAndAnimCards();
            MarkUserEdited();
        }
    }

    private void ClearAnimRef_Click(object sender, RoutedEventArgs e)
    {
        _selectedAnimRefTpl = string.Empty;
        RefreshCloneAndAnimCards();
        MarkUserEdited();
    }

    private void BrowseModel_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new OpenFileDialog { Filter = "模型文件 (*.obj;*.bundle)|*.obj;*.bundle|所有文件 (*.*)|*.*" };
        if (dlg.ShowDialog() != true) return;
        var name = _store.ImportAssetFile("models", dlg.FileName);
        RefreshAssetDropdowns();
        CmbSlotModel.SelectedItem = name;
        if (name.EndsWith(".obj", StringComparison.OrdinalIgnoreCase)) CmbSlotSource.SelectedItem = "Obj";
        else if (name.EndsWith(".bundle", StringComparison.OrdinalIgnoreCase)) CmbSlotSource.SelectedItem = "AssetBundle";
        SyncSelectedModelSlotFromUi();
        SetToast($"已导入模型: assets/models/{name}", false);
    }

    private void BrowseTexture_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new OpenFileDialog { Filter = "贴图文件 (*.png;*.jpg)|*.png;*.jpg" };
        if (dlg.ShowDialog() != true) return;
        var name = _store.ImportAssetFile("textures", dlg.FileName);
        RefreshAssetDropdowns();
        CmbSlotTex.SelectedItem = name;
        SyncSelectedModelSlotFromUi();
        SetToast($"已导入贴图: assets/textures/{name}", false);
    }

    private void BrowseAudio_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new OpenFileDialog { Filter = "音频文件 (*.wav;*.ogg)|*.wav;*.ogg" };
        if (dlg.ShowDialog() != true) return;
        var name = _store.ImportAssetFile("audio", dlg.FileName);
        RebuildAudioClipsPanel();
        PlayAudioPreview(name);
        SetToast($"已导入并试听音频: assets/audio/{name}", false);
    }

    private void AddCategory_Click(object sender, RoutedEventArgs e)
    {
        var key = Microsoft.VisualBasic.Interaction.InputBox("输入新分类英文标识（如 explosives）：", "新增物品分类", "custom");
        if (string.IsNullOrWhiteSpace(key)) return;
        var name = Microsoft.VisualBasic.Interaction.InputBox("输入分类中文显示名称：", "新增物品分类", key);
        _categories.Add(new CategoryDefinition { Key = key.Trim().ToLowerInvariant(), DisplayName = string.IsNullOrWhiteSpace(name) ? key : name.Trim(), DefaultCloneTpl = "544fb3f34bdc2d03748b456a" });
        _store.SaveCategories(_categories);
        ReloadAll();
        SetToast($"已新增分类: {name}", false);
    }

    private void AddCustomBuff_Click(object sender, RoutedEventArgs e) { if (_current == null) return; _current.Effects.CustomBuffs.Add(new CustomStimBuffEntry()); RebuildCustomBuffsPanel(); MarkUserEdited(); }
    private void AddAudioClip_Click(object sender, RoutedEventArgs e) { if (_current == null) return; _current.Audio.Clips.Add(new AudioStageClip()); RebuildAudioClipsPanel(); MarkUserEdited(); }
    private void AddTraderOffer_Click(object sender, RoutedEventArgs e) { if (_current == null) return; _current.Acquisition.TraderOffers.Add(new TraderOfferConfig { TraderId = "696900000000000000000001" }); RebuildTraderOffersPanel(); MarkUserEdited(); }

    private void SearchBox_TextChanged(object sender, TextChangedEventArgs e) => RefreshItemList();
    private void CategoryFilterBox_SelectionChanged(object sender, SelectionChangedEventArgs e) => RefreshItemList();
    private void CmbModelSlotSelect_SelectionChanged(object sender, SelectionChangedEventArgs e) => BindSelectedModelSlot();
    private void ModelSlotField_Changed(object sender, RoutedEventArgs e) => SyncSelectedModelSlotFromUi();
    private void ModelSlotText_Changed(object sender, TextChangedEventArgs e) => SyncSelectedModelSlotFromUi();
    private void ReloadAll_Click(object sender, RoutedEventArgs e)
    {
        if (!ConfirmDiscardUnsavedChanges()) return;
        ReloadAll();
    }

    private void MinimizeWindow_Click(object sender, RoutedEventArgs e) => WindowState = WindowState.Minimized;

    private void MaxRestoreWindow_Click(object sender, RoutedEventArgs e)
    {
        WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;
    }

    private void CloseWindow_Click(object sender, RoutedEventArgs e) => Close();

    private void Window_StateChanged(object sender, EventArgs e)
    {
        if (WindowState == WindowState.Maximized)
        {
            WindowOuterBorder.Margin = new Thickness(7);
            WindowOuterBorder.BorderThickness = new Thickness(0);
            BtnMaxRestore.Content = "❐";
        }
        else
        {
            WindowOuterBorder.Margin = new Thickness(0);
            WindowOuterBorder.BorderThickness = new Thickness(1);
            BtnMaxRestore.Content = "☐";
        }
    }

    private void OpenModFolder_Click(object sender, RoutedEventArgs e)
    {
        try { Process.Start(new ProcessStartInfo("explorer.exe", _store.ModRoot) { UseShellExecute = true }); } catch { }
    }

    private bool _suppressThemeChange;

    private void InitThemeDropdown()
    {
        _suppressThemeChange = true;
        try
        {
            CmbTheme.ItemsSource = ThemeManager.Presets.Select(p => _isEnglish ? p.LabelEn : p.LabelCh).ToList();
            int idx = Array.FindIndex(ThemeManager.Presets, p => p.Key.Equals(ThemeManager.CurrentThemeKey, StringComparison.OrdinalIgnoreCase));
            CmbTheme.SelectedIndex = idx >= 0 ? idx : 0;
        }
        finally { _suppressThemeChange = false; }
    }

    private void CmbTheme_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_suppressThemeChange || CmbTheme.SelectedIndex < 0 || CmbTheme.SelectedIndex >= ThemeManager.Presets.Length)
            return;
        var preset = ThemeManager.Presets[CmbTheme.SelectedIndex];
        ThemeManager.ApplyTheme(preset.Key, _store.ModRoot);
        SetToast(_isEnglish ? $"Theme switched: {preset.LabelEn}" : $"已切换{preset.LabelCh}", false);
    }

    private void ApplyTraderSettingsLocale()
    {
        bool en = _isEnglish;
        TxtTraderViewTitle.Text = en ? "Independent Trader Settings — AkameKaga" : "独立商人设置 — AkameKaga";
        TxtTraderViewSub.Text = en
            ? "Configure built-in trader AkameKaga services (saved to config/trader_config.json, restart SPT.Server to apply)."
            : "配置内置独立商人 AkameKaga 的保险、精修与稀有附魔开关（保存至 config/trader_config.json，重启 SPT.Server 生效）。";
        BtnBackToItems.Content = en ? "← Back to Item Editor" : "← 返回物品编辑";
        TxtTraderMasterHeader.Text = en ? "Master Switch" : "商人总开关 (Master Switch)";
        ChkTraderEnabled.Content = en
            ? "Enable Built-in Independent Trader AkameKaga (disabling hides this trader in-game; items sold via vanilla traders or Flea remain unaffected)"
            : "启用内置独立商人 AkameKaga（关闭后游戏中不加载该商人，不影响自定义物品在原版商人或跳蚤市场出售）";
        TxtTraderInsHeader.Text = en ? "Insurance Settings" : "保险服务设置 (Insurance)";
        ChkTraderIns.Content = en ? "Enable Insurance Service" : "开启保险服务";
        ChkTraderIns100.Content = en ? "100% Insurance Return Chance (off = 85%)" : "开启 100% 回保率（关闭则按 85%）";
        ChkTraderInsAllMaps.Content = en ? "Enable All-Map Insurance (incl. Labs / Labyrinth / etc.)" : "开启全地图投保/回保（含实验室、迷宫、破冰船等原版禁保地图）";
        TxtTraderRepairHeader.Text = en ? "Repair & Rare Enchantment Settings" : "精修与稀有附魔设置 (Repair & Enchantments)";
        ChkTraderRepair.Content = en ? "Enable Repair Service (weapons, armor, helmets, plates)" : "开启精修服务（全品类武器/护甲/头盔/插板）";
        ChkTraderEnchant.Content = en ? "Enable Rare Repair Enchantments (AkameKaga only, 100% Rare)" : "开启精修稀有附魔（仅对 AkameKaga 生效，100% 必出稀有附魔：武器降散布/防故障、护甲减伤）";
        LblTraderQuality.Text = en ? "Repair Quality (lower = less max durability wear, Mechanic=0.7, default=0.1)" : "维修质量（越小损耗越低，机械师=0.7，推荐 0.1）";
        LblTraderPriceCoef.Text = en ? "Repair Price Coef (Mechanic=320, default=500)" : "维修价格系数（机械师=320，推荐 500）";
        BtnTraderReset.Content = en ? "Reset Defaults" : "恢复默认";
        BtnTraderSave.Content = en ? "Save Trader Settings" : "保存商人设置";
    }

    private void BindTraderConfigToView(AkameKagaTraderConfig cfg)
    {
        ChkTraderEnabled.IsChecked = cfg.EnableTrader;
        ChkTraderIns.IsChecked = cfg.EnableInsurance;
        ChkTraderIns100.IsChecked = cfg.Insurance100Percent;
        ChkTraderInsAllMaps.IsChecked = cfg.EnableAllMapInsurance;
        ChkTraderRepair.IsChecked = cfg.EnableRepair;
        ChkTraderEnchant.IsChecked = cfg.EnableRepairEnchantment;
        TxtTraderRepairQuality.Text = cfg.RepairQuality.ToString("0.##", CultureInfo.InvariantCulture);
        TxtTraderRepairPriceCoef.Text = cfg.RepairPriceCoefficient.ToString(CultureInfo.InvariantCulture);
        UpdateTraderSubCardsEnabled();
    }

    private void ChkTraderEnabled_Changed(object sender, RoutedEventArgs e) => UpdateTraderSubCardsEnabled();

    private void UpdateTraderSubCardsEnabled()
    {
        bool enabled = ChkTraderEnabled.IsChecked == true;
        if (CardTraderIns != null) { CardTraderIns.IsEnabled = enabled; CardTraderIns.Opacity = enabled ? 1.0 : 0.45; }
        if (CardTraderRepair != null) { CardTraderRepair.IsEnabled = enabled; CardTraderRepair.Opacity = enabled ? 1.0 : 0.45; }
    }

    private void ShowTraderSettingsView(bool show)
    {
        if (show)
        {
            BindTraderConfigToView(_store.LoadTraderConfig());
            ApplyTraderSettingsLocale();
            MainTabs.Visibility = Visibility.Collapsed;
            TraderSettingsView.Visibility = Visibility.Visible;
        }
        else
        {
            TraderSettingsView.Visibility = Visibility.Collapsed;
            MainTabs.Visibility = Visibility.Visible;
        }
    }

    private void OpenTraderSettings_Click(object sender, RoutedEventArgs e)
    {
        bool currentlyOpen = TraderSettingsView.Visibility == Visibility.Visible;
        ShowTraderSettingsView(!currentlyOpen);
    }

    private void CloseTraderSettings_Click(object sender, RoutedEventArgs e) => ShowTraderSettingsView(false);

    private void ResetTraderSettings_Click(object sender, RoutedEventArgs e)
    {
        BindTraderConfigToView(new AkameKagaTraderConfig());
        SetToast(_isEnglish ? "Reset trader settings to defaults (click Save to apply)." : "已重置为默认参数（点击「保存商人设置」写入文件）。", false);
    }

    private void SaveTraderSettings_Click(object sender, RoutedEventArgs e)
    {
        bool en = _isEnglish;
        if (!double.TryParse(TxtTraderRepairQuality.Text.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out var q) || q < 0.01 || q > 2.0)
        {
            MessageBox.Show(en ? "Repair Quality must be between 0.01 and 2.0." : "维修质量必须在 0.01 ~ 2.0 之间。", en ? "Validation Error" : "校验失败", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }
        if (!int.TryParse(TxtTraderRepairPriceCoef.Text.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var pc) || pc < 0 || pc > 2000)
        {
            MessageBox.Show(en ? "Repair Price Coef must be between 0 and 2000." : "维修价格系数必须在 0 ~ 2000 之间。", en ? "Validation Error" : "校验失败", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        var cfg = new AkameKagaTraderConfig
        {
            EnableTrader = ChkTraderEnabled.IsChecked == true,
            EnableInsurance = ChkTraderIns.IsChecked == true,
            Insurance100Percent = ChkTraderIns100.IsChecked == true,
            EnableAllMapInsurance = ChkTraderInsAllMaps.IsChecked == true,
            EnableRepair = ChkTraderRepair.IsChecked == true,
            EnableRepairEnchantment = ChkTraderEnchant.IsChecked == true,
            RepairQuality = q,
            RepairPriceCoefficient = pc
        };
        _store.SaveTraderConfig(cfg);

        var ts = DateTime.Now.ToString("HH:mm:ss");
        ShowSaveSuccessBadge(ts, 0);
        SetToast(en
            ? $"[{ts}] AkameKaga trader settings saved! Restart SPT.Server to apply."
            : $"[{ts}] 独立商人 AkameKaga 设置已保存！重启 SPT.Server.exe 后生效。", false);
    }

    private void OpenDiagnostics_Click(object sender, RoutedEventArgs e)
    {
        var win = new DiagnosticWindow(_store, _catalog, _isEnglish) { Owner = this };
        win.ShowDialog();
    }

    private void Viewport_MouseDown(object sender, MouseButtonEventArgs e) { _dragging3D = true; _lastMouse3D = e.GetPosition(ObjViewport); ((UIElement)sender).CaptureMouse(); }
    private void Viewport_MouseUp(object sender, MouseButtonEventArgs e) { _dragging3D = false; ((UIElement)sender).ReleaseMouseCapture(); }
    private void Viewport_MouseMove(object sender, MouseEventArgs e)
    {
        if (!_dragging3D) return;
        var pos = e.GetPosition(ObjViewport);
        _angleY += (pos.X - _lastMouse3D.X) * 0.7;
        _angleX += (pos.Y - _lastMouse3D.Y) * 0.7;
        _rotY.Angle = _angleY;
        _rotX.Angle = _angleX;
        _lastMouse3D = pos;
    }

    private void SetToast(string msg, bool isError)
    {
        FooterToast.Text = msg;
        FooterToast.Foreground = (Brush)FindResource(isError ? "DangerBrush" : "OkBrush");
    }

    private static BitmapImage? LoadBitmapSafe(string fullPath)
    {
        if (!File.Exists(fullPath)) return null;
        try
        {
            var bmp = new BitmapImage();
            bmp.BeginInit();
            bmp.CacheOption = BitmapCacheOption.OnLoad;
            bmp.UriSource = new Uri(fullPath);
            bmp.EndInit();
            bmp.Freeze();
            return bmp;
        }
        catch { return null; }
    }

    private static T CloneJson<T>(T obj) => JsonSerializer.Deserialize<T>(JsonSerializer.Serialize(obj))!;
    private static double ParseD(string s, double fb) => double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out var d) ? d : fb;
    private static float ParseF(string s, float fb) => float.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out var f) ? f : fb;
    private static double? ParseNullableD(string s) => double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out var d) ? d : null;
    private static int? ParseNullableInt(string s) => int.TryParse(s, out var n) ? n : null;
}

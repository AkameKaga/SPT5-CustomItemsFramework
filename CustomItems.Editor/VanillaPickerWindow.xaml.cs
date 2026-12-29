using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace CustomItems.Editor;

public sealed class VanillaPickerRowVm : INotifyPropertyChanged
{
    private ImageSource? _icon;

    public OfflineVanillaItem Item { get; init; } = null!;
    public string DisplayName { get; init; } = string.Empty;
    public string SubLabel { get; init; } = string.Empty;
    public string GroupLabel { get; init; } = string.Empty;

    public ImageSource? Icon
    {
        get => _icon;
        set { _icon = value; PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Icon))); }
    }

    public event PropertyChangedEventHandler? PropertyChanged;
}

public partial class VanillaPickerWindow : Window
{
    private static readonly (string Key, string LabelCh, string LabelEn)[] Groups =
    {
        ("supported", "全部支持类别（配件/弹药/医疗/饮食/容器/头甲）", "All Supported"),
        ("muzzles", "枪口配件（消音器 / 制退器 / 消焰器）", "Muzzle Devices (Silencers / Brakes)"),
        ("weapon_mods", "枪械配件（弹匣/握把/枪口/瞄具等）", "Weapon Mods"),
        ("ammo", "弹药 / 子弹", "Ammo"),
        ("medical", "医疗用品 / 针剂 / 手术包", "Medical"),
        ("food", "食物", "Food"),
        ("drinks", "饮料", "Drinks"),
        ("containers", "容器 / 箱子 / 背包 / 安全箱", "Containers / Backpacks / Cases"),
        ("armor_plates", "可拆装防弹插板（美标 III~IV 级 / 俄标 / 侧板）", "Removable Ballistic Plates (US NIJ / RU / Side)"),
        ("armor", "头盔 / 护甲 / 面罩 / 插板（全部防具）", "Armor / Helmets / Plates")
    };

    private readonly OfflineCatalog _catalog;
    private readonly VanillaIconCache _iconCache;
    private readonly bool _usableOnly;
    private readonly bool _isEnglish;

    public OfflineVanillaItem? SelectedItem { get; private set; }

    public VanillaPickerWindow(OfflineCatalog catalog, VanillaIconCache iconCache, bool usableOnly, bool isEnglish, string title, string initialGroupKey = "supported")
    {
        InitializeComponent();
        _catalog = catalog;
        _iconCache = iconCache;
        _usableOnly = usableOnly;
        _isEnglish = isEnglish;
        Title = title;
        TxtPickerTitle.Text = title;

        GroupFilterBox.ItemsSource = Groups.Select(g => isEnglish ? g.LabelEn : g.LabelCh).ToList();
        int initIdx = Array.FindIndex(Groups, g => g.Key.Equals(initialGroupKey, StringComparison.OrdinalIgnoreCase));
        GroupFilterBox.SelectedIndex = initIdx >= 0 ? initIdx : 0;
        RunSearch();
    }

    private void RunSearch()
    {
        var grpKey = GroupFilterBox.SelectedIndex >= 0 && GroupFilterBox.SelectedIndex < Groups.Length
            ? Groups[GroupFilterBox.SelectedIndex].Key
            : "supported";

        var items = _catalog.SearchItems(SearchBox.Text, grpKey, _usableOnly, limit: 0);
        var vms = items.Select(it => new VanillaPickerRowVm
        {
            Item = it,
            DisplayName = _isEnglish ? it.NameEn : it.NameCh,
            SubLabel = BuildSubLabel(it),
            GroupLabel = GroupDisplay(it.GroupKey),
            Icon = _iconCache.GetCachedImmediate(it.Id)
        }).ToList();

        ResultList.ItemsSource = vms;
        TxtResultCount.Text = _isEnglish ? $"Total: {vms.Count} items (double-click to select)" : $"共找到 {vms.Count} 项（可自由滚动浏览，双击直接选定）";
    }

    private void Row_Loaded(object sender, RoutedEventArgs e) => EnsureRowIcon(sender);
    private void Row_DataContextChanged(object sender, DependencyPropertyChangedEventArgs e) => EnsureRowIcon(sender);

    private void EnsureRowIcon(object sender)
    {
        if (sender is FrameworkElement fe && fe.DataContext is VanillaPickerRowVm vm && vm.Icon == null)
        {
            _iconCache.RequestIconAsync(vm.Item.Id, img => { if (img != null) vm.Icon = img; });
        }
    }

    private string BuildSubLabel(OfflineVanillaItem it)
    {
        var baseSub = _isEnglish ? $"Short: {it.ShortNameEn}" : $"简称: {it.ShortNameCh}";
        if (it.ArmorClass is > 0)
        {
            var extra = _isEnglish
                ? $"  ·  [Class {it.ArmorClass} / Dur {it.MaxDurability ?? 0}{(string.IsNullOrEmpty(it.ArmorMaterial) ? "" : $" / {it.ArmorMaterial}")}]"
                : $"  ·  [{it.ArmorClass}级 / 耐久{it.MaxDurability ?? 0}{(string.IsNullOrEmpty(it.ArmorMaterial) ? "" : $" / {it.ArmorMaterial}")}]";
            return baseSub + extra;
        }
        return baseSub;
    }

    private string GroupDisplay(string key) => key switch
    {
        "weapon_mods" => _isEnglish ? "Weapon Mod" : "枪械配件",
        "ammo" => _isEnglish ? "Ammo" : "弹药",
        "medical" => _isEnglish ? "Medical" : "医疗",
        "food" => _isEnglish ? "Food" : "食物",
        "drinks" => _isEnglish ? "Drink" : "饮料",
        "containers" => _isEnglish ? "Container" : "容器",
        "armor_plates" => _isEnglish ? "Ballistic Plate" : "可拆装插板",
        "armor" => _isEnglish ? "Armor / Helmet" : "头甲 / 防具",
        _ => _isEnglish ? "Other" : "其他"
    };

    private void SearchBtn_Click(object sender, RoutedEventArgs e) => RunSearch();
    private void GroupFilterBox_SelectionChanged(object sender, SelectionChangedEventArgs e) { if (IsLoaded) RunSearch(); }
    private void SearchBox_KeyDown(object sender, KeyEventArgs e) { if (e.Key == Key.Enter) RunSearch(); }
    private void ResultList_MouseDoubleClick(object sender, MouseButtonEventArgs e) => Confirm();
    private void Confirm_Click(object sender, RoutedEventArgs e) => Confirm();

    private void Confirm()
    {
        if (ResultList.SelectedItem is VanillaPickerRowVm vm)
        {
            SelectedItem = vm.Item;
            DialogResult = true;
            Close();
        }
    }

    private void Cancel_Click(object sender, RoutedEventArgs e) { DialogResult = false; Close(); }
}

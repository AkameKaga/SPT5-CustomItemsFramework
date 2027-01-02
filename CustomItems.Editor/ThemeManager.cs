using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Media;

namespace CustomItems.Editor;

public sealed record ThemePreset(
    string Key,
    string LabelCh,
    string LabelEn,
    Dictionary<string, string> Colors);

/// <summary>
/// Live UI theme switcher (Tarkov Dark Gold / Arknights: Endfield Industrial Light / Endfield Talos-II Dark).
/// Persists selection into config/editor_settings.json alongside language.
/// </summary>
public static class ThemeManager
{
    public static readonly ThemePreset[] Presets =
    {
        new("tarkov_dark", "皮肤：塔科夫暗金", "Theme: Tarkov Gold", new Dictionary<string, string>
        {
            ["BgBrush"] = "#0F1216",
            ["HeaderBgBrush"] = "#0B0E12",
            ["PanelBrush"] = "#161B22",
            ["CardBrush"] = "#1B212B",
            ["InputBrush"] = "#0D1117",
            ["ButtonBgBrush"] = "#212834",
            ["HoverBgBrush"] = "#2A3444",
            ["SelectedBgBrush"] = "#232B38",
            ["ListItemBgBrush"] = "#1D242E",
            ["ListItemSelectedBgBrush"] = "#252E3A",
            ["BorderBrushDark"] = "#2D3644",
            ["TextBrush"] = "#E6EDF3",
            ["MutedBrush"] = "#8B949E",
            ["AccentBrush"] = "#D4A04A",
            ["AccentHoverBrush"] = "#E6B665",
            ["PrimaryBtnBgBrush"] = "#D4A04A",
            ["PrimaryBtnTextBrush"] = "#111111",
            ["DangerBrush"] = "#F85149",
            ["DangerBgBrush"] = "#2C1618",
            ["DangerBorderBrush"] = "#5C2326",
            ["OkBrush"] = "#3FB950"
        }),
        new("endfield_light", "皮肤：终末地·工业白灰", "Theme: Endfield Light", new Dictionary<string, string>
        {
            ["BgBrush"] = "#ECEEF2",
            ["HeaderBgBrush"] = "#E2E5EC",
            ["PanelBrush"] = "#F5F6F9",
            ["CardBrush"] = "#FFFFFF",
            ["InputBrush"] = "#F7F8FA",
            ["ButtonBgBrush"] = "#E6E9F0",
            ["HoverBgBrush"] = "#DCE1EB",
            ["SelectedBgBrush"] = "#FFF6B8",
            ["ListItemBgBrush"] = "#FFFFFF",
            ["ListItemSelectedBgBrush"] = "#FFF8CC",
            ["BorderBrushDark"] = "#CFD5E0",
            ["TextBrush"] = "#14161A",
            ["MutedBrush"] = "#5B6472",
            ["AccentBrush"] = "#C9A500",
            ["AccentHoverBrush"] = "#E0B900",
            ["PrimaryBtnBgBrush"] = "#FFEE00",
            ["PrimaryBtnTextBrush"] = "#111214",
            ["DangerBrush"] = "#DC2626",
            ["DangerBgBrush"] = "#FEE2E2",
            ["DangerBorderBrush"] = "#FCA5A5",
            ["OkBrush"] = "#15803D"
        }),
        new("endfield_dark", "皮肤：终末地·塔卫二暗黑", "Theme: Endfield Dark", new Dictionary<string, string>
        {
            ["BgBrush"] = "#101114",
            ["HeaderBgBrush"] = "#0A0B0D",
            ["PanelBrush"] = "#15171C",
            ["CardBrush"] = "#1B1E24",
            ["InputBrush"] = "#0D0E11",
            ["ButtonBgBrush"] = "#22262E",
            ["HoverBgBrush"] = "#2B303B",
            ["SelectedBgBrush"] = "#25291C",
            ["ListItemBgBrush"] = "#1A1D23",
            ["ListItemSelectedBgBrush"] = "#26291A",
            ["BorderBrushDark"] = "#2E333E",
            ["TextBrush"] = "#F1F3F5",
            ["MutedBrush"] = "#8C93A0",
            ["AccentBrush"] = "#FFEE00",
            ["AccentHoverBrush"] = "#FFF44F",
            ["PrimaryBtnBgBrush"] = "#FFEE00",
            ["PrimaryBtnTextBrush"] = "#0D0E11",
            ["DangerBrush"] = "#FF4D4F",
            ["DangerBgBrush"] = "#2A1416",
            ["DangerBorderBrush"] = "#5C2226",
            ["OkBrush"] = "#22C55E"
        })
    };

    public static string CurrentThemeKey { get; private set; } = "tarkov_dark";

    public static void ApplyTheme(string? key, string? modRoot = null)
    {
        var preset = Presets.FirstOrDefault(p => p.Key.Equals(key, StringComparison.OrdinalIgnoreCase)) ?? Presets[0];
        CurrentThemeKey = preset.Key;

        var res = Application.Current?.Resources;
        if (res != null)
        {
            foreach (var (brushKey, hex) in preset.Colors)
            {
                var color = (Color)ColorConverter.ConvertFromString(hex);
                res[brushKey] = new SolidColorBrush(color);
            }
        }

        if (!string.IsNullOrWhiteSpace(modRoot))
            SaveThemeSetting(modRoot, preset.Key);
    }

    public static string LoadSavedTheme(string modRoot)
    {
        var path = Path.Combine(modRoot, "config", "editor_settings.json");
        try
        {
            if (File.Exists(path))
            {
                var dict = JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(path));
                if (dict != null && dict.TryGetValue("theme", out var th) && !string.IsNullOrWhiteSpace(th))
                    return th;
            }
        }
        catch { }
        return "tarkov_dark";
    }

    private static void SaveThemeSetting(string modRoot, string themeKey)
    {
        var path = Path.Combine(modRoot, "config", "editor_settings.json");
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            Dictionary<string, string> dict = new();
            if (File.Exists(path))
            {
                dict = JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(path)) ?? new();
            }
            dict["theme"] = themeKey;
            File.WriteAllText(path, JsonSerializer.Serialize(dict, new JsonSerializerOptions { WriteIndented = true }));
        }
        catch { }
    }
}

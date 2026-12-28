using System.Reflection;
using System.Text.Json;
using CustomItems.Shared.Models;
using CustomItems.Shared.Validation;
using SPTarkov.Common.Models.Logging;
using SPTarkov.DI.Annotations;

namespace CustomItems.Server.Services;

[Injectable(InjectionType.Singleton)]
public sealed class ItemRepository
{
    private static readonly JsonSerializerOptions JsonOpts = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true
    };

    private readonly ISptLogger<ItemRepository> _logger;
    private readonly object _syncLock = new();

    public string ModRootPath { get; }
    public string ConfigDir => Path.Combine(ModRootPath, "config");
    public string ItemsDir => Path.Combine(ModRootPath, "items");
    public string AssetsDir => Path.Combine(ModRootPath, "assets");
    public string BackupsDir => Path.Combine(ModRootPath, "backups");
    public string LogsDir => Path.Combine(ModRootPath, "logs");
    public string WwwRootDir => Path.Combine(ModRootPath, "wwwroot");

    public ItemRepository(ISptLogger<ItemRepository> logger)
    {
        _logger = logger;
        var asmDir = Path.GetDirectoryName(Assembly.GetExecutingAssembly().Location)
                     ?? AppContext.BaseDirectory;
        ModRootPath = asmDir;
        EnsureDirectories();
    }

    public void EnsureDirectories()
    {
        Directory.CreateDirectory(ConfigDir);
        Directory.CreateDirectory(ItemsDir);
        Directory.CreateDirectory(Path.Combine(ItemsDir, "medical"));
        Directory.CreateDirectory(Path.Combine(ItemsDir, "surgery"));
        Directory.CreateDirectory(Path.Combine(ItemsDir, "injectors"));
        Directory.CreateDirectory(Path.Combine(ItemsDir, "food"));
        Directory.CreateDirectory(Path.Combine(ItemsDir, "drinks"));
        Directory.CreateDirectory(Path.Combine(ItemsDir, "tactical"));
        Directory.CreateDirectory(Path.Combine(ItemsDir, "other"));

        Directory.CreateDirectory(AssetsDir);
        Directory.CreateDirectory(Path.Combine(AssetsDir, "icons"));
        Directory.CreateDirectory(Path.Combine(AssetsDir, "audio"));
        Directory.CreateDirectory(Path.Combine(AssetsDir, "models"));
        Directory.CreateDirectory(Path.Combine(AssetsDir, "textures"));
        Directory.CreateDirectory(BackupsDir);
        Directory.CreateDirectory(LogsDir);

        EnsureCategoriesFile();
    }

    private void EnsureCategoriesFile()
    {
        var path = Path.Combine(ConfigDir, "categories.json");
        if (File.Exists(path)) return;

        var defaults = new List<CategoryDefinition>
        {
            new() { Key = "medical", DisplayName = "医疗急救", DefaultCloneTpl = "60098ad7c2240c0fe85c570a", Description = "急救包、绷带、止血带、夹板等" },
            new() { Key = "surgery", DisplayName = "手术用品", DefaultCloneTpl = "5d02778e86f774203e7dedbe", Description = "CMS、Surv12 等手术包" },
            new() { Key = "injectors", DisplayName = "注射器 / 针剂", DefaultCloneTpl = "544fb3f34bdc2d03748b456a", Description = "吗啡、丙泊酚、各类战斗兴奋剂" },
            new() { Key = "drugs", DisplayName = "药品 / 止痛药", DefaultCloneTpl = "544fb37f4bdc2dee738b4567", Description = "止痛药、润唇膏、抗生素等口服药物" },
            new() { Key = "food", DisplayName = "食物", DefaultCloneTpl = "544fb62a4bdc2dfb738b4568", Description = "罐头、军粮、巧克力等固体食品" },
            new() { Key = "drinks", DisplayName = "饮料", DefaultCloneTpl = "5448fee04bdc2dbc018b4567", Description = "矿泉水、功能饮料、果汁等饮品" },
            new() { Key = "weapon_mods", DisplayName = "枪械配件", DefaultCloneTpl = "55d4887d4bdc2d962f8b4570", Description = "弹匣、握把、枪口、枪托、护木、瞄具等（自动兼容原版及第三方 Mod 枪械）" },
            new() { Key = "ammo", DisplayName = "弹药 / 子弹", DefaultCloneTpl = "54527a984bdc2d4e668b4567", Description = "各类步枪/手枪/霰弹弹药（自动兼容原版及第三方 Mod 弹匣与枪膛）" }
        };

        File.WriteAllText(path, JsonSerializer.Serialize(defaults, JsonOpts));
    }

    public List<CategoryDefinition> LoadCategories()
    {
        var path = Path.Combine(ConfigDir, "categories.json");
        if (!File.Exists(path)) EnsureCategoriesFile();
        try
        {
            return JsonSerializer.Deserialize<List<CategoryDefinition>>(File.ReadAllText(path), JsonOpts) ?? new();
        }
        catch (Exception ex)
        {
            _logger.Error($"[CustomItems] 读取 categories.json 失败: {ex.Message}");
            return new();
        }
    }

    public void SaveCategories(List<CategoryDefinition> categories)
    {
        lock (_syncLock)
        {
            var path = Path.Combine(ConfigDir, "categories.json");
            File.WriteAllText(path, JsonSerializer.Serialize(categories, JsonOpts));
            foreach (var c in categories)
            {
                if (!string.IsNullOrWhiteSpace(c.Key))
                    Directory.CreateDirectory(Path.Combine(ItemsDir, SanitizeSegment(c.Key)));
            }
        }
    }

    public List<CustomItemDefinition> LoadAllItems()
    {
        lock (_syncLock)
        {
            var results = new List<CustomItemDefinition>();
            if (!Directory.Exists(ItemsDir)) return results;

            foreach (var file in Directory.EnumerateFiles(ItemsDir, "*.json", SearchOption.AllDirectories))
            {
                try
                {
                    var json = File.ReadAllText(file);
                    var item = JsonSerializer.Deserialize<CustomItemDefinition>(json, JsonOpts);
                    if (item != null && !string.IsNullOrWhiteSpace(item.Id))
                    {
                        item.Id = item.Id.Trim().ToLowerInvariant();
                        results.Add(item);
                    }
                }
                catch (Exception ex)
                {
                    _logger.Error($"[CustomItems] 加载物品配置失败 ({file}): {ex.Message}");
                }
            }

            return results.OrderBy(i => i.Category).ThenBy(i => i.InternalName).ToList();
        }
    }

    public CustomItemDefinition? GetItemById(string id)
    {
        var norm = id.Trim().ToLowerInvariant();
        return LoadAllItems().FirstOrDefault(i => i.Id.Equals(norm, StringComparison.OrdinalIgnoreCase));
    }

    public (bool Success, List<ValidationIssue> Issues, CustomItemDefinition? Saved) SaveItem(
        CustomItemDefinition item,
        bool isNew)
    {
        lock (_syncLock)
        {
            item.Id = string.IsNullOrWhiteSpace(item.Id) ? ItemValidator.GenerateMongoId() : item.Id.Trim().ToLowerInvariant();
            item.Category = string.IsNullOrWhiteSpace(item.Category) ? "other" : SanitizeSegment(item.Category);
            item.UpdatedAtUtc = DateTime.UtcNow;

            var existing = LoadAllItems();
            var otherIds = existing
                .Where(x => isNew || !x.Id.Equals(item.Id, StringComparison.OrdinalIgnoreCase))
                .Select(x => x.Id.ToLowerInvariant())
                .ToHashSet();

            var issues = ItemValidator.Validate(item, AssetExists, otherIds);
            if (issues.Any(i => i.Severity == "Error"))
            {
                return (false, issues, null);
            }

            // Backup existing file if overwriting
            var existingFile = FindItemFile(item.Id);
            if (existingFile != null)
            {
                CreateBackup(existingFile, item.Id);
                // If category changed, remove old file
                var newDir = Path.Combine(ItemsDir, item.Category);
                var newPath = Path.Combine(newDir, $"{item.Id}.json");
                if (!string.Equals(existingFile, newPath, StringComparison.OrdinalIgnoreCase))
                {
                    File.Delete(existingFile);
                }
            }

            var targetDir = Path.Combine(ItemsDir, item.Category);
            Directory.CreateDirectory(targetDir);
            var targetPath = Path.Combine(targetDir, $"{item.Id}.json");
            File.WriteAllText(targetPath, JsonSerializer.Serialize(item, JsonOpts));

            _logger.Info($"[CustomItems] 已保存物品配置: {item.Id} ({item.InternalName}) -> {targetPath}");
            return (true, issues, item);
        }
    }

    public bool DeleteItem(string id)
    {
        lock (_syncLock)
        {
            var file = FindItemFile(id);
            if (file == null) return false;
            CreateBackup(file, $"{id}_deleted");
            File.Delete(file);
            _logger.Info($"[CustomItems] 已删除物品配置并备份: {id}");
            return true;
        }
    }

    public bool AssetExists(string relativeUnderAssets)
    {
        var full = ResolveSafeAssetPath(relativeUnderAssets);
        return full != null && File.Exists(full);
    }

    public string? ResolveSafeAssetPath(string relativeUnderAssets)
    {
        var cleaned = relativeUnderAssets.Replace('\\', '/').TrimStart('/');
        if (cleaned.Contains("..")) return null;
        var full = Path.GetFullPath(Path.Combine(AssetsDir, cleaned));
        var root = Path.GetFullPath(AssetsDir);
        return full.StartsWith(root, StringComparison.OrdinalIgnoreCase) ? full : null;
    }

    public List<string> ListAssets(string subFolder)
    {
        var dir = Path.Combine(AssetsDir, SanitizeSegment(subFolder));
        if (!Directory.Exists(dir)) return new();
        return Directory.EnumerateFiles(dir, "*", SearchOption.AllDirectories)
            .Select(f => Path.GetRelativePath(dir, f).Replace('\\', '/'))
            .OrderBy(f => f)
            .ToList();
    }

    public string SaveUploadedAsset(string subFolder, string fileName, byte[] data)
    {
        var safeFolder = SanitizeSegment(subFolder);
        var safeName = SanitizeFileName(fileName);
        var dir = Path.Combine(AssetsDir, safeFolder);
        Directory.CreateDirectory(dir);
        var full = Path.Combine(dir, safeName);
        File.WriteAllBytes(full, data);
        return safeName;
    }

    private string? FindItemFile(string id)
    {
        var norm = (id ?? string.Empty).Trim().ToLowerInvariant();
        if (!ItemValidator.IsValidMongoId(norm)) return null;
        if (!Directory.Exists(ItemsDir)) return null;
        var root = Path.GetFullPath(ItemsDir);
        var match = Directory.EnumerateFiles(ItemsDir, $"{norm}.json", SearchOption.AllDirectories).FirstOrDefault();
        if (match == null) return null;
        return Path.GetFullPath(match).StartsWith(root, StringComparison.OrdinalIgnoreCase) ? match : null;
    }

    private void CreateBackup(string filePath, string tag)
    {
        try
        {
            Directory.CreateDirectory(BackupsDir);
            var stamp = DateTime.Now.ToString("yyyyMMdd_HHmmss");
            var dest = Path.Combine(BackupsDir, $"{tag}_{stamp}.json");
            File.Copy(filePath, dest, true);
        }
        catch (Exception ex)
        {
            _logger.Warning($"[CustomItems] 创建备份失败: {ex.Message}");
        }
    }

    private static string SanitizeSegment(string s) =>
        new string(s.Trim().ToLowerInvariant().Where(c => char.IsLetterOrDigit(c) || c == '_' || c == '-').ToArray());

    private static string SanitizeFileName(string name)
    {
        var justName = Path.GetFileName(name);
        foreach (var ch in Path.GetInvalidFileNameChars())
            justName = justName.Replace(ch, '_');
        return string.IsNullOrWhiteSpace(justName) ? $"asset_{DateTime.UtcNow.Ticks}" : justName;
    }
}

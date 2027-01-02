using System.Reflection;
using System.Text.Json;
using CustomItems.Shared.IO;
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
        foreach (var cat in new[] { "medical", "surgery", "injectors", "drugs", "food", "drinks", "weapon_mods", "ammo", "containers", "armor", "tactical", "other" })
            Directory.CreateDirectory(Path.Combine(ItemsDir, cat));

        Directory.CreateDirectory(AssetsDir);
        Directory.CreateDirectory(Path.Combine(AssetsDir, "icons"));
        Directory.CreateDirectory(Path.Combine(AssetsDir, "audio"));
        Directory.CreateDirectory(Path.Combine(AssetsDir, "models"));
        Directory.CreateDirectory(Path.Combine(AssetsDir, "textures"));
        Directory.CreateDirectory(Path.Combine(AssetsDir, "trader"));
        Directory.CreateDirectory(BackupsDir);
        Directory.CreateDirectory(LogsDir);

        EnsureCategoriesFile();
        EnsureTraderConfigFile();
    }

    private void EnsureTraderConfigFile()
    {
        var path = Path.Combine(ConfigDir, "trader_config.json");
        if (File.Exists(path)) return;
        AtomicFileHelper.WriteAllTextAtomic(path, JsonSerializer.Serialize(new AkameKagaTraderConfig(), JsonOpts));
    }

    public AkameKagaTraderConfig LoadTraderConfig()
    {
        var path = Path.Combine(ConfigDir, "trader_config.json");
        if (!File.Exists(path)) EnsureTraderConfigFile();
        try
        {
            return JsonSerializer.Deserialize<AkameKagaTraderConfig>(File.ReadAllText(path), JsonOpts) ?? new AkameKagaTraderConfig();
        }
        catch (Exception ex)
        {
            _logger.Error($"[CustomItems] 读取 trader_config.json 失败，使用默认配置: {ex.Message}");
            return new AkameKagaTraderConfig();
        }
    }

    private void EnsureCategoriesFile()
    {
        var path = Path.Combine(ConfigDir, "categories.json");
        if (File.Exists(path)) return;

        var defaults = CategoryDefinition.CreateDefaults();
        AtomicFileHelper.WriteAllTextAtomic(path, JsonSerializer.Serialize(defaults, JsonOpts));
    }

    public List<CategoryDefinition> LoadCategories()
    {
        var path = Path.Combine(ConfigDir, "categories.json");
        if (!File.Exists(path)) EnsureCategoriesFile();
        try
        {
            var loaded = JsonSerializer.Deserialize<List<CategoryDefinition>>(File.ReadAllText(path), JsonOpts) ?? CategoryDefinition.CreateDefaults();
            bool changed = false;
            foreach (var def in CategoryDefinition.CreateDefaults())
            {
                if (!loaded.Any(c => c.Key.Equals(def.Key, StringComparison.OrdinalIgnoreCase)))
                {
                    loaded.Add(def);
                    changed = true;
                }
            }
            if (changed)
                AtomicFileHelper.WriteAllTextAtomic(path, JsonSerializer.Serialize(loaded, JsonOpts));
            return loaded;
        }
        catch (Exception ex)
        {
            _logger.Error($"[CustomItems] 读取 categories.json 失败: {ex.Message}");
            return CategoryDefinition.CreateDefaults();
        }
    }

    public void SaveCategories(List<CategoryDefinition> categories)
    {
        lock (_syncLock)
        {
            var path = Path.Combine(ConfigDir, "categories.json");
            AtomicFileHelper.WriteAllTextAtomic(path, JsonSerializer.Serialize(categories, JsonOpts));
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
                    using var fs = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                    using var sr = new StreamReader(fs);
                    var item = JsonSerializer.Deserialize<CustomItemDefinition>(sr.ReadToEnd(), JsonOpts);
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
        bool isNew,
        ISet<string>? reservedIds = null)
    {
        lock (_syncLock)
        {
            item.Id = string.IsNullOrWhiteSpace(item.Id) ? ItemValidator.GenerateUniqueMongoId(reservedIds) : item.Id.Trim().ToLowerInvariant();
            item.Category = string.IsNullOrWhiteSpace(item.Category) ? "other" : SanitizeSegment(item.Category);
            item.UpdatedAtUtc = DateTime.UtcNow;

            var existing = LoadAllItems();
            var otherIds = existing
                .Where(x => isNew || !x.Id.Equals(item.Id, StringComparison.OrdinalIgnoreCase))
                .Select(x => x.Id.ToLowerInvariant())
                .ToHashSet(StringComparer.OrdinalIgnoreCase);

            var issues = ItemValidator.Validate(item, AssetExists, otherIds, reservedIds);
            if (issues.Any(i => i.Severity == "Error"))
            {
                return (false, issues, null);
            }

            var targetDir = Path.Combine(ItemsDir, item.Category);
            Directory.CreateDirectory(targetDir);
            var targetPath = Path.Combine(targetDir, $"{item.Id}.json");

            var existingFile = FindItemFile(item.Id);
            if (existingFile != null)
            {
                CreateBackup(existingFile, item.Id);
            }

            // Atomic write first, then delete old category file if moved so data is never lost on crash
            AtomicFileHelper.WriteAllTextAtomic(targetPath, JsonSerializer.Serialize(item, JsonOpts));

            if (existingFile != null && !string.Equals(existingFile, targetPath, StringComparison.OrdinalIgnoreCase))
            {
                try { File.Delete(existingFile); } catch { }
            }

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

    public string? ResolveSafeAssetPath(string relativeUnderAssets) =>
        AtomicFileHelper.ResolveSafeSubPath(AssetsDir, relativeUnderAssets);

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
        AtomicFileHelper.WriteAllBytesAtomic(full, data);
        return safeName;
    }

    private string? FindItemFile(string id)
    {
        var norm = (id ?? string.Empty).Trim().ToLowerInvariant();
        if (!ItemValidator.IsValidMongoId(norm)) return null;
        if (!Directory.Exists(ItemsDir)) return null;
        var root = Path.GetFullPath(ItemsDir);
        var rootWithSep = root.EndsWith(Path.DirectorySeparatorChar) ? root : root + Path.DirectorySeparatorChar;
        var match = Directory.EnumerateFiles(ItemsDir, $"{norm}.json", SearchOption.AllDirectories).FirstOrDefault();
        if (match == null) return null;
        return Path.GetFullPath(match).StartsWith(rootWithSep, StringComparison.OrdinalIgnoreCase) ? match : null;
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

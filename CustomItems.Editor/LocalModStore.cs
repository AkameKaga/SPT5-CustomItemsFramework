using System.IO;
using System.IO.Compression;
using System.Text.Json;
using CustomItems.Shared.Models;
using CustomItems.Shared.Validation;

namespace CustomItems.Editor;

/// <summary>
/// Pure local file repository for offline desktop management (no web server needed).
/// </summary>
public sealed class LocalModStore
{
    private static readonly JsonSerializerOptions JsonOpts = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true,
        AllowTrailingCommas = true,
        ReadCommentHandling = JsonCommentHandling.Skip
    };

    public List<string> LastLoadErrors { get; } = new();

    public string SptRoot { get; }
    public string ModRoot { get; }
    public string ConfigDir => Path.Combine(ModRoot, "config");
    public string ItemsDir => Path.Combine(ModRoot, "items");
    public string AssetsDir => Path.Combine(ModRoot, "assets");
    public string BackupsDir => Path.Combine(ModRoot, "backups");

    public LocalModStore(string sptRoot)
    {
        SptRoot = sptRoot;
        var runtimeSub = Directory.Exists(Path.Combine(sptRoot, "SPT_Runtime", "user")) ||
                         Directory.Exists(Path.Combine(sptRoot, "SPT_Runtime", "SPT_Data"))
            ? "SPT_Runtime"
            : (Directory.Exists(Path.Combine(sptRoot, "SPT", "user")) ||
               Directory.Exists(Path.Combine(sptRoot, "SPT", "SPT_Data"))
                ? "SPT"
                : "SPT_Runtime");
        ModRoot = Path.Combine(sptRoot, runtimeSub, "user", "mods", "CustomItemsFramework");
        EnsureDirs();
    }

    public void EnsureDirs()
    {
        Directory.CreateDirectory(ConfigDir);
        Directory.CreateDirectory(ItemsDir);
        foreach (var cat in new[] { "medical", "surgery", "injectors", "drugs", "food", "drinks", "weapon_mods", "ammo", "containers", "armor", "tactical", "other" })
            Directory.CreateDirectory(Path.Combine(ItemsDir, cat));
        foreach (var sub in new[] { "icons", "audio", "models", "textures", "trader" })
            Directory.CreateDirectory(Path.Combine(AssetsDir, sub));
        Directory.CreateDirectory(BackupsDir);
    }

    public List<CategoryDefinition> LoadCategories()
    {
        var path = Path.Combine(ConfigDir, "categories.json");
        if (File.Exists(path))
        {
            try
            {
                var loaded = JsonSerializer.Deserialize<List<CategoryDefinition>>(File.ReadAllText(path), JsonOpts) ?? DefaultCategories();
                if (!loaded.Any(c => c.Key.Equals("containers", StringComparison.OrdinalIgnoreCase)))
                {
                    loaded.Add(new CategoryDefinition { Key = "containers", DisplayName = "容器 / 箱子 / 背包", DefaultCloneTpl = "59fb042886f7746c5005a7b2" });
                    File.WriteAllText(path, JsonSerializer.Serialize(loaded, JsonOpts));
                }
                if (!loaded.Any(c => c.Key.Equals("armor", StringComparison.OrdinalIgnoreCase)))
                {
                    loaded.Add(new CategoryDefinition { Key = "armor", DisplayName = "头盔 / 护甲 / 防弹插板", DefaultCloneTpl = "5aa7e276e5b5b000171d0647" });
                    File.WriteAllText(path, JsonSerializer.Serialize(loaded, JsonOpts));
                }
                return loaded;
            }
            catch { }
        }
        var defs = DefaultCategories();
        File.WriteAllText(path, JsonSerializer.Serialize(defs, JsonOpts));
        return defs;
    }

    public void SaveCategories(List<CategoryDefinition> categories)
    {
        File.WriteAllText(Path.Combine(ConfigDir, "categories.json"), JsonSerializer.Serialize(categories, JsonOpts));
        foreach (var c in categories)
            if (!string.IsNullOrWhiteSpace(c.Key))
                Directory.CreateDirectory(Path.Combine(ItemsDir, Sanitize(c.Key)));
    }

    public List<CustomItemDefinition> LoadAllItems()
    {
        var list = new List<CustomItemDefinition>();
        LastLoadErrors.Clear();
        if (!Directory.Exists(ItemsDir))
        {
            LastLoadErrors.Add($"items 目录不存在: {ItemsDir}");
            return list;
        }
        foreach (var f in Directory.EnumerateFiles(ItemsDir, "*.json", SearchOption.AllDirectories))
        {
            try
            {
                using var fs = new FileStream(f, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                using var sr = new StreamReader(fs, System.Text.Encoding.UTF8, detectEncodingFromByteOrderMarks: true);
                var item = JsonSerializer.Deserialize<CustomItemDefinition>(sr.ReadToEnd(), JsonOpts);
                if (item != null && !string.IsNullOrWhiteSpace(item.Id))
                {
                    item.Id = item.Id.Trim().ToLowerInvariant();
                    list.Add(item);
                }
                else
                {
                    LastLoadErrors.Add($"空或缺少 Id: {Path.GetFileName(f)}");
                }
            }
            catch (Exception ex)
            {
                LastLoadErrors.Add($"{Path.GetFileName(f)}: {ex.GetType().Name}: {ex.Message}");
            }
        }
        return list.OrderBy(i => i.Category).ThenBy(i => i.InternalName).ToList();
    }

    public (bool ok, List<ValidationIssue> issues) SaveItem(CustomItemDefinition item, bool isNew)
    {
        item.Id = string.IsNullOrWhiteSpace(item.Id) ? ItemValidator.GenerateMongoId() : item.Id.Trim().ToLowerInvariant();
        item.Category = string.IsNullOrWhiteSpace(item.Category) ? "other" : Sanitize(item.Category);
        item.UpdatedAtUtc = DateTime.UtcNow;

        var existing = LoadAllItems();
        var otherIds = existing
            .Where(x => isNew || !x.Id.Equals(item.Id, StringComparison.OrdinalIgnoreCase))
            .Select(x => x.Id.ToLowerInvariant())
            .ToHashSet();

        var issues = ItemValidator.Validate(item, rel => File.Exists(GetAssetFullPath(rel)), otherIds);
        if (issues.Any(i => i.Severity == "Error"))
            return (false, issues);

        var oldFile = Directory.EnumerateFiles(ItemsDir, $"{item.Id}.json", SearchOption.AllDirectories).FirstOrDefault();
        if (oldFile != null)
        {
            File.Copy(oldFile, Path.Combine(BackupsDir, $"{item.Id}_{DateTime.Now:yyyyMMdd_HHmmss}.json"), true);
            var target = Path.Combine(ItemsDir, item.Category, $"{item.Id}.json");
            if (!string.Equals(oldFile, target, StringComparison.OrdinalIgnoreCase))
                File.Delete(oldFile);
        }

        var dir = Path.Combine(ItemsDir, item.Category);
        Directory.CreateDirectory(dir);
        File.WriteAllText(Path.Combine(dir, $"{item.Id}.json"), JsonSerializer.Serialize(item, JsonOpts));
        return (true, issues);
    }

    public bool DeleteItem(string id)
    {
        var f = Directory.EnumerateFiles(ItemsDir, $"{id.Trim().ToLowerInvariant()}.json", SearchOption.AllDirectories).FirstOrDefault();
        if (f == null) return false;
        File.Copy(f, Path.Combine(BackupsDir, $"{id}_deleted_{DateTime.Now:yyyyMMdd_HHmmss}.json"), true);
        File.Delete(f);
        return true;
    }

    public int ImportItemsFromJson(string json)
    {
        int count = 0;
        if (json.TrimStart().StartsWith('['))
        {
            var list = JsonSerializer.Deserialize<List<CustomItemDefinition>>(json, JsonOpts) ?? new();
            foreach (var it in list) if (SaveItem(it, false).ok) count++;
        }
        else
        {
            var single = JsonSerializer.Deserialize<CustomItemDefinition>(json, JsonOpts);
            if (single != null && SaveItem(single, false).ok) count++;
        }
        return count;
    }

    public string ExportJson(CustomItemDefinition? single = null) =>
        single != null ? JsonSerializer.Serialize(single, JsonOpts) : JsonSerializer.Serialize(LoadAllItems(), JsonOpts);

    /// <summary>
    /// Exports one or more items along with all referenced external assets (models, textures, audio)
    /// into a single shareable .zip package preserving exact CustomItemsFramework folder layout.
    /// </summary>
    public (int itemCount, int assetCount) ExportPackageZip(string zipPath, IEnumerable<CustomItemDefinition> items)
    {
        var list = items.ToList();
        var assetRels = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        if (File.Exists(zipPath)) File.Delete(zipPath);
        using var zip = ZipFile.Open(zipPath, ZipArchiveMode.Create);

        foreach (var item in list)
        {
            var cat = string.IsNullOrWhiteSpace(item.Category) ? "other" : Sanitize(item.Category);
            var entryPath = $"items/{cat}/{item.Id}.json";
            var entry = zip.CreateEntry(entryPath, CompressionLevel.Optimal);
            using (var sw = new StreamWriter(entry.Open()))
                sw.Write(JsonSerializer.Serialize(item, JsonOpts));

            CollectSlotAssets(assetRels, item.Models.StashModel);
            CollectSlotAssets(assetRels, item.Models.FirstPersonModel);
            CollectSlotAssets(assetRels, item.Models.ThirdPersonModel);
            CollectSlotAssets(assetRels, item.Models.DroppedModel);

            if (item.Audio?.Clips != null)
            {
                foreach (var cl in item.Audio.Clips)
                {
                    if (!string.IsNullOrWhiteSpace(cl.AudioPath))
                        assetRels.Add($"audio/{cl.AudioPath.Replace('\\', '/').TrimStart('/')}");
                }
            }
        }

        int assetsAdded = 0;
        foreach (var rel in assetRels)
        {
            var full = GetAssetFullPath(rel);
            if (!File.Exists(full)) continue;
            zip.CreateEntryFromFile(full, $"assets/{rel}", CompressionLevel.Optimal);
            assetsAdded++;
        }

        return (list.Count, assetsAdded);
    }

    /// <summary>
    /// Imports a shareable .zip item package, safely extracting items/ and assets/ into the exact mod directories.
    /// </summary>
    public (int itemCount, int assetCount) ImportPackageZip(string zipPath)
    {
        int itemsImported = 0;
        int assetsImported = 0;

        using var zip = ZipFile.OpenRead(zipPath);
        foreach (var entry in zip.Entries)
        {
            if (string.IsNullOrEmpty(entry.Name)) continue; // directory entry
            var norm = entry.FullName.Replace('\\', '/').TrimStart('/');
            if (norm.Contains("..")) continue; // path traversal guard

            // Support packages that have either "items/..." or "<rootFolder>/items/..."
            int itemsIdx = norm.IndexOf("items/", StringComparison.OrdinalIgnoreCase);
            int assetsIdx = norm.IndexOf("assets/", StringComparison.OrdinalIgnoreCase);

            if (itemsIdx >= 0 && norm.EndsWith(".json", StringComparison.OrdinalIgnoreCase))
            {
                using var sr = new StreamReader(entry.Open());
                var json = sr.ReadToEnd();
                var item = JsonSerializer.Deserialize<CustomItemDefinition>(json, JsonOpts);
                if (item != null && SaveItem(item, isNew: false).ok)
                    itemsImported++;
            }
            else if (assetsIdx >= 0)
            {
                var relUnderAssets = norm[(assetsIdx + "assets/".Length)..];
                if (string.IsNullOrWhiteSpace(relUnderAssets)) continue;
                var dest = Path.GetFullPath(Path.Combine(AssetsDir, relUnderAssets.Replace('/', Path.DirectorySeparatorChar)));
                if (!dest.StartsWith(Path.GetFullPath(AssetsDir), StringComparison.OrdinalIgnoreCase)) continue;

                Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
                using var inStream = entry.Open();
                using var outStream = File.Create(dest);
                inStream.CopyTo(outStream);
                assetsImported++;
            }
            else if (norm.EndsWith(".json", StringComparison.OrdinalIgnoreCase) && !norm.Contains('/'))
            {
                // Root-level standalone item JSON inside a zip
                using var sr = new StreamReader(entry.Open());
                var item = JsonSerializer.Deserialize<CustomItemDefinition>(sr.ReadToEnd(), JsonOpts);
                if (item != null && SaveItem(item, isNew: false).ok)
                    itemsImported++;
            }
        }

        return (itemsImported, assetsImported);
    }

    private static void CollectSlotAssets(HashSet<string> set, ModelSlotConfig? slot)
    {
        if (slot == null || string.Equals(slot.SourceType, "None", StringComparison.OrdinalIgnoreCase)) return;
        if (!string.IsNullOrWhiteSpace(slot.ModelPath))
            set.Add($"models/{slot.ModelPath.Replace('\\', '/').TrimStart('/')}");
        if (!string.IsNullOrWhiteSpace(slot.TexturePath))
            set.Add($"textures/{slot.TexturePath.Replace('\\', '/').TrimStart('/')}");
    }

    public List<string> ListAssets(string subFolder)
    {
        var d = Path.Combine(AssetsDir, subFolder);
        if (!Directory.Exists(d)) return new();
        return Directory.EnumerateFiles(d, "*", SearchOption.AllDirectories)
            .Select(f => Path.GetRelativePath(d, f).Replace('\\', '/'))
            .OrderBy(x => x).ToList();
    }

    public string ImportAssetFile(string subFolder, string sourceFile, string? overrideFileName = null)
    {
        var dir = Path.Combine(AssetsDir, Sanitize(subFolder));
        Directory.CreateDirectory(dir);
        var name = overrideFileName ?? Path.GetFileName(sourceFile);
        var dest = Path.Combine(dir, name);
        if (!string.Equals(Path.GetFullPath(sourceFile), Path.GetFullPath(dest), StringComparison.OrdinalIgnoreCase))
            File.Copy(sourceFile, dest, true);
        return name;
    }

    public string GetAssetFullPath(string relativeUnderAssets) =>
        Path.Combine(AssetsDir, relativeUnderAssets.Replace('/', Path.DirectorySeparatorChar).TrimStart(Path.DirectorySeparatorChar));

    private static List<CategoryDefinition> DefaultCategories() => new()
    {
        new() { Key = "medical", DisplayName = "医疗急救", DefaultCloneTpl = "60098ad7c2240c0fe85c570a" },
        new() { Key = "surgery", DisplayName = "手术用品", DefaultCloneTpl = "5d02778e86f774203e7dedbe" },
        new() { Key = "injectors", DisplayName = "注射器 / 针剂", DefaultCloneTpl = "544fb3f34bdc2d03748b456a" },
        new() { Key = "drugs", DisplayName = "药品 / 止痛药", DefaultCloneTpl = "544fb37f4bdc2dee738b4567" },
        new() { Key = "food", DisplayName = "食物", DefaultCloneTpl = "544fb62a4bdc2dfb738b4568" },
        new() { Key = "drinks", DisplayName = "饮料", DefaultCloneTpl = "5448fee04bdc2dbc018b4567" },
        new() { Key = "weapon_mods", DisplayName = "枪械配件", DefaultCloneTpl = "55d4887d4bdc2d962f8b4570" },
        new() { Key = "ammo", DisplayName = "弹药 / 子弹", DefaultCloneTpl = "54527a984bdc2d4e668b4567" },
        new() { Key = "containers", DisplayName = "容器 / 箱子 / 背包", DefaultCloneTpl = "59fb042886f7746c5005a7b2" },
        new() { Key = "armor", DisplayName = "头盔 / 护甲 / 防弹插板", DefaultCloneTpl = "5aa7e276e5b5b000171d0647" }
    };

    private static string Sanitize(string s) =>
        new string(s.Trim().ToLowerInvariant().Where(c => char.IsLetterOrDigit(c) || c == '_' || c == '-').ToArray());
}

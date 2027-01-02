using System.IO;
using System.IO.Compression;
using System.Text.Json;
using System.Text.RegularExpressions;
using CustomItems.Shared.IO;
using CustomItems.Shared.Models;
using CustomItems.Shared.Validation;

namespace CustomItems.Editor;

/// <summary>
/// Pure local file repository for offline desktop management (no web server needed).
/// Uses atomic file writes, strict path traversal guards, and two-phase transactional ZIP import.
/// </summary>
public sealed class LocalModStore
{
    public const int MaxZipEntries = 500;
    public const long MaxZipSingleFileBytes = 128L * 1024 * 1024;   // 128 MB
    public const long MaxZipTotalBytes = 512L * 1024 * 1024;        // 512 MB
    public const long MaxZipJsonFileBytes = 2L * 1024 * 1024;       // 2 MB

    private static readonly JsonSerializerOptions JsonOpts = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true,
        AllowTrailingCommas = true,
        ReadCommentHandling = JsonCommentHandling.Skip
    };

    public List<string> LastLoadErrors { get; } = new();

    public string SptRoot { get; }
    public string SptRuntimeDir { get; }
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
                : "SPT");
        SptRuntimeDir = Path.Combine(sptRoot, runtimeSub);
        ModRoot = Path.Combine(SptRuntimeDir, "user", "mods", "CustomItemsFramework");
        EnsureDirs();
    }

    public void EnsureDirs()
    {
        Directory.CreateDirectory(ConfigDir);
        Directory.CreateDirectory(ItemsDir);
        foreach (var cat in new[] { "medical", "surgery", "injectors", "drugs", "food", "drinks", "weapon_mods", "ammo", "containers", "armor_plates", "armor", "tactical", "other" })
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
            catch { }
        }
        var defs = CategoryDefinition.CreateDefaults();
        AtomicFileHelper.WriteAllTextAtomic(path, JsonSerializer.Serialize(defs, JsonOpts));
        return defs;
    }

    public void SaveCategories(List<CategoryDefinition> categories)
    {
        AtomicFileHelper.WriteAllTextAtomic(Path.Combine(ConfigDir, "categories.json"), JsonSerializer.Serialize(categories, JsonOpts));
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

    public (bool ok, List<ValidationIssue> issues) SaveItem(
        CustomItemDefinition item,
        bool isNew,
        ISet<string>? reservedIds = null)
    {
        item.Id = string.IsNullOrWhiteSpace(item.Id) ? ItemValidator.GenerateUniqueMongoId(reservedIds) : item.Id.Trim().ToLowerInvariant();
        item.Category = string.IsNullOrWhiteSpace(item.Category) ? "other" : Sanitize(item.Category);
        item.UpdatedAtUtc = DateTime.UtcNow;

        var existing = LoadAllItems();
        var otherIds = existing
            .Where(x => isNew || !x.Id.Equals(item.Id, StringComparison.OrdinalIgnoreCase))
            .Select(x => x.Id.ToLowerInvariant())
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        var issues = ItemValidator.Validate(item, rel => AssetExists(rel), otherIds, reservedIds);
        if (issues.Any(i => i.Severity == "Error"))
            return (false, issues);

        var dir = Path.Combine(ItemsDir, item.Category);
        Directory.CreateDirectory(dir);
        var target = Path.Combine(dir, $"{item.Id}.json");

        var oldFile = FindItemFile(item.Id);
        if (oldFile != null)
        {
            File.Copy(oldFile, Path.Combine(BackupsDir, $"{item.Id}_{DateTime.Now:yyyyMMdd_HHmmss}.json"), true);
        }

        // Write atomically first, then remove old category file if moved
        AtomicFileHelper.WriteAllTextAtomic(target, JsonSerializer.Serialize(item, JsonOpts));

        if (oldFile != null && !string.Equals(oldFile, target, StringComparison.OrdinalIgnoreCase))
        {
            try { File.Delete(oldFile); } catch { }
        }

        return (true, issues);
    }

    public bool DeleteItem(string id)
    {
        var f = FindItemFile(id);
        if (f == null) return false;
        File.Copy(f, Path.Combine(BackupsDir, $"{id}_deleted_{DateTime.Now:yyyyMMdd_HHmmss}.json"), true);
        File.Delete(f);
        return true;
    }

    /// <summary>
    /// Pure read-only scan of local SPT profiles to warn users before deleting/disabling an item
    /// that is still present in a player's stash or equipment. NEVER writes to any profile file.
    /// </summary>
    public List<(string ProfileFile, int Count)> ScanProfilesHoldingItem(string itemId, IEnumerable<string>? derivedIds = null)
    {
        var results = new List<(string, int)>();
        var profilesDir = Path.Combine(SptRuntimeDir, "user", "profiles");
        if (!Directory.Exists(profilesDir) || !ItemValidator.IsValidMongoId(itemId))
            return results;

        var targets = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { itemId.Trim() };
        if (derivedIds != null)
        {
            foreach (var d in derivedIds)
                if (ItemValidator.IsValidMongoId(d)) targets.Add(d.Trim());
        }

        var pattern = string.Join("|", targets.Select(Regex.Escape));
        var regex = new Regex($"\"_tpl\"\\s*:\\s*\"({pattern})\"", RegexOptions.IgnoreCase | RegexOptions.Compiled);

        foreach (var file in Directory.EnumerateFiles(profilesDir, "*.json", SearchOption.TopDirectoryOnly))
        {
            try
            {
                using var fs = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                using var sr = new StreamReader(fs);
                var text = sr.ReadToEnd();
                var matches = regex.Matches(text);
                if (matches.Count > 0)
                    results.Add((Path.GetFileName(file), matches.Count));
            }
            catch { }
        }
        return results;
    }

    public int ImportItemsFromJson(string json, ISet<string>? reservedIds = null)
    {
        int count = 0;
        var clean = json.TrimStart('\uFEFF').TrimStart();
        if (clean.StartsWith('['))
        {
            var list = JsonSerializer.Deserialize<List<CustomItemDefinition>>(clean, JsonOpts) ?? new();
            foreach (var it in list) if (SaveItem(it, false, reservedIds).ok) count++;
        }
        else
        {
            var single = JsonSerializer.Deserialize<CustomItemDefinition>(clean, JsonOpts);
            if (single != null && SaveItem(single, false, reservedIds).ok) count++;
        }
        return count;
    }

    public string ExportJson(CustomItemDefinition? single = null) =>
        single != null ? JsonSerializer.Serialize(single, JsonOpts) : JsonSerializer.Serialize(LoadAllItems(), JsonOpts);

    /// <summary>
    /// Exports one or more items along with ALL referenced external assets (icons, models, textures, audio)
    /// into a single shareable .zip package written atomically via temp file.
    /// </summary>
    public (int itemCount, int assetCount) ExportPackageZip(string zipPath, IEnumerable<CustomItemDefinition> items)
    {
        var list = items.ToList();
        var assetRels = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var tmpZip = $"{zipPath}.{Environment.ProcessId}.{Guid.NewGuid():N}.tmp";

        try
        {
            int assetsAdded = 0;
            using (var zip = ZipFile.Open(tmpZip, ZipArchiveMode.Create))
            {
                foreach (var item in list)
                {
                    var cat = string.IsNullOrWhiteSpace(item.Category) ? "other" : Sanitize(item.Category);
                    var entryPath = $"items/{cat}/{item.Id}.json";
                    var entry = zip.CreateEntry(entryPath, CompressionLevel.Optimal);
                    using (var sw = new StreamWriter(entry.Open()))
                        sw.Write(JsonSerializer.Serialize(item, JsonOpts));

                    if (!string.IsNullOrWhiteSpace(item.CustomIconPath))
                        assetRels.Add($"icons/{item.CustomIconPath.Replace('\\', '/').TrimStart('/')}");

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

                foreach (var rel in assetRels.OrderBy(r => r, StringComparer.OrdinalIgnoreCase))
                {
                    var full = ResolveSafeAssetPath(rel);
                    if (full == null || !File.Exists(full)) continue;
                    zip.CreateEntryFromFile(full, $"assets/{rel}", CompressionLevel.Optimal);
                    assetsAdded++;
                }
            }

            File.Move(tmpZip, zipPath, overwrite: true);
            return (list.Count, assetsAdded);
        }
        catch
        {
            try { if (File.Exists(tmpZip)) File.Delete(tmpZip); } catch { }
            throw;
        }
    }

    /// <summary>
    /// Two-phase transactional ZIP import with Zip-Bomb limits, strict path-traversal guards,
    /// asset folder/extension allowlists, pre-commit validation, and automatic backup of overwritten files.
    /// Any failure leaves existing items/ and assets/ 100% untouched.
    /// </summary>
    public (int itemCount, int assetCount) ImportPackageZip(string zipPath, ISet<string>? reservedIds = null)
    {
        var stagingRoot = Path.Combine(Path.GetTempPath(), $"cif_zip_stage_{Environment.ProcessId}_{Guid.NewGuid():N}");
        var stagingAssets = Path.Combine(stagingRoot, "assets");
        Directory.CreateDirectory(stagingAssets);

        try
        {
            var stagedItems = new List<CustomItemDefinition>();
            var stagedAssetRelPaths = new List<string>();
            long totalExtractedBytes = 0;

            // Phase 1: Safe bounded extraction & full JSON validation inside isolated staging directory
            using (var zip = ZipFile.OpenRead(zipPath))
            {
                if (zip.Entries.Count > MaxZipEntries)
                    throw new InvalidDataException($"压缩包条目数 ({zip.Entries.Count}) 超过安全上限 ({MaxZipEntries})，已拒绝导入。");

                foreach (var entry in zip.Entries)
                {
                    if (string.IsNullOrEmpty(entry.Name)) continue; // directory entry
                    var norm = entry.FullName.Replace('\\', '/').TrimStart('/');
                    if (norm.Contains("..") || norm.Contains(':'))
                        throw new InvalidDataException($"检测到非法路径穿越条目: {entry.FullName}");

                    int itemsIdx = norm.IndexOf("items/", StringComparison.OrdinalIgnoreCase);
                    int assetsIdx = norm.IndexOf("assets/", StringComparison.OrdinalIgnoreCase);

                    if ((itemsIdx >= 0 && norm.EndsWith(".json", StringComparison.OrdinalIgnoreCase)) ||
                        (norm.EndsWith(".json", StringComparison.OrdinalIgnoreCase) && !norm.Contains('/')))
                    {
                        var jsonBytes = ReadEntryBounded(entry, MaxZipJsonFileBytes, ref totalExtractedBytes);
                        var jsonText = System.Text.Encoding.UTF8.GetString(jsonBytes).TrimStart('\uFEFF');
                        var item = JsonSerializer.Deserialize<CustomItemDefinition>(jsonText, JsonOpts)
                                   ?? throw new InvalidDataException($"压缩包内 JSON 反序列化为空: {entry.FullName}");
                        item.Id = string.IsNullOrWhiteSpace(item.Id)
                            ? ItemValidator.GenerateUniqueMongoId(reservedIds)
                            : item.Id.Trim().ToLowerInvariant();
                        item.Category = string.IsNullOrWhiteSpace(item.Category) ? "other" : Sanitize(item.Category);
                        stagedItems.Add(item);
                    }
                    else if (assetsIdx >= 0)
                    {
                        var relUnderAssets = norm[(assetsIdx + "assets/".Length)..].TrimStart('/');
                        if (string.IsNullOrWhiteSpace(relUnderAssets)) continue;

                        var firstSlash = relUnderAssets.IndexOf('/');
                        if (firstSlash <= 0)
                            throw new InvalidDataException($"资源文件必须位于允许的子目录下 (icons/audio/models/textures): {entry.FullName}");

                        var subFolder = relUnderAssets[..firstSlash];
                        if (!AtomicFileHelper.IsAllowedAssetFolder(subFolder))
                            throw new InvalidDataException($"不允许的资源子目录 '{subFolder}': {entry.FullName}");

                        if (!AtomicFileHelper.IsAllowedAssetFile(subFolder, entry.Name))
                            throw new InvalidDataException($"不允许的资源文件类型 '{Path.GetExtension(entry.Name)}': {entry.FullName}");

                        var stageDest = AtomicFileHelper.ResolveSafeSubPath(stagingAssets, relUnderAssets)
                                        ?? throw new InvalidDataException($"非法资源路径: {entry.FullName}");

                        // Also pre-validate final destination inside AssetsDir
                        if (AtomicFileHelper.ResolveSafeSubPath(AssetsDir, relUnderAssets) == null)
                            throw new InvalidDataException($"目标资源路径越界: {entry.FullName}");

                        var bytes = ReadEntryBounded(entry, MaxZipSingleFileBytes, ref totalExtractedBytes);
                        AtomicFileHelper.WriteAllBytesAtomic(stageDest, bytes);
                        stagedAssetRelPaths.Add(relUnderAssets);
                    }
                }
            }

            if (stagedItems.Count == 0 && stagedAssetRelPaths.Count == 0)
                throw new InvalidDataException("压缩包中未发现任何有效的 items/*.json 或 assets/* 文件。");

            // Validate all staged items BEFORE committing any file to production directories
            var existingItems = LoadAllItems();
            var stagedIdSet = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var item in stagedItems)
            {
                if (!stagedIdSet.Add(item.Id))
                    throw new InvalidDataException($"压缩包内包含重复物品 ID: {item.Id}");

                bool CombinedAssetExists(string rel)
                {
                    var st = AtomicFileHelper.ResolveSafeSubPath(stagingAssets, rel);
                    if (st != null && File.Exists(st)) return true;
                    return AssetExists(rel);
                }

                var otherIds = existingItems
                    .Where(x => !x.Id.Equals(item.Id, StringComparison.OrdinalIgnoreCase))
                    .Select(x => x.Id.ToLowerInvariant())
                    .ToHashSet(StringComparer.OrdinalIgnoreCase);

                var issues = ItemValidator.Validate(item, CombinedAssetExists, otherIds, reservedIds);
                var errors = issues.Where(i => i.Severity == "Error").ToList();
                if (errors.Count > 0)
                    throw new InvalidDataException($"物品 {item.Id} 校验失败: {errors[0].Message}");
            }

            // Phase 2: Commit staged assets first (backing up overwritten assets with different content), then items
            var assetBackupRoot = Path.Combine(BackupsDir, $"zip_import_{DateTime.Now:yyyyMMdd_HHmmss}");
            int assetsImported = 0;
            foreach (var rel in stagedAssetRelPaths)
            {
                var src = AtomicFileHelper.ResolveSafeSubPath(stagingAssets, rel)!;
                var dst = AtomicFileHelper.ResolveSafeSubPath(AssetsDir, rel)!;
                var bytes = File.ReadAllBytes(src);

                if (File.Exists(dst))
                {
                    var oldHash = ItemValidator.ComputeSha256Hex(File.ReadAllBytes(dst));
                    var newHash = ItemValidator.ComputeSha256Hex(bytes);
                    if (!string.Equals(oldHash, newHash, StringComparison.OrdinalIgnoreCase))
                    {
                        var bakDest = AtomicFileHelper.ResolveSafeSubPath(assetBackupRoot, rel);
                        if (bakDest != null)
                        {
                            Directory.CreateDirectory(Path.GetDirectoryName(bakDest)!);
                            File.Copy(dst, bakDest, true);
                        }
                    }
                }

                AtomicFileHelper.WriteAllBytesAtomic(dst, bytes);
                assetsImported++;
            }

            int itemsImported = 0;
            foreach (var item in stagedItems)
            {
                if (SaveItem(item, isNew: false, reservedIds).ok)
                    itemsImported++;
            }

            return (itemsImported, assetsImported);
        }
        finally
        {
            try { if (Directory.Exists(stagingRoot)) Directory.Delete(stagingRoot, recursive: true); } catch { }
        }
    }

    private static byte[] ReadEntryBounded(ZipArchiveEntry entry, long maxSingleFileBytes, ref long totalExtractedBytes)
    {
        if (entry.Length > maxSingleFileBytes)
            throw new InvalidDataException($"压缩包条目 '{entry.FullName}' 声明大小 ({entry.Length}B) 超过单文件上限 ({maxSingleFileBytes}B)。");

        using var inStream = entry.Open();
        using var ms = new MemoryStream();
        var buffer = new byte[64 * 1024];
        long entryBytes = 0;
        while (true)
        {
            int read = inStream.Read(buffer, 0, buffer.Length);
            if (read == 0) break;
            entryBytes += read;
            totalExtractedBytes += read;
            if (entryBytes > maxSingleFileBytes)
                throw new InvalidDataException($"压缩包条目 '{entry.FullName}' 解压后超过单文件安全上限，疑似压缩炸弹已中止。");
            if (totalExtractedBytes > MaxZipTotalBytes)
                throw new InvalidDataException($"压缩包总解压大小超过安全上限 ({MaxZipTotalBytes / (1024 * 1024)} MB)，疑似压缩炸弹已中止。");
            ms.Write(buffer, 0, read);
        }
        return ms.ToArray();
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
        var d = Path.Combine(AssetsDir, Sanitize(subFolder));
        if (!Directory.Exists(d)) return new();
        return Directory.EnumerateFiles(d, "*", SearchOption.AllDirectories)
            .Select(f => Path.GetRelativePath(d, f).Replace('\\', '/'))
            .OrderBy(x => x).ToList();
    }

    public string ImportAssetFile(string subFolder, string sourceFile, string? overrideFileName = null)
    {
        var safeFolder = Sanitize(subFolder);
        var name = overrideFileName ?? Path.GetFileName(sourceFile);
        if (!AtomicFileHelper.IsAllowedAssetFile(safeFolder, name))
            throw new InvalidOperationException($"不支持的文件类型: {Path.GetExtension(name)}");

        var dir = Path.Combine(AssetsDir, safeFolder);
        Directory.CreateDirectory(dir);
        var dest = Path.Combine(dir, name);
        if (!string.Equals(Path.GetFullPath(sourceFile), Path.GetFullPath(dest), StringComparison.OrdinalIgnoreCase))
            AtomicFileHelper.WriteAllBytesAtomic(dest, File.ReadAllBytes(sourceFile));
        return name;
    }

    public AkameKagaTraderConfig LoadTraderConfig()
    {
        var path = Path.Combine(ConfigDir, "trader_config.json");
        if (!File.Exists(path))
        {
            var def = new AkameKagaTraderConfig();
            SaveTraderConfig(def);
            return def;
        }
        try
        {
            return JsonSerializer.Deserialize<AkameKagaTraderConfig>(File.ReadAllText(path), JsonOpts) ?? new AkameKagaTraderConfig();
        }
        catch
        {
            return new AkameKagaTraderConfig();
        }
    }

    public void SaveTraderConfig(AkameKagaTraderConfig cfg)
    {
        Directory.CreateDirectory(ConfigDir);
        var path = Path.Combine(ConfigDir, "trader_config.json");
        AtomicFileHelper.WriteAllTextAtomic(path, JsonSerializer.Serialize(cfg, JsonOpts));
    }

    public bool AssetExists(string relativeUnderAssets)
    {
        var full = ResolveSafeAssetPath(relativeUnderAssets);
        return full != null && File.Exists(full);
    }

    public string? ResolveSafeAssetPath(string relativeUnderAssets) =>
        AtomicFileHelper.ResolveSafeSubPath(AssetsDir, relativeUnderAssets);

    public string GetAssetFullPath(string relativeUnderAssets) =>
        ResolveSafeAssetPath(relativeUnderAssets)
        ?? Path.Combine(AssetsDir, relativeUnderAssets.Replace('/', Path.DirectorySeparatorChar).TrimStart(Path.DirectorySeparatorChar));

    private string? FindItemFile(string id)
    {
        var norm = (id ?? string.Empty).Trim().ToLowerInvariant();
        if (!ItemValidator.IsValidMongoId(norm) || !Directory.Exists(ItemsDir)) return null;
        var root = Path.GetFullPath(ItemsDir);
        var rootWithSep = root.EndsWith(Path.DirectorySeparatorChar) ? root : root + Path.DirectorySeparatorChar;
        var match = Directory.EnumerateFiles(ItemsDir, $"{norm}.json", SearchOption.AllDirectories).FirstOrDefault();
        if (match == null) return null;
        return Path.GetFullPath(match).StartsWith(rootWithSep, StringComparison.OrdinalIgnoreCase) ? match : null;
    }

    private static string Sanitize(string s) =>
        new string(s.Trim().ToLowerInvariant().Where(c => char.IsLetterOrDigit(c) || c == '_' || c == '-').ToArray());
}

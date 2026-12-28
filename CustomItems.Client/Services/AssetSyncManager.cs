using System.Collections.Concurrent;
using System.Net.Http;
using System.Reflection;
using System.Text.Json;
using BepInEx.Logging;
using CustomItems.Shared.Models;
using CustomItems.Shared.Validation;
using SPTushonka.Common.Http;

namespace CustomItems.Client.Services;

public sealed class AssetSyncManager
{
    private static readonly JsonSerializerOptions JsonOpts = new()
    {
        PropertyNameCaseInsensitive = true
    };

    // Short timeout for manifest JSON; longer timeout for large 3D model / audio asset downloads
    private static readonly HttpClient PlainHttp = new(new HttpClientHandler
    {
        ServerCertificateCustomValidationCallback = (_, _, _, _) => true
    })
    {
        Timeout = TimeSpan.FromSeconds(10)
    };

    private static readonly HttpClient AssetDownloadHttp = new(new HttpClientHandler
    {
        ServerCertificateCustomValidationCallback = (_, _, _, _) => true
    })
    {
        Timeout = TimeSpan.FromSeconds(120)
    };

    private readonly ManualLogSource _log;
    private DateTime _lastSyncAttemptUtc = DateTime.MinValue;
    private bool _hasSyncedSuccessfully;

    public string CacheRoot { get; }
    public ClientManifest CurrentManifest { get; private set; } = new();
    public ConcurrentDictionary<string, ClientItemEntry> ItemsByTpl { get; } = new(StringComparer.OrdinalIgnoreCase);

    public AssetSyncManager(ManualLogSource log)
    {
        _log = log;
        var asmDir = Path.GetDirectoryName(Assembly.GetExecutingAssembly().Location) ?? AppContext.BaseDirectory;
        CacheRoot = Path.Combine(asmDir, "cache");
        Directory.CreateDirectory(CacheRoot);
    }

    private static string ResolveServerBaseUrl()
    {
        var host = RequestHandler.Host;
        if (!string.IsNullOrWhiteSpace(host))
            return host.TrimEnd('/');
        return "https://127.0.0.1:6969";
    }

    public bool SyncFromServer()
    {
        _lastSyncAttemptUtc = DateTime.UtcNow;
        try
        {
            var baseUrl = ResolveServerBaseUrl();
            var json = PlainHttp.GetStringAsync($"{baseUrl}/custom-items/api/manifest").GetAwaiter().GetResult();
            if (string.IsNullOrWhiteSpace(json))
            {
                _log.LogWarning("[CustomItems] 服务端未返回物品清单，尝试读取本地缓存清单。");
                return LoadLocalFallbackManifest();
            }

            var manifest = JsonSerializer.Deserialize<ClientManifest>(json, JsonOpts);
            if (manifest == null)
            {
                _log.LogError("[CustomItems] 解析服务端清单失败。");
                return LoadLocalFallbackManifest();
            }

            ApplyManifest(manifest);
            File.WriteAllText(Path.Combine(CacheRoot, "manifest.json"), json);

            int downloaded = 0;
            foreach (var asset in manifest.Assets)
            {
                var localPath = GetCachedAssetPath(asset.RelativePath);
                if (localPath == null) continue;

                bool needDownload = true;
                if (File.Exists(localPath))
                {
                    var existingHash = ItemValidator.ComputeSha256Hex(File.ReadAllBytes(localPath));
                    if (string.Equals(existingHash, asset.Sha256, StringComparison.OrdinalIgnoreCase))
                        needDownload = false;
                }

                if (needDownload)
                {
                    try
                    {
                        var encoded = Uri.EscapeDataString(asset.RelativePath).Replace("%2F", "/");
                        var bytes = AssetDownloadHttp.GetByteArrayAsync($"{baseUrl}/custom-items/api/asset/{encoded}").GetAwaiter().GetResult();
                        if (bytes is { Length: > 0 })
                        {
                            Directory.CreateDirectory(Path.GetDirectoryName(localPath)!);
                            File.WriteAllBytes(localPath, bytes);
                            downloaded++;
                        }
                    }
                    catch (Exception ex)
                    {
                        _log.LogWarning($"[CustomItems] 下载资源失败 ({asset.RelativePath}): {ex.Message}");
                    }
                }
            }

            _hasSyncedSuccessfully = true;
            _log.LogInfo($"[CustomItems] 清单同步完成：{manifest.Items.Count} 个自定义物品，{manifest.Assets.Count} 个资源（本次更新 {downloaded} 个），Hash={manifest.ManifestHash[..Math.Min(12, manifest.ManifestHash.Length)]}");
            return true;
        }
        catch (Exception ex)
        {
            _log.LogWarning($"[CustomItems] 同步服务端清单异常: {ex.Message}，回退至本地缓存。");
            return LoadLocalFallbackManifest();
        }
    }

    private bool LoadLocalFallbackManifest()
    {
        var fallback = Path.Combine(CacheRoot, "manifest.json");
        if (!File.Exists(fallback)) return false;
        try
        {
            var manifest = JsonSerializer.Deserialize<ClientManifest>(File.ReadAllText(fallback), JsonOpts);
            if (manifest == null) return false;
            ApplyManifest(manifest);
            _log.LogInfo($"[CustomItems] 已从本地缓存加载 {manifest.Items.Count} 个自定义物品。");
            return true;
        }
        catch (Exception ex)
        {
            _log.LogError($"[CustomItems] 读取本地缓存清单失败: {ex.Message}");
            return false;
        }
    }

    private void ApplyManifest(ClientManifest manifest)
    {
        CurrentManifest = manifest;
        ItemsByTpl.Clear();
        foreach (var item in manifest.Items)
        {
            if (!string.IsNullOrWhiteSpace(item.Id))
                ItemsByTpl[item.Id.Trim()] = item;
        }
    }

    public string? GetCachedAssetPath(string relativeUnderAssets)
    {
        if (string.IsNullOrWhiteSpace(relativeUnderAssets)) return null;
        if (Path.IsPathRooted(relativeUnderAssets) || relativeUnderAssets.Contains(':')) return null;

        var clean = relativeUnderAssets.Replace('\\', '/').TrimStart('/');
        if (string.IsNullOrWhiteSpace(clean) || clean.Contains("..")) return null;

        var assetsRoot = Path.GetFullPath(Path.Combine(CacheRoot, "assets"));
        var assetsRootWithSep = assetsRoot.EndsWith(Path.DirectorySeparatorChar)
            ? assetsRoot
            : assetsRoot + Path.DirectorySeparatorChar;
        var full = Path.GetFullPath(Path.Combine(assetsRoot, clean.Replace('/', Path.DirectorySeparatorChar)));
        if (!full.StartsWith(assetsRootWithSep, StringComparison.OrdinalIgnoreCase))
            return null;

        return full;
    }

    public bool TryGetItem(string? tplId, out ClientItemEntry entry)
    {
        if (!_hasSyncedSuccessfully && ItemsByTpl.IsEmpty && (DateTime.UtcNow - _lastSyncAttemptUtc).TotalSeconds > 10)
        {
            SyncFromServer();
        }
        if (string.IsNullOrWhiteSpace(tplId))
        {
            entry = null!;
            return false;
        }
        return ItemsByTpl.TryGetValue(tplId.Trim(), out entry!);
    }
}

using System.Collections.Concurrent;
using System.Net.Http;
using System.Reflection;
using System.Text.Json;
using BepInEx.Logging;
using CustomItems.Shared.IO;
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
    private readonly object _syncLock = new();
    private DateTime _lastSyncAttemptUtc = DateTime.MinValue;
    private bool _hasSyncedSuccessfully;

    public string CacheRoot { get; }
    public bool HasSyncedSuccessfully => _hasSyncedSuccessfully;
    public ClientManifest CurrentManifest { get; private set; } = new();
    public ConcurrentDictionary<string, ClientItemEntry> ItemsByTpl { get; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Raised when a newer manifest (different ManifestHash) is applied so asset caches can invalidate.</summary>
    public event Action<ClientManifest>? ManifestUpdated;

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
        lock (_syncLock)
        {
            _lastSyncAttemptUtc = DateTime.UtcNow;
            try
            {
                var baseUrl = ResolveServerBaseUrl();
                var json = GetStringWithRetry(PlainHttp, $"{baseUrl}/custom-items/api/manifest", maxRetries: 2);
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

                int downloaded = 0;
                int failed = 0;

                foreach (var asset in manifest.Assets)
                {
                    var localPath = GetCachedAssetPath(asset.RelativePath);
                    if (localPath == null)
                    {
                        _log.LogWarning($"[CustomItems] 跳过非法资源路径: {asset.RelativePath}");
                        continue;
                    }

                    if (FileMatchesHash(localPath, asset.Sha256, asset.SizeBytes))
                        continue;

                    if (DownloadAndVerifyAsset(baseUrl, asset, localPath))
                        downloaded++;
                    else
                        failed++;
                }

                ApplyManifest(manifest);

                // Only persist manifest.json to disk after all referenced assets are verified intact
                if (failed == 0)
                {
                    WriteFileConcurrentSafe(Path.Combine(CacheRoot, "manifest.json"), System.Text.Encoding.UTF8.GetBytes(json), expectedSha256: null);
                    _hasSyncedSuccessfully = true;
                }
                else
                {
                    _hasSyncedSuccessfully = false;
                    _log.LogWarning($"[CustomItems] 有 {failed} 个资源未能完成校验下载，未覆盖本地 manifest.json，将在后续重连时自动补拉。");
                }

                var hashPreview = manifest.ManifestHash.Length > 12 ? manifest.ManifestHash[..12] : manifest.ManifestHash;
                _log.LogInfo($"[CustomItems] 清单同步完成：{manifest.Items.Count} 个自定义物品，{manifest.Assets.Count} 个资源（更新 {downloaded}，失败 {failed}），Hash={hashPreview}");
                return failed == 0;
            }
            catch (Exception ex)
            {
                _hasSyncedSuccessfully = false;
                _log.LogWarning($"[CustomItems] 同步服务端清单异常: {ex.Message}，回退至本地缓存。");
                return LoadLocalFallbackManifest();
            }
        }
    }

    private bool DownloadAndVerifyAsset(string baseUrl, AssetFileEntry asset, string localPath)
    {
        var encoded = Uri.EscapeDataString(asset.RelativePath).Replace("%2F", "/");
        var url = $"{baseUrl}/custom-items/api/asset/{encoded}";

        for (int attempt = 0; attempt <= 2; attempt++)
        {
            if (attempt > 0)
                Thread.Sleep(attempt * 400);

            try
            {
                using var req = new HttpRequestMessage(HttpMethod.Get, url);
                AttachSessionHeaderIfAvailable(req);
                using var resp = AssetDownloadHttp.SendAsync(req).GetAwaiter().GetResult();
                if (!resp.IsSuccessStatusCode)
                {
                    _log.LogWarning($"[CustomItems] 下载资源 HTTP {(int)resp.StatusCode} ({asset.RelativePath}, attempt {attempt + 1})");
                    continue;
                }

                var bytes = resp.Content.ReadAsByteArrayAsync().GetAwaiter().GetResult();
                if (bytes is not { Length: > 0 })
                    continue;

                if (asset.SizeBytes > 0 && bytes.Length != asset.SizeBytes)
                {
                    _log.LogWarning($"[CustomItems] 资源大小不匹配 ({asset.RelativePath}): 期望 {asset.SizeBytes}B，实际 {bytes.Length}B，重试中...");
                    continue;
                }

                if (!string.IsNullOrWhiteSpace(asset.Sha256))
                {
                    var actualHash = ItemValidator.ComputeSha256Hex(bytes);
                    if (!string.Equals(actualHash, asset.Sha256, StringComparison.OrdinalIgnoreCase))
                    {
                        _log.LogWarning($"[CustomItems] 资源 SHA-256 校验失败 ({asset.RelativePath})，拒绝写入损坏文件，重试中...");
                        continue;
                    }
                }

                WriteFileConcurrentSafe(localPath, bytes, asset.Sha256);
                return true;
            }
            catch (Exception ex)
            {
                _log.LogWarning($"[CustomItems] 下载资源异常 ({asset.RelativePath}, attempt {attempt + 1}): {ex.Message}");
            }
        }

        return false;
    }

    private static string? GetStringWithRetry(HttpClient client, string url, int maxRetries)
    {
        for (int attempt = 0; attempt <= maxRetries; attempt++)
        {
            if (attempt > 0) Thread.Sleep(attempt * 300);
            try
            {
                using var req = new HttpRequestMessage(HttpMethod.Get, url);
                AttachSessionHeaderIfAvailable(req);
                using var resp = client.SendAsync(req).GetAwaiter().GetResult();
                if (!resp.IsSuccessStatusCode) continue;
                return resp.Content.ReadAsStringAsync().GetAwaiter().GetResult();
            }
            catch
            {
                if (attempt == maxRetries) throw;
            }
        }
        return null;
    }

    private static void AttachSessionHeaderIfAvailable(HttpRequestMessage req)
    {
        try
        {
            var sid = RequestHandler.SessionId;
            if (!string.IsNullOrWhiteSpace(sid))
                req.Headers.TryAddWithoutValidation("Cookie", $"PHPSESSID={sid}");
        }
        catch { }
    }

    private static bool FileMatchesHash(string localPath, string expectedSha256, long expectedSize)
    {
        if (!File.Exists(localPath)) return false;
        try
        {
            using var fs = new FileStream(localPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            if (expectedSize > 0 && fs.Length != expectedSize) return false;
            if (string.IsNullOrWhiteSpace(expectedSha256)) return fs.Length > 0;
            using var ms = new MemoryStream((int)Math.Min(fs.Length, int.MaxValue));
            fs.CopyTo(ms);
            return string.Equals(ItemValidator.ComputeSha256Hex(ms.ToArray()), expectedSha256, StringComparison.OrdinalIgnoreCase);
        }
        catch
        {
            return false;
        }
    }

    /// <summary>
    /// Atomic write resilient to same-machine multi-process races (e.g. Fika Host + Headless sharing one cache folder).
    /// </summary>
    private static void WriteFileConcurrentSafe(string localPath, byte[] bytes, string? expectedSha256)
    {
        for (int retry = 0; retry < 3; retry++)
        {
            try
            {
                AtomicFileHelper.WriteAllBytesAtomic(localPath, bytes);
                return;
            }
            catch (IOException)
            {
                if (!string.IsNullOrWhiteSpace(expectedSha256) && FileMatchesHash(localPath, expectedSha256, bytes.Length))
                    return;
                Thread.Sleep(80 * (retry + 1));
            }
        }
    }

    private bool LoadLocalFallbackManifest()
    {
        var fallback = Path.Combine(CacheRoot, "manifest.json");
        if (!File.Exists(fallback)) return false;
        try
        {
            using var fs = new FileStream(fallback, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            using var sr = new StreamReader(fs);
            var manifest = JsonSerializer.Deserialize<ClientManifest>(sr.ReadToEnd(), JsonOpts);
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
        var oldHash = CurrentManifest.ManifestHash;
        CurrentManifest = manifest;
        ItemsByTpl.Clear();
        foreach (var item in manifest.Items)
        {
            if (!string.IsNullOrWhiteSpace(item.Id))
                ItemsByTpl[item.Id.Trim()] = item;
        }

        if (!string.Equals(oldHash, manifest.ManifestHash, StringComparison.OrdinalIgnoreCase))
        {
            try { ManifestUpdated?.Invoke(manifest); } catch { }
        }
    }

    public string? GetCachedAssetPath(string relativeUnderAssets)
    {
        var assetsRoot = Path.Combine(CacheRoot, "assets");
        return AtomicFileHelper.ResolveSafeSubPath(assetsRoot, relativeUnderAssets);
    }

    public bool TryGetItem(string? tplId, out ClientItemEntry entry)
    {
        if (!_hasSyncedSuccessfully && (DateTime.UtcNow - _lastSyncAttemptUtc).TotalSeconds > 30)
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

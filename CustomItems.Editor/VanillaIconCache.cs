using System.Collections.Concurrent;
using System.IO;
using System.Net.Http;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace CustomItems.Editor;

/// <summary>
/// Fetches and caches official Tarkov item icons (assets.tarkov.dev / Wiki CDN)
/// into CustomItemsFramework/cache/vanilla_icons/{tpl}.jpg asynchronously.
/// Properly fans out results to ALL concurrent callers requesting the same item icon.
/// </summary>
public sealed class VanillaIconCache
{
    private static readonly HttpClient Http = CreateHttpClient();

    private static HttpClient CreateHttpClient()
    {
        var c = new HttpClient { Timeout = TimeSpan.FromSeconds(10) };
        c.DefaultRequestHeaders.TryAddWithoutValidation("User-Agent", "SPT5-CustomItemsFramework/1.1.5-dev");
        return c;
    }

    private readonly string _cacheDir;
    private readonly ConcurrentDictionary<string, BitmapImage> _memCache = new(StringComparer.OrdinalIgnoreCase);
    private readonly object _pendingLock = new();
    private readonly Dictionary<string, List<Action<ImageSource?>>> _pendingCallbacks = new(StringComparer.OrdinalIgnoreCase);

    public VanillaIconCache(string modRoot)
    {
        _cacheDir = Path.Combine(modRoot, "cache", "vanilla_icons");
        Directory.CreateDirectory(_cacheDir);
    }

    public ImageSource? GetCachedImmediate(string? tplId)
    {
        if (string.IsNullOrWhiteSpace(tplId)) return null;
        var key = tplId.Trim().ToLowerInvariant();
        if (_memCache.TryGetValue(key, out var cached)) return cached;

        foreach (var ext in new[] { ".webp", ".jpg", ".png" })
        {
            var localFile = Path.Combine(_cacheDir, $"{key}{ext}");
            if (!File.Exists(localFile)) continue;
            var bmp = LoadFrozenBitmap(localFile);
            if (bmp != null)
            {
                _memCache[key] = bmp;
                return bmp;
            }
        }
        return null;
    }

    public void RequestIconAsync(string? tplId, Action<ImageSource?> onLoaded)
    {
        if (string.IsNullOrWhiteSpace(tplId)) { onLoaded(null); return; }
        var key = tplId.Trim().ToLowerInvariant();

        var imm = GetCachedImmediate(key);
        if (imm != null) { onLoaded(imm); return; }

        bool startDownload = false;
        lock (_pendingLock)
        {
            if (!_pendingCallbacks.TryGetValue(key, out var list))
            {
                list = new List<Action<ImageSource?>>();
                _pendingCallbacks[key] = list;
                startDownload = true;
            }
            list.Add(onLoaded);
        }

        if (!startDownload) return;

        Task.Run(async () =>
        {
            BitmapImage? bmp = null;
            try
            {
                // tarkov.dev serves all newer EFT items (ballistic plates, new ammo/gear) as .webp;
                // fall back to .jpg for older cached endpoints.
                (byte[] Bytes, string Ext)? downloaded =
                    await TryDownloadImageAsync($"https://assets.tarkov.dev/{key}-icon.webp", ".webp")
                    ?? await TryDownloadImageAsync($"https://assets.tarkov.dev/{key}-grid-image.webp", ".webp")
                    ?? await TryDownloadImageAsync($"https://assets.tarkov.dev/{key}-icon.jpg", ".jpg")
                    ?? await TryDownloadImageAsync($"https://assets.tarkov.dev/{key}-grid-image.jpg", ".jpg");

                if (downloaded is { Bytes.Length: > 100 } dl)
                {
                    var localFile = Path.Combine(_cacheDir, $"{key}{dl.Ext}");
                    var tmpFile = $"{localFile}.{Environment.ProcessId}.{Guid.NewGuid():N}.tmp";
                    await File.WriteAllBytesAsync(tmpFile, dl.Bytes);
                    File.Move(tmpFile, localFile, overwrite: true);
                    bmp = LoadFrozenBitmap(localFile);
                    if (bmp != null) _memCache[key] = bmp;
                }
            }
            catch
            {
                // Do not cache null on transient error so future requests can retry
            }
            finally
            {
                List<Action<ImageSource?>> callbacks;
                lock (_pendingLock)
                {
                    if (_pendingCallbacks.TryGetValue(key, out var list))
                    {
                        callbacks = list;
                        _pendingCallbacks.Remove(key);
                    }
                    else
                    {
                        callbacks = new();
                    }
                }

                if (callbacks.Count > 0)
                {
                    Application.Current?.Dispatcher.BeginInvoke(() =>
                    {
                        foreach (var cb in callbacks)
                        {
                            try { cb(bmp); } catch { }
                        }
                    });
                }
            }
        });
    }

    private static async Task<(byte[] Bytes, string Ext)?> TryDownloadImageAsync(string url, string ext)
    {
        try
        {
            using var resp = await Http.GetAsync(url);
            if (!resp.IsSuccessStatusCode) return null;
            var mediaType = resp.Content.Headers.ContentType?.MediaType;
            if (!string.IsNullOrEmpty(mediaType) && !mediaType.StartsWith("image/", StringComparison.OrdinalIgnoreCase))
                return null;
            var bytes = await resp.Content.ReadAsByteArrayAsync();
            return bytes.Length > 100 ? (bytes, ext) : null;
        }
        catch { return null; }
    }

    private static BitmapImage? LoadFrozenBitmap(string filePath)
    {
        try
        {
            var bmp = new BitmapImage();
            bmp.BeginInit();
            bmp.CacheOption = BitmapCacheOption.OnLoad;
            bmp.UriSource = new Uri(filePath);
            bmp.EndInit();
            bmp.Freeze();
            return bmp;
        }
        catch { return null; }
    }
}

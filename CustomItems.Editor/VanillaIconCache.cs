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
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(10) };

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

        var localFile = Path.Combine(_cacheDir, $"{key}.jpg");
        if (File.Exists(localFile))
        {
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
                var localFile = Path.Combine(_cacheDir, $"{key}.jpg");
                var bytes = await TryDownloadBytesAsync($"https://assets.tarkov.dev/{key}-icon.jpg")
                         ?? await TryDownloadBytesAsync($"https://assets.tarkov.dev/{key}-grid-image.jpg");

                if (bytes is { Length: > 100 })
                {
                    await File.WriteAllBytesAsync(localFile, bytes);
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

    private static async Task<byte[]?> TryDownloadBytesAsync(string url)
    {
        try
        {
            using var resp = await Http.GetAsync(url);
            if (!resp.IsSuccessStatusCode) return null;
            return await resp.Content.ReadAsByteArrayAsync();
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

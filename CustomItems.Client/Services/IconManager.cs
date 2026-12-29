using System.Collections.Concurrent;
using BepInEx.Logging;
using UnityEngine;

namespace CustomItems.Client.Services;

public sealed class IconManager
{
    private readonly AssetSyncManager _sync;
    private readonly ManualLogSource _log;
    private readonly ConcurrentDictionary<string, Sprite> _spriteCache = new(StringComparer.OrdinalIgnoreCase);

    public IconManager(AssetSyncManager sync, ManualLogSource log)
    {
        _sync = sync;
        _log = log;
    }

    public Sprite? GetCustomSprite(string tplId, int cellWidth = 1, int cellHeight = 1)
    {
        if (!_sync.TryGetItem(tplId, out var entry) || string.IsNullOrWhiteSpace(entry.CustomIconPath))
            return null;

        var cacheKey = $"{tplId}|{cellWidth}x{cellHeight}";
        if (_spriteCache.TryGetValue(cacheKey, out var cached) && cached != null)
            return cached;

        var loaded = LoadSpriteFromCache(entry.CustomIconPath, cellWidth, cellHeight);
        if (loaded != null)
            _spriteCache[cacheKey] = loaded;
        return loaded;
    }

    public void ClearCache()
    {
        foreach (var sp in _spriteCache.Values)
        {
            try
            {
                if (sp != null)
                {
                    var tex = sp.texture;
                    UnityEngine.Object.Destroy(sp);
                    if (tex != null) UnityEngine.Object.Destroy(tex);
                }
            }
            catch { }
        }
        _spriteCache.Clear();
    }

    private Sprite? LoadSpriteFromCache(string iconRelPath, int cellWidth, int cellHeight)
    {
        try
        {
            var fullPath = _sync.GetCachedAssetPath($"icons/{iconRelPath.TrimStart('/')}");
            if (fullPath == null || !File.Exists(fullPath))
                return null;

            var bytes = File.ReadAllBytes(fullPath);
            var tex = new Texture2D(2, 2, TextureFormat.RGBA32, false);
            if (!ImageConversion.LoadImage(tex, bytes, false))
            {
                UnityEngine.Object.Destroy(tex);
                return null;
            }

            tex.wrapMode = TextureWrapMode.Clamp;
            tex.filterMode = FilterMode.Bilinear;
            tex.hideFlags = HideFlags.DontUnloadUnusedAsset;

            // Adapt PPU to EFT's 64px-per-cell UI scale so oversized textures fit grid cells cleanly
            float targetPx = Math.Max(64f, Math.Max(cellWidth, cellHeight) * 64f);
            float ppu = Math.Max(100f, Math.Max(tex.width, tex.height) / targetPx * 100f);

            var sprite = Sprite.Create(tex, new Rect(0, 0, tex.width, tex.height), new Vector2(0.5f, 0.5f), ppu);
            sprite.hideFlags = HideFlags.DontUnloadUnusedAsset;
            return sprite;
        }
        catch (Exception ex)
        {
            _log.LogError($"[CustomItems] 加载图标失败 ({iconRelPath}): {ex.Message}");
            return null;
        }
    }
}

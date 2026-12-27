using System.Collections.Concurrent;
using BepInEx.Logging;
using UnityEngine;

namespace CustomItems.Client.Services;

public sealed class IconManager
{
    private readonly AssetSyncManager _sync;
    private readonly ManualLogSource _log;
    private readonly ConcurrentDictionary<string, Sprite?> _spriteCache = new(StringComparer.OrdinalIgnoreCase);

    public IconManager(AssetSyncManager sync, ManualLogSource log)
    {
        _sync = sync;
        _log = log;
    }

    public Sprite? GetCustomSprite(string tplId)
    {
        if (!_sync.TryGetItem(tplId, out var entry) || string.IsNullOrWhiteSpace(entry.CustomIconPath))
            return null;

        return _spriteCache.GetOrAdd(tplId, _ => LoadSpriteFromCache(entry.CustomIconPath));
    }

    private Sprite? LoadSpriteFromCache(string iconRelPath)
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

            var sprite = Sprite.Create(tex, new Rect(0, 0, tex.width, tex.height), new Vector2(0.5f, 0.5f), 100f);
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

using System.Collections.Concurrent;
using BepInEx.Logging;
using CustomItems.Shared.Models;
using UnityEngine;

namespace CustomItems.Client.Services;

public enum ModelSlotContext
{
    FirstPerson,
    ThirdPerson,
    Stash,
    Dropped
}

/// <summary>
/// Non-destructive, instance-level visual model swapper &amp; pooled audio-mute restorer.
/// Preserves 100% of vanilla EFT hand animations, bones, and Animator state machines,
/// caches Mesh/Texture/Material/AssetBundle to avoid VRAM leaks, and restores pooled
/// objects cleanly on both Destroy and AssetPoolObject.ReturnToPool.
/// </summary>
public sealed class ModelSwapManager
{
    private sealed class SwapRecord
    {
        public GameObject? TargetRoot;
        public readonly List<Renderer> HiddenRenderers = new();
        public readonly List<AudioSource> MutedAudioSources = new();
        public GameObject? SpawnedCustomRoot;
    }

    private static readonly string[] HandExcludeKeywords =
    {
        "hand", "arm", "glove", "sleeve", "forearm", "finger", "wrist", "shirt", "cuff", "watch", "human"
    };

    private static readonly string[] PreferredAnchorKeywords =
    {
        "weapon", "item", "syringe", "med", "kit", "bottle", "food", "root"
    };

    private readonly AssetSyncManager _sync;
    private readonly ManualLogSource _log;

    private readonly ConcurrentDictionary<string, Mesh> _meshCache = new(StringComparer.OrdinalIgnoreCase);
    private readonly ConcurrentDictionary<string, Texture2D> _texCache = new(StringComparer.OrdinalIgnoreCase);
    private readonly ConcurrentDictionary<string, Material> _materialCache = new(StringComparer.OrdinalIgnoreCase);
    private readonly ConcurrentDictionary<string, AssetBundle> _bundleCache = new(StringComparer.OrdinalIgnoreCase);
    private readonly ConcurrentDictionary<int, SwapRecord> _activeSwaps = new();

    public ModelSwapManager(AssetSyncManager sync, ManualLogSource log)
    {
        _sync = sync;
        _log = log;
    }

    public void TryApplySwap(GameObject? targetRoot, string? tplId, ModelSlotContext context)
    {
        if (targetRoot == null || string.IsNullOrWhiteSpace(tplId)) return;
        if (!_sync.TryGetItem(tplId, out var entry)) return;

        var slot = ResolveSlot(entry.Models, context);
        if (slot == null || string.Equals(slot.SourceType, "None", StringComparison.OrdinalIgnoreCase) || string.IsNullOrWhiteSpace(slot.ModelPath))
            return;

        if (_activeSwaps.Count > 64)
            PruneDeadSwaps();

        int instanceId = targetRoot.GetInstanceID();
        // Restore any previous visual swap on this pooled object (preserving muted audio records if any)
        RestoreVisualOnly(targetRoot);

        // Find vanilla renderers & fallback shader first
        bool isHandsContext = context is ModelSlotContext.FirstPerson or ModelSlotContext.ThirdPerson;
        Transform? autoAnchor = null;
        Shader? fallbackShader = null;
        var renderers = targetRoot.GetComponentsInChildren<Renderer>(true);
        var toHide = new List<Renderer>();

        foreach (var r in renderers)
        {
            if (r == null) continue;
            if (isHandsContext && IsHandOrArmObject(r.gameObject.name)) continue;

            if (autoAnchor == null)
                autoAnchor = r.transform;
            if (fallbackShader == null && r.sharedMaterial != null)
                fallbackShader = r.sharedMaterial.shader;

            if (slot.HideVanillaItemMesh && r.enabled)
                toHide.Add(r);
        }

        var customObj = BuildCustomVisualObject(slot, fallbackShader);
        if (customObj == null) return;

        var record = _activeSwaps.GetOrAdd(instanceId, _ => new SwapRecord { TargetRoot = targetRoot });
        record.TargetRoot = targetRoot;
        record.SpawnedCustomRoot = customObj;

        foreach (var r in toHide)
        {
            r.enabled = false;
            record.HiddenRenderers.Add(r);
        }

        Transform attachParent = ResolveAttachBone(targetRoot.transform, slot.AttachBoneName, autoAnchor);
        customObj.transform.SetParent(attachParent, false);
        customObj.transform.localPosition = new Vector3(slot.PositionOffset.X, slot.PositionOffset.Y, slot.PositionOffset.Z);
        customObj.transform.localEulerAngles = new Vector3(slot.RotationOffset.X, slot.RotationOffset.Y, slot.RotationOffset.Z);
        customObj.transform.localScale = new Vector3(
            Math.Abs(slot.Scale.X) < 0.0001f ? 1f : slot.Scale.X,
            Math.Abs(slot.Scale.Y) < 0.0001f ? 1f : slot.Scale.Y,
            Math.Abs(slot.Scale.Z) < 0.0001f ? 1f : slot.Scale.Z);

        SetLayerRecursive(customObj, attachParent.gameObject.layer);
    }

    /// <summary>
    /// Mutes vanilla AudioSources on <paramref name="targetRoot"/> that were not already muted,
    /// recording them so RestoreIfSwapped (including ReturnToPool) always unmutes them cleanly.
    /// </summary>
    public void MuteVanillaAudioSources(GameObject? targetRoot)
    {
        if (targetRoot == null) return;
        int id = targetRoot.GetInstanceID();
        var record = _activeSwaps.GetOrAdd(id, _ => new SwapRecord { TargetRoot = targetRoot });
        record.TargetRoot = targetRoot;

        foreach (var src in targetRoot.GetComponentsInChildren<AudioSource>(true))
        {
            if (src != null && !src.mute)
            {
                src.mute = true;
                record.MutedAudioSources.Add(src);
            }
        }
    }

    private void RestoreVisualOnly(GameObject targetRoot)
    {
        int id = targetRoot.GetInstanceID();
        if (!_activeSwaps.TryGetValue(id, out var record)) return;

        try
        {
            if (record.SpawnedCustomRoot != null)
            {
                UnityEngine.Object.Destroy(record.SpawnedCustomRoot);
                record.SpawnedCustomRoot = null;
            }
            foreach (var r in record.HiddenRenderers)
            {
                if (r != null) r.enabled = true;
            }
            record.HiddenRenderers.Clear();
        }
        catch { }
    }

    public void RestoreIfSwapped(GameObject? targetRoot)
    {
        if (targetRoot == null) return;
        int id = targetRoot.GetInstanceID();
        if (!_activeSwaps.TryRemove(id, out var record)) return;

        try
        {
            if (record.SpawnedCustomRoot != null)
                UnityEngine.Object.Destroy(record.SpawnedCustomRoot);

            foreach (var r in record.HiddenRenderers)
            {
                if (r != null) r.enabled = true;
            }

            foreach (var src in record.MutedAudioSources)
            {
                if (src != null) src.mute = false;
            }
        }
        catch (Exception ex)
        {
            _log.LogWarning($"[CustomItems] 还原模型/音效对象池状态异常: {ex.Message}");
        }
    }

    public void PruneDeadSwaps()
    {
        foreach (var kv in _activeSwaps)
        {
            var rec = kv.Value;
            if (rec.TargetRoot == null)
            {
                _activeSwaps.TryRemove(kv.Key, out _);
            }
        }
    }

    public void ClearCache()
    {
        PruneDeadSwaps();

        foreach (var mat in _materialCache.Values)
            try { if (mat != null) UnityEngine.Object.Destroy(mat); } catch { }
        _materialCache.Clear();

        foreach (var mesh in _meshCache.Values)
            try { if (mesh != null) UnityEngine.Object.Destroy(mesh); } catch { }
        _meshCache.Clear();

        foreach (var tex in _texCache.Values)
            try { if (tex != null) UnityEngine.Object.Destroy(tex); } catch { }
        _texCache.Clear();

        foreach (var bundle in _bundleCache.Values)
            try { if (bundle != null) bundle.Unload(false); } catch { }
        _bundleCache.Clear();
    }

    private static ModelSlotConfig? ResolveSlot(ItemModelConfig cfg, ModelSlotContext ctx)
    {
        bool IsConfigured(ModelSlotConfig? s) =>
            s != null && !string.Equals(s.SourceType, "None", StringComparison.OrdinalIgnoreCase) && !string.IsNullOrWhiteSpace(s.ModelPath);

        return ctx switch
        {
            ModelSlotContext.FirstPerson => IsConfigured(cfg.FirstPersonModel) ? cfg.FirstPersonModel : null,
            ModelSlotContext.ThirdPerson => IsConfigured(cfg.ThirdPersonModel) ? cfg.ThirdPersonModel : (IsConfigured(cfg.FirstPersonModel) ? cfg.FirstPersonModel : null),
            ModelSlotContext.Stash => IsConfigured(cfg.StashModel) ? cfg.StashModel : null,
            ModelSlotContext.Dropped => IsConfigured(cfg.DroppedModel) ? cfg.DroppedModel : (IsConfigured(cfg.StashModel) ? cfg.StashModel : null),
            _ => null
        };
    }

    private GameObject? BuildCustomVisualObject(ModelSlotConfig slot, Shader? fallbackShader)
    {
        if (string.Equals(slot.SourceType, "Obj", StringComparison.OrdinalIgnoreCase))
        {
            var mesh = GetOrLoadObjMesh(slot.ModelPath);
            if (mesh == null) return null;

            var mat = GetOrCreateObjMaterial(slot.TexturePath, slot.TintHex, fallbackShader);
            if (mat == null) return null;

            var go = new GameObject($"CIF_CustomObj_{Path.GetFileNameWithoutExtension(slot.ModelPath)}");
            var mf = go.AddComponent<MeshFilter>();
            mf.sharedMesh = mesh;
            var mr = go.AddComponent<MeshRenderer>();
            mr.sharedMaterial = mat;
            return go;
        }

        if (string.Equals(slot.SourceType, "AssetBundle", StringComparison.OrdinalIgnoreCase))
        {
            var bundle = GetOrLoadBundle(slot.ModelPath);
            if (bundle == null) return null;

            GameObject? prefab = null;
            if (!string.IsNullOrWhiteSpace(slot.PrefabAssetName))
            {
                prefab = bundle.LoadAsset(slot.PrefabAssetName, Il2CppInterop.Runtime.Il2CppType.Of<GameObject>())?.TryCast<GameObject>();
            }
            else
            {
                var names = bundle.GetAllAssetNames();
                foreach (var n in names)
                {
                    if (n.EndsWith(".prefab", StringComparison.OrdinalIgnoreCase))
                    {
                        prefab = bundle.LoadAsset(n, Il2CppInterop.Runtime.Il2CppType.Of<GameObject>())?.TryCast<GameObject>();
                        if (prefab != null) break;
                    }
                }
            }

            if (prefab == null)
            {
                _log.LogWarning($"[CustomItems] AssetBundle '{slot.ModelPath}' 中未找到 Prefab 资产。");
                return null;
            }

            return UnityEngine.Object.Instantiate(prefab);
        }

        return null;
    }

    private Material? GetOrCreateObjMaterial(string? texRelPath, string? tintHex, Shader? fallbackShader)
    {
        var key = $"{texRelPath?.Trim() ?? ""}|{tintHex?.Trim() ?? "#FFFFFF"}";
        if (_materialCache.TryGetValue(key, out var cached) && cached != null)
            return cached;

        var tex = string.IsNullOrWhiteSpace(texRelPath) ? null : GetOrLoadTexture(texRelPath);
        var mat = ObjMeshLoader.CreateSafeEftMaterial(tex, tintHex, fallbackShader, _log);
        if (mat != null)
            _materialCache[key] = mat;
        return mat;
    }

    private Mesh? GetOrLoadObjMesh(string modelRelPath)
    {
        if (_meshCache.TryGetValue(modelRelPath, out var cached) && cached != null)
            return cached;

        var full = _sync.GetCachedAssetPath($"models/{modelRelPath.TrimStart('/')}");
        var loaded = full != null ? ObjMeshLoader.LoadObjFile(full, _log) : null;
        if (loaded != null)
            _meshCache[modelRelPath] = loaded;
        return loaded;
    }

    private Texture2D? GetOrLoadTexture(string texRelPath)
    {
        if (_texCache.TryGetValue(texRelPath, out var cached) && cached != null)
            return cached;

        try
        {
            var full = _sync.GetCachedAssetPath($"textures/{texRelPath.TrimStart('/')}");
            if (full == null || !File.Exists(full)) return null;
            var tex = new Texture2D(2, 2, TextureFormat.RGBA32, true);
            if (!ImageConversion.LoadImage(tex, File.ReadAllBytes(full), false))
            {
                UnityEngine.Object.Destroy(tex);
                return null;
            }
            tex.hideFlags = HideFlags.DontUnloadUnusedAsset;
            _texCache[texRelPath] = tex;
            return tex;
        }
        catch (Exception ex)
        {
            _log.LogWarning($"[CustomItems] 加载贴图失败 ({texRelPath}): {ex.Message}");
            return null;
        }
    }

    private AssetBundle? GetOrLoadBundle(string bundleRelPath)
    {
        if (_bundleCache.TryGetValue(bundleRelPath, out var cached) && cached != null)
            return cached;

        try
        {
            var full = _sync.GetCachedAssetPath($"models/{bundleRelPath.TrimStart('/')}");
            if (full == null || !File.Exists(full)) return null;
            var bundle = AssetBundle.LoadFromFile(full);
            if (bundle != null)
                _bundleCache[bundleRelPath] = bundle;
            return bundle;
        }
        catch (Exception ex)
        {
            _log.LogError($"[CustomItems] 加载 AssetBundle 失败 ({bundleRelPath}): {ex.Message}");
            return null;
        }
    }

    private static Transform ResolveAttachBone(Transform root, string? explicitBone, Transform? autoAnchor)
    {
        if (!string.IsNullOrWhiteSpace(explicitBone))
        {
            var found = FindChildRecursive(root, explicitBone.Trim());
            if (found != null) return found;
        }

        if (autoAnchor != null) return autoAnchor;

        foreach (var kw in PreferredAnchorKeywords)
        {
            var found = FindChildContaining(root, kw);
            if (found != null) return found;
        }

        return root;
    }

    private static Transform? FindChildRecursive(Transform parent, string exactName)
    {
        if (parent.name.Equals(exactName, StringComparison.OrdinalIgnoreCase)) return parent;
        for (int i = 0; i < parent.childCount; i++)
        {
            var r = FindChildRecursive(parent.GetChild(i), exactName);
            if (r != null) return r;
        }
        return null;
    }

    private static Transform? FindChildContaining(Transform parent, string keyword)
    {
        if (parent.name.Contains(keyword, StringComparison.OrdinalIgnoreCase) && !IsHandOrArmObject(parent.name))
            return parent;
        for (int i = 0; i < parent.childCount; i++)
        {
            var r = FindChildContaining(parent.GetChild(i), keyword);
            if (r != null) return r;
        }
        return null;
    }

    private static bool IsHandOrArmObject(string name)
    {
        foreach (var kw in HandExcludeKeywords)
            if (name.Contains(kw, StringComparison.OrdinalIgnoreCase))
                return true;
        return false;
    }

    private static void SetLayerRecursive(GameObject go, int layer)
    {
        go.layer = layer;
        for (int i = 0; i < go.transform.childCount; i++)
            SetLayerRecursive(go.transform.GetChild(i).gameObject, layer);
    }
}

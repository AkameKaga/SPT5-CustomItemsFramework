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
/// Non-destructive, instance-level visual model swapper.
/// Preserves 100% of vanilla EFT hand animations, bones, and Animator state machines,
/// hides only vanilla item meshes on the target instance, attaches custom OBJ/AssetBundle
/// geometry to the animated bone, and cleanly restores the instance when returned to pool.
/// </summary>
public sealed class ModelSwapManager
{
    private sealed class SwapRecord
    {
        public readonly List<Renderer> HiddenRenderers = new();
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

    private readonly ConcurrentDictionary<string, Mesh?> _meshCache = new(StringComparer.OrdinalIgnoreCase);
    private readonly ConcurrentDictionary<string, Texture2D?> _texCache = new(StringComparer.OrdinalIgnoreCase);
    private readonly ConcurrentDictionary<string, AssetBundle?> _bundleCache = new(StringComparer.OrdinalIgnoreCase);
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

        int instanceId = targetRoot.GetInstanceID();
        // Restore any previous swap on this pooled object first
        RestoreIfSwapped(targetRoot);

        var customObj = BuildCustomVisualObject(slot);
        if (customObj == null) return;

        var record = new SwapRecord { SpawnedCustomRoot = customObj };

        // 1. Find vanilla item renderers (excluding player hands/arms/gloves for hands contexts)
        bool isHandsContext = context is ModelSlotContext.FirstPerson or ModelSlotContext.ThirdPerson;
        Transform? autoAnchor = null;
        var renderers = targetRoot.GetComponentsInChildren<Renderer>(true);
        foreach (var r in renderers)
        {
            if (r == null) continue;
            if (isHandsContext && IsHandOrArmObject(r.gameObject.name)) continue;

            if (autoAnchor == null)
                autoAnchor = r.transform;

            if (slot.HideVanillaItemMesh && r.enabled)
            {
                r.enabled = false;
                record.HiddenRenderers.Add(r);
            }
        }

        // 2. Resolve attachment bone
        Transform attachParent = ResolveAttachBone(targetRoot.transform, slot.AttachBoneName, autoAnchor);

        // 3. Attach custom visual object with independent position/rotation/scale
        customObj.transform.SetParent(attachParent, false);
        customObj.transform.localPosition = new Vector3(slot.PositionOffset.X, slot.PositionOffset.Y, slot.PositionOffset.Z);
        customObj.transform.localEulerAngles = new Vector3(slot.RotationOffset.X, slot.RotationOffset.Y, slot.RotationOffset.Z);
        customObj.transform.localScale = new Vector3(
            Math.Abs(slot.Scale.X) < 0.0001f ? 1f : slot.Scale.X,
            Math.Abs(slot.Scale.Y) < 0.0001f ? 1f : slot.Scale.Y,
            Math.Abs(slot.Scale.Z) < 0.0001f ? 1f : slot.Scale.Z);

        // Match Unity layer to parent so first-person camera / preview camera renders it properly
        SetLayerRecursive(customObj, attachParent.gameObject.layer);

        _activeSwaps[instanceId] = record;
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
        }
        catch (Exception ex)
        {
            _log.LogWarning($"[CustomItems] 还原模型对象池状态异常: {ex.Message}");
        }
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

    private GameObject? BuildCustomVisualObject(ModelSlotConfig slot)
    {
        if (string.Equals(slot.SourceType, "Obj", StringComparison.OrdinalIgnoreCase))
        {
            var mesh = GetOrLoadObjMesh(slot.ModelPath);
            if (mesh == null) return null;

            var tex = string.IsNullOrWhiteSpace(slot.TexturePath) ? null : GetOrLoadTexture(slot.TexturePath);
            var mat = ObjMeshLoader.CreateSafeEftMaterial(tex, slot.TintHex);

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

    private Mesh? GetOrLoadObjMesh(string modelRelPath)
    {
        return _meshCache.GetOrAdd(modelRelPath, rel =>
        {
            var full = _sync.GetCachedAssetPath($"models/{rel.TrimStart('/')}");
            return full != null ? ObjMeshLoader.LoadObjFile(full, _log) : null;
        });
    }

    private Texture2D? GetOrLoadTexture(string texRelPath)
    {
        return _texCache.GetOrAdd(texRelPath, rel =>
        {
            try
            {
                var full = _sync.GetCachedAssetPath($"textures/{rel.TrimStart('/')}");
                if (full == null || !File.Exists(full)) return null;
                var tex = new Texture2D(2, 2, TextureFormat.RGBA32, true);
                if (!ImageConversion.LoadImage(tex, File.ReadAllBytes(full), false))
                {
                    UnityEngine.Object.Destroy(tex);
                    return null;
                }
                tex.hideFlags = HideFlags.DontUnloadUnusedAsset;
                return tex;
            }
            catch (Exception ex)
            {
                _log.LogWarning($"[CustomItems] 加载贴图失败 ({rel}): {ex.Message}");
                return null;
            }
        });
    }

    private AssetBundle? GetOrLoadBundle(string bundleRelPath)
    {
        return _bundleCache.GetOrAdd(bundleRelPath, rel =>
        {
            try
            {
                var full = _sync.GetCachedAssetPath($"models/{rel.TrimStart('/')}");
                if (full == null || !File.Exists(full)) return null;
                return AssetBundle.LoadFromFile(full);
            }
            catch (Exception ex)
            {
                _log.LogError($"[CustomItems] 加载 AssetBundle 失败 ({rel}): {ex.Message}");
                return null;
            }
        });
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

using System.Text.Json;
using CustomItems.Shared.Models;
using CustomItems.Shared.Validation;
using SPTarkov.DI.Annotations;

namespace CustomItems.Server.Services;

[Injectable(InjectionType.Singleton)]
public sealed class ManifestService
{
    private readonly ItemRepository _repo;
    private readonly CustomItemRegistrar _registrar;

    public ManifestService(ItemRepository repo, CustomItemRegistrar registrar)
    {
        _repo = repo;
        _registrar = registrar;
    }

    /// <summary>
    /// Builds the client manifest.
    /// By default (<paramref name="useActiveSnapshot"/> = true), uses the authoritative in-memory snapshot
    /// registered at server startup so mid-run disk edits never cause host/client split-brain before restart.
    /// </summary>
    public ClientManifest BuildManifest(bool useActiveSnapshot = true)
    {
        var sourceItems = useActiveSnapshot
            ? _registrar.RegisteredDefinitions.OrderBy(i => i.Id, StringComparer.OrdinalIgnoreCase).ToList()
            : _repo.LoadAllItems().Where(i => i.Enabled).OrderBy(i => i.Id, StringComparer.OrdinalIgnoreCase).ToList();

        return BuildManifestFromDefinitions(sourceItems);
    }

    public bool HasPendingDiskChanges()
    {
        var active = BuildManifest(useActiveSnapshot: true);
        var disk = BuildManifest(useActiveSnapshot: false);
        return !string.Equals(active.ManifestHash, disk.ManifestHash, StringComparison.OrdinalIgnoreCase);
    }

    private ClientManifest BuildManifestFromDefinitions(List<CustomItemDefinition> items)
    {
        var assetPaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var clientItems = new List<ClientItemEntry>();

        foreach (var item in items)
        {
            var animRef = string.IsNullOrWhiteSpace(item.Models.AnimationReferenceTpl)
                ? item.CloneFromTpl
                : item.Models.AnimationReferenceTpl;

            _registrar.ClonedArmorChildren.TryGetValue(item.Id, out var armorChildren);

            clientItems.Add(new ClientItemEntry
            {
                Id = item.Id,
                Name = item.Locales.TryGetValue("ch", out var ch) && !string.IsNullOrWhiteSpace(ch.Name)
                    ? ch.Name
                    : item.InternalName,
                Category = item.Category,
                CloneFromTpl = item.CloneFromTpl,
                AnimationReferenceTpl = animRef,
                CustomIconPath = item.CustomIconPath,
                GameplaySignature = ItemValidator.ComputeGameplaySignature(item, armorChildren),
                Models = item.Models,
                Audio = item.Audio
            });

            AddAssetIfPresent(assetPaths, "icons", item.CustomIconPath);
            CollectModelAssets(assetPaths, item.Models.StashModel);
            CollectModelAssets(assetPaths, item.Models.FirstPersonModel);
            CollectModelAssets(assetPaths, item.Models.ThirdPersonModel);
            CollectModelAssets(assetPaths, item.Models.DroppedModel);

            if (string.Equals(item.Audio.Mode, "Custom", StringComparison.OrdinalIgnoreCase))
            {
                foreach (var clip in item.Audio.Clips ?? new List<AudioStageClip>())
                    AddAssetIfPresent(assetPaths, "audio", clip.AudioPath);
            }
        }

        var assetEntries = new List<AssetFileEntry>();
        foreach (var rel in assetPaths.OrderBy(p => p, StringComparer.OrdinalIgnoreCase))
        {
            var full = _repo.ResolveSafeAssetPath(rel);
            if (full == null || !File.Exists(full)) continue;
            var bytes = File.ReadAllBytes(full);
            assetEntries.Add(new AssetFileEntry
            {
                RelativePath = rel,
                SizeBytes = bytes.Length,
                Sha256 = ItemValidator.ComputeSha256Hex(bytes)
            });
        }

        var manifest = new ClientManifest
        {
            SchemaVersion = SchemaConstants.CurrentSchemaVersion,
            FrameworkVersion = SchemaConstants.FrameworkVersion,
            GeneratedAtUtc = DateTime.UtcNow,
            Items = clientItems,
            Assets = assetEntries
        };

        var hashInput = JsonSerializer.Serialize(new { manifest.SchemaVersion, manifest.Items, manifest.Assets });
        manifest.ManifestHash = ItemValidator.ComputeSha256Hex(hashInput);
        return manifest;
    }

    private static void CollectModelAssets(HashSet<string> set, ModelSlotConfig slot)
    {
        if (string.Equals(slot.SourceType, "None", StringComparison.OrdinalIgnoreCase) || string.IsNullOrWhiteSpace(slot.SourceType))
            return;
        AddAssetIfPresent(set, "models", slot.ModelPath);
        AddAssetIfPresent(set, "textures", slot.TexturePath);
    }

    private static void AddAssetIfPresent(HashSet<string> set, string folder, string? path)
    {
        if (string.IsNullOrWhiteSpace(path)) return;
        set.Add($"{folder}/{path.Replace('\\', '/').TrimStart('/')}");
    }
}

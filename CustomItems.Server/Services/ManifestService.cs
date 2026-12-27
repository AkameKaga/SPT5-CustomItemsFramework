using System.Text.Json;
using CustomItems.Shared.Models;
using CustomItems.Shared.Validation;
using SPTarkov.DI.Annotations;

namespace CustomItems.Server.Services;

[Injectable(InjectionType.Singleton)]
public sealed class ManifestService
{
    private readonly ItemRepository _repo;

    public ManifestService(ItemRepository repo)
    {
        _repo = repo;
    }

    public ClientManifest BuildManifest()
    {
        var items = _repo.LoadAllItems().Where(i => i.Enabled).OrderBy(i => i.Id).ToList();
        var assetPaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        var clientItems = new List<ClientItemEntry>();
        foreach (var item in items)
        {
            var animRef = string.IsNullOrWhiteSpace(item.Models.AnimationReferenceTpl)
                ? item.CloneFromTpl
                : item.Models.AnimationReferenceTpl;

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
                foreach (var clip in item.Audio.Clips)
                    AddAssetIfPresent(assetPaths, "audio", clip.AudioPath);
            }
        }

        var assetEntries = new List<AssetFileEntry>();
        foreach (var rel in assetPaths.OrderBy(p => p))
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
            GeneratedAtUtc = DateTime.UtcNow,
            Items = clientItems,
            Assets = assetEntries
        };

        // Compute deterministic hash over items + asset hashes (excluding GeneratedAtUtc)
        var hashInput = JsonSerializer.Serialize(new { manifest.Items, manifest.Assets });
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

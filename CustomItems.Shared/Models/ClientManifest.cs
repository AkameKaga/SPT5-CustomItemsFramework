namespace CustomItems.Shared.Models;

/// <summary>
/// Manifest served by CustomItems.Server and downloaded by CustomItems.Client.
/// Also used by CustomItems.Fika to verify host/client consistency via ManifestHash.
/// </summary>
public sealed class ClientManifest
{
    public int SchemaVersion { get; set; } = SchemaConstants.CurrentSchemaVersion;
    public string FrameworkVersion { get; set; } = "1.0.0";
    public string ManifestHash { get; set; } = string.Empty;
    public DateTime GeneratedAtUtc { get; set; } = DateTime.UtcNow;
    public List<ClientItemEntry> Items { get; set; } = new();
    public List<AssetFileEntry> Assets { get; set; } = new();
}

public sealed class ClientItemEntry
{
    public string Id { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public string Category { get; set; } = string.Empty;
    public string CloneFromTpl { get; set; } = string.Empty;
    public string AnimationReferenceTpl { get; set; } = string.Empty;
    public string CustomIconPath { get; set; } = string.Empty;
    public ItemModelConfig Models { get; set; } = new();
    public ItemAudioConfig Audio { get; set; } = new();
}

public sealed class AssetFileEntry
{
    /// <summary>Relative path under assets/, e.g. icons/my_item.png, audio/inject.wav, models/syringe.obj</summary>
    public string RelativePath { get; set; } = string.Empty;
    public long SizeBytes { get; set; }
    public string Sha256 { get; set; } = string.Empty;
}

public sealed class CategoryDefinition
{
    public string Key { get; set; } = string.Empty;
    public string DisplayName { get; set; } = string.Empty;
    public string DefaultCloneTpl { get; set; } = string.Empty;
    public string Description { get; set; } = string.Empty;
}

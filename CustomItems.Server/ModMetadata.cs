using CustomItems.Shared.Models;
using SPTarkov.Server.Core.Models.Spt.Mod;

namespace CustomItems.Server;

public sealed record ModMetadata : IModMetadata
{
    public string ModGuid { get; init; } = "com.akamekaga.customitems.framework";
    public string Name { get; init; } = "Custom Items Framework";
    public string Author { get; init; } = "AkameKaga";
    public List<string>? Contributors { get; init; } = new();
    public SemanticVersioning.Version Version { get; init; } = new(SchemaConstants.FrameworkVersion);
    public SemanticVersioning.Range SptVersion { get; init; } = new("~5.0.0 || ~5.0.0-0");
    public bool HasPrepatcher { get; init; } = false;
    public List<string>? Incompatibilities { get; init; } = new();
    public Dictionary<string, SemanticVersioning.Range>? ModDependencies { get; init; } = new();
    public string? Url { get; init; } = "https://github.com/AkameKaga/SPT5-CustomItemsFramework";
    public string License { get; init; } = "MITNC-1.0";
}

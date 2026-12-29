using BepInEx;
using BepInEx.Logging;
using BepInEx.Unity.IL2CPP;
using CustomItems.Client.Patches;
using CustomItems.Client.Services;
using CustomItems.Shared.Models;
using HarmonyLib;

namespace CustomItems.Client;

[BepInPlugin(PluginGuid, PluginName, PluginVersion)]
[BepInDependency("com.sptushonka.common", BepInDependency.DependencyFlags.SoftDependency)]
public sealed class CustomItemsClientPlugin : BasePlugin
{
    public const string PluginGuid = "com.akamekaga.customitems.framework";
    public const string PluginName = "Custom Items Framework Client";
    public const string PluginVersion = SchemaConstants.FrameworkVersion;

    public static ManualLogSource? LoggerInstance { get; private set; }
    public static AssetSyncManager? Sync { get; private set; }
    public static IconManager? Icons { get; private set; }
    public static AudioManager? Audio { get; private set; }
    public static ModelSwapManager? Models { get; private set; }

    private Harmony? _harmony;

    public override void Load()
    {
        LoggerInstance = Log;
        Log.LogInfo($"[CustomItems] 正在加载 {PluginName} v{PluginVersion} (SPT 5.0 IL2CPP)...");

        Sync = new AssetSyncManager(Log);
        Icons = new IconManager(Sync, Log);
        Audio = new AudioManager(Sync, Log);
        Models = new ModelSwapManager(Sync, Log);

        Sync.ManifestUpdated += _ =>
        {
            Icons?.ClearCache();
            Audio?.ClearCache();
            Models?.ClearCache();
        };

        Sync.SyncFromServer();

        _harmony = new Harmony(PluginGuid);
        FrameworkPatches.ApplyAll(_harmony);

        Log.LogInfo($"[CustomItems] 客户端已就绪：已加载 {Sync.ItemsByTpl.Count} 个自定义物品定义。");
    }

    public override bool Unload()
    {
        _harmony?.UnpatchSelf();
        Icons?.ClearCache();
        Audio?.ClearCache();
        Models?.ClearCache();
        return base.Unload();
    }
}

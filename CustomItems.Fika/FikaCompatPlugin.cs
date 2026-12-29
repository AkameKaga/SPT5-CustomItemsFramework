using System.Reflection;
using BepInEx;
using BepInEx.Unity.IL2CPP;
using CustomItems.Client;
using CustomItems.Client.Patches;
using CustomItems.Fika.Packets;
using CustomItems.Shared.Models;
using EFT;
using Fika.Core.Main.Components;
using Fika.Core.Main.Utils;
using Fika.Core.Modding;
using Fika.Core.Modding.Events;
using Fika.Core.Networking;
using Fika.Core.Networking.LiteNetLib;
using HarmonyLib;
using UnityEngine;

namespace CustomItems.Fika;

[BepInPlugin("com.akamekaga.customitems.fika", "Custom Items Framework Fika Compat", SchemaConstants.FrameworkVersion)]
[BepInDependency("com.fika.core", BepInDependency.DependencyFlags.HardDependency)]
[BepInDependency(CustomItemsClientPlugin.PluginGuid, BepInDependency.DependencyFlags.HardDependency)]
public sealed class FikaCompatPlugin : BasePlugin
{
    private const string ObservedMedsControllerFullName = "Fika.Core.Main.ObservedClasses.HandsControllers.ObservedMedsController";

    private Harmony? _harmony;
    private IFikaNetworkManager? _netManager;

    public override void Load()
    {
        Log.LogInfo($"[CustomItems.Fika] 正在加载 Project Fika 3.0 联机兼容模块 v{SchemaConstants.FrameworkVersion}...");

        FikaEventDispatcher.SubscribeEvent<FikaNetworkManagerCreatedEvent>(OnNetManagerCreated);
        FikaEventDispatcher.SubscribeEvent<FikaNetworkManagerDestroyedEvent>(OnNetManagerDestroyed);
        FikaEventDispatcher.SubscribeEvent<FikaGameEndedEvent>(OnGameEnded);
        FikaEventDispatcher.SubscribeEvent<FikaRaidStartedEvent>(OnRaidStarted);

        if (CustomItemsClientPlugin.Audio != null)
        {
            CustomItemsClientPlugin.Audio.LocalStageTriggeredWithSeq += OnLocalAudioStageTriggered;
            CustomItemsClientPlugin.Audio.LocalSessionStoppedWithSeq += OnLocalAudioSessionStopped;
        }

        TryPatchObservedMedsController();
    }

    private void TryPatchObservedMedsController()
    {
        try
        {
            var fikaAsm = typeof(FikaBackendUtils).Assembly;
            // Exact lookup avoids ReflectionTypeLoadException from scanning unrelated optional types
            var obsType = fikaAsm.GetType(ObservedMedsControllerFullName, throwOnError: false);
            if (obsType == null)
            {
                Log.LogWarning($"[CustomItems.Fika] 未找到 {ObservedMedsControllerFullName}，跳过远程队友手持模型补丁。");
                return;
            }

            _harmony = new Harmony("com.akamekaga.customitems.fika.observed");

            var spawnMethod = AccessTools.Method(obsType, "Spawn");
            if (spawnMethod != null)
            {
                var postfix = typeof(FikaCompatPlugin).GetMethod(nameof(ObservedMedsStartPostfix), BindingFlags.Static | BindingFlags.NonPublic);
                _harmony.Patch(spawnMethod, postfix: new HarmonyMethod(postfix));
                Log.LogInfo($"[CustomItems.Fika] 已挂载远程队友手持模型补丁: {obsType.FullName}.Spawn");
            }

            // Pair Destroy & DropController so swapped third-person meshes & muted sources are always restored cleanly
            var cleanupPrefix = typeof(FikaCompatPlugin).GetMethod(nameof(ObservedMedsCleanupPrefix), BindingFlags.Static | BindingFlags.NonPublic);
            foreach (var cleanupName in new[] { "Destroy", "DropController" })
            {
                var m = AccessTools.Method(obsType, cleanupName);
                if (m != null)
                    _harmony.Patch(m, prefix: new HarmonyMethod(cleanupPrefix));
            }
        }
        catch (Exception ex)
        {
            Log.LogWarning($"[CustomItems.Fika] 挂载 ObservedMedsController 补丁失败（不影响其他联机功能）: {ex.Message}");
        }
    }

    private static void ObservedMedsStartPostfix(object __instance)
    {
        try
        {
            if (__instance is Player.MedsController ctrl)
            {
                // Delegates to MedsLifecyclePatch which deduplicates via native Pointer
                FrameworkPatches.MedsLifecyclePatch.HandleStart(ctrl);
            }
        }
        catch { }
    }

    private static void ObservedMedsCleanupPrefix(object __instance)
    {
        try
        {
            if (__instance is Player.MedsController ctrl)
            {
                FrameworkPatches.MedsLifecyclePatch.CleanupController(ctrl);
            }
        }
        catch { }
    }

    public override bool Unload()
    {
        _harmony?.UnpatchSelf();
        _netManager = null;
        FikaEventDispatcher.UnsubscribeEvent<FikaNetworkManagerCreatedEvent>(OnNetManagerCreated);
        FikaEventDispatcher.UnsubscribeEvent<FikaNetworkManagerDestroyedEvent>(OnNetManagerDestroyed);
        FikaEventDispatcher.UnsubscribeEvent<FikaGameEndedEvent>(OnGameEnded);
        FikaEventDispatcher.UnsubscribeEvent<FikaRaidStartedEvent>(OnRaidStarted);

        if (CustomItemsClientPlugin.Audio != null)
        {
            CustomItemsClientPlugin.Audio.ExternalRemoteAudioSyncActive = false;
            CustomItemsClientPlugin.Audio.LocalStageTriggeredWithSeq -= OnLocalAudioStageTriggered;
            CustomItemsClientPlugin.Audio.LocalSessionStoppedWithSeq -= OnLocalAudioSessionStopped;
        }
        return base.Unload();
    }

    private void OnNetManagerCreated(FikaNetworkManagerCreatedEvent e)
    {
        _netManager = e.Manager;
        if (CustomItemsClientPlugin.Audio != null)
            CustomItemsClientPlugin.Audio.ExternalRemoteAudioSyncActive = !FikaBackendUtils.IsSinglePlayer;

        if (FikaBackendUtils.IsServer)
        {
            e.Manager.RegisterPacket<ManifestHashPacket, NetPeer>(OnManifestHashReceivedServer);
            e.Manager.RegisterPacket<ManifestMismatchNoticePacket>(OnManifestMismatchReceivedClient);
            e.Manager.RegisterPacket<CustomItemAudioPacket, NetPeer>(OnAudioPacketReceivedServer);
        }
        else
        {
            e.Manager.RegisterPacket<ManifestHashPacket>(OnManifestHashIgnoredClient);
            e.Manager.RegisterPacket<ManifestMismatchNoticePacket>(OnManifestMismatchReceivedClient);
            e.Manager.RegisterPacket<CustomItemAudioPacket>(OnAudioPacketReceivedClient);
        }
    }

    private void OnNetManagerDestroyed(FikaNetworkManagerDestroyedEvent e) => ResetNetManagerState();

    private void OnGameEnded(FikaGameEndedEvent e) => ResetNetManagerState();

    private void ResetNetManagerState()
    {
        _netManager = null;
        if (CustomItemsClientPlugin.Audio != null)
            CustomItemsClientPlugin.Audio.ExternalRemoteAudioSyncActive = false;
    }

    private void OnRaidStarted(FikaRaidStartedEvent e)
    {
        // Recover from startup sync failure / reconnect before reporting manifest hash to host
        if (CustomItemsClientPlugin.Sync is { HasSyncedSuccessfully: false } sync)
        {
            Log.LogInfo("[CustomItems.Fika] 检测到此前资源同步未完全成功，进图前尝试重新同步服务端清单...");
            sync.SyncFromServer();
        }

        if (!FikaBackendUtils.IsClient) return;

        var net = _netManager;
        var manifest = CustomItemsClientPlugin.Sync?.CurrentManifest;
        if (net == null || manifest == null) return;

        var packet = new ManifestHashPacket
        {
            SenderNetId = net.NetId,
            ManifestHash = manifest.ManifestHash,
            ItemCount = manifest.Items.Count
        };
        net.SendData(ref packet, DeliveryMethod.ReliableOrdered, broadcast: false);
    }

    private void OnManifestHashReceivedServer(ManifestHashPacket packet, NetPeer senderPeer)
    {
        var hostManifest = CustomItemsClientPlugin.Sync?.CurrentManifest;
        if (hostManifest == null) return;

        if (!string.Equals(hostManifest.ManifestHash, packet.ManifestHash, StringComparison.OrdinalIgnoreCase))
        {
            Log.LogWarning($"[CustomItems.Fika] 配置不一致警告！客户端 NetId={packet.SenderNetId} 清单哈希 ({packet.ManifestHash}) 与主机 ({hostManifest.ManifestHash}) 不匹配。可能导致模型/图标/音效显示不一致，请确保所有玩家连接同一 SPT 服务器并重启客户端同步。");

            var notice = new ManifestMismatchNoticePacket
            {
                HostHash = hostManifest.ManifestHash,
                HostItemCount = hostManifest.Items.Count
            };
            _netManager?.SendDataToPeer(ref notice, DeliveryMethod.ReliableOrdered, senderPeer);
        }
        else
        {
            Log.LogInfo($"[CustomItems.Fika] 客户端 NetId={packet.SenderNetId} 物品清单校验一致 ({packet.ItemCount} 项)。");
        }
    }

    private void OnManifestHashIgnoredClient(ManifestHashPacket packet) { }

    private void OnManifestMismatchReceivedClient(ManifestMismatchNoticePacket packet)
    {
        if (FikaBackendUtils.IsHeadless) return;

        var msg = $"[CustomItems] 本地自定义物品清单与主机不一致（主机={packet.HostItemCount}项），正在后台尝试重新同步，建议本局结束后重启客户端。";
        Log.LogWarning($"[CustomItems.Fika] {msg} HostHash={packet.HostHash}");
        TryShowInGameWarning(msg);

        // Background re-sync so local cache is up to date for subsequent uses / next raid
        Task.Run(() =>
        {
            try { CustomItemsClientPlugin.Sync?.SyncFromServer(); } catch { }
        });
    }

    private static void TryShowInGameWarning(string message)
    {
        try
        {
            var notifType = typeof(Player).Assembly.GetType("NotificationManagerClass");
            var method = notifType?.GetMethod("DisplayWarningNotification", BindingFlags.Public | BindingFlags.Static);
            if (method != null)
            {
                var ps = method.GetParameters();
                if (ps.Length == 1)
                    method.Invoke(null, new object[] { message });
                else if (ps.Length == 2)
                    method.Invoke(null, new object[] { message, ps[1].HasDefaultValue ? ps[1].DefaultValue! : 1 });
            }
        }
        catch { }
    }

    private void OnLocalAudioStageTriggered(string tplId, string stage, ushort useSeq)
    {
        var net = _netManager;
        if (net == null || FikaBackendUtils.IsSinglePlayer) return;

        var packet = new CustomItemAudioPacket
        {
            PlayerNetId = net.NetId,
            Action = 0,
            ItemTpl = tplId,
            Stage = stage,
            UseSeq = useSeq
        };
        net.SendData(ref packet, DeliveryMethod.ReliableOrdered, broadcast: true);
    }

    private void OnLocalAudioSessionStopped(string tplId, ushort useSeq)
    {
        var net = _netManager;
        if (net == null || FikaBackendUtils.IsSinglePlayer) return;

        var packet = new CustomItemAudioPacket
        {
            PlayerNetId = net.NetId,
            Action = 1,
            ItemTpl = tplId,
            Stage = string.Empty,
            UseSeq = useSeq
        };
        net.SendData(ref packet, DeliveryMethod.ReliableOrdered, broadcast: true);
    }

    private void OnAudioPacketReceivedServer(CustomItemAudioPacket packet, NetPeer senderPeer)
    {
        if (FikaBackendUtils.IsHeadless) return;
        HandleRemoteAudioPacket(packet);
    }

    private void OnAudioPacketReceivedClient(CustomItemAudioPacket packet)
    {
        if (FikaBackendUtils.IsHeadless) return;
        HandleRemoteAudioPacket(packet);
    }

    private void HandleRemoteAudioPacket(CustomItemAudioPacket packet)
    {
        var net = _netManager;
        if (net != null && packet.PlayerNetId == net.NetId) return;

        long remoteSessionId = 0x5F00_0000_0000L | ((long)(uint)packet.PlayerNetId << 16) | packet.UseSeq;
        if (packet.Action == 1)
        {
            CustomItemsClientPlugin.Audio?.StopSession(remoteSessionId, packet.ItemTpl, isLocalPlayer: false);
            return;
        }

        Vector3? pos = null;
        Transform? followTarget = null;
        if (CoopHandler.TryGetCoopHandler(out var coop) &&
            coop.Players.TryGetValue(packet.PlayerNetId, out var remotePlayer) &&
            remotePlayer != null)
        {
            pos = remotePlayer.Position;
            followTarget = remotePlayer.transform;
        }

        CustomItemsClientPlugin.Audio?.TriggerStage(remoteSessionId, packet.ItemTpl, packet.Stage, pos, isLocalPlayer: false, followTarget);
    }
}

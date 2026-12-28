using System.Reflection;
using BepInEx;
using BepInEx.Unity.IL2CPP;
using CustomItems.Client;
using CustomItems.Client.Services;
using CustomItems.Fika.Packets;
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

[BepInPlugin("com.akamekaga.customitems.fika", "Custom Items Framework Fika Compat", "1.1.2")]
[BepInDependency("com.fika.core", BepInDependency.DependencyFlags.HardDependency)]
[BepInDependency(CustomItemsClientPlugin.PluginGuid, BepInDependency.DependencyFlags.HardDependency)]
public sealed class FikaCompatPlugin : BasePlugin
{
    private Harmony? _harmony;

    public override void Load()
    {
        Log.LogInfo("[CustomItems.Fika] 正在加载 Project Fika 3.0 联机兼容模块...");

        FikaEventDispatcher.SubscribeEvent<FikaNetworkManagerCreatedEvent>(OnNetManagerCreated);
        FikaEventDispatcher.SubscribeEvent<FikaRaidStartedEvent>(OnRaidStarted);

        if (CustomItemsClientPlugin.Audio != null)
        {
            CustomItemsClientPlugin.Audio.LocalStageTriggered += OnLocalAudioStageTriggered;
            CustomItemsClientPlugin.Audio.LocalSessionStopped += OnLocalAudioSessionStopped;
        }

        TryPatchObservedMedsController();
    }

    private void TryPatchObservedMedsController()
    {
        try
        {
            var fikaAsm = typeof(FikaBackendUtils).Assembly;
            var obsType = fikaAsm.GetTypes().FirstOrDefault(t => t.Name == "ObservedMedsController");
            if (obsType == null) return;

            var targetMethod = AccessTools.Method(obsType, "ObservedStart")
                               ?? AccessTools.Method(obsType, "Spawn");
            if (targetMethod == null) return;

            _harmony = new Harmony("com.akamekaga.customitems.fika.observed");
            var postfix = typeof(FikaCompatPlugin).GetMethod(nameof(ObservedMedsStartPostfix), BindingFlags.Static | BindingFlags.NonPublic);
            _harmony.Patch(targetMethod, postfix: new HarmonyMethod(postfix));
            Log.LogInfo($"[CustomItems.Fika] 已挂载远程队友手持模型补丁: {obsType.FullName}.{targetMethod.Name}");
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
            if (__instance is not Player.MedsController ctrl) return;
            var item = ctrl.GetItem();
            if (item == null) return;
            var tplId = item.StringTemplateId;
            if (CustomItemsClientPlugin.Sync == null || !CustomItemsClientPlugin.Sync.TryGetItem(tplId, out _))
                return;

            var ctrlGo = ctrl.ControllerGameObject;
            if (ctrlGo != null)
            {
                CustomItemsClientPlugin.Models?.TryApplySwap(ctrlGo, tplId, ModelSlotContext.ThirdPerson);
            }
        }
        catch { }
    }

    public override bool Unload()
    {
        _harmony?.UnpatchSelf();
        FikaEventDispatcher.UnsubscribeEvent<FikaNetworkManagerCreatedEvent>(OnNetManagerCreated);
        FikaEventDispatcher.UnsubscribeEvent<FikaRaidStartedEvent>(OnRaidStarted);

        if (CustomItemsClientPlugin.Audio != null)
        {
            CustomItemsClientPlugin.Audio.LocalStageTriggered -= OnLocalAudioStageTriggered;
            CustomItemsClientPlugin.Audio.LocalSessionStopped -= OnLocalAudioSessionStopped;
        }
        return base.Unload();
    }

    private void OnNetManagerCreated(FikaNetworkManagerCreatedEvent e)
    {
        // Rule 4: ALWAYS register every custom packet on BOTH FikaServer and FikaClient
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

    private void OnRaidStarted(FikaRaidStartedEvent e)
    {
        // Clients report their manifest hash to host for consistency verification
        if (!FikaBackendUtils.IsClient) return;

        var net = FikaGlobals.NetworkManager;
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
            FikaGlobals.NetworkManager?.SendDataToPeer(ref notice, DeliveryMethod.ReliableOrdered, senderPeer);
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
        Log.LogWarning($"[CustomItems.Fika] 主机提示：本地自定义物品清单与主机不一致（主机物品数={packet.HostItemCount}, Hash={packet.HostHash}）。请重启游戏以从服务器重新拉取最新资源。");
    }

    private void OnLocalAudioStageTriggered(string tplId, string stage)
    {
        var net = FikaGlobals.NetworkManager;
        if (net == null || FikaBackendUtils.IsSinglePlayer) return;

        var packet = new CustomItemAudioPacket
        {
            PlayerNetId = net.NetId,
            Action = 0,
            ItemTpl = tplId,
            Stage = stage
        };
        // Rule 5: broadcast: true auto-forwards to all other clients AND invokes server callback once.
        net.SendData(ref packet, DeliveryMethod.ReliableOrdered, broadcast: true);
    }

    private void OnLocalAudioSessionStopped(string tplId)
    {
        var net = FikaGlobals.NetworkManager;
        if (net == null || FikaBackendUtils.IsSinglePlayer) return;

        var packet = new CustomItemAudioPacket
        {
            PlayerNetId = net.NetId,
            Action = 1,
            ItemTpl = tplId,
            Stage = string.Empty
        };
        net.SendData(ref packet, DeliveryMethod.ReliableOrdered, broadcast: true);
    }

    private void OnAudioPacketReceivedServer(CustomItemAudioPacket packet, NetPeer senderPeer)
    {
        // Rule 5: NEVER re-broadcast here (client already sent with broadcast: true).
        // Rule 8: Respect Headless hosts — do not play audio on Headless.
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
        var net = FikaGlobals.NetworkManager;
        if (net != null && packet.PlayerNetId == net.NetId) return;

        int remoteSessionId = unchecked((int)0x5F000000) ^ packet.PlayerNetId;
        if (packet.Action == 1)
        {
            CustomItemsClientPlugin.Audio?.StopSession(remoteSessionId, packet.ItemTpl, isLocalPlayer: false);
            return;
        }

        Vector3? pos = null;
        if (CoopHandler.TryGetCoopHandler(out var coop) &&
            coop.Players.TryGetValue(packet.PlayerNetId, out var remotePlayer) &&
            remotePlayer != null)
        {
            pos = remotePlayer.Position;
        }

        CustomItemsClientPlugin.Audio?.TriggerStage(remoteSessionId, packet.ItemTpl, packet.Stage, pos, isLocalPlayer: false);
    }
}

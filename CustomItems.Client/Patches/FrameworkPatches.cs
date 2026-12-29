using System.Collections.Concurrent;
using AnimationEventSystem;
using CustomItems.Client.Services;
using EFT;
using EFT.AssetsManager;
using EFT.Interactive;
using EFT.InventoryLogic;
using EFT.UI.DragAndDrop;
using EFT.UI.WeaponModding;
using HarmonyLib;
using Il2CppInterop.Runtime.InteropTypes;
using UnityEngine;

namespace CustomItems.Client.Patches;

/// <summary>
/// Safe IL2CPP Harmony patches (avoids ICF-merged [SharedBodyAttribute] stubs):
/// 1. Custom item icons (ItemViewFactory.LoadItemIcon)
/// 2. First-person / third-person model swap + multi-stage audio using native Il2Cpp Pointer session keys
///    (works identically on both SPT 5.0.0 and SPT 5.0.1!)
/// 3. Action stage audio triggered via non-ICF AnimationEventsEmitter.SendEvent
/// 4. Dropped / loot model swap (LootItem.Init)
/// 5. Stash 3D preview model swap (WeaponPreview.PositionGameObject)
/// 6. Safe pool restoration for both meshes and muted AudioSources (AssetPoolObject.ReturnToPool)
/// </summary>
public static class FrameworkPatches
{
    /// <summary>
    /// Universal IL2CPP null check that NEVER emits Il2CppObjectBase.op_Equality / op_Inequality
    /// (which does not exist in SPT 5.0.0's Il2CppInterop.Runtime 1.6.0.0) while checking native Pointer != 0.
    /// </summary>
    private static bool IsIl2CppNull(Il2CppObjectBase? obj) =>
        obj is null || obj.Pointer == IntPtr.Zero;

    private static bool ShouldSkipNonLocalAudio(bool isLocal, Player? player) =>
        !isLocal &&
        CustomItemsClientPlugin.Audio?.ExternalRemoteAudioSyncActive == true &&
        (player == null || !player.IsAI);

    public static void ApplyAll(Harmony harmony)
    {
        harmony.PatchAll(typeof(IconPatch));
        harmony.PatchAll(typeof(MedsLifecyclePatch));
        harmony.PatchAll(typeof(ActionEventPatch));
        harmony.PatchAll(typeof(LootAndPoolPatch));
        harmony.PatchAll(typeof(StashPreviewPatch));
    }

    [HarmonyPatch(typeof(ItemViewFactory), nameof(ItemViewFactory.LoadItemIcon))]
    internal static class IconPatch
    {
        [HarmonyPostfix]
        public static void Postfix(Item item, ref ItemIcon __result)
        {
            if (IsIl2CppNull(item) || IsIl2CppNull(__result)) return;
            var tplId = item.StringTemplateId;
            int w = 1, h = 1;
            try
            {
                var cell = item.CalculateCellSize();
                w = Math.Max(1, cell.X);
                h = Math.Max(1, cell.Y);
            }
            catch { }

            var customSprite = CustomItemsClientPlugin.Icons?.GetCustomSprite(tplId, w, h);
            if (customSprite == null) return;

            __result.Sprite = customSprite;
            __result.NotifyChanged();
        }
    }

    [HarmonyPatch]
    public static class MedsLifecyclePatch
    {
        internal sealed class ActiveSessionInfo
        {
            public long SessionId;
            public string TplId = string.Empty;
            public Player? Player;
            public bool IsLocal;
            public long EmitterPtr;
            public bool ActionTriggered;
        }

        private static readonly ConcurrentDictionary<long, ActiveSessionInfo> ActiveSessions = new();
        private static readonly ConcurrentDictionary<long, ActiveSessionInfo> SessionsByEmitter = new();
        private static readonly ConcurrentDictionary<long, byte> CompletedSessions = new();

        public static long GetNativeSessionId(Player.MedsController ctrl) => ctrl.Pointer.ToInt64();

        [HarmonyPostfix]
        [HarmonyPatch(typeof(Player.MedsController), nameof(Player.MedsController.Spawn))]
        public static void OnSpawnPostfix(Player.MedsController __instance) => HandleStart(__instance);

        [HarmonyPostfix]
        [HarmonyPatch(typeof(Player.MedsController.MedsInHandsOperation), nameof(Player.MedsController.MedsInHandsOperation.Start))]
        public static void OnOperationStartPostfix(Player.MedsController.MedsInHandsOperation __instance)
        {
            if (!IsIl2CppNull(__instance) && __instance._controller != null)
                HandleStart(__instance._controller);
        }

        public static void HandleStart(Player.MedsController? ctrl)
        {
            try
            {
                if (ctrl == null) return;
                long sessionId = GetNativeSessionId(ctrl);
                if (sessionId == 0) return;

                var item = ctrl.GetItem();
                if (IsIl2CppNull(item)) return;
                var tplId = item.StringTemplateId;
                if (CustomItemsClientPlugin.Sync == null || !CustomItemsClientPlugin.Sync.TryGetItem(tplId, out _))
                    return;

                var player = ctrl._player;
                bool isLocal = player != null && player.IsYourPlayer;
                var emitter = ctrl.AnimationEventsEmitter;
                long emitterPtr = !IsIl2CppNull(emitter) ? emitter.Pointer.ToInt64() : 0;

                var info = new ActiveSessionInfo
                {
                    SessionId = sessionId,
                    TplId = tplId,
                    Player = player,
                    IsLocal = isLocal,
                    EmitterPtr = emitterPtr
                };

                if (!ActiveSessions.TryAdd(sessionId, info))
                    return;

                if (emitterPtr != 0)
                    SessionsByEmitter[emitterPtr] = info;

                var ctrlGo = ctrl.ControllerGameObject;

                // 1. Model swap (preserves 100% vanilla hand animations)
                CustomItemsClientPlugin.Models?.TryApplySwap(
                    ctrlGo,
                    tplId,
                    isLocal ? ModelSlotContext.FirstPerson : ModelSlotContext.ThirdPerson);

                // 2. Mute vanilla AudioSources on controller (tracked inside ModelSwapManager for pool-safe unmuting)
                if (CustomItemsClientPlugin.Audio != null && CustomItemsClientPlugin.Audio.ShouldMuteVanilla(tplId) && ctrlGo != null)
                {
                    CustomItemsClientPlugin.Models?.MuteVanillaAudioSources(ctrlGo);
                }

                // 3. Trigger Start stage custom audio (skip remote human players when Fika packet sync is active; keep local & AI bots)
                if (!ShouldSkipNonLocalAudio(isLocal, player))
                {
                    Vector3? pos = player != null ? player.Position : null;
                    Transform? follow = !isLocal && player != null ? player.transform : null;
                    CustomItemsClientPlugin.Audio?.TriggerStage(sessionId, tplId, "Start", pos, isLocal, follow);
                }
            }
            catch (Exception ex)
            {
                CustomItemsClientPlugin.LoggerInstance?.LogError($"[CustomItems] MedsController 启动补丁异常: {ex.Message}");
            }
        }

        internal static void TryTriggerActionForEmitter(long emitterPtr, string? eventName)
        {
            if (emitterPtr == 0 || string.IsNullOrWhiteSpace(eventName)) return;
            if (!eventName.Contains("ThirdAction", StringComparison.OrdinalIgnoreCase) &&
                !eventName.Contains("UseItem", StringComparison.OrdinalIgnoreCase))
            {
                return;
            }

            if (!SessionsByEmitter.TryGetValue(emitterPtr, out var info)) return;
            if (info.ActionTriggered) return;
            info.ActionTriggered = true;

            if (ShouldSkipNonLocalAudio(info.IsLocal, info.Player))
                return;

            Vector3? pos = info.Player != null ? info.Player.Position : null;
            Transform? follow = !info.IsLocal && info.Player != null ? info.Player.transform : null;
            CustomItemsClientPlugin.Audio?.TriggerStage(info.SessionId, info.TplId, "Action", pos, info.IsLocal, follow);
        }

        [HarmonyPostfix]
        [HarmonyPatch(typeof(Player.MedsController.MedsInHandsOperation), nameof(Player.MedsController.MedsInHandsOperation.OnOutUse))]
        public static void OnEndStagePostfix(Player.MedsController.MedsInHandsOperation __instance)
        {
            try
            {
                if (IsIl2CppNull(__instance)) return;
                var ctrl = __instance._controller;
                if (ctrl == null) return;
                var item = ctrl.GetItem();
                if (IsIl2CppNull(item)) return;
                var player = ctrl._player;
                bool isLocal = player != null && player.IsYourPlayer;
                long sessionId = GetNativeSessionId(ctrl);
                CompletedSessions[sessionId] = 1;
                if (!ShouldSkipNonLocalAudio(isLocal, player))
                {
                    Vector3? pos = player != null ? player.Position : null;
                    Transform? follow = !isLocal && player != null ? player.transform : null;
                    CustomItemsClientPlugin.Audio?.TriggerStage(sessionId, item.StringTemplateId, "End", pos, isLocal, follow);
                }
            }
            catch { }
        }

        [HarmonyPrefix]
        [HarmonyPatch(typeof(Player.MedsController), nameof(Player.MedsController.Remove))]
        public static void OnRemovePrefix(Player.MedsController __instance) => CleanupController(__instance);

        [HarmonyPrefix]
        [HarmonyPatch(typeof(Player.MedsController), nameof(Player.MedsController.Destroy))]
        public static void OnDestroyPrefix(Player.MedsController __instance) => CleanupController(__instance);

        public static void CleanupController(Player.MedsController? ctrl)
        {
            if (ctrl == null) return;
            try
            {
                long sessionId = GetNativeSessionId(ctrl);
                bool completedNormally = CompletedSessions.TryRemove(sessionId, out _);
                if (!ActiveSessions.TryRemove(sessionId, out var info)) return;

                if (info.EmitterPtr != 0)
                    SessionsByEmitter.TryRemove(info.EmitterPtr, out _);

                if (!ShouldSkipNonLocalAudio(info.IsLocal, info.Player))
                {
                    CustomItemsClientPlugin.Audio?.StopSession(sessionId, info.TplId, info.IsLocal, preserveEndStage: completedNormally);
                }

                var ctrlGo = ctrl.ControllerGameObject;
                if (ctrlGo != null)
                {
                    CustomItemsClientPlugin.Models?.RestoreIfSwapped(ctrlGo);
                }
            }
            catch { }
        }
    }

    [HarmonyPatch(typeof(AnimationEventsEmitter), nameof(AnimationEventsEmitter.SendEvent))]
    internal static class ActionEventPatch
    {
        [HarmonyPostfix]
        public static void Postfix(AnimationEventsEmitter __instance, string functionName)
        {
            try
            {
                if (IsIl2CppNull(__instance)) return;
                MedsLifecyclePatch.TryTriggerActionForEmitter(__instance.Pointer.ToInt64(), functionName);
            }
            catch { }
        }
    }

    [HarmonyPatch]
    internal static class LootAndPoolPatch
    {
        [HarmonyPostfix]
        [HarmonyPatch(typeof(LootItem), nameof(LootItem.Init), new[] { typeof(Item), typeof(string), typeof(GameWorld), typeof(bool), typeof(Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppReferenceArray<MongoID>), typeof(string), typeof(bool) })]
        public static void OnLootInitPostfix(LootItem __instance, Item item)
        {
            try
            {
                if (__instance == null || IsIl2CppNull(item)) return;
                CustomItemsClientPlugin.Models?.TryApplySwap(__instance.gameObject, item.StringTemplateId, ModelSlotContext.Dropped);
            }
            catch { }
        }

        [HarmonyPrefix]
        [HarmonyPatch(typeof(AssetPoolObject), nameof(AssetPoolObject.ReturnToPool), new Type[0])]
        public static void OnReturnToPoolPrefix(AssetPoolObject __instance)
        {
            try
            {
                if (__instance != null && __instance.gameObject != null)
                    CustomItemsClientPlugin.Models?.RestoreIfSwapped(__instance.gameObject);
            }
            catch { }
        }
    }

    [HarmonyPatch(typeof(WeaponPreview), nameof(WeaponPreview.PositionGameObject))]
    internal static class StashPreviewPatch
    {
        [HarmonyPostfix]
        public static void Postfix(WeaponPreview __instance, GameObject itemGameObject)
        {
            try
            {
                if (__instance == null || itemGameObject == null) return;
                var item = __instance._currentItem;
                if (IsIl2CppNull(item)) return;
                CustomItemsClientPlugin.Models?.TryApplySwap(itemGameObject, item.StringTemplateId, ModelSlotContext.Stash);
            }
            catch { }
        }
    }
}

using EFT;
using EFT.AssetsManager;
using EFT.Interactive;
using EFT.InventoryLogic;
using EFT.UI.DragAndDrop;
using EFT.UI.WeaponModding;
using HarmonyLib;
using CustomItems.Client.Services;
using UnityEngine;

namespace CustomItems.Client.Patches;

/// <summary>
/// Safe IL2CPP Harmony patches (avoids ICF-merged empty stubs like OnPlayerDead / IEventsConsumerOnThirdAction):
/// 1. Custom item icons (ItemViewFactory.LoadItemIcon)
/// 2. First-person / third-person model swap + multi-stage audio (MedsInHandsOperation.Start / OnOutUse / MedsController.Destroy)
/// 3. Dropped / loot model swap (LootItem.Init)
/// 4. Stash 3D preview model swap (WeaponPreview.PositionGameObject)
/// 5. Safe pool restoration (AssetPoolObject.ReturnToPool)
/// </summary>
public static class FrameworkPatches
{
    public static void ApplyAll(Harmony harmony)
    {
        harmony.PatchAll(typeof(IconPatch));
        harmony.PatchAll(typeof(MedsLifecyclePatch));
        harmony.PatchAll(typeof(LootAndPoolPatch));
        harmony.PatchAll(typeof(StashPreviewPatch));
    }

    [HarmonyPatch(typeof(ItemViewFactory), nameof(ItemViewFactory.LoadItemIcon))]
    internal static class IconPatch
    {
        [HarmonyPostfix]
        public static void Postfix(Item item, ref ItemIcon __result)
        {
            if (item == null || __result == null) return;
            var tplId = item.StringTemplateId;
            var customSprite = CustomItemsClientPlugin.Icons?.GetCustomSprite(tplId);
            if (customSprite == null) return;

            __result.Sprite = customSprite;
            __result.NotifyChanged();
        }
    }

    [HarmonyPatch]
    internal static class MedsLifecyclePatch
    {
        private static readonly HashSet<int> StartedSessions = new();
        private static readonly HashSet<int> CompletedSessions = new();

        [HarmonyPostfix]
        [HarmonyPatch(typeof(Player.MedsController), nameof(Player.MedsController.Spawn))]
        public static void OnSpawnPostfix(Player.MedsController __instance) => HandleStart(__instance);

        [HarmonyPostfix]
        [HarmonyPatch(typeof(Player.MedsController.MedsInHandsOperation), nameof(Player.MedsController.MedsInHandsOperation.Start))]
        public static void OnOperationStartPostfix(Player.MedsController.MedsInHandsOperation __instance)
        {
            if (__instance != null && __instance._controller != null)
                HandleStart(__instance._controller);
        }

        private static void HandleStart(Player.MedsController? ctrl)
        {
            try
            {
                if (ctrl == null) return;
                int sessionId = ctrl.GetHashCode();
                if (!StartedSessions.Add(sessionId)) return;

                var item = ctrl.GetItem();
                if (item == null) return;
                var tplId = item.StringTemplateId;
                if (CustomItemsClientPlugin.Sync == null || !CustomItemsClientPlugin.Sync.TryGetItem(tplId, out _))
                    return;

                var player = ctrl._player;
                bool isLocal = player != null && player.IsYourPlayer;
                var ctrlGo = ctrl.ControllerGameObject;

                // 1. Model swap (preserves 100% vanilla hand animations)
                CustomItemsClientPlugin.Models?.TryApplySwap(
                    ctrlGo,
                    tplId,
                    isLocal ? ModelSlotContext.FirstPerson : ModelSlotContext.ThirdPerson);

                // 2. Mute vanilla AudioSources on controller if requested
                if (CustomItemsClientPlugin.Audio != null && CustomItemsClientPlugin.Audio.ShouldMuteVanilla(tplId) && ctrlGo != null)
                {
                    foreach (var src in ctrlGo.GetComponentsInChildren<AudioSource>(true))
                    {
                        if (src != null) src.mute = true;
                    }
                }

                // 3. Trigger Start stage custom audio (plus Action stage if any configured with delay)
                Vector3? pos = player != null ? player.Position : null;
                CustomItemsClientPlugin.Audio?.TriggerStage(sessionId, tplId, "Start", pos, isLocal);
                CustomItemsClientPlugin.Audio?.TriggerStage(sessionId, tplId, "Action", pos, isLocal);
            }
            catch (Exception ex)
            {
                CustomItemsClientPlugin.LoggerInstance?.LogError($"[CustomItems] MedsController 启动补丁异常: {ex.Message}");
            }
        }

        [HarmonyPostfix]
        [HarmonyPatch(typeof(Player.MedsController.MedsInHandsOperation), nameof(Player.MedsController.MedsInHandsOperation.OnOutUse))]
        public static void OnEndStagePostfix(Player.MedsController.MedsInHandsOperation __instance)
        {
            try
            {
                var ctrl = __instance?._controller;
                if (ctrl == null) return;
                var item = ctrl.GetItem();
                if (item == null) return;
                var player = ctrl._player;
                bool isLocal = player != null && player.IsYourPlayer;
                Vector3? pos = player != null ? player.Position : null;
                int sessionId = ctrl.GetHashCode();
                CompletedSessions.Add(sessionId);
                CustomItemsClientPlugin.Audio?.TriggerStage(sessionId, item.StringTemplateId, "End", pos, isLocal);
            }
            catch { }
        }

        [HarmonyPrefix]
        [HarmonyPatch(typeof(Player.MedsController), nameof(Player.MedsController.Remove))]
        public static void OnRemovePrefix(Player.MedsController __instance) => CleanupController(__instance);

        [HarmonyPrefix]
        [HarmonyPatch(typeof(Player.MedsController), nameof(Player.MedsController.Destroy))]
        public static void OnDestroyPrefix(Player.MedsController __instance) => CleanupController(__instance);

        private static void CleanupController(Player.MedsController? ctrl)
        {
            if (ctrl == null) return;
            try
            {
                int sessionId = ctrl.GetHashCode();
                bool completedNormally = CompletedSessions.Remove(sessionId);
                if (!StartedSessions.Remove(sessionId)) return;

                var item = ctrl.GetItem();
                var player = ctrl._player;
                bool isLocal = player != null && player.IsYourPlayer;

                CustomItemsClientPlugin.Audio?.StopSession(sessionId, item?.StringTemplateId, isLocal, preserveEndStage: completedNormally);

                var ctrlGo = ctrl.ControllerGameObject;
                if (ctrlGo != null)
                {
                    CustomItemsClientPlugin.Models?.RestoreIfSwapped(ctrlGo);
                    foreach (var src in ctrlGo.GetComponentsInChildren<AudioSource>(true))
                    {
                        if (src != null) src.mute = false;
                    }
                }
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
                if (__instance == null || item == null) return;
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
                if (item == null) return;
                CustomItemsClientPlugin.Models?.TryApplySwap(itemGameObject, item.StringTemplateId, ModelSlotContext.Stash);
            }
            catch { }
        }
    }
}

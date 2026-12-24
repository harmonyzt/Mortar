using System;
using System.Collections.Generic;
using System.Reflection;
using CommonAssets.Scripts.ArtilleryShelling.Client;
using EFT;
using EFT.InventoryLogic;
using HarmonyLib;
using SPTushonka.Reflection.Patching;
using UnityEngine;

namespace Mortar.Patches
{
    internal class EyeGripPatch : ModulePatch
    {
        private sealed class Grip
        {
            internal UsableHandsPrefab Hands;
            internal Transform Original;
            internal Transform Offset;
        }

        private static readonly Dictionary<IntPtr, Grip> Grips = new Dictionary<IntPtr, Grip>();

#pragma warning disable SPT0001 // The Eye is created through a delegate, which is not inlined
        protected override MethodBase GetTargetMethod() =>
            AccessTools.Method(typeof(ObjectsFactory), "CreateItemUsablePrefab",
                new[] { typeof(Item), typeof(IPlayer) });
#pragma warning restore SPT0001

        [PatchPostfix]
        private static void Postfix(Item __0, GameObject __result)
        {
            if (!Plugin.Enable.Value || !EyeWarning.IsEye(__0) || __result == null)
            {
                return;
            }

            var hands = __result.GetComponent<UsableHandsPrefab>();
            if (hands == null || hands.ItemSpawnTransform == null)
            {
                Plugin.LogSource.LogWarning("[Mortar] Eye grip attachment was not found.");
                return;
            }

            var offset = new GameObject("Mortar_EyeGrip").transform;
            offset.SetParent(hands.ItemSpawnTransform, false);
            
            // Match the Eye's Y-axis case and base pivot to the jammer's Z-axis case center
            offset.localRotation = Quaternion.Euler(90f, 0f, 0f);
            offset.localPosition = new Vector3(0f, 0.0002f, -0.102f);
            Grips[hands.Pointer] = new Grip { Hands = hands, Original = hands.ItemSpawnTransform, Offset = offset };
            hands.ItemSpawnTransform = offset;
        }

        internal static void Restore(WeaponPrefab prefab)
        {
            if (Grips.Count == 0 || !Grips.Remove(prefab.Pointer, out Grip grip))
            {
                return;
            }

            grip.Hands.ItemSpawnTransform = grip.Original;

            if (grip.Offset != null)
            {
                UnityEngine.Object.Destroy(grip.Offset.gameObject);
            }
        }
    }

    internal class EyeGripResetPatch : ModulePatch
    {
        protected override MethodBase GetTargetMethod() => AccessTools.Method(typeof(WeaponPrefab), "ReturnToPool");

        // Restore after native cleanup has returned the attached item to its pool
        [PatchPostfix]
        private static void Postfix(WeaponPrefab __instance) => EyeGripPatch.Restore(__instance);
    }

    // VisualPass calls this right before it applies the hand IK, so both weights can be set here.
    // Zero hand IK and an unlocked shoulder leave the left arm on its body pose.
    internal class EyeShoulderPatch : ModulePatch
    {
        protected override MethodBase GetTargetMethod() => AccessTools.Method(typeof(PlayerBones), "SetShoulders");

        [PatchPrefix]
        private static void Prefix(PlayerBones __instance, ref float str)
        {
            if (!EyeWarning.LeftArmActive)
            {
                return;
            }

            Player player = EyeWarning.LocalPlayer;
            if (player == null || player.PlayerBones != __instance || !EyeLeftArmPosePatch.UseBodyPose(player))
            {
                return;
            }

            str = 0f;
            player._firstPersonLeftHand = 0f;
            player._smoothLW = 0f;
        }
    }

    internal class EyeLeftArmPosePatch : ModulePatch
    {
        protected override MethodBase GetTargetMethod() => AccessTools.Method(typeof(Player), "VisualPass");

        internal static bool UseBodyPose(Player player) => player.FirstPersonPointOfView &&
                                                           EyeWarning.ControlsLeftArm(player);

        [PatchPostfix]
        private static void Postfix(Player __instance)
        {
            if (!EyeWarning.LeftArmActive || !UseBodyPose(__instance) || !__instance.HealthController.IsAlive)
            {
                return;
            }

            var bones = __instance.PlayerBones;
            Transform upper = bones.Shoulders[0];
            Transform forearm = bones.Forearms[0];
            Transform hand = bones.LeftPalm;

            if (upper == null || forearm == null || hand == null)
            {
                return;
            }

            Vector3 down = (bones.Pelvis.position - bones.Spine3.position).normalized;
            Vector3 outward = -__instance.Transform.right;

            // Cover the draw too; blending from the native pose exposes its raised left hand
            upper.rotation = Quaternion.FromToRotation(forearm.position - upper.position, down + outward * 0.08f) *
                             upper.rotation;

            forearm.rotation =
                Quaternion.FromToRotation(hand.position - forearm.position,
                    down + __instance.Transform.forward * 0.12f) * forearm.rotation;
        }
    }

    internal class EyeSwitchSoundPatch : ModulePatch
    {
#pragma warning disable SPT0003 // The shared body only serves the same class
        protected override MethodBase GetTargetMethod() =>
            AccessTools.Method(typeof(BaseSoundPlayer), "SoundEventHandler");
#pragma warning restore SPT0003

        [PatchPrefix]
        private static bool Prefix(BaseSoundPlayer __instance, string soundName)
        {
            if ((soundName != "Switch" && soundName != "Place") || !CoopSupport.Enabled)
            {
                return true;
            }

            Player player = __instance.playersBridge?.iPlayer?.TryCast<Player>();
            if (player == null)
            {
                return true;
            }

            if (soundName == "Switch")
            {
                return EyeWarning.OnSwitchSound(__instance, player);
            }

            return !(player.HandsController is Player.QuickUseItemController hands) || !EyeWarning.IsEye(hands.Item);
        }
    }

    internal class EyeUseCompletePatch : ModulePatch
    {
#pragma warning disable SPT0003 // The shared body only serves the same class
        protected override MethodBase GetTargetMethod() =>
            AccessTools.Method(typeof(Player.QuickUseItemController), "OnUseCompleteAction");
#pragma warning restore SPT0003

        [PatchPrefix]
        private static void Prefix(Player.QuickUseItemController __instance) => EyeWarning.OnUseCompleted(__instance);
    }

    // Debugging here, dont enable
    // internal class EyeProbeSpawnPatch : ModulePatch
    // {
    //     protected override MethodBase GetTargetMethod() =>
    //         AccessTools.Method(typeof(Player.QuickUseItemController), "Spawn");
    //
    //     [PatchPostfix]
    //     private static void Postfix(Player.QuickUseItemController __instance) => EyeAnimationProbe.Begin(__instance);
    // }

    internal class EyeAlarmPatch : ModulePatch
    {
        protected override MethodBase GetTargetMethod() =>
            AccessTools.Method(typeof(ArtilleryAlarmLogic), "InvokeAlarmSignal");

        [PatchPrefix]
        private static bool Prefix(ArtilleryAlarmLogic __instance, IPlayer player)
        {
            if (!CoopSupport.Enabled)
            {
                return true;
            }

            if (CoopSupport.IsHeadless || EyeWarning.IsMuted(player))
            {
                return false;
            }

            if (!EyeWarning.TracksAlarm(player))
            {
                return true;
            }

            // Same sound as the game plays for your own Eye, but the game doesn't keep the handle to stop it
            if (player.HealthController.IsAlive)
            {
                AudioHandle alarm = MonoBehaviourSingleton<BetterAudio>.Instance.PlayNonspatial(__instance._alarmSound)
                    .InGroup(BetterAudio.AudioSourceGroupType.Nonspatial)
                    .WithVolume(ArtilleryAlarmLogic.ALARM_SOUND_VOLUME)
                    .Start();
                EyeWarning.TrackAlarm(alarm);
            }

            return false;
        }
    }
}

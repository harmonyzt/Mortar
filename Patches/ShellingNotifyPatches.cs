using System.Linq;
using System.Reflection;
using CommonAssets.Scripts.ArtilleryShelling.Client;
using EFT;
using EFT.Communications;
using EFT.GlobalEvents;
using EFT.GlobalEvents.ArtilleryShellingEcents;
using HarmonyLib;
using SPTushonka.Reflection.Patching;
using UnityEngine;

namespace Mortar.Patches
{
    /// <summary>
    /// SPT locale data has no "ShellingWarningMessage" key, so we gotta have custom thing
    /// </summary>
    internal class ShellingWarningPatch : ModulePatch
    {
        protected override MethodBase GetTargetMethod()
        {
            // ShowNotifyMessage itself is inlined into this
            return AccessTools.Method(typeof(ArtilleryAlarmLogic), nameof(ArtilleryAlarmLogic.NotifyProcess));
        }

        [PatchPrefix]
        private static bool Prefix(ArtilleryAlarmLogic __instance)
        {
            // The game shows a queued message once it has waited this long
            if (!CoopSupport.Enabled || __instance._notifyMessageQueue.Count == 0 ||
                __instance._elapseNotifyTime + Time.deltaTime < ArtilleryAlarmLogic.SHELLING_NOTIFY_HOLD_TIME)
            {
                return true;
            }

            EyeWarning.Queue();

            // solo fallback
            if (!CoopSupport.IsClient)
            {
                MapSiren.Trigger();
            }

            if (Plugin.EnableWarningText.Value && string.IsNullOrEmpty(Plugin.CustomWarningText.Value))
            {
                return true;
            }

            // Take the message out in place of the game, so that its own notification stays away
            __instance._notifyMessageQueue.Dequeue();
            __instance._elapseNotifyTime = 0f;

            if (Plugin.EnableWarningText.Value && !CoopSupport.IsHeadless)
            {
                NotificationManager.DisplayMessageNotification(Plugin.CustomWarningText.Value);
            }

            return false;
        }
    }

    /// <summary>
    /// Show the configured text instead of the raw key. (because SPT doesn't have a locale key for it)
    /// </summary>
    internal class ShellingBusyPatch : ModulePatch
    {
        protected override MethodBase GetTargetMethod()
        {
            return AccessTools.Method(typeof(ArtilleryAlarmLogic), nameof(ArtilleryAlarmLogic.OnNotifyEvent));
        }

        [PatchPrefix]
        private static bool Prefix(NotifyEvent notifyEvent)
        {
            // The game's own handler throws without a local player
            if (GamePlayerOwner.MyPlayer == null)
            {
                return false;
            }

            if (!Plugin.Enable.Value || notifyEvent == null)
            {
                return true;
            }

            if (notifyEvent.MessageType != NotifyEvent.EMessageType.ArtilleryBusy)
            {
                return true;
            }

            if (notifyEvent.ReceiverId != GamePlayerOwner.MyPlayer.RaidId)
            {
                return true;
            }

            if (string.IsNullOrEmpty(Plugin.CustomBusyText.Value))
            {
                return true;
            }

            NotificationManager.DisplayMessageNotification(Plugin.CustomBusyText.Value);

            return false;
        }
    }

    /// <summary>
    /// This notifies players carrying the artillery detector
    /// </summary>
    internal class ShellingNotifyEveryonePatch : ModulePatch
    {
        protected override MethodBase GetTargetMethod()
        {
            // ReceiveShellingNotificationToPlayers itself is inlined into this
            return AccessTools.Method(typeof(ArtilleryAlarmLogic),
                nameof(ArtilleryAlarmLogic.OnReceiveShellingNotify));
        }

        [PatchPrefix]
        private static bool Prefix(ArtilleryAlarmLogic __instance, ShellingNotifyEvent notifyEvent)
        {
            // The game's own handler throws without a local player or a player list
            Player myPlayer = GamePlayerOwner.MyPlayer;
            if (myPlayer == null || notifyEvent == null)
            {
                return false;
            }

            bool listed = notifyEvent.PlayersIDs != null && notifyEvent.PlayersIDs.Contains(myPlayer.RaidId);
            if (listed || (CoopSupport.Enabled && CoopSupport.WarnEveryone))
            {
                __instance._notifyMessageQueue.Enqueue(notifyEvent.ZoneId);
            }

            return false;
        }
    }

    /// <summary>
    /// CheckPlayersAlertState() only feeds alarm stages / beeps to players holding item 6655e35b6bc645cb7b059912.
    /// This makes the local player count as carrying it.
    /// </summary>
    internal class ForceDetectorPatch : ModulePatch
    {
        protected override MethodBase GetTargetMethod()
        {
            return AccessTools.Method(typeof(ArtilleryShellingControllerServer),
                nameof(ArtilleryShellingControllerServer.HasDetector));
        }

        [PatchPrefix]
        private static bool Prefix(Player player, ref bool __result)
        {
            if (!CoopSupport.Enabled || !CoopSupport.ForceDetector || player == null)
            {
                return true;
            }

            Player myPlayer = GamePlayerOwner.MyPlayer;
            if (myPlayer != null && myPlayer.RaidId == player.RaidId)
            {
                __result = true;

                return false;
            }

            return true;
        }
    }
}
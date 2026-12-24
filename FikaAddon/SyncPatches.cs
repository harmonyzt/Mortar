using System.Reflection;
using CommonAssets.Scripts.ArtilleryShelling.Client;
using Comfort.Common;
using EFT;
using Fika.Core.Main.GameMode;
using Fika.Core.Main.Players;
using Fika.Core.Main.Utils;
using HarmonyLib;
using SPTushonka.Reflection.Patching;

namespace Mortar.Fika
{
    internal class MapSetupPatch : ModulePatch
    {
        protected override MethodBase GetTargetMethod() =>
            AccessTools.Method(typeof(BaseGameController), nameof(BaseGameController.InitShellingController));

        [PatchPrefix]
        private static void Prefix(GameWorld gameWorld, JsonType.LocationSettings.Location location)
        {
            // Fika doesn't use LocalGame.Run, which the base mod patches for solo raids
            CoopSupport.HostRules = null;
            CoopSupport.PrepareMap(gameWorld.LocationId, FikaBackendUtils.IsClient);
            if (location.Id != gameWorld.LocationId)
            {
                CoopSupport.PrepareMap(location.Id, FikaBackendUtils.IsClient);
            }

            SyncPlugin.Instance.BeginRaid();
        }

        [PatchPostfix]
        private static void Postfix() => SyncPlugin.Instance.HostReady();
    }

    internal class PlayerReadyPatch : ModulePatch
    {
        protected override MethodBase GetTargetMethod() =>
            AccessTools.Method(typeof(ObservedPlayer), nameof(ObservedPlayer.InitObservedPlayer));

        [PatchPostfix]
        private static void Postfix(ObservedPlayer __instance) => SyncPlugin.Instance.ApplyPlayerState(__instance);
    }

    internal class ClientReadyPatch : ModulePatch
    {
        protected override MethodBase GetTargetMethod() =>
            AccessTools.Method(typeof(ArtilleryShellingControllerClient), nameof(ArtilleryShellingControllerClient.Init));

        [PatchPostfix]
        private static void Postfix() => SyncPlugin.Instance.ClientReady();
    }

    internal class ProjectileSettingsPatch : ModulePatch
    {
        // The pool's own GetProjectile is inlined into this
        protected override MethodBase GetTargetMethod() =>
            AccessTools.Method(typeof(ArtilleryShellingControllerClient),
                nameof(ArtilleryShellingControllerClient.CreateActiveProjectile));

        [PatchPostfix]
        private static void Postfix(ArtilleryProjectileClient __result)
        {
            // The native pool prewarms before the client's settings handshake completes
            if (CoopSupport.Enabled && __result != null)
            {
                __result.SetExplosiveItemParams(
                    Singleton<GlobalConfiguration>.Instance.ArtilleryShelling.ProjectileExplosionParams);
            }
        }
    }

    internal class HumanDetectorPatch : ModulePatch
    {
        protected override MethodBase GetTargetMethod() =>
            AccessTools.Method(typeof(ArtilleryShellingControllerServer),
                nameof(ArtilleryShellingControllerServer.HasDetector));

        [PatchPrefix]
        private static bool Prefix(Player player, ref bool __result)
        {
            if (CoopSupport.Enabled && CoopSupport.ForceDetector && FikaBackendUtils.IsServer
                && player is FikaPlayer && !player.IsAI)
            {
                __result = true;

                return false;
            }

            return true;
        }
    }
}

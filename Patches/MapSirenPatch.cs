using System.Reflection;
using HarmonyLib;
using SPTushonka.Reflection.Patching;

namespace Mortar.Patches
{
    internal class MapSirenTriggerPatch : ModulePatch
    {
        protected override MethodBase GetTargetMethod()
        {
            // AddNotifyShellingZOneToQueue is inlined for planned shelling, so this watches the queue it fills
            return AccessTools.Method(typeof(ArtilleryShellingControllerServer),
                nameof(ArtilleryShellingControllerServer.NotifyShellingZoneProcess));
        }

        [PatchPrefix]
        private static void Prefix(ArtilleryShellingControllerServer __instance)
        {
            if (__instance._notifyZoneShellingMessagesQueue.Count > 0)
            {
                MapSiren.Trigger();
            }
        }
    }
}

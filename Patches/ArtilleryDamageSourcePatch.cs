using System.Reflection;
using CommonAssets.Scripts.ArtilleryShelling;
using CommonAssets.Scripts.ArtilleryShelling.Client;
using EFT.Ballistics;
using HarmonyLib;
using SPTushonka.Reflection.Patching;

namespace Mortar.Patches
{
    internal class ArtilleryDamageSourcePatch : ModulePatch
    {
        protected override MethodBase GetTargetMethod()
        {
            return AccessTools.Method(typeof(ArtilleryProjectileServer), "GetDamageInfo");
        }

        [PatchPostfix]
        private static void Postfix(ArtilleryProjectileServer __instance, ref DamageInfo __result)
        {
            if (CoopSupport.Enabled)
                __result.SourceId = FragmentAmmoPatch.ResolveTemplate(__instance._explosiveItem.FragmentType);
        }
    }

    internal class ArtilleryClientDamageSourcePatch : ModulePatch
    {
        protected override MethodBase GetTargetMethod()
        {
            return AccessTools.Method(typeof(ArtilleryProjectileClient), "GetDamageInfo");
        }

        [PatchPostfix]
        private static void Postfix(ArtilleryProjectileClient __instance, ref DamageInfo __result)
        {
            if (CoopSupport.Enabled)
                __result.SourceId = FragmentAmmoPatch.ResolveTemplate(__instance._explosiveItem.FragmentType);
        }
    }
}

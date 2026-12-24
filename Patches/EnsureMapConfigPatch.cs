using System;
using System.Collections.Generic;
using System.Reflection;
using CommonAssets.Scripts.ArtilleryShelling;
using Comfort.Common;
using EFT;
using HarmonyLib;
using SPTushonka.Reflection.Patching;

namespace Mortar.Patches
{
    // Runs before LocalGame reaches the shelling controller
    internal class EnsureMapConfigPatch : ModulePatch
    {
        private static readonly string[] SkippedLocations =
        {
            "hideout"
        };

        private static bool _loggedExplosionOverride;
        private static ArtilleryShellingGlobalSettings _settingsOwner;
        private static ArtilleryProjectileExplosionParams _originalExplosion;
        private static int _originalMaxStrikes;

        private static readonly Dictionary<string, ArtilleryShellingMapConfiguration> OriginalMaps =
            new Dictionary<string, ArtilleryShellingMapConfiguration>(StringComparer.OrdinalIgnoreCase);

        protected override MethodBase GetTargetMethod()
        {
            return AccessTools.Method(typeof(BaseLocalGame<EftGamePlayerOwner>), "Run");
        }

        [PatchPrefix]
        private static void Prefix(BaseLocalGame<EftGamePlayerOwner> __instance)
        {
            Prepare(ResolveLocationIds(__instance));
        }

        internal static void Prepare(IEnumerable<string> locationIds, bool requireClientMap = false)
        {
            try
            {
                if (!Plugin.Enable.Value)
                {
                    return;
                }

                ArtilleryShellingGlobalSettings settings =
                    Singleton<GlobalConfiguration>.Instance?.ArtilleryShelling;
                if (settings == null)
                {
                    Plugin.LogSource.LogWarning(
                        "[Mortar] GlobalConfiguration.ArtilleryShelling is null, cannot inject map config.");
                    return;
                }

                if (settings.ArtilleryMapsConfigs == null)
                {
                    settings.ArtilleryMapsConfigs =
                        new Il2CppSystem.Collections.Generic.Dictionary<string, ArtilleryShellingMapConfiguration>();
                }

                if (_settingsOwner == null || _settingsOwner.Pointer != settings.Pointer)
                {
                    _settingsOwner = settings;
                    _originalExplosion = settings.ProjectileExplosionParams;
                    _originalMaxStrikes = settings.MaxCalledShellingCount;
                    OriginalMaps.Clear();
                    StrikeService.ClearSynthesizedMaps();
                }

                settings.ProjectileExplosionParams = _originalExplosion;
                settings.MaxCalledShellingCount = _originalMaxStrikes;
                EnsureGlobalSettings(settings);

                StrikeService.ResetRaidState();
                Plugin.Runner?.PrepareRaid();
                foreach (string locationId in locationIds)
                {
                    if (!string.IsNullOrEmpty(locationId) && Array.IndexOf(SkippedLocations, locationId) < 0)
                    {
                        ProcessLocation(settings, locationId, requireClientMap);
                    }
                }
            }
            catch (Exception ex)
            {
                Plugin.LogSource.LogError($"[Mortar] EnsureMapConfigPatch error: {ex}");
            }
        }

        private static void ProcessLocation(ArtilleryShellingGlobalSettings settings,
            string locationId, bool requireClientMap)
        {
            ArtilleryShellingMapConfiguration config;
            if (StrikeService.IsSynthesized(locationId) || !settings.ArtilleryMapsConfigs.ContainsKey(locationId))
            {
                if (!Plugin.EnableOnUnsupportedMaps.Value && !requireClientMap)
                {
                    settings.ArtilleryMapsConfigs.Remove(locationId);

                    return;
                }

                config = MapConfigFactory.Build(locationId);
                StrikeService.MarkSynthesized(locationId);
                Plugin.LogSource.LogInfo($"[Mortar] synthesized artillery config for '{locationId}'.");
            }
            else if (OriginalMaps.TryGetValue(locationId, out ArtilleryShellingMapConfiguration original))
            {
                config = original.Clone();
            }
            else
            {
                config = settings.ArtilleryMapsConfigs[locationId];
                OriginalMaps.Add(locationId, config.Clone());
            }

            // Scheduled flags must not mutate the next raid's original zone array.
            if (config.ShellingZones != null)
            {
                config.ShellingZones = MapConfigFactory.CopyZones(config.ShellingZones);
            }

            if (Plugin.EnableScheduledShelling.Value && !config.PlanedShellingOn)
            {
                MapConfigFactory.EnableScheduledShelling(config);
                Plugin.LogSource.LogInfo(
                    $"[Mortar] planned shelling enabled for '{locationId}' (delay {config.InitShellingTimer}s).");
            }

            // Also write back when restoring the original scheduled-shelling flags.
            settings.ArtilleryMapsConfigs[locationId] = config;
        }

        private static void EnsureGlobalSettings(ArtilleryShellingGlobalSettings settings)
        {
            if (Plugin.UseModExplosionParams.Value || settings.ProjectileExplosionParams == null)
            {
                settings.ProjectileExplosionParams = Plugin.BuildExplosionParams(_originalExplosion);
                if (!_loggedExplosionOverride)
                {
                    _loggedExplosionOverride = true;
                    Plugin.LogSource.LogInfo("[Mortar] using Mortar explosion params (Explosion.* config).");
                }
            }

            if (Plugin.MaxSimultaneousStrikes.Value > 0)
            {
                settings.MaxCalledShellingCount = Plugin.MaxSimultaneousStrikes.Value;
            }

            if (settings.MaxCalledShellingCount < 1)
            {
                settings.MaxCalledShellingCount = 3;
            }
        }

        private static IEnumerable<string> ResolveLocationIds(BaseLocalGame<EftGamePlayerOwner> game)
        {
            HashSet<string> ids = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            try
            {
                // Key used by Run's controller-creation check.
                AddId(ids, game._raidSettings?.selectedLocation?.Id);

                // Key used by GameWorld.LocationId / controller Init().
                AddId(ids, game.Location?.Id);
            }
            catch (Exception ex)
            {
                Plugin.LogSource.LogWarning($"[Mortar] could not resolve raid location id: {ex.Message}");
            }

            return ids;
        }

        private static void AddId(HashSet<string> ids, string id)
        {
            if (string.IsNullOrEmpty(id) || Array.IndexOf(SkippedLocations, id) >= 0)
            {
                return;
            }

            ids.Add(id);
        }
    }
}

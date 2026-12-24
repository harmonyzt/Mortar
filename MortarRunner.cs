using System;
using System.Collections.Generic;
using Comfort.Common;
using EFT;
using EFT.GlobalEvents;
using EFT.InventoryLogic;
using UnityEngine;

namespace Mortar
{
    internal class MortarRunner : MonoBehaviour
    {
        private Il2CppSystem.Action _unsubscribeFlare;
        private bool _subscribeTried;
        private bool _raidActive;
        private float _nextAmbientStrikeTime;

        public MortarRunner(IntPtr pointer) : base(pointer)
        {
        }

        internal void PrepareRaid()
        {
            _raidActive = false;
            EyeWarning.Reset();
            MapSiren.ResetRaidState();
        }

        private void OnDestroy()
        {
            _unsubscribeFlare?.Invoke();
            _unsubscribeFlare = null;
            EyeWarning.Reset();
            MapSiren.Dispose();
        }

        // Make sure we are subscribed to the flare firing event
        private void EnsureFlareSubscription()
        {
            if (_subscribeTried)
            {
                return;
            }

            _subscribeTried = true;

            try
            {
                _unsubscribeFlare = GlobalEventsController.Instance.SubscribeOnEvent<FlareSuccessEvent>(
                    new Action<FlareSuccessEvent>(OnFlareSuccess));
                Plugin.LogSource.LogInfo("[Mortar] subscribed to FlareSuccessEvent.");
            }
            catch (Exception ex)
            {
                Plugin.LogSource.LogError($"[Mortar] could not subscribe to FlareSuccessEvent: {ex}");
            }
        }

        // If flare hits the success height, this gets triggered
        private void OnFlareSuccess(FlareSuccessEvent flare)
        {
            try
            {
                if (!CoopSupport.Enabled)
                {
                    return;
                }

                EFlareTriggerMode mode = CoopSupport.HostRules?.FlareMode ?? Plugin.FlareTriggerModeConfig.Value;
                if (mode == EFlareTriggerMode.Off ||
                    (mode == EFlareTriggerMode.VanillaOnly && CoopSupport.Network == null))
                {
                    // VanillaOnly is handled by BSG's ArtilleryShellingControllerServer.OnFlareSuccessEvent.
                    return;
                }

                AmmoTemplate template = flare.AmmoTemplate;
                if (template == null)
                {
                    return;
                }

                bool isArtilleryFlare = template.ContainsType(FlareEventType.CallArtilleryOnMyself);
                if (mode == EFlareTriggerMode.VanillaOnly && !isArtilleryFlare)
                {
                    return;
                }

                if (CoopSupport.Network != null && (flare.FiredPlayer == null || !flare.FiredPlayer.IsYourPlayer))
                {
                    return;
                }

                if (!isArtilleryFlare && (CoopSupport.HostRules?.ExcludeQuestFlares ?? Plugin.ExcludeQuestAndExitFlares.Value))
                {
                    if (template.ContainsType(FlareEventType.Quest)
                        || template.ContainsType(FlareEventType.ExitActivate)
                        || template.ContainsType(FlareEventType.Airdrop))
                    {
                        return;
                    }
                }

                if (flare.FiredPlayer == null || flare.FiredPlayer.PlayerBones == null)
                {
                    return;
                }

                Vector3 target = (CoopSupport.HostRules?.StrikeAtFlare ?? Plugin.StrikeAtFlarePosition.Value)
                    ? flare._flarePosition
                    : flare.FiredPlayer.Transform.position;

                StrikeService.TryCallStrike(target, "flare", flare.FiredPlayer);
            }
            catch (Exception ex)
            {
                Plugin.LogSource.LogError($"[Mortar] OnFlareSuccess error: {ex}");
            }
        }

        private void Update()
        {
            try
            {
                EnsureFlareSubscription();
                EyeWarning.Update();
                if (!CoopSupport.Enabled)
                {
                    return;
                }

                ArtilleryShellingControllerServer controller = ArtilleryShellingControllerServer.Instance;
                GameWorld world = Singleton<GameWorld>.Instance;
                if (world == null || world.ClientShellingController == null)
                {
                    _raidActive = false;
                    return;
                }

                if (!_raidActive)
                {
                    _raidActive = true;
                    float min = Mathf.Min(Plugin.RandomStrikeMinSeconds.Value, Plugin.RandomStrikeMaxSeconds.Value);
                    float max = Mathf.Max(Plugin.RandomStrikeMinSeconds.Value, Plugin.RandomStrikeMaxSeconds.Value);
                    _nextAmbientStrikeTime = Time.time + UnityEngine.Random.Range(min, max);
                }

                // if (EnableHotkeyStrike.Value && (CoopSupport.HostRules?.AllowHotkeys ?? true) && Hotkey.Value.IsDown())
                // {
                //     HandleHotkey(controller);
                // }

                // Map specific chances
                if (!CoopSupport.IsClient && controller != null && Plugin.EnableRandomAmbientStrikes.Value &&
                    Time.time >= _nextAmbientStrikeTime)
                {
                    float min = Mathf.Min(Plugin.RandomStrikeMinSeconds.Value, Plugin.RandomStrikeMaxSeconds.Value);
                    float max = Mathf.Max(Plugin.RandomStrikeMinSeconds.Value, Plugin.RandomStrikeMaxSeconds.Value);
                    _nextAmbientStrikeTime = Time.time + UnityEngine.Random.Range(min, max);

                    float chance = Plugin.GetAmbientChance(world.LocationId);
                    if (chance >= 1f || (chance > 0f && UnityEngine.Random.value <= chance))
                    {
                        HandleAmbient(controller);
                    }
                }
            }
            catch (Exception ex)
            {
                Plugin.LogSource.LogError($"[Mortar] Update error: {ex}");
            }
        }

        // Custom ambient strikes (not BSG route of handling)
        private static void HandleAmbient(ArtilleryShellingControllerServer controller)
        {
            Player player = PickAmbientTarget(controller._gameWorld);
            if (player == null)
            {
                return;
            }

            float radius = Plugin.RandomStrikeRadius.Value;
            Vector3 offset = new Vector3(UnityEngine.Random.Range(-radius, radius), 0f,
                UnityEngine.Random.Range(-radius, radius));
            Vector3 target = player.Position + offset;

            if (Physics.Raycast(target + Vector3.up * 300f, Vector3.down, out RaycastHit hit, 400f,
                    EFTHardSettings.Instance.MOVEMENT_MASK))
            {
                target = hit.point;
            }
            else
            {
                return;
            }

            StrikeService.TryCallStrike(target, "ambient", player);
        }

        private static Player PickAmbientTarget(GameWorld world)
        {
            if (world == null)
            {
                return null;
            }

            Player own = world.MainPlayer;
            if (own != null && !CoopSupport.IsHeadless)
            {
                return own.HealthController.IsAlive ? own : null;
            }

            // A headless host's own player is only a stand-in, so pick one of the real ones
            List<Player> candidates = new List<Player>();
            for (int i = 0; i < world.AllAlivePlayersList.Count; i++)
            {
                Player candidate = world.AllAlivePlayersList[i];
                if (candidate != null && !candidate.IsAI && !candidate.IsYourPlayer &&
                    candidate.HealthController.IsAlive)
                {
                    candidates.Add(candidate);
                }
            }

            return candidates.Count > 0 ? candidates[UnityEngine.Random.Range(0, candidates.Count)] : null;
        }
    }
}

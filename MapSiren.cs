using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Threading.Tasks;
using Audio.SpatialSystem;
using BepInEx.Unity.IL2CPP.Utils;
using Comfort.Common;
using EFT;
using NLayer;
using UnityEngine;

namespace Mortar
{
    /// <summary>
    /// Map-wide sirens played when artillery is called
    /// </summary>
    public static class MapSiren
    {
        private sealed class Pcm
        {
            public float[] Samples;
            public int Channels;
            public int SampleRate;
        }

        // A null clip is still loading
        private static readonly Dictionary<string, AudioClip> Loaded =
            new(StringComparer.OrdinalIgnoreCase);

        private static SirenMapDefinition _map;
        private static bool _warnedNotReady;
        private static float _playingUntil = float.NegativeInfinity;

        internal static void ResetRaidState()
        {
            _playingUntil = float.NegativeInfinity;
            _warnedNotReady = false;
        }

        internal static void Dispose()
        {
            foreach (AudioClip clip in Loaded.Values)
            {
                if (clip != null)
                {
                    UnityEngine.Object.Destroy(clip);
                }
            }

            Loaded.Clear();
            _map = null;
        }

        internal static void Prepare(string locationId, bool force = false)
        {
            if (!Plugin.Enable.Value || CoopSupport.IsHeadless)
            {
                return;
            }

            SirenMapDefinition map = SirenRegistry.Find(locationId);
            if (map == null || !map.IsEnabled)
            {
                return;
            }

            if (force)
            {
                // A clip loaded before the raid scene is up is swept by EFT's asset cleanup,
                // so reload everything after OnGameStarted.
                Dispose();
            }

            _map = map;

            foreach (SirenSoundDefinition sound in map.Sounds)
            {
                EnsureLoaded(sound);
            }
        }

        private static void EnsureLoaded(SirenSoundDefinition sound)
        {
            if (string.IsNullOrEmpty(sound.ResourcePath) || Loaded.ContainsKey(sound.ResourcePath))
            {
                return;
            }

            Loaded[sound.ResourcePath] = null;
            Plugin.Runner.StartCoroutine(Load(sound.ResourcePath));
        }

        public static void Trigger(string expectedLocationId = null)
        {
            if (!Plugin.Enable.Value)
            {
                return;
            }

            // Only the host decides whether the event happens
            if (!CoopSupport.IsClient && !CoopSupport.Enabled)
            {
                return;
            }

            GameWorld world = Singleton<GameWorld>.Instance;
            if (world == null)
            {
                return;
            }

            string locationId = world.LocationId;
            if (!string.IsNullOrEmpty(expectedLocationId) &&
                !string.Equals(locationId, expectedLocationId, StringComparison.OrdinalIgnoreCase))
            {
                return;
            }

            SirenMapDefinition map = _map;
            if (map == null || !string.Equals(map.LocationId, locationId, StringComparison.OrdinalIgnoreCase))
            {
                map = SirenRegistry.Find(locationId);
            }

            if (map == null || !map.IsEnabled)
            {
                return;
            }

            float now = Time.realtimeSinceStartup;
            if (now < _playingUntil)
            {
                Plugin.LogSource.LogInfo($"[Mortar] {map.Name} siren skipped: still playing.");

                return;
            }

            // The host owns the event. Set the guard first so a warning fallback or a
            // duplicate shelling entry cannot broadcast it twice.
            _playingUntil = now + 2f;
            if (!CoopSupport.IsClient && CoopSupport.Network != null)
            {
                Plugin.LogSource.LogInfo($"[Mortar] Broadcasting {map.Name} siren.");
                CoopSupport.Network.BroadcastSiren(map.LocationId);
            }

            if (CoopSupport.IsHeadless)
            {
                return;
            }

            List<(SirenSoundDefinition Definition, AudioClip Clip)> ready = new();
            foreach (SirenSoundDefinition sound in map.Sounds)
            {
                if (Loaded.TryGetValue(sound.ResourcePath, out AudioClip clip) && clip != null)
                {
                    ready.Add((sound, clip));
                }
            }

            if (ready.Count == 0)
            {
                if (!_warnedNotReady)
                {
                    _warnedNotReady = true;
                    Plugin.LogSource.LogInfo($"[Mortar] {map.Name} siren warning arrived but no clip is loaded.");
                }

                return;
            }

            float longest = 0f;
            foreach ((SirenSoundDefinition definition, AudioClip clip) in ready)
            {
                longest = Mathf.Max(longest, Play(map, definition, clip));
            }

            _playingUntil = now + Mathf.Max(longest, 2f) + 2f;
        }

        private static float Play(SirenMapDefinition map, SirenSoundDefinition definition, AudioClip clip)
        {
            float duration = definition.Loop
                ? Mathf.Max(definition.LoopSeconds, clip.length)
                : clip.length;

            float delay = Mathf.Max(0f, definition.DelaySeconds);

            if (delay > 0f)
            {
                Plugin.Runner.StartCoroutine(PlayDelayed(map, definition, clip, delay, duration));
            }
            else
            {
                PlayNow(map, definition, clip, duration);
            }

            return delay + duration;
        }

        private static IEnumerator PlayDelayed(
            SirenMapDefinition map,
            SirenSoundDefinition definition,
            AudioClip clip,
            float delay,
            float duration)
        {
            float start = Time.realtimeSinceStartup;
            while (Time.realtimeSinceStartup - start < delay)
            {
                yield return null;
            }

            if (!Plugin.Enable.Value)
            {
                yield break;
            }

            // A delayed sound must not fire after the raid ended or after a map change.
            GameWorld world = Singleton<GameWorld>.Instance;
            if (world == null ||
                !string.Equals(world.LocationId, map.LocationId, StringComparison.OrdinalIgnoreCase))
            {
                yield break;
            }

            PlayNow(map, definition, clip, duration);
        }

        private static void PlayNow(
            SirenMapDefinition map,
            SirenSoundDefinition definition,
            AudioClip clip,
            float duration)
        {
            try
            {
                BetterAudio audio = Singleton<BetterAudio>.Instance;
                if (audio == null || !MonoBehaviourSingleton<SpatialAudioSystem>.Instantiated)
                {
                    Plugin.LogSource.LogWarning("[Mortar] EFT audio is not available, siren skipped.");

                    return;
                }

                Vector3 origin = definition.Origin ?? map.Origin;

                PlayOptions options = PlayOptions.Default;
                options.volume = definition.Volume;
                options.occlusionTest = EOcclusionTest.None;
                options.spatialize = definition.Spatial;
                options.isLooped = definition.Loop;

                BetterSource source = audio.PlayAtPoint(
                    origin,
                    clip,
                    BetterAudio.AudioSourceGroupType.Environment,
                    2000,
                    ref options);

                if (source == null)
                {
                    Plugin.LogSource.LogWarning($"[Mortar] Could not borrow a source for '{definition.ResourcePath}'.");

                    return;
                }

                // Cull at 2 km so the source starts even when we are far away
                // Then apply real hearing distance
                if (definition.Spatial && definition.MaxDistance > 0f)
                {
                    source.SetRolloff(definition.MaxDistance);
                }

                // PlayAtPoint never sets base volume and we drive occlusion ourselves
                source.Loop = definition.Loop;
                source.SetBaseVolume(definition.Volume);
                source.UpdateSourceVolume(1f);
                Plugin.Runner.StartCoroutine(DriveSource(new AudioHandle(source), definition, origin, duration));
            }
            catch (Exception ex)
            {
                Plugin.LogSource.LogWarning($"[Mortar] Siren playback failed: {ex}");
            }
        }

        /// <summary>
        /// Custom outdoor / indoor / isolated support and muffling sound
        /// Releases the source when the (possibly looped) sound is done
        /// </summary>
        private static IEnumerator DriveSource(
            AudioHandle handle,
            SirenSoundDefinition definition,
            Vector3 origin,
            float duration)
        {
            float cutoff = 22000f;
            float volumeFactor = 1f;
            float elapsed = 0f;

            // The game takes a finished source back by itself and hands it to the next sound
            while (elapsed < duration && handle.IsValid)
            {
                BetterSource source = handle.Source;
                float targetCutoff = 22000f;
                float targetVolume = 1f;

                SpatialAudioSystem system = MonoBehaviourSingleton<SpatialAudioSystem>.Instantiated
                    ? MonoBehaviourSingleton<SpatialAudioSystem>.Instance
                    : null;

                ISpatialAudioRoom room = system?.ListenerCurrentRoom;
                if (room != null && !room.IsOutdoor)
                {
                    targetCutoff = room.IsIsolated ? 600f : 1100f;
                    targetVolume = room.IsIsolated ? 0.55f : 0.75f;
                }

                float k = 1f - Mathf.Exp(-Time.deltaTime / 0.6f);
                cutoff = Mathf.Lerp(cutoff, targetCutoff, k);
                volumeFactor = Mathf.Lerp(volumeFactor, targetVolume, k);

                // Flat sources have no Unity 3D attenuation, so fade them by hand
                float distanceFactor = 1f;
                if (!definition.Spatial && definition.MaxDistance > 0f &&
                    system?.ListenerTransform != null)
                {
                    float distance = Vector3.Distance(system.ListenerTransform.position, origin);
                    float t = Mathf.Clamp01(distance / definition.MaxDistance);
                    distanceFactor = 1f - t * t;
                }

                source.SetLowPassFilterParameters(cutoff, 1f);
                source.SetOcclusionVolumeFactor(volumeFactor * distanceFactor);
                source.UpdateSourceVolume(1f);

                elapsed += Time.deltaTime;
                yield return null;
            }

            if (handle.IsValid)
            {
                BetterSource source = handle.Source;
                source.SetLowPassFilterParameters(22000f, 1f);
                source.SetOcclusionVolumeFactor(1f);
                source.UpdateSourceVolume(1f);
                handle.Release();
            }
        }

        // The game ships without Unity's audio downloader, so the MP3 is decoded here
        private static IEnumerator Load(string resourcePath)
        {
            Task<Pcm> decoding = Task.Run(() => Decode(resourcePath));
            while (!decoding.IsCompleted)
            {
                yield return null;
            }

            if (!Loaded.TryGetValue(resourcePath, out AudioClip existing) || existing != null)
            {
                yield break;
            }

            if (decoding.IsFaulted)
            {
                Loaded.Remove(resourcePath);
                Plugin.LogSource.LogWarning(
                    $"[Mortar] Siren '{resourcePath}' failed to load: {decoding.Exception.InnerException?.Message}");
                yield break;
            }

            Pcm pcm = decoding.Result;
            AudioClip clip = AudioClip.Create("Mortar_" + Path.GetFileNameWithoutExtension(resourcePath),
                pcm.Samples.Length / pcm.Channels, pcm.Channels, pcm.SampleRate, false);
            clip.SetData(pcm.Samples, 0);
            clip.hideFlags = HideFlags.DontUnloadUnusedAsset;
            Loaded[resourcePath] = clip;

            Plugin.LogSource.LogInfo($"[Mortar] Siren prewarmed: '{resourcePath}' " +
                                     $"({clip.length:0.0}s, channels={clip.channels}, freq={clip.frequency}).");
        }

        private static Pcm Decode(string resourcePath)
        {
            using Stream stream = OpenAudio(resourcePath);
            using MpegFile mp3 = new MpegFile(stream);

            List<float> samples = new List<float>();
            float[] buffer = new float[1 << 16];
            int read;
            while ((read = mp3.ReadSamples(buffer, 0, buffer.Length)) > 0)
            {
                samples.AddRange(new ArraySegment<float>(buffer, 0, read));
            }

            if (samples.Count == 0)
            {
                throw new InvalidDataException("no audio in the file");
            }

            return new Pcm { Samples = samples.ToArray(), Channels = mp3.Channels, SampleRate = mp3.SampleRate };
        }

        /// <summary>
        /// Prefer an external Resources/ next to the DLL
        /// </summary>
        private static Stream OpenAudio(string resourcePath)
        {
            Assembly assembly = typeof(MapSiren).Assembly;

            string assemblyDir = Path.GetDirectoryName(assembly.Location);
            if (!string.IsNullOrEmpty(assemblyDir))
            {
                string external = Path.Combine(assemblyDir, "Resources", resourcePath);
                if (File.Exists(external))
                {
                    return File.OpenRead(external);
                }
            }

            string suffix = resourcePath.Replace('/', '.');
            foreach (string name in assembly.GetManifestResourceNames())
            {
                if (name.EndsWith(suffix, StringComparison.OrdinalIgnoreCase))
                {
                    return assembly.GetManifestResourceStream(name);
                }
            }

            throw new FileNotFoundException("missing from Resources and the assembly");
        }
    }
}

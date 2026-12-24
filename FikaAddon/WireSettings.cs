using System;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;
using CommonAssets.Scripts.ArtilleryShelling;
using EFT;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using UnityEngine;

namespace Mortar.Fika
{
    // The host's raid settings as plain classes: the game's own types can't go through a JSON serializer
    internal sealed class RaidSnapshot
    {
        public string Location { get; set; }
        public WireMap Map { get; set; }
        public WireExplosion Explosion { get; set; }
        public RaidRules Rules { get; set; }
        public string[] Warnings { get; set; }
    }

    internal static class WireJson
    {
        private static readonly JsonSerializerOptions Options = new JsonSerializerOptions
        {
            IncludeFields = true,
            Converters = { new Vector2Converter(), new Vector3Converter() }
        };

        internal static string Serialize<T>(T value) => JsonSerializer.Serialize(value, Options);
        internal static T Deserialize<T>(string json) => JsonSerializer.Deserialize<T>(json, Options);

        private static float[] ReadFloats(ref Utf8JsonReader reader, int count)
        {
            float[] values = JsonSerializer.Deserialize<float[]>(ref reader);
            return values != null && values.Length == count ? values : throw new JsonException();
        }

        private sealed class Vector2Converter : JsonConverter<Vector2>
        {
            public override Vector2 Read(ref Utf8JsonReader reader, Type type, JsonSerializerOptions options)
            {
                float[] v = ReadFloats(ref reader, 2);
                return new Vector2(v[0], v[1]);
            }

            public override void Write(Utf8JsonWriter writer, Vector2 value, JsonSerializerOptions options) =>
                JsonSerializer.Serialize(writer, new[] { value.x, value.y });
        }

        private sealed class Vector3Converter : JsonConverter<Vector3>
        {
            public override Vector3 Read(ref Utf8JsonReader reader, Type type, JsonSerializerOptions options)
            {
                float[] v = ReadFloats(ref reader, 3);
                return new Vector3(v[0], v[1], v[2]);
            }

            public override void Write(Utf8JsonWriter writer, Vector3 value, JsonSerializerOptions options) =>
                JsonSerializer.Serialize(writer, new[] { value.x, value.y, value.z });
        }
    }

    internal sealed class WireMap
    {
        public bool PlanedShellingOn { get; set; }
        public float InitShellingTimer { get; set; }
        public float InitCalledShellingTime { get; set; }
        public float BeforeShellingSignalTime { get; set; }
        public int ShellingCount { get; set; }
        public int ZonesInShelling { get; set; }
        public bool NewZonesForEachShelling { get; set; }
        public WireZone[] ShellingZones { get; set; }
        public WireBrigade[] Brigades { get; set; }
        public Vector2 PauseBetweenShellings { get; set; }
        public WireAirdrop Airdrop { get; set; }

        internal static WireMap From(ArtilleryShellingMapConfiguration map) => new WireMap
        {
            PlanedShellingOn = map.PlanedShellingOn,
            InitShellingTimer = map.InitShellingTimer,
            InitCalledShellingTime = map.InitCalledShellingTime,
            BeforeShellingSignalTime = map.BeforeShellingSignalTime,
            ShellingCount = map.ShellingCount,
            ZonesInShelling = map.ZonesInShelling,
            NewZonesForEachShelling = map.NewZonesForEachShelling,
            ShellingZones = map.ShellingZones?.Select(WireZone.From).ToArray() ?? Array.Empty<WireZone>(),
            Brigades = map.Brigades?.Select(WireBrigade.From).ToArray() ?? Array.Empty<WireBrigade>(),
            PauseBetweenShellings = map.PauseBetweenShellings,
            Airdrop = WireAirdrop.From(map.ArtilleryShellingAirDropSettings)
        };

        internal ArtilleryShellingMapConfiguration ToGame() => new ArtilleryShellingMapConfiguration
        {
            PlanedShellingOn = PlanedShellingOn,
            InitShellingTimer = InitShellingTimer,
            InitCalledShellingTime = InitCalledShellingTime,
            BeforeShellingSignalTime = BeforeShellingSignalTime,
            ShellingCount = ShellingCount,
            ZonesInShelling = ZonesInShelling,
            NewZonesForEachShelling = NewZonesForEachShelling,
            ShellingZones = ShellingZones.Select(zone => zone.ToGame()).ToArray(),
            Brigades = Brigades.Select(brigade => brigade.ToGame()).ToArray(),
            PauseBetweenShellings = PauseBetweenShellings,
            ArtilleryShellingAirDropSettings = Airdrop?.ToGame()
        };
    }

    // Clients need zone definitions for alarms, not the host's impact grid (PointsWorldPositions)
    internal sealed class WireZone
    {
        public string Id { get; set; }
        public Vector2 PointsInShellings { get; set; }
        public int ShellingRounds { get; set; }
        public int ShotCount { get; set; }
        public Vector2 PauseBetweenRounds { get; set; }
        public Vector2 PauseBetweenShots { get; set; }
        public Vector3 Center { get; set; }
        public Vector2 ExplosionDistanceRange { get; set; }
        public float Rotate { get; set; }
        public Vector2 GridStep { get; set; }
        public Vector2 Points { get; set; }
        public float PointRadius { get; set; }
        public Vector2[] AlarmStages { get; set; }
        public int LootTemplateId { get; set; }
        public bool UsedInPlanedShelling { get; set; }
        public bool UseInCalledShelling { get; set; }
        public bool IsActive { get; set; }
        public Vector2[] ZoneBounds { get; set; }
        public string TriggerInclude { get; set; }
        public string TriggerExclude { get; set; }

        internal static WireZone From(ArtilleryShellingZone zone)
        {
            var bounds = new Vector2[zone.ZoneBounds?.Count ?? 0];
            for (int i = 0; i < bounds.Length; i++)
            {
                bounds[i] = zone.ZoneBounds[i];
            }

            return new WireZone
            {
                Id = zone.ID,
                PointsInShellings = zone.PointsInShellings,
                ShellingRounds = zone.ShellingRounds,
                ShotCount = zone.ShotCount,
                PauseBetweenRounds = zone.PauseBetweenRounds,
                PauseBetweenShots = zone.PauseBetweenShots,
                Center = zone.Center,
                ExplosionDistanceRange = zone.ExplosionDistanceRange,
                Rotate = zone.Rotate,
                GridStep = zone.GridStep,
                Points = zone.Points,
                PointRadius = zone.PointRadius,
                AlarmStages = zone.AlarmStages?.Select(stage => stage.Value).ToArray() ?? Array.Empty<Vector2>(),
                LootTemplateId = zone.LootTemplateId,
                UsedInPlanedShelling = zone.UsedInPlanedShelling,
                UseInCalledShelling = zone.UseInCalledShelling,
                IsActive = zone.IsActive,
                ZoneBounds = bounds,
                TriggerInclude = zone.TriggerInclude,
                TriggerExclude = zone.TriggerExclude
            };
        }

        internal ArtilleryShellingZone ToGame()
        {
            var bounds = new Il2CppSystem.Collections.Generic.List<Vector2>();
            foreach (Vector2 point in ZoneBounds)
            {
                bounds.Add(point);
            }

            return new ArtilleryShellingZone
            {
                ID = Id,
                PointsInShellings = PointsInShellings,
                ShellingRounds = ShellingRounds,
                ShotCount = ShotCount,
                PauseBetweenRounds = PauseBetweenRounds,
                PauseBetweenShots = PauseBetweenShots,
                Center = Center,
                ExplosionDistanceRange = ExplosionDistanceRange,
                Rotate = Rotate,
                GridStep = GridStep,
                Points = Points,
                PointsWorldPositions = new Il2CppStructArray<Vector3>(0),
                PointRadius = PointRadius,
                AlarmStages = AlarmStages.Select(stage => new AlarmStage { Value = stage }).ToArray(),
                LootTemplateId = LootTemplateId,
                UsedInPlanedShelling = UsedInPlanedShelling,
                UseInCalledShelling = UseInCalledShelling,
                IsActive = IsActive,
                ZoneBounds = bounds,
                TriggerInclude = TriggerInclude,
                TriggerExclude = TriggerExclude
            };
        }
    }

    internal sealed class WireBrigade
    {
        public int Id { get; set; }
        public Vector3[] Guns { get; set; }

        internal static WireBrigade From(ArtilleryBrigade brigade) => new WireBrigade
        {
            Id = brigade.ID,
            Guns = brigade.ArtilleryGuns?.Select(gun => gun.Position).ToArray() ?? Array.Empty<Vector3>()
        };

        internal ArtilleryBrigade ToGame() => new ArtilleryBrigade
        {
            ID = Id,
            ArtilleryGuns = Guns.Select(position => new ArtilleryGun { Position = position }).ToArray()
        };
    }

    internal sealed class WireAirdrop
    {
        public bool UseAirDrop { get; set; }
        public int AirDropTime { get; set; }
        public string LootTemplateId { get; set; }
        public Vector3 AirDropPosition { get; set; }

        internal static WireAirdrop From(ArtilleryShellingAirDropSettings settings) => settings == null
            ? null
            : new WireAirdrop
            {
                UseAirDrop = settings.UseAirDrop,
                AirDropTime = settings.AirDropTime,
                LootTemplateId = settings.LootTemplateId,
                AirDropPosition = settings.AirDropPosition
            };

        internal ArtilleryShellingAirDropSettings ToGame() => new ArtilleryShellingAirDropSettings
        {
            UseAirDrop = UseAirDrop,
            AirDropTime = AirDropTime,
            LootTemplateId = LootTemplateId,
            AirDropPosition = AirDropPosition
        };
    }

    internal sealed class WireExplosion
    {
        public Vector3 Blindness { get; set; }
        public Vector3 Contusion { get; set; }
        public Vector3 ArmorDistanceDistanceDamage { get; set; }
        public float DeadlyDistance { get; set; }
        public float MinExplosionDistance { get; set; }
        public float MaxExplosionDistance { get; set; }
        public int FragmentsCount { get; set; }
        public float Strength { get; set; }
        public string FragmentType { get; set; }
        public float ArmorDamage { get; set; }
        public float StaminaBurnRate { get; set; }
        public float PenetrationPower { get; set; }
        public float DirectionalDamageAngle { get; set; }
        public float DirectionalDamageMultiplier { get; set; }
        public float MaxShakeEffectDistance { get; set; }
        public float ShakeEffectExponentValue { get; set; }
        public float CameraPositionShakeStrength { get; set; }
        public float CameraRotationShakeStrength { get; set; }
        public float ShakeTime { get; set; }

        internal static WireExplosion From(ArtilleryProjectileExplosionParams source) => new WireExplosion
        {
            Blindness = source.Blindness,
            Contusion = source.Contusion,
            ArmorDistanceDistanceDamage = source.ArmorDistanceDistanceDamage,
            DeadlyDistance = source.DeadlyDistance,
            MinExplosionDistance = source.MinExplosionDistance,
            MaxExplosionDistance = source.MaxExplosionDistance,
            FragmentsCount = source.FragmentsCount,
            Strength = source.Strength,
            FragmentType = source.FragmentType,
            ArmorDamage = source.ArmorDamage,
            StaminaBurnRate = source.StaminaBurnRate,
            PenetrationPower = source.PenetrationPower,
            DirectionalDamageAngle = source.DirectionalDamageAngle,
            DirectionalDamageMultiplier = source.DirectionalDamageMultiplier,
            MaxShakeEffectDistance = source.MaxShakeEffectDistance,
            ShakeEffectExponentValue = source.ShakeEffectExponentValue,
            CameraPositionShakeStrength = source.CameraPositionShakeStrength,
            CameraRotationShakeStrength = source.CameraRotationShakeStrength,
            ShakeTime = source.ShakeTime
        };

        internal ArtilleryProjectileExplosionParams ToGame() => new ArtilleryProjectileExplosionParams
        {
            Blindness = Blindness,
            Contusion = Contusion,
            ArmorDistanceDistanceDamage = ArmorDistanceDistanceDamage,
            DeadlyDistance = DeadlyDistance,
            MinExplosionDistance = MinExplosionDistance,
            MaxExplosionDistance = MaxExplosionDistance,
            FragmentsCount = FragmentsCount,
            Strength = Strength,
            FragmentType = FragmentType,
            ArmorDamage = ArmorDamage,
            StaminaBurnRate = StaminaBurnRate,
            PenetrationPower = PenetrationPower,
            DirectionalDamageAngle = DirectionalDamageAngle,
            DirectionalDamageMultiplier = DirectionalDamageMultiplier,
            MaxShakeEffectDistance = MaxShakeEffectDistance,
            ShakeEffectExponentValue = ShakeEffectExponentValue,
            CameraPositionShakeStrength = CameraPositionShakeStrength,
            CameraRotationShakeStrength = CameraRotationShakeStrength,
            ShakeTime = ShakeTime
        };
    }
}

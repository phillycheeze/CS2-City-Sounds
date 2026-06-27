using Colossal.Mathematics;
using Game.Common;
using Game.Effects;
using Game.Net;
using Game.Tools;
using Game.Vehicles;
using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;
using UnityEngine;

namespace CitySounds.Systems
{
    /// <summary>
    /// Plays occasional car-horn honks at active traffic jams dynamically based on vehicle types.
    ///
    /// CS2 marks a congested LANE with a <see cref="Game.Net.Bottleneck"/> component (this is the
    /// "Traffic Jam" notification in-game.
    /// </summary>
    public partial class CarHornSoundSystem : OneShotSoundSystem
    {
        private struct JamInfo
        {
            public Entity Lane;
            public float3 Position;
            public bool   IsTruck;
        }

        protected override SFXConfig Config { get; } = new SFXConfig(
            name: "CarHorn",
            volume: 0.2f,
            minMaxDistance: new float2(1f, 310f),
            fadeTimes: new float2(0f, 0f),
            loop: false,
            rolloffMode: AudioRolloffMode.Custom,
            rolloffCurve: BuildFalloffCurve(nearFraction: 0.01f, farFloor: 0.1f)
        );

        public const string PoolCar   = "car";
        public const string PoolTruck = "truck";

        // Traffic jams are slow-moving; polling a few times a second is plenty.
        protected override int UpdateInterval => 8;

        private const float kHonkIntervalMin = 5f;
        private const float kHonkIntervalMax = 13f;
        private const float kJamClusterRadius = 35f;
        private const float kJamClusterRadiusSq = kJamClusterRadius * kJamClusterRadius;

        private NativeHashMap<Entity, int> m_NextHonkFrame;
        private Unity.Mathematics.Random m_Rng;

        private EntityQuery m_Query;
        private ComponentLookup<Curve> m_CurveLookup;
        private ComponentLookup<Bottleneck> m_BottleneckLookup;

        private BufferLookup<LaneObject> m_LaneObjectLookup;
        private ComponentLookup<CarCurrentLane> m_CarLaneLookup;
        private ComponentLookup<DeliveryTruck> m_DeliveryTruckLookup;
        private ComponentLookup<CargoTransport> m_CargoTransportLookup;

        protected override void OnCreateSystem()
        {
            m_NextHonkFrame = new NativeHashMap<Entity, int>(32, Allocator.Persistent);
            m_Rng           = new Unity.Mathematics.Random(0x9E3779B1u);

            m_CurveLookup      = GetComponentLookup<Curve>(isReadOnly: true);
            m_BottleneckLookup = GetComponentLookup<Bottleneck>(isReadOnly: true);
            m_LaneObjectLookup = GetBufferLookup<LaneObject>(isReadOnly: true);
            m_CarLaneLookup    = GetComponentLookup<CarCurrentLane>(isReadOnly: true);
            m_DeliveryTruckLookup   = GetComponentLookup<DeliveryTruck>(isReadOnly: true);
            m_CargoTransportLookup  = GetComponentLookup<CargoTransport>(isReadOnly: true);
            m_Query = GetEntityQuery(
                ComponentType.ReadOnly<Bottleneck>(),
                ComponentType.ReadOnly<Curve>(),
                ComponentType.Exclude<Deleted>(),
                ComponentType.Exclude<Temp>()
            );
            RequireForUpdate(m_Query);
        }

        protected override void OnDestroySystem()
        {
            if (m_NextHonkFrame.IsCreated) m_NextHonkFrame.Dispose();
        }

        protected override void OnUpdateSystem(SourceUpdateData sourceUpdate)
        {
            m_CurveLookup.Update(this);
            m_BottleneckLookup.Update(this);
            m_LaneObjectLookup.Update(this);
            m_CarLaneLookup.Update(this);
            m_DeliveryTruckLookup.Update(this);
            m_CargoTransportLookup.Update(this);

            using var jams  = m_Query.ToEntityArray(Allocator.Temp);
            var seen        = new NativeHashSet<Entity>(jams.Length, Allocator.Temp);
            var jamInfos    = new NativeList<JamInfo>(jams.Length, Allocator.Temp);
            var jamVehicles = new NativeList<Entity>(16, Allocator.Temp);

            for (int i = 0; i < jams.Length; i++)
            {
                Entity lane = jams[i];
                if (!m_BottleneckLookup.TryGetComponent(lane, out var bn)) continue;
                if (!m_CurveLookup.TryGetComponent(lane, out var curve)) continue;

                seen.Add(lane);

                // Schedule first honk on new jams; skip until interval has elapsed.
                if (!m_NextHonkFrame.TryGetValue(lane, out int nextFrame))
                    nextFrame = m_Frame + SecondsToFrames(m_Rng.NextFloat(kHonkIntervalMin, kHonkIntervalMax));
                m_NextHonkFrame[lane] = nextFrame;
                if (m_Frame < nextFrame) continue;

                float t    = bn.m_Position * 0.003921569f; // m_Position / 255
                float3 pos = MathUtils.Position(curve.m_Bezier, t);

                jamVehicles.Clear();
                CollectJamVehicles(lane, jamVehicles);
                Entity vehicle = PickHonkingVehicle(jamVehicles, pos);
                bool truck = false;
                if (vehicle != Entity.Null)
                {
                    if (TransformLookup.TryGetComponent(vehicle, out var vt)) pos = vt.m_Position;
                    truck = IsTruck(vehicle);
                }

                jamInfos.Add(new JamInfo { Lane = lane, Position = pos, IsTruck = truck });
                m_NextHonkFrame[lane] = m_Frame + SecondsToFrames(m_Rng.NextFloat(kHonkIntervalMin, kHonkIntervalMax));
            }

            jamVehicles.Dispose();
            PruneStale(m_NextHonkFrame, seen);

            for (int i = 0; i < jamInfos.Length; i++)
                PlayOneShot(jamInfos[i].Position, sourceUpdate, jamInfos[i].IsTruck ? PoolTruck : PoolCar);

            jamInfos.Dispose();
            seen.Dispose();
        }

        private void CollectJamVehicles(Entity lane, NativeList<Entity> outVehicles)
        {
            if (!m_LaneObjectLookup.TryGetBuffer(lane, out var laneObjects)) return;

            for (int o = 0; o < laneObjects.Length; o++)
            {
                Entity obj = laneObjects[o].m_LaneObject;
                if (m_CarLaneLookup.HasComponent(obj) && !outVehicles.Contains(obj))
                    outVehicles.Add(obj);
            }
        }

        private Entity PickHonkingVehicle(NativeList<Entity> candidates, float3 jamPoint)
        {
            if (candidates.Length == 0) return Entity.Null;

            Entity nearest = Entity.Null;
            float nearestSq = float.MaxValue;
            int nearbyCount = 0;

            for (int i = 0; i < candidates.Length; i++)
            {
                if (!TransformLookup.TryGetComponent(candidates[i], out var t)) continue;
                float distSq = math.distancesq(t.m_Position, jamPoint);
                if (distSq < kJamClusterRadiusSq) nearbyCount++;
                if (distSq < nearestSq) { nearestSq = distSq; nearest = candidates[i]; }
            }

            if (nearbyCount == 0) return nearest;
            int pick = m_Rng.NextInt(nearbyCount);

            for (int i = 0; i < candidates.Length; i++)
            {
                // TODO: consider looking up the m_Velocity on the Moving component to filter out vehicles that are moving
                if (!TransformLookup.TryGetComponent(candidates[i], out var t)) continue;
                if (math.distancesq(t.m_Position, jamPoint) < kJamClusterRadiusSq && pick-- == 0)
                    return candidates[i];
            }

            return nearest;
        }

        private bool IsTruck(Entity vehicle) =>
            m_DeliveryTruckLookup.HasComponent(vehicle)
            || m_CargoTransportLookup.HasComponent(vehicle);
    }
}

using CitySounds;
using Game.Audio;
using Game.Common;
using Game.Effects;
using Game.Objects;
using Game.Tools;
using Game.Vehicles;
using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;
using UnityEngine;

namespace CitySounds.Systems
{
    public partial class TrainBrakingSoundSystem : LoopingSoundSystem
    {
        private const float kMinSpeedDelta  = 0.2f; // speed change threshold for decel/accel detection
        private const float kLowerIntensityThreshold = 0.3f;
        private const float kMediumIntensityThreshold = 0.6f;
        private const float kHighIntensityThreshold = 1.2f;
        private const float kMinTriggerSpeed = 1f; 
        private const float kStopSpeed      = 1f; // consider stopped below this speed (gives time for fade out of braking)

        protected override SFXConfig Config { get; } = new SFXConfig(
            name: "TrainBraking",
            volume: 0.45f,
            minMaxDistance: new float2(1f, 160f),
            fadeTimes: new float2(0.2f, 0.9f),
            loop: false
        );

        private const float kDecelSmoothing = 0.25f; // EMA alpha: higher = reacts faster, lower = smoother

        private NativeHashMap<Entity, float> m_PrevSpeed;
        private NativeHashMap<Entity, float> m_SmoothedDecel;
        private NativeHashSet<Entity> m_SoundActive;
        private EntityQuery m_Query;
        private ComponentLookup<TrainNavigation> m_TrainNavigationLookup;
        private ComponentLookup<Controller> m_ControllerLookup;

        protected override void OnCreateSystem()
        {
            m_PrevSpeed      = new NativeHashMap<Entity, float>(64, Allocator.Persistent);
            m_SmoothedDecel  = new NativeHashMap<Entity, float>(64, Allocator.Persistent);
            m_SoundActive    = new NativeHashSet<Entity>(16, Allocator.Persistent);
            m_TrainNavigationLookup  = GetComponentLookup<TrainNavigation>(isReadOnly: true);
            m_ControllerLookup       = GetComponentLookup<Controller>(isReadOnly: true);
            m_Query = GetEntityQuery(
                ComponentType.ReadOnly<Train>(),
                ComponentType.ReadOnly<PublicTransport>(),
                ComponentType.ReadOnly<TrainNavigation>(),
                ComponentType.ReadOnly<Game.Objects.Transform>(),
                ComponentType.Exclude<Deleted>(),
                ComponentType.Exclude<Temp>()
            );
            RequireForUpdate(m_Query);
        }

        protected override void OnDestroySystem()
        {
            if (m_PrevSpeed.IsCreated)     m_PrevSpeed.Dispose();
            if (m_SmoothedDecel.IsCreated) m_SmoothedDecel.Dispose();
            if (m_SoundActive.IsCreated)   m_SoundActive.Dispose();
        }

        protected override void OnUpdateSystem(SourceUpdateData sourceUpdate)
        {
            m_TrainNavigationLookup.Update(this);
            m_ControllerLookup.Update(this);

            NativeArray<Entity> trains = m_Query.ToEntityArray(Allocator.Temp);
            var seenLocos = new NativeHashSet<Entity>(trains.Length, Allocator.Temp);

            for (int i = 0; i < trains.Length; i++)
            {
                Entity train = trains[i];
                // Locomotive might have Controller component, so get non-self-referential entities
                if (m_ControllerLookup.TryGetComponent(train, out var leadCtrl)
                    && leadCtrl.m_Controller != Entity.Null
                    && leadCtrl.m_Controller != train) continue; // carriage, skip
                if (!m_TrainNavigationLookup.TryGetComponent(train, out var nav)) continue;

                seenLocos.Add(train);

                float currentSpeed  = nav.m_Speed;
                float prevSpeed     = m_PrevSpeed.TryGetValue(train, out float p) ? p : currentSpeed;
                m_PrevSpeed[train]  = currentSpeed;

                float rawDecel      = math.max(0f, prevSpeed - currentSpeed);
                float prevSmoothed  = m_SmoothedDecel.TryGetValue(train, out float sd) ? sd : 0f;
                float smoothedDecel = math.lerp(prevSmoothed, rawDecel, kDecelSmoothing);
                m_SmoothedDecel[train] = smoothedDecel;

                bool soundActive    = m_SoundActive.Contains(train);
                bool isDecelerating = currentSpeed < prevSpeed - kMinSpeedDelta && currentSpeed > kMinTriggerSpeed;
                bool isAccelerating = currentSpeed > prevSpeed + kMinSpeedDelta;
                bool isStopped      = currentSpeed < kStopSpeed;

                if (soundActive)
                {
                    if (isAccelerating || isStopped)
                    {
                        Mod.log.Debug($"Train BRAKING END loco={train.Index} speed={currentSpeed:F2} accel={isAccelerating} stopped={isStopped}");
                        m_SoundActive.Remove(train);
                    }
                }
                else if (isDecelerating)
                {
                    Mod.log.Debug($"Train BRAKING START loco={train.Index} speed={currentSpeed:F2} prev={prevSpeed:F2}");
                    m_SoundActive.Add(train);
                }
            }

            // Pass 2: all entities (locos + carriages) - mark active based on their loco's braking
            BeginActiveScan();
            for (int i = 0; i < trains.Length; i++)
            {
                Entity train = trains[i];
                Entity loco  = m_ControllerLookup.TryGetComponent(train, out var ctrl) ? ctrl.m_Controller : train;

                if (!m_SoundActive.Contains(loco)) continue;
                if (!TransformLookup.TryGetComponent(train, out var transform)) continue;

                float smoothedDecel = m_SmoothedDecel.TryGetValue(loco, out float sd) ? sd : 0f;
                float intensity = smoothedDecel >= kHighIntensityThreshold   ? 1.0f
                                : smoothedDecel >= kMediumIntensityThreshold ? 0.7f
                                : smoothedDecel >= kLowerIntensityThreshold  ? 0.4f
                                : 0.2f;

                MarkActive(train, transform, intensity);
            }
            CommitActiveSounds(sourceUpdate);

            PruneStale(m_PrevSpeed, seenLocos);
            PruneStale(m_SmoothedDecel, seenLocos);
            PruneStale(m_SoundActive, seenLocos);

            trains.Dispose();
            seenLocos.Dispose();
        }
    }
}

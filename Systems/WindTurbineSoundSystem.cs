using Game.Buildings;
using Game.Common;
using Game.Effects;
using Game.Prefabs;
using Game.Tools;
using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;
using UnityEngine;

namespace CitySounds.Systems
{
    public partial class WindTurbineSoundSystem : LoopingSoundSystem
    {
        protected override int UpdateInterval => 8;

        protected override SFXConfig Config { get; } = new SFXConfig(
            name: "WindTurbine",
            volume: 0.40f,
            minMaxDistance: new float2(2f, 200f),
            fadeTimes: new float2(1f, 2f),
            loop: true,
            rolloffMode: AudioRolloffMode.Custom,
            rolloffCurve: BuildFalloffCurve(nearFraction: 0.03f, farFloor: 0.05f)
        );

        private EntityQuery m_Query;
        private ComponentLookup<PrefabRef> m_PrefabRefLookup;
        private ComponentLookup<WindPoweredData> m_WindPoweredDataLookup;
        private BufferLookup<Efficiency> m_EfficiencyLookup;

        protected override void OnCreateSystem()
        {
            m_PrefabRefLookup       = GetComponentLookup<PrefabRef>(isReadOnly: true);
            m_WindPoweredDataLookup = GetComponentLookup<WindPoweredData>(isReadOnly: true);
            m_EfficiencyLookup      = GetBufferLookup<Efficiency>(isReadOnly: true);
            m_Query = GetEntityQuery(
                ComponentType.ReadOnly<ElectricityProducer>(),
                ComponentType.ReadOnly<PrefabRef>(),
                ComponentType.ReadOnly<Game.Objects.Transform>(),
                ComponentType.Exclude<Deleted>(),
                ComponentType.Exclude<Temp>()
            );
            RequireForUpdate(m_Query);
        }

        protected override void OnUpdateSystem(SourceUpdateData sourceUpdate)
        {
            m_PrefabRefLookup.Update(this);
            m_WindPoweredDataLookup.Update(this);
            m_EfficiencyLookup.Update(this);

            using NativeArray<Entity> entities = m_Query.ToEntityArray(Allocator.Temp);

            BeginActiveScan();
            for (int i = 0; i < entities.Length; i++)
            {
                Entity e = entities[i];
                if (!m_PrefabRefLookup.TryGetComponent(e, out var prefabRef)) continue;
                if (!m_WindPoweredDataLookup.HasComponent(prefabRef.m_Prefab)) continue;
                if (!TransformLookup.TryGetComponent(e, out var transform)) continue;

                // Dynamic volume of sfx based on efficiency (rotation speed essentially)
                float intensity = 1f;
                if (m_EfficiencyLookup.TryGetBuffer(e, out var efficiencyBuffer) && efficiencyBuffer.Length > 0)
                    intensity = efficiencyBuffer[0].m_Efficiency;

                MarkActive(e, transform, intensity);
            }
            CommitActiveSounds(sourceUpdate);
        }
    }
}

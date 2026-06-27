using Game.Common;
using Game.Effects;
using Game.Net;
using Game.Tools;
using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;
using UnityEngine;

namespace CitySounds.Systems
{
    public partial class LevelCrossingSoundSystem : LoopingSoundSystem
    {
        protected override SFXConfig Config { get; } = new SFXConfig(
            name: "LevelCrossingBell",
            volume: 0.35f,
            minMaxDistance: new float2(4f, 210f),
            fadeTimes: new float2(0.5f, 1f),
            loop: true,
            rolloffMode: AudioRolloffMode.Custom,
            rolloffCurve: BuildFalloffCurve(nearFraction: 0.05f, farFloor: 0.1f)
        );

        protected override int UpdateInterval => 4;

        private EntityQuery m_Query;
        private ComponentLookup<TrafficLights> m_NetTrafficLightsLookup;
        private ComponentLookup<Game.Objects.TrafficLight> m_ObjTrafficLightLookup;
        private BufferLookup<Game.Objects.SubObject> m_SubObjectLookup;

        protected override void OnCreateSystem()
        {
            m_NetTrafficLightsLookup = GetComponentLookup<TrafficLights>(isReadOnly: true);
            m_ObjTrafficLightLookup = GetComponentLookup<Game.Objects.TrafficLight>(isReadOnly: true);
            m_SubObjectLookup = GetBufferLookup<Game.Objects.SubObject>(isReadOnly: true);
            m_Query = GetEntityQuery(
                ComponentType.ReadOnly<TrafficLights>(),
                ComponentType.ReadOnly<Game.Objects.SubObject>(),
                ComponentType.Exclude<Deleted>(),
                ComponentType.Exclude<Temp>()
            );
            RequireForUpdate(m_Query);
        }

        protected override void OnUpdateSystem(SourceUpdateData sourceUpdate)
        {
            m_NetTrafficLightsLookup.Update(this);
            m_ObjTrafficLightLookup.Update(this);
            m_SubObjectLookup.Update(this);

            NativeArray<Entity> nodes = m_Query.ToEntityArray(Allocator.Temp);

            int crossingCount = 0;
            BeginActiveScan();
            for (int i = 0; i < nodes.Length; i++)
            {
                Entity node = nodes[i];
                var netTL = m_NetTrafficLightsLookup[node];
                if ((netTL.m_Flags & TrafficLightFlags.LevelCrossing) == 0) continue;
                crossingCount++;

                if (!m_SubObjectLookup.TryGetBuffer(node, out var subObjects)) continue;

                bool isActive = false;
                Game.Objects.Transform signalTransform = default;
                bool foundTransform = false;
                for (int j = 0; j < subObjects.Length; j++)
                {
                    Entity sub = subObjects[j].m_SubObject;
                    if (!m_ObjTrafficLightLookup.TryGetComponent(sub, out var tl)) continue;

                    if ((tl.m_State & Game.Objects.TrafficLightState.Flashing) != 0)
                        isActive = true;

                    if (!foundTransform && TransformLookup.TryGetComponent(sub, out signalTransform))
                        foundTransform = true;
                }

                if (isActive && foundTransform)
                    MarkActive(node, signalTransform);
            }
            CommitActiveSounds(sourceUpdate, "Crossing");

            nodes.Dispose();
        }
    }
}

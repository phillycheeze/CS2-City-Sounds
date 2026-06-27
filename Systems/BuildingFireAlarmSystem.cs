using Game.Common;
using Game.Effects;
using Game.Tools;
using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;
using UnityEngine;

namespace CitySounds.Systems
{
    public partial class BuildingFireAlarmSystem : LoopingSoundSystem
    {
        protected override int UpdateInterval => 4;

        private EntityQuery m_Query;
        private ComponentLookup<Game.Events.OnFire> m_OnFireLookup;

        protected override SFXConfig Config { get; } = new SFXConfig(
            name: "BuildingFireAlarm",
            volume: 0.30f,
            minMaxDistance: new float2(5f, 200f),
            fadeTimes: new float2(0f, 1.0f),
            loop: true,
            rolloffMode: AudioRolloffMode.Custom,
            rolloffCurve: BuildFalloffCurve(nearFraction: 0.04f, farFloor: 0.1f)
        );

        protected override void OnCreateSystem()
        {
            m_OnFireLookup = GetComponentLookup<Game.Events.OnFire>(isReadOnly: true);
            m_Query = GetEntityQuery(
                ComponentType.ReadOnly<Game.Events.OnFire>(),
                ComponentType.ReadOnly<Game.Objects.Transform>(),
                ComponentType.ReadOnly<Game.Buildings.Building>(),
                ComponentType.Exclude<Deleted>(),
                ComponentType.Exclude<Temp>()
            );
            RequireForUpdate(m_Query);
        }

        protected override void OnUpdateSystem(SourceUpdateData sourceUpdate)
        {
            m_OnFireLookup.Update(this);

            using NativeArray<Entity> burning = m_Query.ToEntityArray(Allocator.Temp);

            BeginActiveScan();
            for (int i = 0; i < burning.Length; i++)
            {
                Entity e = burning[i];
                if (!m_OnFireLookup.TryGetComponent(e, out var onFire)) continue;
                if (TransformLookup.TryGetComponent(e, out var transform))
                    MarkActive(e, transform);
            }
            CommitActiveSounds(sourceUpdate, "Fire");
        }

        protected override void OnDestroySystem()
        {
            base.OnDestroySystem();
        }
    }
}

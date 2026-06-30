using Game.Effects;
using Game.Prefabs;
using Unity.Burst;
using Unity.Collections;
using Unity.Entities;
using Unity.Jobs;

namespace CitySounds.Systems
{
    /// <summary>
    /// Base for looping / persistent positional sounds by maintaining active proxy entities
    /// </summary>
    public abstract partial class LoopingSoundSystem : AudioPlusSoundSystem
    {
        private NativeHashMap<Entity, Entity> m_ProxyEntities;

        protected readonly struct ActiveSource
        {
            public readonly Entity Key;
            public readonly Game.Objects.Transform Transform;
            public readonly float Intensity;
            public ActiveSource(Entity key, Game.Objects.Transform transform, float intensity)
            {
                Key = key;
                Transform = transform;
                Intensity = intensity;
            }
        }

        private NativeList<ActiveSource> m_PendingActive;
        private NativeHashSet<Entity> m_ActiveSounds;
        private NativeHashSet<Entity> m_ActiveScratch;
        private ComponentLookup<EffectInstance> m_EffectInstanceLookup;

        protected override void OnCreate()
        {
            m_ProxyEntities        = new NativeHashMap<Entity, Entity>(32, Allocator.Persistent);
            m_PendingActive        = new NativeList<ActiveSource>(32, Allocator.Persistent);
            m_ActiveSounds         = new NativeHashSet<Entity>(32, Allocator.Persistent);
            m_ActiveScratch        = new NativeHashSet<Entity>(32, Allocator.Persistent);
            m_EffectInstanceLookup = GetComponentLookup<EffectInstance>(isReadOnly: false);
            base.OnCreate();
        }

        protected override void OnDestroy()
        {
            base.OnDestroy();
            if (m_ProxyEntities.IsCreated)
            {
                // EntityManager directly — the ECB barrier may not play back during world teardown.
                var proxies = m_ProxyEntities.GetValueArray(Allocator.Temp);
                for (int i = 0; i < proxies.Length; i++)
                    EntityManager.DestroyEntity(proxies[i]);
                proxies.Dispose();
                m_ProxyEntities.Dispose();
            }
            if (m_PendingActive.IsCreated) m_PendingActive.Dispose();
            if (m_ActiveSounds.IsCreated)  m_ActiveSounds.Dispose();
            if (m_ActiveScratch.IsCreated) m_ActiveScratch.Dispose();
        }

        protected void BeginActiveScan() => m_PendingActive.Clear();

        protected void MarkActive(Entity key, Game.Objects.Transform transform, float intensity = 1f) =>
            m_PendingActive.Add(new ActiveSource(key, transform, intensity));

        protected void CommitActiveSounds(SourceUpdateData sourceUpdate, string logLabel = null)
        {
            m_ActiveScratch.Clear();
            for (int i = 0; i < m_PendingActive.Length; i++)
                m_ActiveScratch.Add(m_PendingActive[i].Key);

            // Stop sources that are no longer marked active.
            var previous = m_ActiveSounds.ToNativeArray(Allocator.Temp);
            for (int i = 0; i < previous.Length; i++)
            {
                if (!m_ActiveScratch.Contains(previous[i]))
                {
                    if (logLabel != null) Mod.log.Info($"{logLabel} STOP key={previous[i].Index}");
                    StopSound(previous[i], sourceUpdate);
                }
            }
            previous.Dispose();

            // Start newly-marked sources; refresh position + intensity for every marked source.
            for (int i = 0; i < m_PendingActive.Length; i++)
            {
                ActiveSource a = m_PendingActive[i];
                if (!m_ActiveSounds.Contains(a.Key))
                {
                    if (logLabel != null) Mod.log.Info($"{logLabel} START key={a.Key.Index}");
                    StartSound(a.Key, a.Transform, sourceUpdate);
                }
                UpdateSoundEffect(a.Key, a.Transform, a.Intensity);
            }

            (m_ActiveSounds, m_ActiveScratch) = (m_ActiveScratch, m_ActiveSounds);
        }

        // --- Optional per-frame position update job (for moving sources)
        [BurstCompile]
        private struct UpdatePositionsJob : IJob
        {
            [ReadOnly] public NativeHashMap<Entity, Entity> ProxyEntities;
            [ReadOnly] public NativeList<ActiveSource>      ActiveSources;
            public float                                    VolumeScale;
            public ComponentLookup<EffectInstance>          EffectInstances;

            public void Execute()
            {
                for (int i = 0; i < ActiveSources.Length; i++)
                {
                    ActiveSource a = ActiveSources[i];
                    if (ProxyEntities.TryGetValue(a.Key, out var proxy))
                        EffectInstances[proxy] = new EffectInstance
                        {
                            m_Position  = a.Transform.m_Position,
                            m_Rotation  = a.Transform.m_Rotation,
                            m_Intensity = a.Intensity * VolumeScale,
                        };
                }
            }
        }

        protected void SchedulePositionUpdates()
        {
            m_EffectInstanceLookup.Update(this);

            var job = new UpdatePositionsJob
            {
                ProxyEntities   = m_ProxyEntities,
                ActiveSources   = m_PendingActive,
                VolumeScale     = VolumeScale,
                EffectInstances = m_EffectInstanceLookup,
            };

            JobHandle handle = job.Schedule(Dependency);
            m_Barrier.AddJobHandleForProducer(handle);
            Dependency = handle;
        }

        private void StartSound(Entity key, Game.Objects.Transform transform, SourceUpdateData sourceUpdate)
        {
            Entity proxy = GetOrCreateProxy(key, transform);
            SetEffectInstance(proxy, transform);
            sourceUpdate.Add(proxy, transform);
        }

        private void StopSound(Entity key, SourceUpdateData sourceUpdate)
        {
            if (m_ProxyEntities.TryGetValue(key, out Entity proxy))
                sourceUpdate.Remove(proxy);
        }

        private void UpdateSoundEffect(Entity key, Game.Objects.Transform transform, float intensity)
        {
            if (m_ProxyEntities.TryGetValue(key, out Entity proxy))
            {
                if (!EntityManager.Exists(proxy)) { m_ProxyEntities.Remove(key); return; }
                SetEffectInstance(proxy, transform, intensity);
            }
        }

        private void SetEffectInstance(Entity proxy, Game.Objects.Transform transform, float intensity = 1f)
        {
            EntityManager.SetComponentData(proxy, new EffectInstance
            {
                m_Position = transform.m_Position,
                m_Rotation = transform.m_Rotation,
                m_Intensity = intensity * VolumeScale
            });
        }

        private Entity GetOrCreateProxy(Entity key, Game.Objects.Transform transform)
        {
            if (m_ProxyEntities.TryGetValue(key, out Entity existing))
            {
                if (!EntityManager.Exists(existing))
                {
                    m_ProxyEntities.Remove(key);
                    // fall through to recreate
                }
                else
                {
                    // Refresh prefab ref in case the active pool changed since this proxy was created.
                    EntityManager.SetComponentData(existing, new PrefabRef { m_Prefab = SFXPrefabEntity });
                    return existing;
                }
            }

            Entity proxy = EntityManager.CreateEntity();
            EntityManager.AddComponentData(proxy, new PrefabRef { m_Prefab = SFXPrefabEntity });
            EntityManager.AddComponentData(proxy, new EffectInstance
            {
                m_Position = transform.m_Position,
                m_Rotation = transform.m_Rotation,
                m_Intensity = 1f
            });
            EntityManager.SetName(proxy, $"CitySounds_{Config.Name}_{key.Index}");
            m_ProxyEntities[key] = proxy;
            return proxy;
        }
    }
}

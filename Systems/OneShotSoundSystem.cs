using Game.Effects;
using Game.Prefabs;
using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;

namespace CitySounds.Systems
{
    /// <summary>
    /// One time, set-and-forget, audio sound injection
    /// </summary>
    public abstract partial class OneShotSoundSystem : AudioPlusSoundSystem
    {
        // Honk/chime cadence helpers convert seconds → frames assuming ~60fps simulation.
        // Not an easy way to cleanup the effect after it's done playing.
        // Lingering proxy entities aren't a big deal, so just add a large number of seconds to the end.
        protected const float kFramesPerSecond = 60f;
        private const float kDefaultMargin = 5f; // extra seconds

        private struct OneShotEntry
        {
            public Entity Proxy;
            public int ExpiryFrame;
        }

        private NativeList<OneShotEntry> m_OneShots;

        protected override void OnCreate()
        {
            m_OneShots = new NativeList<OneShotEntry>(32, Allocator.Persistent);
            base.OnCreate();
        }

        protected override void OnDestroy()
        {
            base.OnDestroy();
            if (m_OneShots.IsCreated) m_OneShots.Dispose();
        }

        protected override void OnPostUpdate(SourceUpdateData sourceUpdate)
        {
            EntityCommandBuffer ecb = default;
            for (int i = m_OneShots.Length - 1; i >= 0; i--)
            {
                if (m_Frame < m_OneShots[i].ExpiryFrame) continue;
                if (!ecb.IsCreated) ecb = m_Barrier.CreateCommandBuffer();
                sourceUpdate.Remove(m_OneShots[i].Proxy);
                ecb.DestroyEntity(m_OneShots[i].Proxy);
                m_OneShots.RemoveAtSwapBack(i);
            }
        }

        protected void PlayOneShot(float3 position, SourceUpdateData sourceUpdate,
            string pool = DefaultPool, float extraSeconds = kDefaultMargin)
        {
            Entity proxy = SpawnOneShot(position, sourceUpdate, pool);
            int expiry = m_Frame + SecondsToFrames(MaxClipLength + extraSeconds);
            m_OneShots.Add(new OneShotEntry { Proxy = proxy, ExpiryFrame = expiry });
        }

        private Entity SpawnOneShot(float3 position, SourceUpdateData sourceUpdate, string pool)
        {
            var transform = new Game.Objects.Transform { m_Position = position, m_Rotation = quaternion.identity };
            Entity proxy = EntityManager.CreateEntity();
            EntityManager.AddComponentData(proxy, new PrefabRef { m_Prefab = GetPoolPrefab(pool) });
            EntityManager.AddComponentData(proxy, new EffectInstance
            {
                m_Position  = position,
                m_Rotation  = quaternion.identity,
                m_Intensity = VolumeScale
            });
            EntityManager.SetName(proxy, $"CitySounds_{Config.Name}_{(pool == DefaultPool ? "oneshot" : pool)}");
            sourceUpdate.Add(proxy, transform);
            return proxy;
        }

        protected static int SecondsToFrames(float seconds) => (int)math.ceil(seconds * kFramesPerSecond);
    }
}

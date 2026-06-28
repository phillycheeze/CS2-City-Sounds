using Colossal.Logging;
using Game;
using Game.Audio;
using Game.Effects;
using Game.Prefabs;
using Game.Prefabs.Effects;
using Unity.Collections;
using Unity.Entities;
using Unity.Jobs;
using Unity.Mathematics;
using UnityEngine;

namespace CitySounds.Systems
{
    /// <summary>
    /// Core base for AudioPlus sound systems. Owns the engine-facing clip pipeline. It turns the
    /// assigned clip pool(s) into SFX prefab entities.
    /// </summary>
    public abstract partial class AudioPlusSoundSystem : SystemBase
    {
        protected readonly struct SFXConfig
        {
            public readonly string Name;
            public readonly float Volume;
            public readonly float2 MinMaxDistance;
            public readonly float2 FadeTimes;
            public readonly bool Loop;
            public readonly AudioRolloffMode RolloffMode;
            public readonly AnimationCurve RolloffCurve;

            public SFXConfig(string name, float volume, float2 minMaxDistance, float2 fadeTimes, bool loop,
                AudioRolloffMode rolloffMode = AudioRolloffMode.Linear, AnimationCurve rolloffCurve = null)
            {
                Name = name;
                Volume = volume;
                MinMaxDistance = minMaxDistance;
                FadeTimes = fadeTimes;
                Loop = loop;
                RolloffMode = rolloffMode;
                RolloffCurve = rolloffCurve;
            }
        }

        /// <summary>
        /// Builds a custom rolloff curve for use with <see cref="AudioRolloffMode.Custom"/>.
        /// </summary>
        protected static AnimationCurve BuildFalloffCurve(float nearFraction = 0.05f, float farFloor = 0.1f)
        {
            var curve = new AnimationCurve(
                new Keyframe(0f, 1f),
                new Keyframe(nearFraction, 1f),
                new Keyframe(0.3f, 0.22f),                       // steep near-field drop
                new Keyframe(0.8f, farFloor),                    // quiet plateau across the long tail
                new Keyframe(1f, 0f)                             // silent beyond max distance
            );
            for (int i = 0; i < curve.length; i++)
                curve.SmoothTangents(i, 0f);
            return curve;
        }

        private static ILog log => Mod.log;
        protected const string DefaultPool = "";

        private AudioManager m_AudioManager;
        private System.Collections.Generic.Dictionary<string, AudioClip[]> m_PendingPools;
        private System.Collections.Generic.Dictionary<string, Entity> m_PoolPrefabs
            = new System.Collections.Generic.Dictionary<string, Entity>();
        private NativeList<Entity> m_ClipEntities;
        private float m_MaxClipLength;
        private bool m_SFXReady;
        private string m_ActivePool = DefaultPool;
        protected int m_Frame;

        // Exposed to subclasses for ECB-based proxy setup
        protected EndFrameBarrier m_Barrier;
        protected Entity SFXPrefabEntity => GetPoolPrefab(DefaultPool);

        protected Entity GetPoolPrefab(string pool)
        {
            if (pool == DefaultPool) pool = m_ActivePool;
            return pool != null && m_PoolPrefabs.TryGetValue(pool, out Entity e) ? e : Entity.Null;
        }

        // User-facing volume multiplier (1f = baked baseline). Applied live to each source's
        // EffectInstance.m_Intensity, so changing it never rebuilds the SFX prefabs.
        private float m_VolumeScale = 1f;
        public float VolumeScale
        {
            get => m_VolumeScale;
            set => m_VolumeScale = math.max(0f, value);
        }

        protected float MaxClipLength => m_MaxClipLength;
        protected abstract SFXConfig Config { get; }
        protected virtual int UpdateInterval => 1;

        // Re-usable for child systems, they all use this
        private ComponentLookup<Game.Objects.Transform> m_TransformLookup;
        protected ComponentLookup<Game.Objects.Transform> TransformLookup => m_TransformLookup;

        /// <summary>
        /// Builds an SFX prefab for every named pool once and keeps them all alive for the system's
        /// lifetime. Each pool's prefab gets one AudioSourceData entry per clip, so AudioManager
        /// random-picks for free variety.
        /// </summary>
        public void SetClipPools(System.Collections.Generic.Dictionary<string, AudioClip[]> pools, string activePool)
        {
            int poolCount = pools?.Count ?? 0;
            log.Info($"[{GetType().Name}] SetClipPools: {poolCount} pool(s), active='{activePool}'");
            m_PendingPools = poolCount > 0 ? pools : null;
            m_ActivePool = activePool;
        }

        /// <summary>
        /// Switches which pre-built pool is active (e.g. when the user picks a different sound).
        /// </summary>
        public void SetActivePool(string pool)
        {
            log.Info($"[{GetType().Name}] SetActivePool: '{pool}'");
            m_ActivePool = pool;
        }

        protected override void OnCreate()
        {
            m_AudioManager = World.GetOrCreateSystemManaged<AudioManager>();
            m_Barrier = World.GetOrCreateSystemManaged<EndFrameBarrier>();
            m_ClipEntities = new NativeList<Entity>(4, Allocator.Persistent);
            m_TransformLookup = GetComponentLookup<Game.Objects.Transform>(isReadOnly: true);
            OnCreateSystem();
        }

        protected override void OnDestroy()
        {
            OnDestroySystem();
            if (m_SFXReady) DestroySFXPrefab();
            if (m_ClipEntities.IsCreated) m_ClipEntities.Dispose();
        }

        private void DestroySFXPrefab()
        {
            foreach (var prefab in m_PoolPrefabs.Values)
                EntityManager.DestroyEntity(prefab);
  
            EntityManager.DestroyEntity(m_ClipEntities.AsArray());
            m_PoolPrefabs.Clear();
            m_ClipEntities.Clear();
        }

        protected override void OnUpdate()
        {
            m_Frame++;

            if (m_PendingPools != null)
                InitializeSFXPrefab();

            if (!m_SFXReady)
            {
                return;
            }

            if (m_Frame % UpdateInterval != 0) return;

            // TODO: Consider moving entire structure to Job system to prevent this stalling main-thread
            // In-game audio system register in Mod2 phase and run before us, it's likely those jobs are already complete.
            SourceUpdateData sourceUpdate2 = m_AudioManager.GetSourceUpdateData(out JobHandle deps2);
            deps2.Complete();

            m_TransformLookup.Update(this);
            OnUpdateSystem(sourceUpdate2);
            OnPostUpdate(sourceUpdate2);

            // Use Dependency so job-based subclasses properly chain their scheduled work
            m_AudioManager.AddSourceUpdateWriter(Dependency);
            m_Barrier.AddJobHandleForProducer(Dependency);
        }

        protected static void PruneStale<TValue>(NativeHashMap<Entity, TValue> map, NativeHashSet<Entity> seen)
            where TValue : unmanaged
        {
            using var keys = map.GetKeyArray(Allocator.Temp);
            for (int i = 0; i < keys.Length; i++)
                if (!seen.Contains(keys[i])) map.Remove(keys[i]);
        }

        protected static void PruneStale(NativeHashSet<Entity> set, NativeHashSet<Entity> seen)
        {
            using var keys = set.ToNativeArray(Allocator.Temp);
            for (int i = 0; i < keys.Length; i++)
                if (!seen.Contains(keys[i])) set.Remove(keys[i]);
        }

        private void InitializeSFXPrefab()
        {
            m_ClipEntities.Clear();
            m_PoolPrefabs.Clear();
            m_MaxClipLength = 0f;

            foreach (var pool in m_PendingPools)
            {
                Entity prefab = BuildPoolPrefab(pool.Key, pool.Value);
                if (prefab != Entity.Null)
                    m_PoolPrefabs[pool.Key] = prefab;
                else
                    log.Warn($"[{GetType().Name}] pool '{pool.Key}' built no prefab (no valid clips)");
            }

            string poolNames = string.Join(", ", m_PoolPrefabs.Keys);
            log.Info($"[{GetType().Name}] SFX ready — {m_PoolPrefabs.Count} pool(s) [{poolNames}], {m_ClipEntities.Length} clips, maxLen={m_MaxClipLength:F2}s");
            m_PendingPools = null;
            m_SFXReady = true;
        }

        private Entity BuildPoolPrefab(string pool, AudioClip[] clips)
        {
            var cfg = Config;
            string label = pool == DefaultPool ? cfg.Name : $"{cfg.Name}_{pool}";

            Entity prefab = EntityManager.CreateEntity();
            var sourceBuffer = EntityManager.AddBuffer<AudioSourceData>(prefab);

            int firstClipId = 0;
            float3 sourceSize = float3.zero;
            int added = 0;
            for (int i = 0; i < clips.Length; i++)
            {
                AudioClip clip = clips[i];
                if (clip == null) continue;

                var sfx = ScriptableObject.CreateInstance<SFX>();
                sfx.name = clips.Length > 1 ? $"{label}_{i}" : label;
                sfx.m_AudioClip = clip;
                sfx.m_Volume = cfg.Volume;
                sfx.m_Pitch = 1f;
                sfx.m_SpatialBlend = 1f;
                sfx.m_Doppler = 0f;
                sfx.m_Loop = cfg.Loop;
                sfx.m_MinMaxDistance = cfg.MinMaxDistance;
                sfx.m_MixerGroup = MixerGroup.World;
                sfx.m_Priority = 128;
                sfx.m_FadeTimes = cfg.FadeTimes;
                sfx.m_RolloffMode = cfg.RolloffMode;
                if (cfg.RolloffMode == AudioRolloffMode.Custom && cfg.RolloffCurve != null)
                    sfx.m_RolloffCurve = cfg.RolloffCurve;

                int clipId = m_AudioManager.RegisterSFX(sfx);
                if (added == 0) { firstClipId = clipId; sourceSize = sfx.m_SourceSize; }
                m_MaxClipLength = math.max(m_MaxClipLength, clip.length);

                Entity clipEntity = EntityManager.CreateEntity();
                EntityManager.AddComponentData(clipEntity, new AudioEffectData
                {
                    m_AudioClipId = clipId,
                    m_MaxDistance = cfg.MinMaxDistance.y,
                    m_SourceSize = sfx.m_SourceSize,
                    m_FadeTimes = cfg.FadeTimes
                });
                EntityManager.SetName(clipEntity, $"CitySounds_{label}_clip{i}");
                m_ClipEntities.Add(clipEntity);

                sourceBuffer.Add(new AudioSourceData { m_SFXEntity = clipEntity });
                added++;
            }

            if (added == 0) { EntityManager.DestroyEntity(prefab); return Entity.Null; }

            // Prefab's own AudioEffectData drives distance/fade for the source-add path.
            EntityManager.AddComponentData(prefab, new AudioEffectData
            {
                m_AudioClipId = firstClipId,
                m_MaxDistance = cfg.MinMaxDistance.y,
                m_SourceSize = sourceSize,
                m_FadeTimes = cfg.FadeTimes
            });
            EntityManager.AddComponentData(prefab, new PrefabRef { m_Prefab = prefab });
            EntityManager.SetName(prefab, $"CitySounds_{label}");
            return prefab;
        }

        protected abstract void OnCreateSystem();
        protected abstract void OnUpdateSystem(SourceUpdateData sourceUpdate);
        protected virtual void OnDestroySystem() { }
        protected virtual void OnPostUpdate(SourceUpdateData sourceUpdate) { }
    }
}

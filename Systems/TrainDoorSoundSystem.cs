using Game.Common;
using Game.Effects;
using Game.Simulation;
using Game.Tools;
using Game.Vehicles;
using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;

namespace CitySounds.Systems
{
    /// <summary>
    /// Plays a one-shot door chime when a train begins boarding (doors open) and again just before
    /// it departs (doors close). Close detection uses PublicTransport.m_DepartureFrame: when the
    /// train is still boarding and the departure frame is within kDoorCloseLeadFrames, the close
    /// chime fires once.
    /// </summary>
    public partial class TrainDoorSoundSystem : OneShotSoundSystem
    {
        public const string PoolOpen  = "open";
        public const string PoolClose = "close";

        private const uint kDoorCloseLeadFrames = 60u; // fire close chime ~1 s before departure

        private struct ChimeEvent
        {
            public float3 Position;
            public bool   IsClose;
        }

        protected override SFXConfig Config { get; } = new SFXConfig(
            name: "TrainDoors",
            volume: 0.35f,
            minMaxDistance: new float2(1f, 110f),
            fadeTimes: new float2(0f, 0.5f),
            loop: false
        );

        private NativeHashMap<Entity, bool> m_WasBoarding;
        private NativeHashMap<Entity, uint> m_CloseFiredForDeparture;
        private SimulationSystem m_SimulationSystem;
        private EntityQuery m_Query;
        private ComponentLookup<Game.Vehicles.PublicTransport> m_PublicTransportLookup;
        private ComponentLookup<Controller> m_ControllerLookup;

        protected override void OnCreateSystem()
        {
            m_WasBoarding              = new NativeHashMap<Entity, bool>(64, Allocator.Persistent);
            m_CloseFiredForDeparture   = new NativeHashMap<Entity, uint>(64, Allocator.Persistent);
            m_SimulationSystem         = World.GetOrCreateSystemManaged<SimulationSystem>();
            m_PublicTransportLookup    = GetComponentLookup<Game.Vehicles.PublicTransport>(isReadOnly: true);
            m_ControllerLookup         = GetComponentLookup<Controller>(isReadOnly: true);
            m_Query = GetEntityQuery(
                ComponentType.ReadOnly<Train>(),
                ComponentType.ReadOnly<Game.Vehicles.PublicTransport>(),
                ComponentType.ReadOnly<Game.Objects.Transform>(),
                ComponentType.Exclude<Deleted>(),
                ComponentType.Exclude<Temp>()
            );
            RequireForUpdate(m_Query);
        }

        protected override void OnDestroySystem()
        {
            if (m_WasBoarding.IsCreated)            m_WasBoarding.Dispose();
            if (m_CloseFiredForDeparture.IsCreated)  m_CloseFiredForDeparture.Dispose();
        }

        protected override void OnUpdateSystem(SourceUpdateData sourceUpdate)
        {
            m_PublicTransportLookup.Update(this);
            m_ControllerLookup.Update(this);
            uint simFrame = m_SimulationSystem.frameIndex;

            using var trains = m_Query.ToEntityArray(Allocator.Temp);
            var seen   = new NativeHashSet<Entity>(trains.Length, Allocator.Temp);
            var chimes = new NativeList<ChimeEvent>(trains.Length, Allocator.Temp);

            for (int i = 0; i < trains.Length; i++)
            {
                Entity train = trains[i];

                // Read boarding state from the locomotive; carriages have blank PublicTransport data.
                Entity loco = m_ControllerLookup.TryGetComponent(train, out var ctrl)
                    && ctrl.m_Controller != Entity.Null ? ctrl.m_Controller : train;
                if (!m_PublicTransportLookup.TryGetComponent(loco, out var pt)) continue;

                seen.Add(train);
                bool isBoarding  = (pt.m_State & PublicTransportFlags.Boarding) != 0;
                bool wasBoarding = m_WasBoarding.TryGetValue(train, out bool prev) && prev;

                if (!TransformLookup.TryGetComponent(train, out var transform))
                {
                    m_WasBoarding[train] = isBoarding;
                    continue;
                }

                // Doors just opened
                if (isBoarding && !wasBoarding)
                {
                    Mod.log.Debug($"Train doors OPENED entity={train.Index}");
                    chimes.Add(new ChimeEvent { Position = transform.m_Position, IsClose = false });
                }

                // About to depart, close the doors
                uint leadFrames = (uint)math.ceil(kDoorCloseLeadFrames * m_SimulationSystem.selectedSpeed);
                if (isBoarding && pt.m_DepartureFrame > simFrame
                    && pt.m_DepartureFrame - simFrame <= leadFrames)
                {
                    bool alreadyFired = m_CloseFiredForDeparture.TryGetValue(train, out uint firedFor)
                                        && firedFor == pt.m_DepartureFrame;
                    if (!alreadyFired)
                    {
                        Mod.log.Debug($"Train doors CLOSING entity={train.Index} departs in {pt.m_DepartureFrame - simFrame} frames");
                        chimes.Add(new ChimeEvent { Position = transform.m_Position, IsClose = true });
                        m_CloseFiredForDeparture[train] = pt.m_DepartureFrame;
                    }
                }

                m_WasBoarding[train] = isBoarding;
            }

            PruneStale(m_WasBoarding, seen);
            PruneStale(m_CloseFiredForDeparture, seen);

            for (int i = 0; i < chimes.Length; i++)
                PlayOneShot(chimes[i].Position, sourceUpdate, chimes[i].IsClose ? PoolClose : PoolOpen);

            chimes.Dispose();
            seen.Dispose();
        }
    }
}

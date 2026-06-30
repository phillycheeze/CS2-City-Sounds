using CitySounds.Systems;
using Colossal.IO.AssetDatabase;
using Colossal.Logging;
using Game;
using Game.Modding;
using Game.SceneFlow;
using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using UnityEngine;
using UnityEngine.Networking;

namespace CitySounds
{
    public class Mod : IMod
    {
        public static ILog log = LogManager.GetLogger(nameof(CitySounds)).SetShowsErrorsInUI(false);
        private Setting m_Setting;
        private string m_ModDir;

        private Dictionary<string, AudioClip> m_Clips;

        private LevelCrossingSoundSystem m_LevelCrossing;
        private BuildingFireAlarmSystem m_FireAlarm;
        private TrainDoorSoundSystem m_TrainDoor;
        private TrainBrakingSoundSystem m_TrainBraking;
        private CarHornSoundSystem m_CarHorn;
        private WindTurbineSoundSystem m_WindTurbine;

        public void OnLoad(UpdateSystem updateSystem)
        {
            log.Info(nameof(OnLoad));
            m_Clips = new Dictionary<string, AudioClip>();

            if (GameManager.instance.modManager.TryGetExecutableAsset(this, out var asset))
            {
                log.Info($"Current mod asset at {asset.path}");
                m_ModDir = Path.GetDirectoryName(asset.path);
            }

            m_Setting = new Setting(this);
            m_Setting.RegisterInOptionsUI();
            GameManager.instance.localizationManager.AddSource("en-US", new LocaleEN(m_Setting));
            MigrateSettingsIfNeeded();
            AssetDatabase.global.LoadSettings(nameof(CitySounds), m_Setting, new Setting(this));

            m_LevelCrossing = Register<LevelCrossingSoundSystem>(updateSystem);
            m_FireAlarm     = Register<BuildingFireAlarmSystem>(updateSystem);
            m_TrainDoor     = Register<TrainDoorSoundSystem>(updateSystem);
            m_TrainBraking  = Register<TrainBrakingSoundSystem>(updateSystem);
            m_CarHorn       = Register<CarHornSoundSystem>(updateSystem);
            m_WindTurbine   = Register<WindTurbineSoundSystem>(updateSystem);

            m_Setting.SetLevelCrossingSoundCallback(f => m_LevelCrossing.SetActivePool(f));
            m_Setting.SetFireAlarmSoundCallback(f => m_FireAlarm.SetActivePool(f));
            m_Setting.SetTrainBrakingSoundCallback(f => m_TrainBraking.SetActivePool(f));

            m_Setting.SetLevelCrossingVolumeCallback(s => m_LevelCrossing.VolumeScale = s);
            m_Setting.SetFireAlarmVolumeCallback(s => m_FireAlarm.VolumeScale = s);
            m_Setting.SetTrainDoorVolumeCallback(s => m_TrainDoor.VolumeScale = s);
            m_Setting.SetTrainBrakingVolumeCallback(s => m_TrainBraking.VolumeScale = s);
            m_Setting.SetCarHornVolumeCallback(s => m_CarHorn.VolumeScale = s);
            m_Setting.SetWindTurbineVolumeCallback(s => m_WindTurbine.VolumeScale = s);

            m_LevelCrossing.VolumeScale = Setting.ToScale(m_Setting.LevelCrossingVolume);
            m_FireAlarm.VolumeScale     = Setting.ToScale(m_Setting.FireAlarmVolume);
            m_TrainDoor.VolumeScale     = Setting.ToScale(m_Setting.TrainDoorVolume);
            m_TrainBraking.VolumeScale  = Setting.ToScale(m_Setting.TrainBrakingVolume);
            m_CarHorn.VolumeScale       = Setting.ToScale(m_Setting.CarHornVolume);
            m_WindTurbine.VolumeScale   = Setting.ToScale(m_Setting.WindTurbineVolume);

            GameManager.instance.StartCoroutine(LoadAllClips());
        }

        private void MigrateSettingsIfNeeded()
        {
            string baseDir = UnityEngine.Application.persistentDataPath;
            string newFile = Path.Combine(baseDir, "ModsSettings", "CitySounds", "CitySounds.coc");
            string oldFile = Path.Combine(baseDir, "ModsSettings", "AudioPlus", "AudioPlus.coc");
            string marker  = Path.Combine(baseDir, "ModsSettings", "CitySounds", ".migrated");

            if (File.Exists(marker)) return;

            try
            {
                if (!File.Exists(newFile) && File.Exists(oldFile))
                {
                    log.Info($"Migrating settings from {oldFile} to {newFile}");
                    Directory.CreateDirectory(Path.GetDirectoryName(newFile));
                    File.Copy(oldFile, newFile);
                }

                Directory.CreateDirectory(Path.GetDirectoryName(marker));
                File.WriteAllText(marker, DateTime.UtcNow.ToString("o"));
            }
            catch (Exception e)
            {
                log.Warn($"Settings migration failed: {e.Message}");
            }
        }

        private T Register<T>(UpdateSystem updateSystem) where T : AudioPlusSoundSystem
        {
            updateSystem.UpdateAt<T>(SystemUpdatePhase.GameSimulation);
            return updateSystem.World.GetOrCreateSystemManaged<T>();
        }

        private IEnumerator LoadAllClips()
        {
            if (m_ModDir == null)
            {
                log.Error("Mod directory unknown; cannot load audio clips");
                yield break;
            }

            string audioRoot = Path.Combine(m_ModDir, "Audio");
            if (!Directory.Exists(audioRoot))
            {
                log.Error($"Audio folder not found at {audioRoot}");
                yield break;
            }

            foreach (string fullPath in Directory.GetFiles(audioRoot, "*.ogg", SearchOption.AllDirectories))
            {
                string relativePath = fullPath.Substring(m_ModDir.Length).TrimStart('\\', '/').Replace('\\', '/');
                yield return LoadAudioClip(relativePath, clip => m_Clips[relativePath] = clip);
            }

            log.Info($"Audio catalog loaded: {m_Clips.Count} clip(s)");
            ActivateAll();
        }

        // Builds every selectable clip into its own SFX pool once, marking the saved selection as
        // active. Called a single time after the catalog loads; switching later goes through
        // SetActivePool (the dropdown callbacks above), which never rebuilds.
        private void ActivateAll()
        {
            BuildVariants(m_LevelCrossing, "LevelCrossing", m_Setting.AllLevelCrossingSounds, m_Setting.LevelCrossingSound);
            BuildVariants(m_FireAlarm,     "FireAlarm",     m_Setting.AllFireAlarmSounds,     m_Setting.FireAlarmSound);
            BuildVariants(m_TrainBraking,  "TrainBraking",  m_Setting.AllTrainBrakingSounds,  m_Setting.TrainBrakingSound);

            // Train doors aren't user-selectable: fixed open/close pools, no switching for now.
            m_TrainDoor.SetClipPools(new Dictionary<string, AudioClip[]>
            {
                { TrainDoorSoundSystem.PoolOpen,  ResolvePool("TrainDoors", new[] { "door_open_default.ogg"  }) },
                { TrainDoorSoundSystem.PoolClose, ResolvePool("TrainDoors", new[] { "door_close_default.ogg" }) },
            }, activePool: TrainDoorSoundSystem.PoolOpen);

            // Wind turbines aren't user-selectable: single fixed pool.
            m_WindTurbine.SetClipPools(new Dictionary<string, AudioClip[]>
            {
                { "default", ResolvePool("WindTurbine", new[] { "turbine_default.ogg" }) },
            }, activePool: "default");

            // Car horns aren't user-selectable: fixed per-vehicle-type pools, no switching for now.
            m_CarHorn.SetClipPools(new Dictionary<string, AudioClip[]>
            {
                { CarHornSoundSystem.PoolCar,   ResolvePool("CarHorn", new[] { 
                    "horn_car_1.ogg", "horn_car_2.ogg", "horn_car_3.ogg", "horn_car_4.ogg"
                }) },
                { CarHornSoundSystem.PoolTruck, ResolvePool("CarHorn", new[] {
                    "horn_truck_1.ogg", "horn_truck_2.ogg", "horn_truck_3.ogg"
                }) },
            }, activePool: CarHornSoundSystem.PoolCar);
        }

        // One single-clip pool per selectable file (keyed by filename), with the saved choice active.
        private void BuildVariants(AudioPlusSoundSystem system, string subfolder, string[] files, string active)
        {
            var pools = new Dictionary<string, AudioClip[]>();
            foreach (string f in files)
                pools[f] = new[] { Resolve(subfolder, f) };
            system.SetClipPools(pools, active);
        }

        private AudioClip[] ResolvePool(string subfolder, string[] files) =>
            Array.ConvertAll(files, f => Resolve(subfolder, f));

        private AudioClip Resolve(string subfolder, string file)
        {
            string key = AudioPath(subfolder, file);
            if (m_Clips.TryGetValue(key, out AudioClip clip)) return clip;
            log.Warn($"Clip not in catalog: {key}");
            return null;
        }

        private static string AudioPath(string subfolder, string filename) => $"Audio/{subfolder}/{filename}";

        // Workaround since the game's audio database doesn't expose helper methods like the other ones do
        private IEnumerator LoadAudioClip(string relativePath, Action<AudioClip> onLoaded)
        {
            string url = "file:///" + m_ModDir.Replace("\\", "/") + "/" + relativePath;
            log.Debug($"Loading audio from: {url}");

            using (UnityWebRequest request = UnityWebRequestMultimedia.GetAudioClip(url, AudioType.OGGVORBIS))
            {
                ((DownloadHandlerAudioClip)request.downloadHandler).streamAudio = false;
                yield return request.SendWebRequest();

                if (request.result != UnityWebRequest.Result.Success)
                {
                    log.Error($"Failed to load {relativePath}: {request.error}");
                    yield break;
                }

                AudioClip clip = DownloadHandlerAudioClip.GetContent(request);
                log.Info($"Loaded {relativePath}: {clip.name} ({clip.length:F2}s)");
                onLoaded(clip);
            }
        }

        public void OnDispose()
        {
            log.Info(nameof(OnDispose));
            if (m_Setting != null)
            {
                m_Setting.UnregisterInOptionsUI();
                m_Setting = null;
            }
        }
    }
}

using System;
using System.Collections.Generic;
using Colossal;
using Colossal.IO.AssetDatabase;
using Game.Modding;
using Game.Settings;
using Game.UI;
using Game.UI.Widgets;

namespace CitySounds
{
    [FileLocation("ModsSettings/CitySounds/CitySounds")]
    [SettingsUIGroupOrder(kPresetGroup, kLevelCrossingGroup, kFireAlarmGroup, kTrainBrakingGroup, kVolumeGroup)]
    [SettingsUIShowGroupName(kPresetGroup, kLevelCrossingGroup, kFireAlarmGroup, kTrainBrakingGroup, kVolumeGroup)]
    public class Setting : ModSetting
    {
        public const string kSoundsSection  = "Sounds";
        public const string kVolumeSection  = "Volume";
        public const string kPresetGroup    = "Preset";
        public const string kLevelCrossingGroup = "LevelCrossing";
        public const string kFireAlarmGroup     = "FireAlarm";
        public const string kTrainBrakingGroup  = "TrainBraking";
        public const string kVolumeGroup        = "Volumes";

        public Setting(IMod mod) : base(mod) { }

        [SettingsUISection(kSoundsSection, kPresetGroup)]
        [SettingsUIButton]
        [SettingsUIButtonGroup("CitySounds.Presets")]
        public bool ApplyPresetDefault { set { ApplyPreset(SoundPresets.Default); } }

        [SettingsUISection(kSoundsSection, kPresetGroup)]
        [SettingsUIButton]
        [SettingsUIButtonGroup("CitySounds.Presets")]
        public bool ApplyPresetDE { set { ApplyPreset(SoundPresets.DE); } }

        [SettingsUISection(kSoundsSection, kPresetGroup)]
        [SettingsUIButton]
        [SettingsUIButtonGroup("CitySounds.Presets")]
        public bool ApplyPresetJP { set { ApplyPreset(SoundPresets.JP); } }

        private void ApplyPreset(PresetData p)
        {
            LevelCrossingSound = p.LevelCrossing;
            FireAlarmSound     = p.FireAlarm;
            TrainBrakingSound  = p.TrainBraking;
        }


        private Action<string> m_OnLevelCrossingSoundChanged;
        public void SetLevelCrossingSoundCallback(Action<string> cb) => m_OnLevelCrossingSoundChanged = cb;

        private string m_LevelCrossingSound = "bell_classic.ogg";

        [SettingsUISection(kSoundsSection, kLevelCrossingGroup)]
        [SettingsUIDropdown(typeof(Setting), nameof(GetLevelCrossingSounds))]
        public string LevelCrossingSound
        {
            get => m_LevelCrossingSound;
            set { m_LevelCrossingSound = value; m_OnLevelCrossingSoundChanged?.Invoke(value); }
        }

        public DropdownItem<string>[] GetLevelCrossingSounds() => new[]
        {
            new DropdownItem<string> { value = "bell_classic.ogg", displayName = "Classic Bell" },
            new DropdownItem<string> { value = "bell_de.ogg", displayName = "DE: Bell" },
            new DropdownItem<string> { value = "bell_jp.ogg", displayName = "JP: Bell" },
        };
        public string[] AllLevelCrossingSounds => Array.ConvertAll(GetLevelCrossingSounds(), d => d.value);


        private Action<string> m_OnFireAlarmSoundChanged;
        public void SetFireAlarmSoundCallback(Action<string> cb) => m_OnFireAlarmSoundChanged = cb;

        private string m_FireAlarmSound = "alarm_classic.ogg";

        [SettingsUISection(kSoundsSection, kFireAlarmGroup)]
        [SettingsUIDropdown(typeof(Setting), nameof(GetFireAlarmSounds))]
        public string FireAlarmSound
        {
            get => m_FireAlarmSound;
            set { m_FireAlarmSound = value; m_OnFireAlarmSoundChanged?.Invoke(value); }
        }

        public DropdownItem<string>[] GetFireAlarmSounds() => new[]
        {
            new DropdownItem<string> { value = "alarm_classic.ogg", displayName = "Classic Alarm" },
        };
        public string[] AllFireAlarmSounds => Array.ConvertAll(GetFireAlarmSounds(), d => d.value);


        private Action<string> m_OnTrainBrakingSoundChanged;
        public void SetTrainBrakingSoundCallback(Action<string> cb) => m_OnTrainBrakingSoundChanged = cb;

        private string m_TrainBrakingSound = "screech_default.ogg";

        [SettingsUISection(kSoundsSection, kTrainBrakingGroup)]
        [SettingsUIDropdown(typeof(Setting), nameof(GetTrainBrakingSounds))]
        public string TrainBrakingSound
        {
            get => m_TrainBrakingSound;
            set { m_TrainBrakingSound = value; m_OnTrainBrakingSoundChanged?.Invoke(value); }
        }

        public DropdownItem<string>[] GetTrainBrakingSounds() => new[]
        {
            new DropdownItem<string> { value = "screech_default.ogg", displayName = "Default Screech" },
        };
        public string[] AllTrainBrakingSounds => Array.ConvertAll(GetTrainBrakingSounds(), d => d.value);


        // ---- Per-system volume sliders (percent of each system's baked baseline; 100 = default) ----

        private Action<float> m_OnLevelCrossingVolumeChanged;
        private Action<float> m_OnFireAlarmVolumeChanged;
        private Action<float> m_OnTrainDoorVolumeChanged;
        private Action<float> m_OnTrainBrakingVolumeChanged;
        private Action<float> m_OnCarHornVolumeChanged;
        private Action<float> m_OnWindTurbineVolumeChanged;

        public void SetLevelCrossingVolumeCallback(Action<float> cb) => m_OnLevelCrossingVolumeChanged = cb;
        public void SetFireAlarmVolumeCallback(Action<float> cb)     => m_OnFireAlarmVolumeChanged = cb;
        public void SetTrainDoorVolumeCallback(Action<float> cb)     => m_OnTrainDoorVolumeChanged = cb;
        public void SetTrainBrakingVolumeCallback(Action<float> cb)  => m_OnTrainBrakingVolumeChanged = cb;
        public void SetCarHornVolumeCallback(Action<float> cb)       => m_OnCarHornVolumeChanged = cb;
        public void SetWindTurbineVolumeCallback(Action<float> cb)   => m_OnWindTurbineVolumeChanged = cb;

        // Converts a stored percent (0..200) into a 0..2 volume scale factor.
        public static float ToScale(int percent) => percent / 100f;

        private int m_LevelCrossingVolume = 100;
        private int m_FireAlarmVolume     = 100;
        private int m_TrainDoorVolume     = 100;
        private int m_TrainBrakingVolume  = 100;
        private int m_CarHornVolume       = 100;
        private int m_WindTurbineVolume   = 100;

        [SettingsUISection(kVolumeSection, kVolumeGroup)]
        [SettingsUISlider(min = 0, max = 200, step = 5, scalarMultiplier = 1, unit = Unit.kPercentage)]
        public int LevelCrossingVolume
        {
            get => m_LevelCrossingVolume;
            set { m_LevelCrossingVolume = value; m_OnLevelCrossingVolumeChanged?.Invoke(ToScale(value)); }
        }

        [SettingsUISection(kVolumeSection, kVolumeGroup)]
        [SettingsUISlider(min = 0, max = 200, step = 5, scalarMultiplier = 1, unit = Unit.kPercentage)]
        public int FireAlarmVolume
        {
            get => m_FireAlarmVolume;
            set { m_FireAlarmVolume = value; m_OnFireAlarmVolumeChanged?.Invoke(ToScale(value)); }
        }

        [SettingsUISection(kVolumeSection, kVolumeGroup)]
        [SettingsUISlider(min = 0, max = 200, step = 5, scalarMultiplier = 1, unit = Unit.kPercentage)]
        public int TrainDoorVolume
        {
            get => m_TrainDoorVolume;
            set { m_TrainDoorVolume = value; m_OnTrainDoorVolumeChanged?.Invoke(ToScale(value)); }
        }

        [SettingsUISection(kVolumeSection, kVolumeGroup)]
        [SettingsUISlider(min = 0, max = 200, step = 5, scalarMultiplier = 1, unit = Unit.kPercentage)]
        public int TrainBrakingVolume
        {
            get => m_TrainBrakingVolume;
            set { m_TrainBrakingVolume = value; m_OnTrainBrakingVolumeChanged?.Invoke(ToScale(value)); }
        }

        [SettingsUISection(kVolumeSection, kVolumeGroup)]
        [SettingsUISlider(min = 0, max = 200, step = 5, scalarMultiplier = 1, unit = Unit.kPercentage)]
        public int CarHornVolume
        {
            get => m_CarHornVolume;
            set { m_CarHornVolume = value; m_OnCarHornVolumeChanged?.Invoke(ToScale(value)); }
        }

        [SettingsUISection(kVolumeSection, kVolumeGroup)]
        [SettingsUISlider(min = 0, max = 200, step = 5, scalarMultiplier = 1, unit = Unit.kPercentage)]
        public int WindTurbineVolume
        {
            get => m_WindTurbineVolume;
            set { m_WindTurbineVolume = value; m_OnWindTurbineVolumeChanged?.Invoke(ToScale(value)); }
        }

        public override void SetDefaults()
        {
            m_LevelCrossingSound = SoundPresets.Default.LevelCrossing;
            m_FireAlarmSound     = SoundPresets.Default.FireAlarm;
            m_TrainBrakingSound  = SoundPresets.Default.TrainBraking;

            m_LevelCrossingVolume = 100;
            m_FireAlarmVolume     = 100;
            m_TrainDoorVolume     = 100;
            m_TrainBrakingVolume  = 100;
            m_CarHornVolume       = 100;
            m_WindTurbineVolume   = 100;
        }
    }

    public class LocaleEN : IDictionarySource
    {
        private readonly Setting m_Setting;
        public LocaleEN(Setting setting) { m_Setting = setting; }

        public IEnumerable<KeyValuePair<string, string>> ReadEntries(IList<IDictionaryEntryError> errors, Dictionary<string, int> indexCounts)
        {
            return new Dictionary<string, string>
            {
                { m_Setting.GetSettingsLocaleID(), "City Sounds" },
                { m_Setting.GetOptionTabLocaleID(Setting.kSoundsSection), "Sounds" },
                { m_Setting.GetOptionTabLocaleID(Setting.kVolumeSection), "Volume" },

                { m_Setting.GetOptionGroupLocaleID(Setting.kPresetGroup), "Region Preset" },
                { m_Setting.GetOptionLabelLocaleID(nameof(Setting.ApplyPresetDefault)), "Default" },
                { m_Setting.GetOptionDescLocaleID(nameof(Setting.ApplyPresetDefault)), "Apply the default international sound set" },
                { m_Setting.GetOptionLabelLocaleID(nameof(Setting.ApplyPresetDE)), "DE" },
                { m_Setting.GetOptionDescLocaleID(nameof(Setting.ApplyPresetDE)), "Apply the German regional sound set" },
                { m_Setting.GetOptionLabelLocaleID(nameof(Setting.ApplyPresetJP)), "JP" },
                { m_Setting.GetOptionDescLocaleID(nameof(Setting.ApplyPresetJP)), "Apply the Japanese regional sound set" },

                { m_Setting.GetOptionGroupLocaleID(Setting.kLevelCrossingGroup), "Level Crossing Bell" },
                { m_Setting.GetOptionLabelLocaleID(nameof(Setting.LevelCrossingSound)), "Bell Sound" },
                { m_Setting.GetOptionDescLocaleID(nameof(Setting.LevelCrossingSound)), "Sound played when a rail level crossing activates" },

                { m_Setting.GetOptionGroupLocaleID(Setting.kFireAlarmGroup), "Fire Alarm" },
                { m_Setting.GetOptionLabelLocaleID(nameof(Setting.FireAlarmSound)), "Alarm Sound" },
                { m_Setting.GetOptionDescLocaleID(nameof(Setting.FireAlarmSound)), "Sound played when a building is on fire" },

                { m_Setting.GetOptionGroupLocaleID(Setting.kTrainBrakingGroup), "Train Braking" },
                { m_Setting.GetOptionLabelLocaleID(nameof(Setting.TrainBrakingSound)), "Braking Sound" },
                { m_Setting.GetOptionDescLocaleID(nameof(Setting.TrainBrakingSound)), "Sound played when a train approaches a station" },

                { m_Setting.GetOptionGroupLocaleID(Setting.kVolumeGroup), "Sound Volumes" },

                { m_Setting.GetOptionLabelLocaleID(nameof(Setting.LevelCrossingVolume)), "Level Crossing Bell" },
                { m_Setting.GetOptionDescLocaleID(nameof(Setting.LevelCrossingVolume)), "Volume of the level crossing bell, as a percentage of its default (100% = default)" },

                { m_Setting.GetOptionLabelLocaleID(nameof(Setting.FireAlarmVolume)), "Fire Alarm" },
                { m_Setting.GetOptionDescLocaleID(nameof(Setting.FireAlarmVolume)), "Volume of building fire alarms, as a percentage of its default (100% = default)" },

                { m_Setting.GetOptionLabelLocaleID(nameof(Setting.TrainDoorVolume)), "Train Doors" },
                { m_Setting.GetOptionDescLocaleID(nameof(Setting.TrainDoorVolume)), "Volume of train door open/close sounds, as a percentage of its default (100% = default)" },

                { m_Setting.GetOptionLabelLocaleID(nameof(Setting.TrainBrakingVolume)), "Train Braking" },
                { m_Setting.GetOptionDescLocaleID(nameof(Setting.TrainBrakingVolume)), "Volume of train braking screech, as a percentage of its default (100% = default)" },

                { m_Setting.GetOptionLabelLocaleID(nameof(Setting.CarHornVolume)), "Car Horns" },
                { m_Setting.GetOptionDescLocaleID(nameof(Setting.CarHornVolume)), "Volume of vehicle horns, as a percentage of its default (100% = default)" },

                { m_Setting.GetOptionLabelLocaleID(nameof(Setting.WindTurbineVolume)), "Wind Turbines" },
                { m_Setting.GetOptionDescLocaleID(nameof(Setting.WindTurbineVolume)), "Volume of wind turbine ambient sound, as a percentage of its default (100% = default)" },
            };
        }

        public void Unload() { }
    }
}

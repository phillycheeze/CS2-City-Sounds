namespace CitySounds
{
    public struct PresetData
    {
        public string LevelCrossing;
        public string FireAlarm;
        public string TrainBraking;
    }

    public static class SoundPresets
    {
        public static readonly PresetData Default = new PresetData
        {
            LevelCrossing = "bell_classic.ogg",
            FireAlarm     = "alarm_classic.ogg",
            TrainBraking  = "screech_default.ogg",
        };

        public static readonly PresetData DE = new PresetData
        {
            LevelCrossing = "bell_de.ogg",
            FireAlarm     = "alarm_classic.ogg",
            TrainBraking  = "screech_default.ogg",
        };

        public static readonly PresetData JP = new PresetData
        {
            LevelCrossing = "bell_jp.ogg",
            FireAlarm     = "alarm_classic.ogg",
            TrainBraking  = "screech_default.ogg",
        };
    }
}

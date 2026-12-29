using System;
using System.IO;
using UnityEngine;

namespace Streetlights
{
    // Streetlights.json in the mod folder. Ctrl+Shift+L turns streetlights on and off.
    [Serializable]
    public sealed class Settings
    {
        public bool Enabled = true;
        public bool StreetCorners = true;        // place streetlights at street corners / intersections
        public bool RailroadCrossings = true;    // place streetlights above every railroad grade crossing
        public float Brightness = 1.0f;          // 0.25..2.5; scales ground pool intensity & globe glow
        public float LightRange = 32f;           // spotlight reach in metres (16..45)
        public int MaxActiveLights = 36;         // nearest poles casting real Unity Spot lights (8..64)
        public float LightDistance = 240f;       // distance from camera where ground light pools appear (100..400)
        public bool AlwaysOn = false;            // test mode: keep lights on during the day too

        internal static Settings Current = new Settings();
        internal static int Version;             // incremented when layout-affecting settings change
        internal static int VisualVersion;       // incremented when brightness/range/always-on change
        private static string _path;

        internal static void Load(string dir)
        {
            _path = Path.Combine(dir ?? "", "Streetlights.json");
            try
            {
                if (File.Exists(_path))
                    Current = JsonUtility.FromJson<Settings>(File.ReadAllText(_path)) ?? new Settings();
                else
                    Save();
            }
            catch (Exception e)
            {
                ModEntry.Log?.Warning("Streetlights: couldn't read Streetlights.json, using defaults: " + e.Message);
                Current = new Settings();
            }
        }

        internal static void Save()
        {
            try
            {
                File.WriteAllText(_path, JsonUtility.ToJson(Current, true));
            }
            catch (Exception e)
            {
                ModEntry.Log?.Warning("Streetlights: couldn't save Streetlights.json: " + e.Message);
            }
        }
    }
}

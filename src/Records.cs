// GPL-3.0-only with the Puck linking exception. See LICENSE and PUCK-EXCEPTION.txt.
using System;
using System.Collections.Generic;
using System.IO;
using Newtonsoft.Json;
using UnityEngine;

namespace PuckControl
{
    internal enum Medal { None = 0, Bronze = 1, Silver = 2, Gold = 3 }

    internal sealed class Record
    {
        public float Best;   // seconds, 0 = never cleared
        public Medal Medal;
        public int Clears;
        public int Attempts;
    }

    internal sealed class Config
    {
        public string MenuKey = "F6";
        public string RetryKey = "X";
        public string NextKey = "N";
        /// <summary>In the menu: switch between control drills and shooting (the arrow keys work too).</summary>
        public string ModeKey = "M";
        /// <summary>Shooting: show a worked example of the current spot.</summary>
        public string HelpKey = "H";
        /// <summary>Free skate: a puck just ahead of your blade.</summary>
        public string PuckKey = "G";
        /// <summary>Free skate: the reset spot (RetryKey brings you back) is where you stand.</summary>
        public string SpotKey = "B";
        /// <summary>Open the menu by itself the first time you're on the ice in Practice.</summary>
        public bool AutoOpenMenu = true;
        /// <summary>"Press F6" banner + chat line the first time you're on the ice each session.</summary>
        public bool JoinHint = true;
        /// <summary>The drill / shooting panel on the left while training.</summary>
        public bool ShowPanel = true;
        /// <summary>Shooting: the worked example (H) is on when you pick a spot.</summary>
        public bool ExampleByDefault = false;
        /// <summary>A chat line with your time / goals after each clear or round.</summary>
        public bool ResultsInChat = true;
        /// <summary>The "if you like it, rate it" prompt has been shown (it asks once, after your first shooting gold).</summary>
        public bool RatingAsked = false;
        /// <summary>Drills: a see-through copy of your best run skates alongside you, and each gate shows how far ahead or behind it you are.</summary>
        public bool Ghost = true;
        /// <summary>v1.5's simulated ping. The game has its own setting for it now (Lag.Migrate moves it over).</summary>
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)]
        public int? PingMs;
        /// <summary>The region the game's practice latency was set from (a re-test updates it), or "".</summary>
        public string PingRegion = "";
        /// <summary>The regions and their pings from the last test, so the list shows at once (and offline).</summary>
        public List<Region> PingRegions = new List<Region>();
        public DateTime PingTested;
    }

    /// <summary>Personal bests + config, stored next to the game exe like other Puck mods do.</summary>
    internal static class Store
    {
        static string Dir => Path.GetFullPath(".");
        static string RecordsPath => Path.Combine(Dir, "PuckControl_records.json");
        static string ConfigPath => Path.Combine(Dir, "PuckControl_config.json");

        public static Dictionary<string, Record> Records = new Dictionary<string, Record>();
        public static Config Config = new Config();

        public static void Load()
        {
            Records = Read(RecordsPath, new Dictionary<string, Record>());
            Config = Read(ConfigPath, new Config());
            if (!File.Exists(ConfigPath)) Write(ConfigPath, Config);
        }

        public static Record Get(string id)
        {
            if (!Records.TryGetValue(id, out var r)) Records[id] = r = new Record();
            return r;
        }

        public static void Save() => Write(RecordsPath, Records);
        public static void SaveConfig() => Write(ConfigPath, Config);

        public static void ResetAll() { Records.Clear(); Save(); Ghosts.Clear(); }

        internal static T Read<T>(string path, T fallback)
        {
            try
            {
                if (File.Exists(path)) return JsonConvert.DeserializeObject<T>(File.ReadAllText(path)) ?? fallback;
            }
            catch (Exception e) { Debug.LogWarning($"[PuckControl] Couldn't read {path}, using defaults: {e.Message}"); }
            return fallback;
        }

        internal static void Write(string path, object value, bool indent = true)
        {
            try { File.WriteAllText(path, JsonConvert.SerializeObject(value, indent ? Formatting.Indented : Formatting.None)); }
            catch (Exception e) { Debug.LogWarning($"[PuckControl] Couldn't write {path}: {e.Message}"); }
        }
    }
}

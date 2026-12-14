// GPL-3.0-only with the Puck linking exception. See LICENSE and PUCK-EXCEPTION.txt.
using HarmonyLib;
using UnityEngine;

namespace PuckControl
{
    /// <summary>
    /// The game's own practice latency (Settings > "Practice latency", B1572 on): in Practice it holds your inputs back
    /// by this much before they reach the server on your PC, the delay a client has online. The mod used to do this
    /// itself; now the Ping tab is a way to set the game's number to your real ping to a region.
    /// </summary>
    internal static class Lag
    {
        /// <summary>Test hook: the HUD chip shows on a dedicated server (no skater of its own) for screenshots.</summary>
        internal static bool TestShowChip;

        public static int Ms => SettingsManager.PracticeLatency;

        /// <summary>The game is adding the delay right now (you're in Practice and it isn't 0).</summary>
        public static bool Active => PracticeLatencyUtils.IsSimulating();

        public static void Set(int ms)
        {
            ms = Mathf.Clamp(ms, 0, 1000);
            // the headless checks share the player's saved settings: change it for this run only
            if (Application.isBatchMode) AccessTools.Field(typeof(SettingsManager), "practiceLatency").SetValue(null, ms);
            else EventManager.Trigger(new SettingsPracticeLatencyChangeRequested(ms));
        }

        /// <summary>v1.5 kept its own number: hand one that was in use to the game, once.</summary>
        public static void Migrate()
        {
            var c = Store.Config;
            if (c.PingMs == null) return;
            if (c.PingMs > 0) Set(c.PingMs.Value);
            c.PingMs = null;
            Store.SaveConfig();
        }
    }
}

// GPL-3.0-only with the Puck linking exception. See LICENSE and PUCK-EXCEPTION.txt.
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Debug = UnityEngine.Debug;

namespace PuckControl
{
    /// <summary>A place Puck hosts matches: one of the backend's probes (the Edgegap data centres its matchmaker
    /// pings to pick your region; the New Server window lists the same ones as "CONTINENT: CITY").</summary>
    internal sealed class Region
    {
        public string Id, City, Continent, Country, Host;
        public ushort Port;
        public int Priority;
        public double Lat, Lon;
        /// <summary>Round trip in ms from the last test (middle of 3), -1 = no answer.</summary>
        public int Ms = -1;
    }

    /// <summary>
    /// Measures your ping to each region the way Puck does: a TCP connection to the region's probe, "ping" out,
    /// time until the echo (BackendManagerController.PingProbe). The region list comes from the backend
    /// (playerGetProbesRequest) and is cached in the config so it also works offline.
    /// </summary>
    internal static class Ping
    {
        const int Samples = 3, Parallel = 6, TimeoutMs = 1500;
        const float AskTimeout = 5f;

        public static List<Region> Regions => Store.Config.PingRegions;
        /// <summary>Bumps whenever a result or the list changes (the menu redraws on it).</summary>
        public static int Version { get; private set; }
        public static bool Testing { get; private set; }
        public static int Done { get; private set; }
        /// <summary>Why there's nothing to show (no backend, no cache), or null.</summary>
        public static string Problem { get; private set; }

        /// <summary>Workshop captures only: results are swapped for pings from a random made-up place (and the test
        /// time for a random one), so the gallery doesn't give away where the person taking it lives.</summary>
        internal static bool Mask;
        static double fakeLat, fakeLon;

        static readonly ConcurrentQueue<Action> toMain = new ConcurrentQueue<Action>();
        static float askedAt = -1f;
        static int generation;

        public static void Init() => EventManager.Subscribe<PlayerGetProbesResponded>(OnProbes);
        public static void Dispose() { EventManager.Unsubscribe<PlayerGetProbesResponded>(OnProbes); generation++; Testing = false; }

        /// <summary>Main thread, every frame: results from the ping threads, and the backend's answer timing out.</summary>
        public static void Tick()
        {
            while (toMain.TryDequeue(out var a)) a();
            if (askedAt >= 0f && UnityEngine.Time.unscaledTime - askedAt > AskTimeout)
            {
                askedAt = -1f;
                Debug.LogWarning("[PuckControl] No region list from the backend; testing the cached one");
                PingAll();
            }
        }

        /// <summary>Asks the backend for the current regions (if connected), then pings each one.</summary>
        public static void Test()
        {
            if (Testing) return;
            Problem = null;
            Testing = true;
            Done = 0;
            Version++;
            if (GlobalStateManager.BackendConnectionPhase == BackendConnectionPhase.Connected)
            {
                askedAt = UnityEngine.Time.unscaledTime;
                EventManager.Trigger<ProbesRequested>();
            }
            else PingAll();
        }

        /// <summary>The backend's region list. The game's New Server window asks for it too; either way it refreshes ours.</summary>
        static void OnProbes(PlayerGetProbesResponded message)
        {
            try
            {
                var res = message.Response;
                if (res == null || !res.success || res.data?.probes == null) return;
                var old = Regions.ToDictionary(r => r.Id);
                // one per city, the highest priority (what UINewServerController does)
                var fresh = res.data.probes
                    .Where(p => !string.IsNullOrEmpty(p.host) && p.port > 0)
                    .GroupBy(p => p.ToLabel()).Select(g => g.OrderByDescending(p => p.priority).First())
                    .Select(p => new Region
                    {
                        Id = p.id, City = p.city, Continent = p.continent, Country = p.country, Host = p.host, Port = p.port, Priority = p.priority,
                        Lat = p.latitude, Lon = p.longitude,
                        Ms = old.TryGetValue(p.id, out var o) ? o.Ms : -1,
                    }).ToList();
                if (fresh.Count == 0) return;
                Store.Config.PingRegions = fresh;
                Version++;
                if (askedAt >= 0f) { askedAt = -1f; PingAll(); }
            }
            catch (Exception e) { Debug.LogWarning("[PuckControl] Couldn't read the region list: " + e.Message); }
        }

        static void PingAll()
        {
            var list = Regions.ToList();
            if (list.Count == 0)
            {
                Testing = false;
                Problem = "Not connected to Puck's servers, so there's no region list yet. Set a ping by hand, or test again once you're online.";
                Version++;
                return;
            }
            int gen = ++generation;
            if (Mask) PickFakeHome(list);
            var queue = new ConcurrentQueue<Region>(list);
            int left = list.Count;
            for (int w = 0; w < Math.Min(Parallel, list.Count); w++)
            {
                Task.Run(() =>
                {
                    while (gen == generation && queue.TryDequeue(out var r))
                    {
                        int ms = Measure(r.Host, r.Port);
                        toMain.Enqueue(() =>
                        {
                            if (gen != generation) return;
                            r.Ms = Mask && ms > 0 ? FakeMs(r) : ms;
                            Done++;
                            Version++;
                            if (--left == 0) Finish();
                        });
                    }
                });
            }
        }

        static void Finish()
        {
            Testing = false;
            var c = Store.Config;
            c.PingTested = Mask ? DateTime.Today.AddMinutes(rng.Next(9 * 60, 22 * 60)) : DateTime.Now;
            var picked = Regions.FirstOrDefault(r => r.Id == c.PingRegion);
            if (picked != null && picked.Ms > 0) Lag.Set(picked.Ms);   // follow the region you picked
            Store.SaveConfig();
            Version++;
            Debug.Log("[PuckControl] Ping test: " + string.Join(", ", Regions.OrderBy(r => r.Ms < 0 ? int.MaxValue : r.Ms).Select(r => $"{r.City} {(r.Ms < 0 ? "-" : r.Ms + "ms")}")));
        }

        /// <summary>Middle of a few round trips (one connection each: a probe answers once, then hangs up). -1 = no answer.</summary>
        internal static int Measure(string host, int port)
        {
            var got = new List<int>();
            for (int i = 0; i < Samples; i++) { int ms = Once(host, port); if (ms >= 0) got.Add(ms); }
            if (got.Count == 0) return -1;
            got.Sort();
            return got[got.Count / 2];
        }

        static int Once(string host, int port)
        {
            try
            {
                using (var c = new TcpClient())
                {
                    c.NoDelay = true;
                    var connect = c.ConnectAsync(host, port);
                    if (!connect.Wait(TimeoutMs) || !c.Connected) return -1;
                    var s = c.GetStream();
                    s.ReadTimeout = TimeoutMs;
                    var ping = Encoding.ASCII.GetBytes("ping");
                    var buf = new byte[64];
                    var sw = Stopwatch.StartNew();
                    s.Write(ping, 0, ping.Length);
                    int n = s.Read(buf, 0, buf.Length);
                    sw.Stop();
                    return n > 0 ? Math.Max(1, (int)Math.Round(sw.Elapsed.TotalMilliseconds)) : -1;
                }
            }
            catch { return -1; }
        }

        static readonly Random rng = new Random();

        /// <summary>A random spot a few hundred km from a random region (so the list still looks like somewhere real).</summary>
        static void PickFakeHome(List<Region> list)
        {
            var near = list[rng.Next(list.Count)];
            fakeLat = Math.Max(-60, Math.Min(65, near.Lat + (rng.NextDouble() - 0.5) * 8));
            fakeLon = near.Lon + (rng.NextDouble() - 0.5) * 12;
        }

        /// <summary>Round trip from the fake home: ~1 ms per 60 km of great-circle distance (fibre plus routing), a few ms
        /// of base, a little noise.</summary>
        static int FakeMs(Region r)
        {
            double rad = Math.PI / 180, dLat = (r.Lat - fakeLat) * rad, dLon = (r.Lon - fakeLon) * rad;
            double a = Math.Sin(dLat / 2) * Math.Sin(dLat / 2) + Math.Cos(fakeLat * rad) * Math.Cos(r.Lat * rad) * Math.Sin(dLon / 2) * Math.Sin(dLon / 2);
            double km = 2 * 6371 * Math.Asin(Math.Min(1, Math.Sqrt(a)));
            return (int)Math.Round(6 + km / 60 * (0.9 + rng.NextDouble() * 0.25));
        }

        // ---------- shared wording / colours ----------

        /// <summary>Puck's server browser filters on ping; its matchmaking default is 50 ms. Bands are a guess, see STATUS.</summary>
        public static UnityEngine.Color Color(int ms) =>
            ms <= 0 ? new UnityEngine.Color(0.75f, 0.75f, 0.75f)
            : ms < 60 ? new UnityEngine.Color(0.35f, 1f, 0.55f)
            : ms < 120 ? new UnityEngine.Color(1f, 0.82f, 0.25f)
            : new UnityEngine.Color(1f, 0.45f, 0.4f);

        /// <summary>Signal bars lit for a ping (4 = best).</summary>
        public static int Bars(int ms) => ms <= 0 ? 0 : ms < 60 ? 4 : ms < 120 ? 3 : ms < 200 ? 2 : 1;

        public static string Short(string continent) => continent switch
        {
            "North America" => "N. AMERICA",
            "South America" => "S. AMERICA",
            _ => (continent ?? "").ToUpperInvariant(),
        };
    }
}

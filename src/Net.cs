// GPL-3.0-only with the Puck linking exception. See LICENSE and PUCK-EXCEPTION.txt.
using System;
using System.Collections.Generic;
using Newtonsoft.Json;
using Unity.Collections;
using Unity.Netcode;
using UnityEngine;

namespace PuckControl
{
    /// <summary>One message, both directions, sent as JSON. `t` says what it is; every other field is optional, and
    /// unknown fields are ignored, so either side can add fields without breaking an older peer. The full list is
    /// in docs/server.md.</summary>
#pragma warning disable CS0649   // a JSON DTO: the deserializer fills fields this side never assigns
    internal sealed class Msg
    {
        public string t;
        // hello / welcome / allowed
        public int? v;
        public string ver;
        public bool? allowed;
        public string why;
        // requests (client -> server)
        public string mode;          // "drills" | "shooting" | "free"
        public int? index;
        public string action;
        public bool? example;
        // state (server -> client)
        public string state;         // RunState name
        public float[] net;          // mouth of the net in use (x, y, z): the client picks the nearest of its own
        public int? gates, dribbles, cones, shotNo, goals, spot, side, hand;
        public bool? receiving;
        public int? gold, silver;    // timed course targets for this player
        public int[] hit;            // drills: indices of the cones touched this rep
        public ulong? pid;           // drills: NetworkObjectId of your puck (the ghost records it)
        public bool[] results;       // shooting: this round's shots, true = goal
        public float? elapsed, left, limit;
        // events (server -> client)
        public string id, color, title, sub;
        public bool? ok;
        public float? time, secs;
        public float[] at, facing;   // free skate: the reset spot and which way it faces; `at` in "defenders": see Defenders.Message
        // courses
        public string course;        // a course as text: the one to start (request), the one on the ice (event; none = nothing)
                                     // with a shot pack `index` is the shot: try it out from here (request), the one on the ice (event)
        public string cid;           // state: the course or pack being played (instead of `index`; a pack's shot is `spot`)
        public bool? repeat;         // unscored, loop the current pack shot
        public bool? courses;        // welcome: this server can put courses on the ice

        public static float[] V(Vector3 v) => new[] { v.x, v.y, v.z };
        public static Vector3 V(float[] a) => a != null && a.Length >= 3 ? new Vector3(a[0], a[1], a[2]) : Vector3.zero;
    }
#pragma warning restore CS0649

    /// <summary>Client &lt;-&gt; server transport: NGO named messages ("PuckControl.c2s" / "PuckControl.s2c"), the
    /// same mechanism other Puck server mods use. When the target is this same process (Practice: you are the host;
    /// headless tests: the dedicated server watches its own bot) it skips the network and calls the handler directly,
    /// still through JSON, so practice exercises the same code path a server does.</summary>
    internal static class Net
    {
        public const int Protocol = 1;
        public const string C2S = "PuckControl.c2s", S2C = "PuckControl.s2c";
        static readonly JsonSerializerSettings Json = new JsonSerializerSettings { NullValueHandling = NullValueHandling.Ignore };

        static CustomMessagingManager registeredOn;
        /// <summary>Server: clients that said hello, so they have the mod and want our messages.</summary>
        static readonly HashSet<ulong> modded = new HashSet<ulong>();

        public static Action<ulong, Msg> OnServerMessage;   // (sender, msg)
        public static Action<Msg> OnClientMessage;

        public static string Encode(Msg m) => JsonConvert.SerializeObject(m, Json);
        public static Msg Decode(string s)
        {
            try { return JsonConvert.DeserializeObject<Msg>(s, Json); }
            catch (Exception e) { Debug.LogWarning("[PuckControl] Bad message: " + e.Message); return null; }
        }

        static NetworkManager Nm => NetworkManager.Singleton;
        public static bool IsServer => Nm && Nm.IsListening && Nm.IsServer;
        public static bool IsRemoteClient => Nm && Nm.IsListening && !Nm.IsServer && Nm.IsClient;
        public static ulong LocalId => Nm ? Nm.LocalClientId : 0;

        /// <summary>Each frame: (re)register the handlers for the current session. NGO makes a new messaging manager
        /// every time a host, server or client starts.</summary>
        public static void Poll()
        {
            var nm = Nm;
            var cmm = nm && nm.IsListening ? nm.CustomMessagingManager : null;
            if (cmm == registeredOn) return;
            registeredOn = cmm;
            modded.Clear();
            if (cmm == null) return;
            if (nm.IsServer) cmm.RegisterNamedMessageHandler(C2S, (sender, r) => Receive(r, m => OnServerMessage?.Invoke(sender, m)));
            if (nm.IsClient && !nm.IsServer) cmm.RegisterNamedMessageHandler(S2C, (sender, r) => Receive(r, m => OnClientMessage?.Invoke(m)));
        }

        static void Receive(FastBufferReader r, Action<Msg> handle)
        {
            try
            {
                r.ReadValueSafe(out string s);
                var m = Decode(s);
                if (m != null && !string.IsNullOrEmpty(m.t)) handle(m);
            }
            catch (Exception e) { Debug.LogError("[PuckControl] Message failed: " + e); }
        }

        public static void MarkModded(ulong clientId) => modded.Add(clientId);
        public static void Forget(ulong clientId) => modded.Remove(clientId);
        public static bool HasMod(ulong clientId) => clientId == LocalId || modded.Contains(clientId);

        /// <summary>Client -> server.</summary>
        public static void ToServer(Msg m)
        {
            var nm = Nm;
            if (!nm || !nm.IsListening) return;
            string s = Encode(m);
            if (nm.IsServer) { Deliver(() => { var d = Decode(s); if (d != null) OnServerMessage?.Invoke(nm.LocalClientId, d); }); return; }
            Send(C2S, NetworkManager.ServerClientId, s);
        }

        /// <summary>Server -> one client. Dropped for clients without the mod (bots, vanilla players).</summary>
        public static void ToClient(ulong clientId, Msg m)
        {
            var nm = Nm;
            if (!nm || !nm.IsListening || !nm.IsServer) return;
            string s = Encode(m);
            if (clientId == nm.LocalClientId) { Deliver(() => { var d = Decode(s); if (d != null) OnClientMessage?.Invoke(d); }); return; }
            if (!modded.Contains(clientId)) return;
            Send(S2C, clientId, s);
        }

        static void Deliver(Action a)
        {
            try { a(); } catch (Exception e) { Debug.LogError("[PuckControl] Local message failed: " + e); }
        }

        static void Send(string name, ulong to, string s)
        {
            var cmm = Nm.CustomMessagingManager;
            if (cmm == null) return;
            using (var w = new FastBufferWriter(FastBufferWriter.GetWriteSize(s), Allocator.Temp, 64 * 1024))
            {
                w.WriteValueSafe(s);
                cmm.SendNamedMessage(name, to, w, w.Length > 1200 ? NetworkDelivery.ReliableFragmentedSequenced : NetworkDelivery.ReliableSequenced);
            }
        }
    }
}

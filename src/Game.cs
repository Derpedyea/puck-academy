// GPL-3.0-only with the Puck linking exception. See LICENSE and PUCK-EXCEPTION.txt.
using System;
using System.Collections.Generic;
using HarmonyLib;
using UnityEngine;

namespace PuckControl
{
    /// <summary>The few things the mod asks of the game that it doesn't offer directly: its managers (their instance
    /// is private since B1572), placing a player, freezing a puck. One file to look at when a game update moves
    /// something.</summary>
    internal static class Game
    {
        static class Found<T> where T : Component { public static T Value; }

        /// <summary>The game's one manager of this type, or null while there is none.</summary>
        public static T The<T>() where T : Component
        {
            if (!Found<T>.Value) Found<T>.Value = UnityEngine.Object.FindFirstObjectByType<T>(FindObjectsInactive.Include);
            return Found<T>.Value;
        }

        static readonly System.Reflection.FieldInfo puckPrefab = AccessTools.Field(typeof(PuckManager), "puckPrefab");
        public static Puck PuckPrefab
        {
            get
            {
                var manager = The<PuckManager>();
                return manager ? puckPrefab?.GetValue(manager) as Puck : null;
            }
        }

        /// <summary>Server only. The game spawns it during the call.</summary>
        public static Puck SpawnPuck(Vector3 at)
        {
            Puck made = null;
            EventManager.Trigger(new PuckSpawnRequested(at, Quaternion.identity, false, p => made = p));
            return made;
        }

        public static void Despawn(Puck puck)
        {
            if (puck && puck.IsSpawned) EventManager.Trigger(new PuckDespawnRequested(puck));
        }

        public static void DespawnAllPucks() => EventManager.Trigger(new PucksDespawnRequested());

        // ---------- what the game's own classes lost, under the names they had ----------

        public static void Server_Freeze(this Puck puck) { if (puck.IsServer) puck.Rigidbody.constraints = RigidbodyConstraints.FreezeAll; }
        public static void Server_Unfreeze(this Puck puck) { if (puck.IsServer) puck.Rigidbody.constraints = RigidbodyConstraints.None; }

        public static void Server_Teleport(this PlayerBody body, Vector3 at, Quaternion facing)
        {
            if (!body.IsServer) return;
            var rb = body.Rigidbody;
            rb.position = at; rb.rotation = facing;
            body.transform.SetPositionAndRotation(at, facing);
            if (!rb.isKinematic) { rb.linearVelocity = Vector3.zero; rb.angularVelocity = Vector3.zero; }
        }

        static float stand = 0.1f;

        /// <summary>The height a skater's body rests at on top of a surface: measured whenever they're standing on one, so
        /// a rep can start anywhere, even from mid-air.</summary>
        public static float StandOn(this PlayerBody body, float surface)
        {
            Vector3 at = body.transform.position;
            if (body.IsGrounded && Mathf.Abs(body.Rigidbody.linearVelocity.y) < 0.2f && Physics.Raycast(at + Vector3.up, Vector3.down, out var hit, 1.6f, LayerMask.GetMask("Ice"), QueryTriggerInteraction.Ignore))
                stand = Mathf.Clamp(at.y - hit.point.y, -0.3f, 0.5f);
            return surface + stand;
        }

        static readonly AccessTools.FieldRef<PlayerBody, CompressedNetworkVariable<float, byte>> stamina =
            AccessTools.FieldRefAccess<PlayerBody, CompressedNetworkVariable<float, byte>>("stamina");
        public static void Server_SetStamina(this PlayerBody body, float amount) => stamina(body).Value = amount;

        static readonly Action<PlayerBody, float> dash =
            AccessTools.MethodDelegate<Action<PlayerBody, float>>(AccessTools.Method(typeof(PlayerBody), "Dash"));
        public static void DashRight(this PlayerBody body) => dash(body, 1f);
        public static void DashLeft(this PlayerBody body) => dash(body, -1f);
    }

    /// <summary>When a stick last touched this puck. The game's own log mixes the stick with the skater's body, and
    /// reports the end of a contact late.</summary>
    internal sealed class StickTouches : MonoBehaviour
    {
        readonly Dictionary<Stick, float> last = new Dictionary<Stick, float>();

        public static StickTouches Of(Puck puck) =>
            puck.TryGetComponent<StickTouches>(out var t) ? t : puck.gameObject.AddComponent<StickTouches>();

        public float Last(Stick stick) => last.TryGetValue(stick, out float at) ? at : float.NegativeInfinity;

        void OnCollisionEnter(Collision c) => Note(c);
        void OnCollisionStay(Collision c) => Note(c);
        void OnCollisionExit(Collision c) => Note(c);
        void Note(Collision c) { if (c.gameObject.TryGetComponent<Stick>(out var stick)) last[stick] = Time.time; }
    }
}

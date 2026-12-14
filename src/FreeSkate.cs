// GPL-3.0-only with the Puck linking exception. See LICENSE and PUCK-EXCEPTION.txt.
using UnityEngine;

namespace PuckControl
{
    /// <summary>Server side: free skate for one player. No clock, no markers to chase. Practice binds only: a puck on
    /// your stick (G), back to your reset spot with a fresh puck (X), and set that spot where you stand (B). The spot
    /// starts at centre ice, facing the net you were facing. Its ring is drawn by the player's client (see Markers).</summary>
    internal sealed class FreeSkate
    {
        /// <summary>After a teleport the stick swings back into place: wait before placing the puck at the blade.</summary>
        const float PuckDelay = 0.45f;
        /// <summary>The puck goes this far ahead of the blade (along your facing): far enough not to spawn inside it.</summary>
        const float AheadOfBlade = 0.3f;

        /// <summary>Headless checks: the free skate of this process's own player (see Sessions.Mine).</summary>
        public static FreeSkate Instance => Sessions.Mine?.Free;
        public bool Active { get; private set; }
        internal Puck CurrentPuck => puck;
        internal Vector3 Spot => spot;
        internal Vector3 SpotFacing => spotFacing;

        readonly Session session;
        Player player => session.Player;
        Puck puck;
        Vector3 spot, spotFacing;
        bool hasSpot;
        float puckAt = -1f;

        public FreeSkate(Session s) { session = s; }

        public bool Begin(out string error)
        {
            error = null;
            if (!Sessions.Allowed(out error)) return false;
            if (!Rink.Ensure()) { error = "No rink loaded yet."; return false; }
            if (!player || !player.PlayerBody || !player.Stick) { error = "Pick a team and a skater position first (P)."; return false; }
            session.Drills.Stop();
            session.Shooting.Stop();
            if (!hasSpot)
            {
                var t = player.PlayerBody.transform;
                var net = Rink.NetFacing(t.position, t.forward);
                spot = Rink.Center;
                spotFacing = net != null ? net.Out : Pack.Flat(t.forward).normalized;
                hasSpot = true;
            }
            Session.ClearIce(null);   // alone on your server (bots aside): the warmup pucks go, so it's just your puck
            Active = true;
            PuckToStick();   // you're where you were; a fresh puck on your stick
            return true;
        }

        public void Stop()
        {
            if (!Active) return;
            Active = false;
            puckAt = -1f;
            puck = null;   // the puck stays on the ice: it's just a puck now
        }

        /// <summary>G: your free-skate puck moves to just ahead of your blade (other pucks on the ice are left alone).</summary>
        public void PuckToStick()
        {
            if (!Active) return;
            puckAt = Time.time;   // right away: no teleport, the blade is where it is
        }

        /// <summary>X: back to the reset spot, facing the way it was saved, full stamina, with a fresh puck on your stick.</summary>
        public void Reset()
        {
            if (!Active || !player || !player.PlayerBody) return;
            Despawn();
            Vector3 at = spot;
            at.y = player.PlayerBody.transform.position.y;
            player.PlayerBody.Server_Teleport(at, Quaternion.LookRotation(spotFacing, Vector3.up));
            player.PlayerBody.Server_SetStamina(1f);   // back to the spot rested
            puckAt = Time.time + PuckDelay;
        }

        /// <summary>B: the reset spot is where you stand now, facing where you face. True if it was set.</summary>
        public bool SetSpot()
        {
            if (!Active || !player || !player.PlayerBody) return false;
            var t = player.PlayerBody.transform;
            spot = t.position;
            Vector3 f = Pack.Flat(t.forward);
            spotFacing = f.sqrMagnitude > 1e-4f ? f.normalized : spotFacing;
            session.Emit(new Msg { t = "spot" });   // the client's banner names its own retry key
            return true;
        }

        public void Tick()
        {
            if (!Active) return;
            if (!Sessions.Allowed(out _) || !player || !player.PlayerBody || !player.Stick) { Stop(); return; }
            if (puckAt >= 0f && Time.time >= puckAt)
            {
                puckAt = -1f;
                Despawn();
                puck = Game.SpawnPuck(PuckSpot(player));
            }
        }

        /// <summary>Just ahead of the blade along your facing, on the ice, kept off the boards.</summary>
        internal static Vector3 PuckSpot(Player p)
        {
            Vector3 fwd = Pack.Flat(p.PlayerBody.transform.forward).normalized;
            Vector3 at = p.Stick.BladeHandlePosition + fwd * AheadOfBlade;
            at.x = Mathf.Clamp(at.x, Rink.Center.x - Rink.HalfX + 0.5f, Rink.Center.x + Rink.HalfX - 0.5f);
            at.z = Mathf.Clamp(at.z, Rink.Center.z - Rink.HalfZ + 0.5f, Rink.Center.z + Rink.HalfZ - 0.5f);
            at.y = Rink.IceY + 0.05f;
            return at;
        }

        /// <summary>Only our own puck: on a server the others belong to other players.</summary>
        internal void Despawn()
        {
            Game.Despawn(puck);
            puck = null;
        }
    }
}

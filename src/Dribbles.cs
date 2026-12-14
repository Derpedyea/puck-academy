// GPL-3.0-only with the Puck linking exception. See LICENSE and PUCK-EXCEPTION.txt.
using UnityEngine;

namespace PuckControl
{
    /// <summary>
    /// Counts stickhandling touches. A dribble is the puck changing sideways direction across your body
    /// (forehand to backhand or back) with your stick on it. There's no centre line to cross: narrow
    /// dribbles out on the forehand side count. Puck wobble under 25 cm doesn't count. A puck sliding
    /// free while you turn doesn't count either, because the stick never touched it.
    /// </summary>
    internal sealed class DribbleCounter
    {
        /// <summary>Sideways travel (m) after a turnaround before it counts. Filters wobble and noise.</summary>
        public const float MinSwing = 0.25f;
        /// <summary>The stick touch has to land within this long (s) before the turnaround began.</summary>
        public const float TouchSlack = 0.2f;

        int dir;                 // current sideways direction: -1, +1, or 0 before the first leg
        float extreme, extremeTime;  // furthest point of the current leg, and when (the turnaround is around then)
        float lo, hi, loTime, hiTime;  // before the first leg: the range seen so far
        float lastTouch = float.NegativeInfinity;
        bool started;

        public int Count { get; private set; }

        public void Reset() { Count = 0; Resume(); }

        // Keep earned dribbles but don't credit a pass across the ice as a change of hands.
        public void Resume()
        {
            dir = 0; started = false;
            lastTouch = float.NegativeInfinity;
        }

        /// <param name="lateral">Puck offset across your heading, in metres (body frame, so steering cancels out).</param>
        /// <param name="lastStickTouch">When the stick last touched the puck (Time.time). Pass `time` while it's
        /// touching now. A timestamp rather than a yes/no, so a quick tap between two frames still counts.</param>
        /// <returns>True on the frame a dribble is counted.</returns>
        public bool Feed(float lateral, float lastStickTouch, float time)
        {
            if (lastStickTouch > lastTouch) lastTouch = lastStickTouch;
            if (!started) { started = true; lo = hi = lateral; loTime = hiTime = time; return false; }

            if (dir == 0)   // waiting for the first clear sideways leg, either way
            {
                if (lateral < lo) { lo = lateral; loTime = time; }
                if (lateral > hi) { hi = lateral; hiTime = time; }
                int d = lateral - lo >= MinSwing ? 1 : hi - lateral >= MinSwing ? -1 : 0;
                if (d == 0) return false;
                dir = d; extreme = lateral; extremeTime = time;
                return Credit(d > 0 ? loTime : hiTime);
            }
            if ((lateral - extreme) * dir >= 0f)   // still heading the same way: extend the leg
            {
                extreme = lateral; extremeTime = time;
                return false;
            }
            if ((extreme - lateral) * dir < MinSwing) return false;

            float turnedAt = extremeTime;   // a new leg in the opposite direction is confirmed
            dir = -dir; extreme = lateral; extremeTime = time;
            return Credit(turnedAt);
        }

        /// <summary>Counts the leg only if the stick touched the puck around or after its turnaround.</summary>
        bool Credit(float turnedAt)
        {
            if (lastTouch < turnedAt - TouchSlack) return false;
            Count++;
            return true;
        }
    }
}

using System.Collections.Generic;

namespace SetsunaAccess
{
    /// <summary>
    /// What the wall radar hears, without Unity (so the tests can drive it). Each of the four screen directions
    /// has a reading: a wall close by, an open way, or an exit of the area that way. A sound is wanted only when a
    /// direction's reading changes, and only once the new reading has held for a moment (a jagged rock face read
    /// at 0.9 m, then 1.1 m, then 0.9 m is one wall, not three). The in-between distances keep the last reading,
    /// so a wall at the edge of "close" doesn't flicker. The first readings after a reset are taken silently:
    /// arriving on a map shouldn't play four sounds at once.
    /// </summary>
    internal sealed class RadarLogic
    {
        public enum Reading { Unknown, Wall, Open, Exit }

        // A wall within this much free walking is close; the way is open from OpenFrom on.
        public const float WallWithin = 1.0f, OpenFrom = 2.0f;
        // An exit this close that way counts; once heard it holds out to ExitKeep.
        public const float ExitWithin = 6f, ExitKeep = 7.5f;
        // How long a new reading must hold before it's believed.
        public const float Hold = 0.2f;

        public const int Up = 0, Right = 1, Down = 2, Left = 3;

        private readonly Reading[] _state = new Reading[4];
        private readonly Reading[] _pending = new Reading[4];
        private readonly float[] _since = new float[4];

        public Reading State(int dir) { return _state[dir]; }

        public void Reset()
        {
            for (var i = 0; i < 4; i++) { _state[i] = Reading.Unknown; _pending[i] = Reading.Unknown; _since[i] = 0f; }
        }

        /// <summary>
        /// One look in every direction: free walking distance and distance to the nearest exit that way
        /// (float.MaxValue for none). movingAway: the direction the player is walking away from (-1 for none or
        /// standing still); a wall there giving way to open ground is only the wall left behind, so it's quiet.
        /// Returns the directions whose sound should play now, with what they now read.
        /// </summary>
        public List<KeyValuePair<int, Reading>> Update(float now, float[] free, float[] exit, int movingAway)
        {
            var cues = new List<KeyValuePair<int, Reading>>();
            for (var d = 0; d < 4; d++)
            {
                var cur = _state[d];
                Reading seen;
                if (exit[d] <= ExitWithin || (cur == Reading.Exit && exit[d] <= ExitKeep)) seen = Reading.Exit;
                else if (free[d] < WallWithin) seen = Reading.Wall;
                else if (free[d] >= OpenFrom) seen = Reading.Open;
                else seen = cur == Reading.Exit || cur == Reading.Unknown ? Reading.Wall : cur; // in between: as it was

                if (seen == cur) { _pending[d] = cur; continue; }
                if (seen != _pending[d]) { _pending[d] = seen; _since[d] = now; continue; }
                if (now - _since[d] < Hold) continue;

                _state[d] = seen;
                if (cur == Reading.Unknown) continue;
                if (d == movingAway && seen == Reading.Open) continue;
                cues.Add(new KeyValuePair<int, Reading>(d, seen));
            }
            // Walls first (the thing to stop for), then exits, then open ways.
            cues.Sort((a, b) => Rank(a.Value).CompareTo(Rank(b.Value)));
            return cues;
        }

        private static int Rank(Reading r) { return r == Reading.Wall ? 0 : r == Reading.Exit ? 1 : 2; }
    }
}

using System;
using System.Collections.Generic;

namespace SetsunaAccess
{
    /// <summary>
    /// A route's shape in words: where it really bends, and the stretches between bends as screen directions.
    /// Routes come off a half-metre grid, so a slanted path is a staircase of tiny steps; those are smoothed away
    /// by keeping only points that stand out from the straight line between their neighbours by more than a
    /// tolerance (split recursively at the worst point). Unity-free for the tests: x = right, y = up the screen.
    /// </summary>
    internal static class RouteShape
    {
        public struct P
        {
            public float X, Y;
            public P(float x, float y) { X = x; Y = y; }
            public float Length { get { return (float)Math.Sqrt(X * X + Y * Y); } }
            public static P operator -(P a, P b) { return new P(a.X - b.X, a.Y - b.Y); }
        }

        public struct Leg
        {
            public int Octant;
            public float Length;
        }

        /// <summary>Indices of the points where the route really bends, first and last included.</summary>
        public static List<int> Bends(IList<P> pts, float tolerance)
        {
            var result = new List<int>();
            if (pts.Count == 0) return result;
            var keep = new bool[pts.Count];
            keep[0] = keep[pts.Count - 1] = true;
            var work = new Stack<KeyValuePair<int, int>>();
            work.Push(new KeyValuePair<int, int>(0, pts.Count - 1));
            while (work.Count > 0)
            {
                var span = work.Pop();
                int a = span.Key, b = span.Value, worst = -1;
                var most = tolerance;
                for (var i = a + 1; i < b; i++)
                {
                    var off = OffLine(pts[i], pts[a], pts[b]);
                    if (off > most) { most = off; worst = i; }
                }
                if (worst < 0) continue;
                keep[worst] = true;
                work.Push(new KeyValuePair<int, int>(a, worst));
                work.Push(new KeyValuePair<int, int>(worst, b));
            }
            for (var i = 0; i < pts.Count; i++) if (keep[i]) result.Add(i);
            return result;
        }

        /// <summary>
        /// The stretches between bends, as octants (0 = up, 2 = right, 4 = down, 6 = left) and lengths. Stretches
        /// shorter than minLeg (stepping round a rock) are dropped, then neighbours going the same way are joined.
        /// </summary>
        public static List<Leg> Legs(IList<P> pts, List<int> bends, float minLeg)
        {
            var raw = new List<Leg>();
            for (var i = 1; i < bends.Count; i++)
            {
                var d = pts[bends[i]] - pts[bends[i - 1]];
                if (d.Length > 0.01f) raw.Add(new Leg { Octant = Octant(d), Length = d.Length });
            }
            var kept = raw.FindAll(l => l.Length >= minLeg);
            if (kept.Count == 0 && raw.Count > 0)
            {
                var longest = raw[0];
                foreach (var l in raw) if (l.Length > longest.Length) longest = l;
                kept.Add(longest);
            }
            var legs = new List<Leg>();
            foreach (var l in kept)
            {
                if (legs.Count > 0 && legs[legs.Count - 1].Octant == l.Octant)
                    legs[legs.Count - 1] = new Leg { Octant = l.Octant, Length = legs[legs.Count - 1].Length + l.Length };
                else legs.Add(l);
            }
            return legs;
        }

        /// <summary>0 = up, 1 = up right ... 7 = up left.</summary>
        public static int Octant(P v)
        {
            var angle = Math.Atan2(v.X, v.Y) * 180.0 / Math.PI;
            if (angle < 0) angle += 360.0;
            return (int)Math.Round(angle / 45.0) % 8;
        }

        private static float OffLine(P p, P a, P b)
        {
            var ab = b - a;
            var len2 = ab.X * ab.X + ab.Y * ab.Y;
            if (len2 < 1e-6f) return (p - a).Length;
            var t = Math.Max(0f, Math.Min(1f, ((p.X - a.X) * ab.X + (p.Y - a.Y) * ab.Y) / len2));
            return new P(p.X - (a.X + ab.X * t), p.Y - (a.Y + ab.Y * t)).Length;
        }
    }
}

using System;
using System.Collections.Generic;

namespace SetsunaAccess
{
    /// <summary>
    /// The walkable map of one floor, built from its collision triangles by the game's own movement rules.
    /// Unity-free: the triangles come in as plain floats, so the tests can build maps from made-up geometry,
    /// and the build can run on a background thread.
    ///
    /// Rules (checked against the decompiled code and real walks; see mod/tools/geo/bake.py, the offline twin):
    ///  - Ground = up-facing faces of the ground layer (HitGround), sampled at each 0.5 m square's centre. Every
    ///    distinct surface in a square is its own level (a bridge over a river, a balcony over a street).
    ///  - Walls = faces steeper than |normal.y| &lt; 0.35 on any solid layer, between 0.3 m (the game's own
    ///    stopping ray) and 1.2 m above the level. Clearance = horizontal distance from the square's centre to
    ///    the nearest wall, in 0.1 m.
    ///  - Headroom = distance from the level up to the next solid face.
    ///  - A step to a neighbouring square lands where the game's ground probe would (the highest surface there
    ///    at or below 1.5 m above the feet), and is open when no wall lies within 0.12 m of the line between the
    ///    two centres in the body band.
    /// Everything is computed twice when non-ground walls exist: once against all walls, once against the
    /// ground layer only (the world map's thin HitWall slabs don't stop the party's own movement code).
    /// </summary>
    internal sealed class WalkGrid
    {
        public const float Cell = 0.5f;
        public const float BandLo = 0.3f, BandHi = 1.2f, Steep = 0.35f, ProbeUp = 1.5f, MinHead = 1.2f, MinClear = 0.15f;
        public const float EdgeR = 0.12f, ClearCap = 2.0f;
        // About 600 m square. The world map is 0.58 million; the biggest field 0.24 million. Several arrays of this
        // many entries are held at once, in a 32-bit game.
        public const int MaxSquares = 2500000;
        private const float Slice = 0.2f, Sample = 0.1f, Merge = 0.05f;

        public const byte Standable = 1, WalkSlope = 2, HeadOk = 4;
        public static readonly int[] DX = { 1, 1, 0, -1, -1, -1, 0, 1 };
        public static readonly int[] DZ = { 0, 1, 1, 1, 0, -1, -1, -1 };

        public int X0, Z0, NX, NZ;
        public int[] Start;          // levels of column c: Start[c] .. Start[c+1]-1, lowest first
        public float[] Y;
        public byte[] Clear, ClearG; // decimetres, capped at ClearCap
        public byte[] Head;          // decimetres, 255 = open
        public byte[] Flags;
        public byte[] Steps, StepsG; // bit d = the step in direction d (DX/DZ) is free of walls
        public string Stats = "";

        public int Levels { get { return Y == null ? 0 : Y.Length; } }

        /// <summary>Column index of square (x, z), or -1 outside the map.</summary>
        public int Column(int x, int z)
        {
            x -= X0; z -= Z0;
            return x < 0 || z < 0 || x >= NX || z >= NZ ? -1 : z * NX + x;
        }

        public int LevelCount(int x, int z)
        {
            var c = Column(x, z);
            return c < 0 ? 0 : Start[c + 1] - Start[c];
        }

        /// <summary>
        /// The level the game's ground probe finds in square (x, z) for feet at height feetY: the highest surface
        /// at or below feetY + 1.5. -1 when there's none (no ground below, or only above).
        /// </summary>
        public int Probe(int x, int z, float feetY)
        {
            var c = Column(x, z);
            if (c < 0) return -1;
            var best = -1;
            for (var i = Start[c]; i < Start[c + 1]; i++)
                if (Y[i] <= feetY + ProbeUp) best = i; else break;
            return best;
        }

        /// <summary>The level in square (x, z) nearest to height y, within tolerance; -1 if none.</summary>
        public int Near(int x, int z, float y, float tolerance)
        {
            var c = Column(x, z);
            if (c < 0) return -1;
            int best = -1;
            var bestD = tolerance;
            for (var i = Start[c]; i < Start[c + 1]; i++)
            {
                var d = Math.Abs(Y[i] - y);
                if (d <= bestD) { bestD = d; best = i; }
            }
            return best;
        }

        /// <summary>Any ground within r squares of (x, z).</summary>
        public bool GroundNear(int x, int z, int r)
        {
            for (var dz = -r; dz <= r; dz++)
                for (var dx = -r; dx <= r; dx++)
                    if (LevelCount(x + dx, z + dz) > 0) return true;
            return false;
        }

        public static int Dir(int dx, int dz)
        {
            for (var d = 0; d < 8; d++) if (DX[d] == dx && DZ[d] == dz) return d;
            return -1;
        }

        // ---- building ---------------------------------------------------------------------------

        /// <summary>
        /// Build from triangles: tris holds 9 floats per triangle (three x,y,z corners, world space), ground[i]
        /// says whether triangle i is on the ground layer. Null when there's no ground at all.
        /// </summary>
        public static WalkGrid Build(float[] tris, bool[] ground)
        {
            var watch = System.Diagnostics.Stopwatch.StartNew();
            var n = ground.Length;
            float minX = float.MaxValue, minZ = float.MaxValue, maxX = float.MinValue, maxZ = float.MinValue;
            var anyGround = false;
            for (var t = 0; t < n; t++)
            {
                if (!ground[t]) continue;
                anyGround = true;
                for (var k = 0; k < 3; k++)
                {
                    float x = tris[t * 9 + k * 3], z = tris[t * 9 + k * 3 + 2];
                    if (x < minX) minX = x; if (x > maxX) maxX = x;
                    if (z < minZ) minZ = z; if (z > maxZ) maxZ = z;
                }
            }
            if (!anyGround) return null;
            var g = new WalkGrid();
            g.X0 = (int)Math.Floor(minX / Cell) - 1;
            g.Z0 = (int)Math.Floor(minZ / Cell) - 1;
            g.NX = (int)Math.Floor(maxX / Cell) + 2 - g.X0;
            g.NZ = (int)Math.Floor(maxZ / Cell) + 2 - g.Z0;
            if ((long)g.NX * g.NZ > MaxSquares) return null; // a runaway collider; the probes carry on as before

            // Normals, and which triangles are walls (for everything) and ground walls.
            var ny = new float[n];
            var wall = new bool[n];
            var anyOtherWall = false;
            for (var t = 0; t < n; t++)
            {
                var o = t * 9;
                float ax = tris[o + 3] - tris[o], ay = tris[o + 4] - tris[o + 1], az = tris[o + 5] - tris[o + 2];
                float bx = tris[o + 6] - tris[o], by = tris[o + 7] - tris[o + 1], bz = tris[o + 8] - tris[o + 2];
                float cx = ay * bz - az * by, cy = az * bx - ax * bz, cz = ax * by - ay * bx;
                var len = (float)Math.Sqrt(cx * cx + cy * cy + cz * cz);
                if (len < 1e-10f) { ny[t] = float.NaN; continue; }
                ny[t] = cy / len;
                wall[t] = Math.Abs(ny[t]) < Steep;
                if (wall[t] && !ground[t]) anyOtherWall = true;
            }

            // Ground levels: up-facing ground faces crossing each square's centre line.
            var gc = new List<int>(); var gy = new List<float>(); var gn = new List<float>();
            var sc = new List<int>(); var sy = new List<float>();
            for (var t = 0; t < n; t++)
            {
                if (float.IsNaN(ny[t]) || Math.Abs(ny[t]) < 1e-6f) continue;
                Crossings(g, tris, t, (col, y) =>
                {
                    sc.Add(col); sy.Add(y);
                    if (ground[t] && ny[t] > 0f) { gc.Add(col); gy.Add(y); gn.Add(ny[t]); }
                });
            }
            BuildLevels(g, gc, gy, gn, out var levelNy);

            // Headroom: the first solid face above each level, in the same column.
            var headKeys = new double[sc.Count];
            for (var i = 0; i < sc.Count; i++) headKeys[i] = sc[i] * 100000.0 + 50000.0 + sy[i]; // heights kept positive
            Array.Sort(headKeys);
            var L = g.Levels;
            g.Head = new byte[L];
            for (var c = 0; c < g.NX * g.NZ; c++)
                for (var i = g.Start[c]; i < g.Start[c + 1]; i++)
                {
                    var key = c * 100000.0 + 50000.0 + g.Y[i] + Merge;
                    var p = UpperBound(headKeys, key);
                    var h = p < headKeys.Length && headKeys[p] < (c + 1) * 100000.0 ? headKeys[p] - c * 100000.0 - 50000.0 - g.Y[i] : double.PositiveInfinity;
                    g.Head[i] = double.IsInfinity(h) ? (byte)255 : (byte)Math.Min(254, Math.Floor(h * 10));
                }

            // Walls sliced into points, and clearance against them.
            float minY = float.MaxValue, maxY = float.MinValue;
            foreach (var y in g.Y) { if (y < minY) minY = y; if (y > maxY) maxY = y; }
            var all = new WallPoints(g, tris, wall, null, minY + BandLo, maxY + BandHi);
            float[] exact;
            g.Clear = ClearanceOf(g, all, out exact);
            g.Flags = new byte[L];
            for (var i = 0; i < L; i++)
            {
                byte f = 0;
                if (levelNy[i] >= Steep) f |= WalkSlope;
                if (g.Head[i] >= MinHead * 10) f |= HeadOk;
                if ((f & (WalkSlope | HeadOk)) == (WalkSlope | HeadOk) && exact[i] >= MinClear) f |= Standable;
                g.Flags[i] = f;
            }
            g.Steps = StepsOf(g, all, g.Clear);
            if (anyOtherWall)
            {
                var onlyGround = new WallPoints(g, tris, wall, ground, minY + BandLo, maxY + BandHi);
                float[] exactG;
                g.ClearG = ClearanceOf(g, onlyGround, out exactG);
                g.StepsG = StepsOf(g, onlyGround, g.ClearG);
            }
            else { g.ClearG = g.Clear; g.StepsG = g.Steps; }

            var standable = 0; var multi = 0;
            for (var i = 0; i < L; i++) if ((g.Flags[i] & Standable) != 0) standable++;
            for (var c = 0; c < g.NX * g.NZ; c++) if (g.Start[c + 1] - g.Start[c] > 1) multi++;
            g.Stats = g.NX + "x" + g.NZ + " squares, " + L + " levels, " + standable + " standable, " + multi + " stacked, "
                      + n + " triangles, " + all.Count + " wall points" + (anyOtherWall ? " (+ ground-only set)" : "")
                      + ", " + watch.ElapsedMilliseconds + " ms";
            return g;
        }

        /// <summary>Where triangle t crosses the vertical lines through square centres.</summary>
        private static void Crossings(WalkGrid g, float[] tris, int t, Action<int, float> hit)
        {
            var o = t * 9;
            float ax = tris[o], ay = tris[o + 1], az = tris[o + 2];
            float bx = tris[o + 3], by = tris[o + 4], bz = tris[o + 5];
            float cx = tris[o + 6], cy = tris[o + 7], cz = tris[o + 8];
            var ix0 = (int)Math.Ceiling(Math.Min(ax, Math.Min(bx, cx)) / Cell - 0.5);
            var ix1 = (int)Math.Floor(Math.Max(ax, Math.Max(bx, cx)) / Cell - 0.5);
            var iz0 = (int)Math.Ceiling(Math.Min(az, Math.Min(bz, cz)) / Cell - 0.5);
            var iz1 = (int)Math.Floor(Math.Max(az, Math.Max(bz, cz)) / Cell - 0.5);
            double v0x = cx - ax, v0z = cz - az, v1x = bx - ax, v1z = bz - az;
            double d00 = v0x * v0x + v0z * v0z, d01 = v0x * v1x + v0z * v1z, d11 = v1x * v1x + v1z * v1z;
            var den = d00 * d11 - d01 * d01;
            if (Math.Abs(den) < 1e-14) return;
            for (var ix = ix0; ix <= ix1; ix++)
                for (var iz = iz0; iz <= iz1; iz++)
                {
                    var col = g.Column(ix, iz);
                    if (col < 0) continue;
                    double px = (ix + 0.5) * Cell - ax, pz = (iz + 0.5) * Cell - az;
                    double d20 = px * v0x + pz * v0z, d21 = px * v1x + pz * v1z;
                    var u = (d11 * d20 - d01 * d21) / den;
                    var v = (d00 * d21 - d01 * d20) / den;
                    const double e = -1e-7;
                    if (u < e || v < e || u + v > 1 - e) continue;
                    hit(col, (float)(ay + u * (cy - ay) + v * (by - ay)));
                }
        }

        /// <summary>Sort the ground crossings by column and height and merge surfaces closer than Merge.</summary>
        private static void BuildLevels(WalkGrid g, List<int> gc, List<float> gy, List<float> gn, out float[] levelNy)
        {
            var count = gc.Count;
            var keys = new double[count];
            var idx = new int[count];
            for (var i = 0; i < count; i++) { keys[i] = gc[i] * 100000.0 + gy[i]; idx[i] = i; }
            Array.Sort(keys, idx);
            var ys = new List<float>(); var ns = new List<float>(); var cols = new List<int>();
            for (var k = 0; k < count; k++)
            {
                var i = idx[k];
                var last = ys.Count - 1;
                if (last >= 0 && cols[last] == gc[i] && gy[i] - ys[last] < Merge)
                {
                    ys[last] = Math.Max(ys[last], gy[i]);
                    ns[last] = Math.Max(ns[last], gn[i]);
                    continue;
                }
                cols.Add(gc[i]); ys.Add(gy[i]); ns.Add(gn[i]);
            }
            var ncol = g.NX * g.NZ;
            g.Start = new int[ncol + 1];
            foreach (var c in cols) g.Start[c + 1]++;
            for (var c = 0; c < ncol; c++) g.Start[c + 1] += g.Start[c];
            g.Y = ys.ToArray();
            levelNy = ns.ToArray();
        }

        private static int UpperBound(double[] a, double key)
        {
            int lo = 0, hi = a.Length;
            while (lo < hi) { var m = (lo + hi) >> 1; if (a[m] <= key) lo = m + 1; else hi = m; }
            return lo;
        }

        /// <summary>Points along every wall face at heights k * Slice, bucketed by square for nearest-wall queries.</summary>
        private sealed class WallPoints
        {
            private readonly WalkGrid _g;
            private readonly int[] _start;
            private readonly float[] _x, _z;
            private readonly short[] _k;
            public int Count { get { return _x.Length; } }

            public WallPoints(WalkGrid g, float[] tris, bool[] wall, bool[] only, float lo, float hi)
            {
                _g = g;
                var ncol = g.NX * g.NZ;
                // Which heights matter near each square: a wall point at height h can only touch a level y with
                // y + BandLo <= h <= y + BandHi, and only within ClearCap. Keeping just those points matters on the
                // world map: its slabs are up to 10 m tall over flat land, and the game is a 32-bit process.
                float[] near0, near1;
                NearbyLevelRange(g, out near0, out near1);
                _start = new int[ncol + 1];
                Slices(g, tris, wall, only, lo, hi, near0, near1, (x, z, k, col) => _start[col + 1]++);
                for (var c = 0; c < ncol; c++) _start[c + 1] += _start[c];
                var total = _start[ncol];
                _x = new float[total]; _z = new float[total]; _k = new short[total];
                var fill = new int[ncol];
                Slices(g, tris, wall, only, lo, hi, near0, near1, (x, z, k, col) =>
                {
                    var at = _start[col] + fill[col]++;
                    _x[at] = x; _z[at] = z; _k[at] = k;
                });
            }

            /// <summary>Per square: the lowest and highest level within reach of a clearance query (ClearCap).</summary>
            private static void NearbyLevelRange(WalkGrid g, out float[] lo, out float[] hi)
            {
                int nx = g.NX, nz = g.NZ, r = (int)Math.Ceiling(ClearCap / Cell) + 1;
                var a = new float[nx * nz]; var b = new float[nx * nz];
                for (var c = 0; c < nx * nz; c++)
                {
                    a[c] = float.MaxValue; b[c] = float.MinValue;
                    if (g.Start[c] < g.Start[c + 1]) { a[c] = g.Y[g.Start[c]]; b[c] = g.Y[g.Start[c + 1] - 1]; }
                }
                var ta = new float[nx * nz]; var tb = new float[nx * nz];
                for (var z = 0; z < nz; z++)
                    for (var x = 0; x < nx; x++)
                    {
                        float mn = float.MaxValue, mx = float.MinValue;
                        for (var d = Math.Max(0, x - r); d <= Math.Min(nx - 1, x + r); d++)
                        {
                            var c = z * nx + d;
                            if (a[c] < mn) mn = a[c];
                            if (b[c] > mx) mx = b[c];
                        }
                        ta[z * nx + x] = mn; tb[z * nx + x] = mx;
                    }
                lo = a; hi = b;
                for (var x = 0; x < nx; x++)
                    for (var z = 0; z < nz; z++)
                    {
                        float mn = float.MaxValue, mx = float.MinValue;
                        for (var d = Math.Max(0, z - r); d <= Math.Min(nz - 1, z + r); d++)
                        {
                            var c = d * nx + x;
                            if (ta[c] < mn) mn = ta[c];
                            if (tb[c] > mx) mx = tb[c];
                        }
                        lo[z * nx + x] = mn; hi[z * nx + x] = mx;
                    }
            }

            private delegate void PointSink(float x, float z, short k, int col);

            private static void Slices(WalkGrid g, float[] tris, bool[] wall, bool[] only, float lo, float hi,
                                       float[] near0, float[] near1, PointSink sink)
            {
                var kLo = (int)Math.Ceiling(lo / Slice); var kHi = (int)Math.Floor(hi / Slice);
                for (var t = 0; t < wall.Length; t++)
                {
                    if (!wall[t] || (only != null && !only[t])) continue;
                    var o = t * 9;
                    float y0 = tris[o + 1], y1 = tris[o + 4], y2 = tris[o + 7];
                    var k0 = Math.Max(kLo, (int)Math.Ceiling(Math.Min(y0, Math.Min(y1, y2)) / Slice));
                    var k1 = Math.Min(kHi, (int)Math.Floor(Math.Max(y0, Math.Max(y1, y2)) / Slice));
                    for (var k = k0; k <= k1; k++)
                    {
                        var h = k * Slice;
                        float ax = 0, az = 0, bx = 0, bz = 0;
                        var found = 0;
                        for (var e = 0; e < 3 && found < 2; e++)
                        {
                            int i = e, j = (e + 1) % 3;
                            float yi = tris[o + i * 3 + 1], yj = tris[o + j * 3 + 1];
                            if ((yi - h) * (yj - h) > 0 || yi == yj) continue;
                            var s = (h - yi) / (yj - yi);
                            var qx = tris[o + i * 3] + (tris[o + j * 3] - tris[o + i * 3]) * s;
                            var qz = tris[o + i * 3 + 2] + (tris[o + j * 3 + 2] - tris[o + i * 3 + 2]) * s;
                            if (found == 0) { ax = qx; az = qz; } else { bx = qx; bz = qz; }
                            found++;
                        }
                        if (found == 0) continue;
                        if (found == 1) { bx = ax; bz = az; }
                        var len = Math.Sqrt((bx - ax) * (bx - ax) + (bz - az) * (bz - az));
                        var steps = (int)Math.Ceiling(len / Sample) + 1;
                        for (var s = 0; s < steps; s++)
                        {
                            var f = steps == 1 ? 0f : (float)s / (steps - 1);
                            var x = ax + (bx - ax) * f; var z = az + (bz - az) * f;
                            var col = g.Column((int)Math.Floor(x / Cell), (int)Math.Floor(z / Cell));
                            if (col < 0) continue; // beyond the ground: nothing to stand next to it
                            // No level nearby has its body band at this height (with a little slack for rounding).
                            if (near0[col] > h - BandLo + 0.01f || near1[col] < h - BandHi - 0.01f) continue;
                            sink(x, z, (short)k, col);
                        }
                    }
                }
            }

            /// <summary>Distance from (x, z) to the nearest wall point with height in [lo, hi], up to cap.</summary>
            public float Nearest(float x, float z, float lo, float hi, float cap)
            {
                var kLo = (int)Math.Ceiling(lo / Slice); var kHi = (int)Math.Floor(hi / Slice);
                int sx = (int)Math.Floor(x / Cell), sz = (int)Math.Floor(z / Cell);
                var best = cap * cap;
                var rings = (int)Math.Ceiling(cap / Cell) + 1;
                for (var r = 0; r <= rings; r++)
                {
                    // Every point in ring r is at least (r - 1) squares away from any point in the centre square.
                    var near = Math.Max(0, r - 1) * Cell;
                    if (near * near >= best) break;
                    for (var dz = -r; dz <= r; dz++)
                        for (var dx = -r; dx <= r; dx++)
                        {
                            if (Math.Abs(dx) != r && Math.Abs(dz) != r) continue;
                            var c = _g.Column(sx + dx, sz + dz);
                            if (c < 0) continue;
                            for (var i = _start[c]; i < _start[c + 1]; i++)
                            {
                                if (_k[i] < kLo || _k[i] > kHi) continue;
                                float ex = _x[i] - x, ez = _z[i] - z;
                                var d = ex * ex + ez * ez;
                                if (d < best) best = d;
                            }
                        }
                }
                return (float)Math.Sqrt(best);
            }
        }

        private static float CenterX(WalkGrid g, int col) { return (col % g.NX + g.X0 + 0.5f) * Cell; }
        private static float CenterZ(WalkGrid g, int col) { return (col / g.NX + g.Z0 + 0.5f) * Cell; }

        private static byte[] ClearanceOf(WalkGrid g, WallPoints walls, out float[] exact)
        {
            var clear = new byte[g.Levels];
            exact = new float[g.Levels];
            for (var c = 0; c < g.NX * g.NZ; c++)
            {
                if (g.Start[c] == g.Start[c + 1]) continue;
                float x = CenterX(g, c), z = CenterZ(g, c);
                for (var i = g.Start[c]; i < g.Start[c + 1]; i++)
                {
                    exact[i] = walls.Nearest(x, z, g.Y[i] + BandLo, g.Y[i] + BandHi, ClearCap);
                    clear[i] = (byte)Math.Min(ClearCap * 10, Math.Floor(exact[i] * 10));
                }
            }
            return clear;
        }

        private static byte[] StepsOf(WalkGrid g, WallPoints walls, byte[] clear)
        {
            var steps = new byte[g.Levels];
            for (var c = 0; c < g.NX * g.NZ; c++)
            {
                if (g.Start[c] == g.Start[c + 1]) continue;
                int sx = c % g.NX + g.X0, sz = c / g.NX + g.Z0;
                float x = CenterX(g, c), z = CenterZ(g, c);
                for (var i = g.Start[c]; i < g.Start[c + 1]; i++)
                    for (var d = 0; d < 8; d++)
                    {
                        var j = g.Probe(sx + DX[d], sz + DZ[d], g.Y[i]);
                        if (j < 0) continue;
                        var seg = (DX[d] != 0 && DZ[d] != 0 ? 1.41421356f : 1f) * Cell;
                        var blocked = false;
                        // Points a quarter, half and three quarters along; each tested in the band of the nearer end.
                        for (var q = 1; q <= 3 && !blocked; q++)
                        {
                            var frac = q * 0.25f;
                            var who = frac <= 0.5f ? i : j;
                            var fromWho = frac <= 0.5f ? frac : 1f - frac;
                            if (clear[who] / 10f >= seg * fromWho + EdgeR + 0.1f) continue; // nothing that close
                            var px = x + DX[d] * Cell * frac; var pz = z + DZ[d] * Cell * frac;
                            if (walls.Nearest(px, pz, g.Y[who] + BandLo, g.Y[who] + BandHi, EdgeR + 0.01f) < EdgeR) blocked = true;
                        }
                        if (!blocked) steps[i] |= (byte)(1 << d);
                    }
            }
            return steps;
        }
    }
}

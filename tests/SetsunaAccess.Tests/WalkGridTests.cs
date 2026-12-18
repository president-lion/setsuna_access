using System;
using System.Collections.Generic;
using System.IO;
using SetsunaAccess;
using Xunit;
using Xunit.Abstractions;

public class WalkGridTests
{
    private readonly ITestOutputHelper _out;
    public WalkGridTests(ITestOutputHelper output) { _out = output; }

    // ---- made-up geometry ----------------------------------------------------------------------

    private sealed class Geo
    {
        public readonly List<float> Tris = new List<float>();
        public readonly List<bool> Ground = new List<bool>();

        public void Tri(float[] a, float[] b, float[] c, bool ground)
        {
            Tris.AddRange(a); Tris.AddRange(b); Tris.AddRange(c); Ground.Add(ground);
        }

        /// <summary>A flat floor facing up, x0..x1 by z0..z1 at height y.</summary>
        public Geo Floor(float x0, float z0, float x1, float z1, float y)
        {
            Tri(new[] { x0, y, z0 }, new[] { x0, y, z1 }, new[] { x1, y, z1 }, true);
            Tri(new[] { x0, y, z0 }, new[] { x1, y, z1 }, new[] { x1, y, z0 }, true);
            return this;
        }

        /// <summary>An upright wall along x = x0 from z0 to z1, from y0 to y1 (both sides, like a thin slab).</summary>
        public Geo WallX(float x0, float z0, float z1, float y0, float y1, bool ground = true)
        {
            Tri(new[] { x0, y0, z0 }, new[] { x0, y1, z0 }, new[] { x0, y1, z1 }, ground);
            Tri(new[] { x0, y0, z0 }, new[] { x0, y1, z1 }, new[] { x0, y0, z1 }, ground);
            return this;
        }

        public WalkGrid Build() { return WalkGrid.Build(Tris.ToArray(), Ground.ToArray()); }
    }

    private static int Lv(WalkGrid g, float x, float z, float y)
    {
        return g.Near((int)Math.Floor(x / WalkGrid.Cell), (int)Math.Floor(z / WalkGrid.Cell), y, 0.2f);
    }

    [Fact]
    public void AnOpenFloorIsStandableEverywhere()
    {
        var g = new Geo().Floor(0, 0, 10, 10, 0).Build();
        var i = Lv(g, 5.25f, 5.25f, 0f);
        Assert.True(i >= 0);
        Assert.True((g.Flags[i] & WalkGrid.Standable) != 0);
        Assert.Equal(255, g.Head[i]);
        Assert.Equal(0xFF, g.Steps[i]);
    }

    [Fact]
    public void AWallCutsStepsAndShowsInClearance()
    {
        // Wall at x = 5 across the whole floor.
        var g = new Geo().Floor(0, 0, 10, 10, 0).WallX(5f, 0, 10, 0, 3).Build();
        var left = Lv(g, 4.75f, 5.25f, 0f);   // square 9: centre x 4.75, 0.25 from the wall
        Assert.Equal(2, g.Clear[left]);
        Assert.Equal(0, g.Steps[left] & (1 << 0)); // east, through the wall: shut
        Assert.NotEqual(0, g.Steps[left] & (1 << 4)); // west: open
        var far = Lv(g, 2.25f, 5.25f, 0f);
        Assert.True(g.Clear[far] >= 20);
    }

    [Fact]
    public void ALowKerbBelowTheBandDoesNotBlock()
    {
        // 0.2 m high step face: under the 0.3 m stopping ray.
        var g = new Geo().Floor(0, 0, 10, 10, 0).WallX(5f, 0, 10, 0, 0.2f).Build();
        var left = Lv(g, 4.75f, 5.25f, 0f);
        Assert.NotEqual(0, g.Steps[left] & 1);
    }

    [Fact]
    public void ABridgeOverAFloorIsTwoLevelsAndTheProbeFindsTheRightOne()
    {
        var g = new Geo().Floor(0, 0, 10, 10, 0).Floor(4, 0, 6, 10, 3).Build();
        int x = (int)Math.Floor(5.25f / 0.5f), z = 10;
        Assert.Equal(2, g.LevelCount(x, z));
        Assert.Equal(3f, g.Y[g.Probe(x, z, 3f)], 2);   // on the bridge: stays on it
        Assert.Equal(0f, g.Y[g.Probe(x, z, 0f)], 2);   // below: the floor, the bridge is over 1.5 m up
        var under = g.Probe(x, z, 0f);
        Assert.Equal(30, g.Head[under]);                // 3 m up to the bridge, in decimetres
    }

    [Fact]
    public void NonGroundWallsAreKeptApartForTheGroundOnlyRules()
    {
        var g = new Geo().Floor(0, 0, 10, 10, 0).WallX(5f, 0, 10, 0, 3, ground: false).Build();
        var left = Lv(g, 4.75f, 5.25f, 0f);
        Assert.Equal(0, g.Steps[left] & 1);
        Assert.NotEqual(0, g.StepsG[left] & 1);
        Assert.True(g.ClearG[left] >= 20);
    }

    [Fact]
    public void NoGroundNoMap()
    {
        Assert.Null(new Geo().WallX(0, 0, 5, 0, 3, ground: false).Build());
    }

    // ---- against the offline baker on real floors (only where the research files exist) ---------

    private static readonly string Research = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "research", "maps"));

    [Theory]
    [InlineData("ma_0032_02")]
    [InlineData("ma_0003_01")]
    [InlineData("ma_0000_01")]
    [InlineData("ma_0009_01")]
    [InlineData("ma_0043_01")]
    public void MatchesTheOfflineBaker(string floor)
    {
        var trisPath = Path.Combine(Research, "tris", floor + ".tris");
        var gridPath = Path.Combine(Research, "grids", floor + ".sgrd");
        if (!File.Exists(trisPath) || !File.Exists(gridPath)) { _out.WriteLine("no research files for " + floor); return; }

        float[] tris; bool[] ground;
        using (var r = new BinaryReader(File.OpenRead(trisPath)))
        {
            var n = r.ReadInt32();
            tris = new float[n * 9]; ground = new bool[n];
            for (var t = 0; t < n; t++) { for (var k = 0; k < 9; k++) tris[t * 9 + k] = r.ReadSingle(); ground[t] = r.ReadByte() != 0; }
        }
        var g = WalkGrid.Build(tris, ground);
        _out.WriteLine(floor + ": " + g.Stats);

        using (var r = new BinaryReader(File.OpenRead(gridPath)))
        {
            Assert.Equal("SGRD", new string(r.ReadChars(4)));
            r.ReadUInt16(); r.ReadUInt16(); r.ReadSingle();
            int x0 = r.ReadInt32(), z0 = r.ReadInt32(), nx = r.ReadInt32(), nz = r.ReadInt32();
            for (var k = 0; k < 7; k++) r.ReadSingle();
            var levels = (int)r.ReadUInt32();
            Assert.Equal(x0, g.X0); Assert.Equal(z0, g.Z0); Assert.Equal(nx, g.NX); Assert.Equal(nz, g.NZ);
            var start = new int[nx * nz + 1];
            for (var c = 0; c <= nx * nz; c++) start[c] = (int)r.ReadUInt32();
            var y = new float[levels]; var clear = new byte[levels]; var flags = new byte[levels]; var steps = new byte[levels];
            for (var i = 0; i < levels; i++)
            {
                y[i] = r.ReadSingle(); clear[i] = r.ReadByte(); r.ReadByte(); r.ReadByte(); flags[i] = r.ReadByte();
                steps[i] = r.ReadByte(); r.ReadByte(); r.ReadUInt16();
            }
            _out.WriteLine("offline levels " + levels + ", ours " + g.Levels);
            Assert.Equal(levels, g.Levels);
            int yBad = 0, standBad = 0, clearBad = 0, stepBad = 0, stepBits = 0;
            for (var c = 0; c < nx * nz; c++)
            {
                Assert.Equal(start[c + 1] - start[c], g.Start[c + 1] - g.Start[c]);
                for (int i = start[c], j = g.Start[c]; i < start[c + 1]; i++, j++)
                {
                    if (Math.Abs(y[i] - g.Y[j]) > 0.01f) yBad++;
                    if ((flags[i] & 1) != (g.Flags[j] & 1))
                    {
                        standBad++;
                        if (standBad <= 5) _out.WriteLine("standable differs at col " + c + " y " + y[i] + ": offline flags " + flags[i] + " clear " + clear[i]
                                                         + ", ours flags " + g.Flags[j] + " clear " + g.Clear[j] + " head " + g.Head[j]);
                    }
                    if (Math.Abs(Math.Min(clear[i], (byte)20) - g.Clear[j]) > 1) clearBad++;
                    for (var d = 0; d < 8; d++)
                    {
                        // Offline steps also need a standable target and the rise/drop limits; ours leave those to Nav.
                        if ((steps[i] & (1 << d)) == 0) continue;
                        stepBits++;
                        if ((g.Steps[j] & (1 << d)) == 0) stepBad++;
                    }
                }
            }
            _out.WriteLine("height off " + yBad + ", standable differs " + standBad + ", clearance off by more than 0.1 m " + clearBad
                           + ", offline-open steps we shut " + stepBad + " of " + stepBits);
            Assert.Equal(0, yBad);
            Assert.True(standBad <= levels / 200, "standable differs on " + standBad);
            Assert.True(clearBad <= levels / 100, "clearance differs on " + clearBad);
            Assert.True(stepBad <= stepBits / 200, "steps differ: " + stepBad);
        }
    }
}

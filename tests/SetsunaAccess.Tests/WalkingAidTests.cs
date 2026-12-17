using System;
using System.Collections.Generic;
using System.IO;
using SetsunaAccess;
using Xunit;
using P = SetsunaAccess.RouteShape.P;
using Reading = SetsunaAccess.RadarLogic.Reading;

public class RadarLogicTests
{
    private static readonly float[] NoExit = { float.MaxValue, float.MaxValue, float.MaxValue, float.MaxValue };

    private static List<KeyValuePair<int, Reading>> Run(RadarLogic r, float from, float to, float[] free, float[] exit = null, int away = -1)
    {
        var all = new List<KeyValuePair<int, Reading>>();
        for (var t = from; t <= to + 1e-4f; t += 0.1f) all.AddRange(r.Update(t, free, exit ?? NoExit, away));
        return all;
    }

    [Fact]
    public void FirstReadingsAreSilent()
    {
        var r = new RadarLogic();
        Assert.Empty(Run(r, 0f, 1f, new[] { 0.5f, 3f, 0.5f, 3f }));
        Assert.Equal(Reading.Wall, r.State(RadarLogic.Up));
        Assert.Equal(Reading.Open, r.State(RadarLogic.Right));
    }

    [Fact]
    public void AChangeSoundsOnceAfterHolding()
    {
        var r = new RadarLogic();
        Run(r, 0f, 1f, new[] { 3f, 0.5f, 3f, 0.5f });
        var cues = Run(r, 1.1f, 2f, new[] { 3f, 3f, 3f, 0.5f }); // the right-hand wall gives way
        Assert.Single(cues);
        Assert.Equal(RadarLogic.Right, cues[0].Key);
        Assert.Equal(Reading.Open, cues[0].Value);
    }

    [Fact]
    public void ABlipShorterThanTheHoldIsIgnored()
    {
        var r = new RadarLogic();
        Run(r, 0f, 1f, new[] { 3f, 3f, 3f, 3f });
        Assert.Empty(r.Update(1.1f, new[] { 0.5f, 3f, 3f, 3f }, NoExit, -1));
        Assert.Empty(Run(r, 1.2f, 2f, new[] { 3f, 3f, 3f, 3f }));
    }

    [Fact]
    public void InBetweenDistancesKeepTheLastReading()
    {
        var r = new RadarLogic();
        Run(r, 0f, 1f, new[] { 0.5f, 3f, 3f, 3f });
        Assert.Empty(Run(r, 1.1f, 2f, new[] { 1.5f, 3f, 3f, 3f }));
        Assert.Equal(Reading.Wall, r.State(RadarLogic.Up));
    }

    [Fact]
    public void TheWallLeftBehindIsQuiet()
    {
        var r = new RadarLogic();
        Run(r, 0f, 1f, new[] { 3f, 3f, 0.5f, 3f });
        Assert.Empty(Run(r, 1.1f, 2f, new[] { 3f, 3f, 3f, 3f }, null, RadarLogic.Down));
    }

    [Fact]
    public void ExitsWinAndWallsComeFirst()
    {
        var r = new RadarLogic();
        Run(r, 0f, 1f, new[] { 3f, 3f, 3f, 3f });
        var cues = Run(r, 1.1f, 2f, new[] { 3f, 0.5f, 3f, 3f }, new[] { 4f, float.MaxValue, float.MaxValue, float.MaxValue });
        Assert.Equal(2, cues.Count);
        Assert.Equal(Reading.Wall, cues[0].Value);
        Assert.Equal(Reading.Exit, cues[1].Value);
        Assert.Equal(RadarLogic.Up, cues[1].Key);
    }
}

public class RouteShapeTests
{
    [Fact]
    public void AStaircaseIsOneStraightLeg()
    {
        // A diagonal drawn on a half-metre grid: right, up, right, up...
        var pts = new List<P>();
        for (var i = 0; i < 10; i++) { pts.Add(new P(i * 0.5f, i * 0.5f)); pts.Add(new P(i * 0.5f + 0.5f, i * 0.5f)); }
        var legs = RouteShape.Legs(pts, RouteShape.Bends(pts, 0.6f), 1f);
        Assert.Single(legs);
        Assert.Equal(1, legs[0].Octant); // up right
    }

    [Fact]
    public void AnLShapeIsTwoLegs()
    {
        var pts = new List<P>();
        for (var i = 0; i <= 10; i++) pts.Add(new P(0f, i * 0.5f));
        for (var i = 1; i <= 8; i++) pts.Add(new P(-i * 0.5f, 5f));
        var legs = RouteShape.Legs(pts, RouteShape.Bends(pts, 0.6f), 1f);
        Assert.Equal(2, legs.Count);
        Assert.Equal(0, legs[0].Octant);
        Assert.Equal(5f, legs[0].Length, 1);
        Assert.Equal(6, legs[1].Octant);
        Assert.Equal(4f, legs[1].Length, 1);
    }

    [Fact]
    public void ASidestepIsDroppedAndTheStretchesJoin()
    {
        var pts = new List<P> { new P(0, 0), new P(0, 4), new P(0.7f, 4.2f), new P(0.7f, 9) };
        var legs = RouteShape.Legs(pts, RouteShape.Bends(pts, 0.3f), 1f);
        Assert.Single(legs);
        Assert.Equal(0, legs[0].Octant);
    }
}

public class WavTests
{
    private static MemoryStream Make(short format, short channels, int rate, short bits, byte[] data)
    {
        var ms = new MemoryStream();
        var w = new BinaryWriter(ms);
        w.Write("RIFF".ToCharArray()); w.Write(36 + data.Length); w.Write("WAVE".ToCharArray());
        w.Write("fmt ".ToCharArray()); w.Write(16); w.Write(format); w.Write(channels); w.Write(rate);
        w.Write(rate * channels * bits / 8); w.Write((short)(channels * bits / 8)); w.Write(bits);
        w.Write("data".ToCharArray()); w.Write(data.Length); w.Write(data);
        ms.Position = 0;
        return ms;
    }

    [Fact]
    public void Reads24BitStereoAsMono()
    {
        // One frame: left = +half scale, right = -half scale -> 0; second frame both +half -> 0.5.
        var data = new byte[] { 0, 0, 0x40, 0, 0, 0xC0, 0, 0, 0x40, 0, 0, 0x40 };
        var s = Wav.Read(Make(1, 2, 44100, 24, data), 44100);
        Assert.Equal(2, s.Length);
        Assert.Equal(0f, s[0], 3);
        Assert.Equal(0.5f, s[1], 3);
    }

    [Fact]
    public void ReadsFloatAndResamples()
    {
        var data = new byte[4 * 4];
        for (var i = 0; i < 4; i++) Buffer.BlockCopy(BitConverter.GetBytes(0.25f), 0, data, i * 4, 4);
        var s = Wav.Read(Make(3, 1, 22050, 32, data), 44100);
        Assert.Equal(8, s.Length);
        Assert.Equal(0.25f, s[3], 3);
    }

    [Fact]
    public void RejectsNonWav()
    {
        Assert.Null(Wav.Read(new MemoryStream(new byte[] { 1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12 }), 44100));
    }
}

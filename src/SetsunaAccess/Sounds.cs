using System;
using System.Collections.Generic;
using System.IO;

namespace SetsunaAccess
{
    /// <summary>
    /// The mod's cues by name. A WAV the player drops in UserData\SetsunaAccess\sounds\&lt;name&gt;.wav wins (picked up
    /// within two seconds of being saved, no restart); then the recordings built into the DLL (mod/sounds); then a
    /// sound made up here. Any WAV works: 8, 16, 24 or 32-bit, float, any rate, mono or stereo (mixed to mono).
    /// </summary>
    internal static class Sounds
    {
        public const string Beacon = "beacon", Momentum = "momentum", Bump = "wall",
            RadarWall = "radar_wall", RadarOpen = "radar_open", RadarExit = "radar_exit";

        private sealed class Entry
        {
            public float[] Samples;
            public DateTime Stamp;
            public float CheckedAt = -100f;
        }

        private static readonly Dictionary<string, Entry> _cache = new Dictionary<string, Entry>();
        private static bool _readme;

        public static string Folder { get { return Path.Combine(Log.Dir ?? ".", "sounds"); } }

        /// <summary>Samples at 44.1 kHz mono, or null when there's nothing for that name at all.</summary>
        public static float[] Get(string name)
        {
            WriteReadme();
            Entry e;
            var now = UnityEngine.Time.unscaledTime;
            if (_cache.TryGetValue(name, out e) && now - e.CheckedAt < 2f) return e.Samples;
            if (e == null) { e = new Entry(); _cache[name] = e; }
            e.CheckedAt = now;
            var file = Path.Combine(Folder, name + ".wav");
            DateTime stamp;
            try { stamp = File.Exists(file) ? File.GetLastWriteTimeUtc(file) : DateTime.MinValue; }
            catch { stamp = DateTime.MinValue; }
            if (e.Samples != null && stamp == e.Stamp) return e.Samples;
            e.Stamp = stamp;
            float[] s = null;
            if (stamp != DateTime.MinValue)
            {
                try { using (var st = File.OpenRead(file)) s = Wav.Read(st, Mixer.Rate); }
                catch (Exception ex) { Log.Once("Sounds." + name, ex); }
                if (s == null) Log.Append("nav.log", "sound " + name + ".wav unreadable, using the built-in one");
            }
            if (s == null)
                try
                {
                    using (var st = typeof(Sounds).Assembly.GetManifestResourceStream("sounds." + name + ".wav"))
                        if (st != null) s = Wav.Read(st, Mixer.Rate);
                }
                catch (Exception ex) { Log.Once("Sounds.res." + name, ex); }
            if (s == null) s = Make(name);
            e.Samples = s;
            return s;
        }

        private static void WriteReadme()
        {
            if (_readme) return;
            _readme = true;
            try
            {
                Directory.CreateDirectory(Folder);
                File.WriteAllText(Path.Combine(Folder, "README.txt"), Strings.SoundsReadme.Replace("\n", "\r\n"));
            }
            catch (Exception ex) { Log.Once("Sounds.Readme", ex); }
        }

        // ---- made-up defaults ----------------------------------------------------------------

        private static float[] Make(string name)
        {
            switch (name)
            {
                case RadarWall: return Knock();
                case RadarOpen: return Air();
                case RadarExit: return Chime();
                case Momentum: return Tone(1320f, 0.09f, 0.5f);
                case Bump: return Tone(160f, 0.06f, 0.5f);
                case Beacon: return Tone(660f, 0.07f, 0.45f);
                default: return null;
            }
        }

        private static float[] Tone(float hz, float seconds, float vol)
        {
            var n = (int)(Mixer.Rate * seconds);
            var s = new float[n];
            var fade = Mixer.Rate * 0.005f;
            for (var i = 0; i < n; i++)
                s[i] = (float)Math.Sin(2 * Math.PI * hz * i / Mixer.Rate) * Math.Min(1f, Math.Min(i, n - i) / fade) * vol;
            return s;
        }

        /// <summary>A short dull knock: a low sine that drops in pitch, with a soft click on top.</summary>
        private static float[] Knock()
        {
            var n = (int)(Mixer.Rate * 0.09f);
            var s = new float[n];
            var rnd = new Random(7);
            double phase = 0, lp = 0;
            for (var i = 0; i < n; i++)
            {
                var t = (double)i / Mixer.Rate;
                phase += 2 * Math.PI * (210 - 90 * t / 0.09) / Mixer.Rate;
                lp += (rnd.NextDouble() * 2 - 1 - lp) * 0.25;
                var body = Math.Sin(phase) * Math.Exp(-t * 45);
                var click = lp * Math.Exp(-t * 300);
                s[i] = (float)((body * 0.7 + click * 0.5) * Math.Min(1.0, i / 40.0));
            }
            return s;
        }

        /// <summary>A soft rush of air that swells and fades: way open.</summary>
        private static float[] Air()
        {
            var n = (int)(Mixer.Rate * 0.16f);
            var s = new float[n];
            var rnd = new Random(11);
            double a = 0, b = 0;
            for (var i = 0; i < n; i++)
            {
                var x = rnd.NextDouble() * 2 - 1;
                a += (x - a) * 0.12;   // low-pass
                b += (a - b) * 0.02;   // its slow part, taken off: a band of hiss
                var env = Math.Sin(Math.PI * i / n);
                s[i] = (float)((a - b) * env * 1.6);
            }
            return s;
        }

        /// <summary>Two quick rising bell notes: a way out of the area.</summary>
        private static float[] Chime()
        {
            var note = (int)(Mixer.Rate * 0.07f);
            var s = new float[note * 2 + (int)(Mixer.Rate * 0.08f)];
            for (var k = 0; k < 2; k++)
            {
                var hz = k == 0 ? 988.0 : 1319.0;
                for (var i = 0; i < s.Length - k * note; i++)
                {
                    var t = (double)i / Mixer.Rate;
                    var v = (Math.Sin(2 * Math.PI * hz * t) + 0.3 * Math.Sin(2 * Math.PI * hz * 2.01 * t)) * Math.Exp(-t * 18) * Math.Min(1.0, i / 60.0);
                    s[k * note + i] += (float)(v * 0.3);
                }
            }
            return s;
        }
    }
}

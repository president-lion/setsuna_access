using System;
using System.IO;
using System.Runtime.InteropServices;
using UnityEngine;

namespace SetsunaAccess
{
    /// <summary>
    /// The mod's cues (beacon, Momentum window, bumps, radar). The game ships with Unity audio disabled
    /// (AudioManager.m_DisableAudio) and plays everything through CRI, so these go straight to Windows through
    /// the Mixer, which plays any number at once. If waveOut can't open, one at a time through winmm PlaySound
    /// (a WAV built in memory, pan baked in). Which recording each cue uses: Sounds.
    /// </summary>
    internal static class Tones
    {
        [DllImport("winmm.dll", SetLastError = true)]
        private static extern bool PlaySound(IntPtr sound, IntPtr hmod, uint flags);

        private const uint SND_ASYNC = 0x1, SND_NODEFAULT = 0x2, SND_MEMORY = 0x4;
        private const int Rate = 44100;

        // PlaySound reads the buffer while it plays, so it must stay allocated until the next call.
        private static IntPtr _playing = IntPtr.Zero;

        /// <summary>Any named cue (Sounds): pan -1..1, pitch multiplier, volume, optional delay before it starts.</summary>
        public static void Cue(string name, float pan, float pitch, float volume, float delay = 0f)
        {
            if (WalkTest.Enabled) return; // the tester runs silent
            var s = Sounds.Get(name);
            if (s == null) return;
            if (Mixer.Available) Mixer.Play(s, pan, pitch, volume * Settings.CueVolume, delay);
            else PlaySamples(s, pitch, pan, volume * Settings.CueVolume);
        }

        public static void Momentum() { Cue(Sounds.Momentum, 0f, 1f, 1f); }

        /// <summary>Low thud: walking into something, panned to the side pushed toward.</summary>
        public static void Bump(float pan = 0f, float pitch = 1f) { Cue(Sounds.Bump, pan, pitch, 1f); }

        /// <summary>Walking beacon: pan -1..1 (left..right), pitch multiplier.</summary>
        public static void Beacon(float pan, float pitch, bool noRoute = false)
        {
            // Without a walkable route the beep drops lower, so a straight-line guess sounds different.
            Cue(Sounds.Beacon, pan, (noRoute ? 0.67f : 1f) * pitch, 0.8f);
        }

        private static void PlaySamples(float[] mono, float pitch, float pan, float volume)
        {
            var samples = Mathf.Approximately(pitch, 1f) ? mono : Wav.Resample(mono, pitch);
            var angle = (Mathf.Clamp(pan, -1f, 1f) + 1f) * Mathf.PI / 4f;
            float left = Mathf.Cos(angle) * volume, right = Mathf.Sin(angle) * volume;
            var w = Header(samples.Length, out var ms);
            foreach (var s in samples)
            {
                w.Write((short)(Mathf.Clamp(s * left, -1f, 1f) * short.MaxValue));
                w.Write((short)(Mathf.Clamp(s * right, -1f, 1f) * short.MaxValue));
            }
            w.Flush();
            Send(ms.ToArray());
        }

        private static void Send(byte[] wav)
        {
            try
            {
                var mem = Marshal.AllocHGlobal(wav.Length);
                Marshal.Copy(wav, 0, mem, wav.Length);
                PlaySound(mem, IntPtr.Zero, SND_MEMORY | SND_ASYNC | SND_NODEFAULT);
                // The new call has stopped the previous sound, so its buffer can go.
                if (_playing != IntPtr.Zero) Marshal.FreeHGlobal(_playing);
                _playing = mem;
            }
            catch (Exception ex) { Log.Once("Tones", ex); }
        }

        /// <summary>A 44.1 kHz 16-bit stereo WAV header for <paramref name="n"/> frames; the samples follow.</summary>
        private static BinaryWriter Header(int n, out MemoryStream ms)
        {
            ms = new MemoryStream(44 + n * 4);
            var w = new BinaryWriter(ms);
            w.Write(new[] { (byte)'R', (byte)'I', (byte)'F', (byte)'F' });
            w.Write(36 + n * 4);
            w.Write(new[] { (byte)'W', (byte)'A', (byte)'V', (byte)'E', (byte)'f', (byte)'m', (byte)'t', (byte)' ' });
            w.Write(16); w.Write((short)1); w.Write((short)2); w.Write(Rate); w.Write(Rate * 4); w.Write((short)4); w.Write((short)16);
            w.Write(new[] { (byte)'d', (byte)'a', (byte)'t', (byte)'a' });
            w.Write(n * 4);
            return w;
        }
    }
}

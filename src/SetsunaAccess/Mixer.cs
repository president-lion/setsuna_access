using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Threading;

namespace SetsunaAccess
{
    /// <summary>
    /// The mod's own little sound card: any number of sounds at once, each with its own pan, pitch and volume,
    /// some of them looping with those changed live (a sound that stays on a thing and moves as you walk).
    /// The game plays everything through CRI with Unity audio off, and winmm PlaySound plays one sound at a
    /// time, so this mixes in a background thread and feeds Windows' waveOut directly: four 23 ms blocks
    /// queued, about 70 ms from a call to the speakers.
    /// </summary>
    internal static class Mixer
    {
        public const int Rate = 44100;
        private const int Frames = 1024, Blocks = 4;

        public sealed class Voice
        {
            internal float[] Samples;
            internal double Pos;
            internal bool Looping;
            internal volatile bool Ended;
            internal float Delay; // frames of silence before it starts
            /// <summary>-1 left .. 1 right.</summary>
            public volatile float Pan;
            /// <summary>Playback speed: 2 = an octave up.</summary>
            public volatile float Pitch = 1f;
            public volatile float Volume = 1f;
            public bool Playing { get { return !Ended; } }
            public void Stop() { Ended = true; }
        }

        private static readonly List<Voice> _voices = new List<Voice>();
        private static Thread _thread;
        private static IntPtr _device;
        private static bool _tried, _ok;
        private static AutoResetEvent _wake;

        /// <summary>False when waveOut couldn't be opened; callers fall back to PlaySound.</summary>
        public static bool Available { get { Start(); return _ok; } }

        public static Voice Play(float[] mono, float pan, float pitch, float volume, float delaySeconds = 0f)
        {
            return Add(mono, pan, pitch, volume, false, delaySeconds);
        }

        public static Voice Loop(float[] mono, float pan, float pitch, float volume)
        {
            return Add(mono, pan, pitch, volume, true, 0f);
        }

        private static Voice Add(float[] mono, float pan, float pitch, float volume, bool loop, float delay)
        {
            if (mono == null || mono.Length == 0 || !Available) return null;
            var v = new Voice { Samples = mono, Pan = pan, Pitch = pitch, Volume = volume, Looping = loop, Delay = delay * Rate };
            lock (_voices) _voices.Add(v);
            return v;
        }

        public static void StopAll()
        {
            lock (_voices) { foreach (var v in _voices) v.Ended = true; }
        }

        // ---- waveOut -------------------------------------------------------------------------

        [StructLayout(LayoutKind.Sequential)]
        private struct WaveFormat
        {
            public short Tag, Channels;
            public int SamplesPerSec, AvgBytesPerSec;
            public short BlockAlign, BitsPerSample, Size;
        }

        [DllImport("winmm.dll")] private static extern int waveOutOpen(out IntPtr device, int id, ref WaveFormat fmt, IntPtr callback, IntPtr instance, int flags);
        [DllImport("winmm.dll")] private static extern int waveOutPrepareHeader(IntPtr device, IntPtr header, int size);
        [DllImport("winmm.dll")] private static extern int waveOutWrite(IntPtr device, IntPtr header, int size);

        private const int WAVE_MAPPER = -1, CALLBACK_EVENT = 0x50000, WHDR_DONE = 1;
        // WAVEHDR: lpData, dwBufferLength, dwBytesRecorded, dwUser, dwFlags, dwLoops, lpNext, reserved.
        private static readonly int FlagsOffset = IntPtr.Size + 4 + 4 + IntPtr.Size;
        private static readonly int HeaderSize = IntPtr.Size * 4 + 4 * 4;

        private static void Start()
        {
            if (_tried) return;
            _tried = true;
            try
            {
                var fmt = new WaveFormat { Tag = 1, Channels = 2, SamplesPerSec = Rate, AvgBytesPerSec = Rate * 4, BlockAlign = 4, BitsPerSample = 16 };
                _wake = new AutoResetEvent(false);
                var err = waveOutOpen(out _device, WAVE_MAPPER, ref fmt, _wake.SafeWaitHandle.DangerousGetHandle(), IntPtr.Zero, CALLBACK_EVENT);
                if (err != 0) { Log.Append("nav.log", "mixer: waveOutOpen failed " + err + ", one sound at a time"); return; }
                _ok = true;
                _thread = new Thread(Run) { IsBackground = true, Name = "SetsunaAccess mixer", Priority = ThreadPriority.AboveNormal };
                _thread.Start();
            }
            catch (Exception ex) { Log.Once("Mixer.Start", ex); _ok = false; }
        }

        private static void Run()
        {
            var headers = new IntPtr[Blocks];
            var data = new IntPtr[Blocks];
            var bytes = Frames * 4;
            for (var i = 0; i < Blocks; i++)
            {
                data[i] = Marshal.AllocHGlobal(bytes);
                headers[i] = Marshal.AllocHGlobal(HeaderSize);
                for (var b = 0; b < HeaderSize; b += 4) Marshal.WriteInt32(headers[i], b, 0);
                Marshal.WriteIntPtr(headers[i], 0, data[i]);
                Marshal.WriteInt32(headers[i], IntPtr.Size, bytes);
                waveOutPrepareHeader(_device, headers[i], HeaderSize);
                Marshal.WriteInt32(headers[i], FlagsOffset, Marshal.ReadInt32(headers[i], FlagsOffset) | WHDR_DONE);
            }
            var mix = new float[Frames * 2];
            var pcm = new short[Frames * 2];
            while (true)
            {
                try
                {
                    var wrote = false;
                    for (var i = 0; i < Blocks; i++)
                    {
                        if ((Marshal.ReadInt32(headers[i], FlagsOffset) & WHDR_DONE) == 0) continue;
                        Mix(mix);
                        for (var s = 0; s < mix.Length; s++)
                        {
                            var x = mix[s];
                            // Soft ceiling: several loud cues together bend instead of clipping.
                            if (x > 0.8f) x = 0.8f + (x - 0.8f) / (1f + (x - 0.8f) * 5f);
                            else if (x < -0.8f) x = -0.8f + (x + 0.8f) / (1f - (x + 0.8f) * 5f);
                            pcm[s] = (short)(Math.Max(-1f, Math.Min(1f, x)) * 32767f);
                        }
                        Marshal.Copy(pcm, 0, data[i], pcm.Length);
                        Marshal.WriteInt32(headers[i], FlagsOffset, Marshal.ReadInt32(headers[i], FlagsOffset) & ~WHDR_DONE);
                        waveOutWrite(_device, headers[i], HeaderSize);
                        wrote = true;
                    }
                    if (!wrote) _wake.WaitOne(30, false);
                }
                catch (Exception ex) { Log.Once("Mixer.Run", ex); Thread.Sleep(100); }
            }
        }

        private static readonly List<Voice> _snapshot = new List<Voice>();

        private static void Mix(float[] mix)
        {
            Array.Clear(mix, 0, mix.Length);
            lock (_voices)
            {
                _voices.RemoveAll(v => v.Ended);
                _snapshot.Clear();
                _snapshot.AddRange(_voices);
            }
            foreach (var v in _snapshot)
            {
                var src = v.Samples;
                var n = src.Length;
                var step = Math.Max(0.05, (double)v.Pitch);
                var angle = (Math.Max(-1f, Math.Min(1f, v.Pan)) + 1f) * Math.PI / 4.0;
                var vol = Math.Max(0f, v.Volume);
                float left = (float)Math.Cos(angle) * vol, right = (float)Math.Sin(angle) * vol;
                var pos = v.Pos;
                for (var f = 0; f < Frames; f++)
                {
                    if (v.Delay >= 1f) { v.Delay -= 1f; continue; }
                    if (pos >= n)
                    {
                        if (!v.Looping) { v.Ended = true; break; }
                        pos -= n;
                    }
                    var a = (int)pos;
                    var b = a + 1 < n ? a + 1 : (v.Looping ? 0 : a);
                    var t = (float)(pos - a);
                    var s = src[a] + (src[b] - src[a]) * t;
                    mix[f * 2] += s * left;
                    mix[f * 2 + 1] += s * right;
                    pos += step;
                }
                v.Pos = pos;
            }
        }
    }
}

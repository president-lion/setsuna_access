using System;
using System.IO;

namespace SetsunaAccess
{
    /// <summary>
    /// Reads a WAV file into mono float samples at a given rate. Handles 8, 16, 24 and 32-bit PCM, 32 and 64-bit
    /// float and the extensible header, any channel count (averaged) and any rate (linear resampling).
    /// Unity-free so the tests can check it.
    /// </summary>
    internal static class Wav
    {
        public static float[] Read(Stream st, int rate)
        {
            var r = new BinaryReader(st);
            if (Tag(r) != "RIFF") return null;
            r.ReadInt32();
            if (Tag(r) != "WAVE") return null;
            int format = 0, channels = 0, srcRate = 0, bits = 0;
            while (st.Position + 8 <= st.Length)
            {
                var id = Tag(r);
                var size = r.ReadInt32();
                if (size < 0) return null;
                if (id == "fmt ")
                {
                    var fmt = r.ReadBytes(size);
                    if (fmt.Length < 16) return null;
                    format = BitConverter.ToInt16(fmt, 0) & 0xFFFF;
                    channels = BitConverter.ToInt16(fmt, 2);
                    srcRate = BitConverter.ToInt32(fmt, 4);
                    bits = BitConverter.ToInt16(fmt, 14);
                    // WAVE_FORMAT_EXTENSIBLE: the real format is the first two bytes of the sub-format GUID.
                    if (format == 0xFFFE && fmt.Length >= 26) format = BitConverter.ToInt16(fmt, 24);
                    if (size % 2 == 1 && st.Position < st.Length) r.ReadByte();
                }
                else if (id == "data")
                {
                    if (channels < 1 || srcRate <= 0 || bits < 8) return null;
                    var bytesPer = bits / 8;
                    var data = r.ReadBytes(Math.Min(size, (int)(st.Length - st.Position)));
                    var frames = data.Length / (bytesPer * channels);
                    var mono = new float[frames];
                    for (var i = 0; i < frames; i++)
                    {
                        var sum = 0f;
                        for (var c = 0; c < channels; c++)
                        {
                            var o = (i * channels + c) * bytesPer;
                            float v;
                            if (format == 3) v = bits == 64 ? (float)BitConverter.ToDouble(data, o) : BitConverter.ToSingle(data, o);
                            else if (format != 1) return null;
                            else if (bits == 8) v = (data[o] - 128) / 128f;
                            else if (bits == 16) v = BitConverter.ToInt16(data, o) / 32768f;
                            else if (bits == 24) v = ((data[o] << 8 | data[o + 1] << 16 | data[o + 2] << 24) >> 8) / 8388608f;
                            else if (bits == 32) v = BitConverter.ToInt32(data, o) / 2147483648f;
                            else return null;
                            sum += v;
                        }
                        mono[i] = sum / channels;
                    }
                    return srcRate == rate ? mono : Resample(mono, (double)srcRate / rate);
                }
                else
                {
                    var skip = size + (size & 1);
                    if (st.Position + skip > st.Length) break;
                    st.Position += skip;
                }
            }
            return null;
        }

        private static string Tag(BinaryReader r)
        {
            var b = r.ReadBytes(4);
            return b.Length < 4 ? "" : new string(new[] { (char)b[0], (char)b[1], (char)b[2], (char)b[3] });
        }

        /// <summary>Reads the source at <paramref name="step"/> samples per output sample.</summary>
        public static float[] Resample(float[] src, double step)
        {
            var n = (int)(src.Length / step);
            var dst = new float[n];
            for (var i = 0; i < n; i++)
            {
                var pos = i * step;
                var a = (int)pos;
                var b = Math.Min(a + 1, src.Length - 1);
                dst[i] = src[a] + (src[b] - src[a]) * (float)(pos - a);
            }
            return dst;
        }
    }
}

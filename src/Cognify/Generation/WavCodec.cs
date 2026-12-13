using System.Text;

namespace Cognify.Generation;

/// <summary>A decoded audio clip: mono samples in [-1, 1] plus the sample rate.</summary>
public sealed record AudioClip(double[] Samples, int SampleRate)
{
    /// <summary>Duration in seconds.</summary>
    public double Duration => Samples.Length / (double)SampleRate;
}

/// <summary>
/// Pure-C# RIFF/WAVE codec. Reads 8/16/24/32-bit PCM, 32/64-bit float and
/// G.711 A-law / µ-law WAVs (mono or stereo, downmixed to mono for
/// analysis), including the WAVE_FORMAT_EXTENSIBLE headers most modern
/// recorders write, and writes 16-bit PCM.
/// </summary>
public static class WavCodec
{
    private const ushort FormatPcm = 1;
    private const ushort FormatFloat = 3;
    private const ushort FormatALaw = 6;
    private const ushort FormatMuLaw = 7;
    private const ushort FormatExtensible = 0xFFFE;

    /// <summary>Decodes a WAV file into mono samples.</summary>
    public static AudioClip Decode(byte[] data)
    {
        if (data.Length < 12 || data[0] != 'R' || data[1] != 'I' || data[2] != 'F' || data[3] != 'F')
            throw new InvalidDataException("not a RIFF/WAVE stream");
        if (data[8] != 'W' || data[9] != 'A' || data[10] != 'V' || data[11] != 'E')
            throw new InvalidDataException("RIFF file is not a WAVE file");
        long pos = 12;
        int sampleRate = 0, channels = 1, bits = 0;
        ushort format = FormatPcm;
        byte[]? samplesChunk = null;

        while (pos + 8 <= data.Length)
        {
            int at = (int)pos;
            var id = Encoding.ASCII.GetString(data, at, 4);
            // A size with the top bit set is a streaming writer's "until end
            // of file" marker; treat it as running to the end.
            long size = (uint)(data[at + 4] | (data[at + 5] << 8) | (data[at + 6] << 16) | (data[at + 7] << 24));
            int body = at + 8;
            if (id == "fmt " && size >= 16 && body + 16 <= data.Length)
            {
                format = (ushort)(data[body] | (data[body + 1] << 8));
                channels = data[body + 2] | (data[body + 3] << 8);
                sampleRate = data[body + 4] | (data[body + 5] << 8) | (data[body + 6] << 16) | (data[body + 7] << 24);
                bits = data[body + 14] | (data[body + 15] << 8);
                // Extensible: the real format tag is the first two bytes of the SubFormat GUID.
                if (format == FormatExtensible && size >= 40 && body + 26 <= data.Length)
                    format = (ushort)(data[body + 24] | (data[body + 25] << 8));
            }
            else if (id == "data")
            {
                samplesChunk = data[body..(int)Math.Min((long)body + size, data.Length)];
            }
            // Chunks are word-aligned; a bogus size parks the cursor past the end.
            pos = (long)body + size + (size & 1);
        }

        if (samplesChunk is null)
            throw new InvalidDataException("WAV has no data chunk");
        if (sampleRate < 1000 || sampleRate > 384000)
            throw new InvalidDataException($"implausible WAV sample rate {sampleRate}");
        if (channels < 1 || channels > 64)
            throw new InvalidDataException($"implausible WAV channel count {channels}");
        bool companded = format is FormatALaw or FormatMuLaw;
        if (bits % 8 != 0 || bits < 8 || bits > 64 || (companded && bits != 8))
            throw new InvalidDataException($"unsupported WAV sample size {bits} bits");
        if (format is not (FormatPcm or FormatFloat or FormatALaw or FormatMuLaw))
            throw new InvalidDataException($"unsupported WAV format tag {format} (only PCM, float and G.711)");

        int bytesPer = bits / 8;
        int frameCount = samplesChunk.Length / (bytesPer * channels);
        var samples = new double[frameCount];
        for (int frame = 0; frame < frameCount; frame++)
        {
            double sum = 0;
            for (int ch = 0; ch < channels; ch++)
            {
                int o = (frame * channels + ch) * bytesPer;
                sum += ReadSample(samplesChunk, o, bits, format);
            }
            samples[frame] = Clamp(sum / channels);
        }
        return new AudioClip(samples, sampleRate);
    }

    /// <summary>Encodes mono samples as a 16-bit PCM WAV.</summary>
    public static byte[] Encode(double[] samples, int sampleRate, int channels = 1)
    {
        if (channels is not (1 or 2))
            throw new ArgumentOutOfRangeException(nameof(channels), "only mono or stereo can be written");
        int dataLength = samples.Length * 2 * channels;
        using var stream = new MemoryStream(44 + dataLength);
        using (var writer = new BinaryWriter(stream, Encoding.UTF8, leaveOpen: true))
        {
            writer.Write("RIFF"u8);
            writer.Write(36 + dataLength);
            writer.Write("WAVE"u8);
            writer.Write("fmt "u8);
            writer.Write(16);
            writer.Write((short)FormatPcm);
            writer.Write((short)channels);
            writer.Write(sampleRate);
            writer.Write(sampleRate * 2 * channels);
            writer.Write((short)(2 * channels));
            writer.Write((short)16);
            writer.Write("data"u8);
            writer.Write(dataLength);
            foreach (var sample in samples)
            {
                short value = (short)Math.Round(Math.Clamp(sample, -1, 1) * short.MaxValue);
                writer.Write(value);
                if (channels == 2) writer.Write(value);
            }
        }
        return stream.ToArray();
    }

    private static double ReadSample(byte[] data, int offset, int bits, ushort format)
    {
        if (format == FormatALaw) return ALaw(data[offset]);
        if (format == FormatMuLaw) return MuLaw(data[offset]);
        bool isFloat = format == FormatFloat;
        if (isFloat && bits == 32 && offset + 4 <= data.Length)
        {
            float value = BitConverter.Int32BitsToSingle(
                data[offset] | (data[offset + 1] << 8) | (data[offset + 2] << 16) | (data[offset + 3] << 24));
            return Clamp(value);
        }
        if (isFloat && bits == 64 && offset + 8 <= data.Length)
        {
            ulong raw = (ulong)(data[offset] | (data[offset + 1] << 8) | (data[offset + 2] << 16) | (data[offset + 3] << 24))
                        | ((ulong)(data[offset + 4] | (data[offset + 5] << 8) | (data[offset + 6] << 16) | (data[offset + 7] << 24)) << 32);
            return Clamp(BitConverter.UInt64BitsToDouble(raw));
        }
        if (bits == 8) return (data[offset] - 128) / 128.0;
        if (bits == 16 && offset + 2 <= data.Length)
            return (short)(data[offset] | (data[offset + 1] << 8)) / 32768.0;
        if (bits == 24 && offset + 3 <= data.Length)
        {
            int value = data[offset] | (data[offset + 1] << 8) | (data[offset + 2] << 16);
            if ((value & 0x800000) != 0) value |= unchecked((int)0xFF000000);
            return value / 8388608.0;
        }
        if (bits == 32 && offset + 4 <= data.Length)
        {
            int value = data[offset] | (data[offset + 1] << 8) | (data[offset + 2] << 16) | (data[offset + 3] << 24);
            return value / 2147483648.0;
        }
        return 0;
    }

    // G.711 companding (the classic Sun conversions), scaled to [-1, 1].
    private static double ALaw(byte value)
    {
        int a = value ^ 0x55;
        int t = (a & 0x0F) << 4;
        int seg = (a & 0x70) >> 4;
        switch (seg)
        {
            case 0: t += 8; break;
            case 1: t += 0x108; break;
            default: t += 0x108; t <<= seg - 1; break;
        }
        return ((a & 0x80) != 0 ? t : -t) / 32768.0;
    }

    private static double MuLaw(byte value)
    {
        int u = ~value & 0xFF;
        int t = ((u & 0x0F) << 3) + 0x84;
        t <<= (u & 0x70) >> 4;
        return ((u & 0x80) != 0 ? 0x84 - t : t - 0x84) / 32768.0;
    }

    private static double Clamp(double value) => double.IsFinite(value) ? Math.Clamp(value, -1, 1) : 0;
}

namespace Cognify.Senses;

using System.Buffers.Binary;

/// <summary>
/// Native hearing, step 1 — a dependency-free RIFF/WAVE reader. Parses real
/// PCM audio (8/16/24/32-bit integer and 32-bit IEEE float, any channel
/// count) into a mono sample stream: channels are averaged, so the mind
/// hears ONE waveform no matter how the clip was recorded. This is the
/// "listen without converting to text" contract: bytes in, samples out —
/// no speech recognition ever runs.
/// </summary>
public static class WavReader
{
    /// <summary>One parsed clip: mono samples in -1..1 and its sample rate.</summary>
    public sealed record MonoSignal(double[] Samples, int SampleRate)
    {
        /// <summary>Clip length in seconds.</summary>
        public double DurationSeconds => SampleRate > 0 ? Samples.Length / (double)SampleRate : 0;
    }

    /// <summary>Parses WAV bytes into a mono signal. Throws
    /// InvalidDataException with a plain reason for anything that is not a
    /// supported PCM/float WAV.</summary>
    public static MonoSignal Read(byte[] bytes)
    {
        if (bytes is null || bytes.Length < 44)
            throw new InvalidDataException("not a WAV file: too short");
        int pos = 0;

        if (bytes[0] != 'R' || bytes[1] != 'I' || bytes[2] != 'F' || bytes[3] != 'F')
            throw new InvalidDataException("not a WAV file: missing RIFF header");

        pos = 12; // skip 'RIFF' + size + 'WAVE'
        ushort format = 0, channels = 0, bits = 0;
        int sampleRate = 0;
        byte[]? data = null;

        // Walk the chunks — fmt must come before data in well-formed files.
        while (pos + 8 <= bytes.Length)
        {
            string id = System.Text.Encoding.ASCII.GetString(bytes, pos, 4);
            int size = (int)BinaryPrimitives.ReadUInt32LittleEndian(bytes.AsSpan(pos + 4));
            int body = pos + 8;
            if (body + size > bytes.Length) size = bytes.Length - body;
            if (id == "fmt ")
            {
                format = BinaryPrimitives.ReadUInt16LittleEndian(bytes.AsSpan(body));
                channels = BinaryPrimitives.ReadUInt16LittleEndian(bytes.AsSpan(body + 2));
                sampleRate = (int)BinaryPrimitives.ReadUInt32LittleEndian(bytes.AsSpan(body + 4));
                bits = BinaryPrimitives.ReadUInt16LittleEndian(bytes.AsSpan(body + 14));
            }
            else if (id == "data")
            {
                data = bytes[body..(body + size)];
            }
            pos = body + size + (size & 1); // chunks are word-aligned
        }

        if (data is null || channels == 0 || sampleRate == 0 || bits == 0)
            throw new InvalidDataException("not a WAV file: missing fmt or data chunk");
        bool isFloat = format == 3 || (format == 0xFFFE && bits == 32);
        if (format != 1 && !isFloat)
            throw new InvalidDataException($"unsupported WAV format tag {format} (need PCM or IEEE float)");

        int frameBytes = bits / 8 * channels;
        if (frameBytes == 0 || data.Length < frameBytes)
            throw new InvalidDataException("WAV data chunk too small for its format");

        int frames = data.Length / frameBytes;
        var samples = new double[frames];
        for (int f = 0; f < frames; f++)
        {
            double acc = 0;
            for (int ch = 0; ch < channels; ch++)
            {
                int o = f * frameBytes + ch * (bits / 8);
                acc += bits switch
                {
                    8 => (data[o] - 128) / 127.0,                       // unsigned
                    16 => BinaryPrimitives.ReadInt16LittleEndian(data.AsSpan(o)) / 32768.0,
                    24 => (((data[o + 2] << 24) | (data[o + 1] << 16) | (data[o] << 8)) >> 8) / 8388608.0,
                    32 => isFloat
                        ? BitConverter.Int32BitsToSingle(BinaryPrimitives.ReadInt32LittleEndian(data.AsSpan(o)))
                        : BinaryPrimitives.ReadInt32LittleEndian(data.AsSpan(o)) / 2147483648.0,
                    _ => throw new InvalidDataException($"unsupported bit depth {bits}"),
                };
            }
            samples[f] = acc / channels;   // downmix to mono by averaging
        }
        return new MonoSignal(samples, sampleRate);
    }

    /// <summary>Builds a 16-bit mono WAV byte array from samples — the
    /// deterministic test-asset generator and the round-trip partner of
    /// <see cref="Read"/>.</summary>
    public static byte[] Write(double[] samples, int sampleRate = 16000)
    {
        int dataBytes = samples.Length * 2;
        var bytes = new byte[44 + dataBytes];
        System.Text.Encoding.ASCII.GetBytes("RIFF").AsSpan().CopyTo(bytes);
        BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(4), 36 + dataBytes);
        System.Text.Encoding.ASCII.GetBytes("WAVEfmt ").AsSpan().CopyTo(bytes.AsSpan(8));
        BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(16), 16);
        BinaryPrimitives.WriteInt16LittleEndian(bytes.AsSpan(20), 1);   // PCM
        BinaryPrimitives.WriteInt16LittleEndian(bytes.AsSpan(22), 1);   // mono
        BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(24), sampleRate);
        BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(28), sampleRate * 2);
        BinaryPrimitives.WriteInt16LittleEndian(bytes.AsSpan(32), 2);   // block align
        BinaryPrimitives.WriteInt16LittleEndian(bytes.AsSpan(34), 16);  // bits
        System.Text.Encoding.ASCII.GetBytes("data").AsSpan().CopyTo(bytes.AsSpan(36));
        BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(40), dataBytes);
        for (int i = 0; i < samples.Length; i++)
        {
            short v = (short)Math.Clamp((int)Math.Round(samples[i] * 32767), short.MinValue, short.MaxValue);
            BinaryPrimitives.WriteInt16LittleEndian(bytes.AsSpan(44 + i * 2), v);
        }
        return bytes;
    }
}

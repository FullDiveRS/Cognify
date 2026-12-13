using Cognify.Imaging;
using System.Text;

namespace Cognify.Generation;

/// <summary>
/// Writes uncompressed 24-bit AVI video (RIFF container with '00db' DIB
/// frames plus an index). Plays in Windows Media Player, VLC and ffplay —
/// a dependency-free "real file you can double-click" video format. File
/// sizes are honest (uncompressed): keep frames small.
/// </summary>
public static class AviWriter
{
    /// <summary>Size of the AVISTREAMHEADER body ('strh' chunk).</summary>
    internal const int StreamHeaderSize = 56;

    /// <summary>Size of the BITMAPINFOHEADER body ('strf' chunk).</summary>
    internal const int BitmapInfoHeaderSize = 40;

    /// <summary>Size of the AVIMAINHEADER body ('avih' chunk).</summary>
    internal const int MainHeaderSize = 56;

    /// <summary>Encodes same-size RGB frames into an AVI byte stream.</summary>
    public static byte[] Encode(IReadOnlyList<PixelBuffer> frames, int framesPerSecond = 10)
    {
        if (frames.Count == 0)
            throw new ArgumentException("need at least one frame", nameof(frames));
        int width = frames[0].Width;
        int height = frames[0].Height;
        if (frames.Any(f => f.Width != width || f.Height != height))
            throw new ArgumentException("all frames must share the same size", nameof(frames));
        int fps = Math.Clamp(framesPerSecond, 1, 60);

        var frameBytes = frames.Select(FrameData).ToList();
        int frameSize = frameBytes[0].Length;
        int moviSize = frameBytes.Sum(f => f.Length + 8);
        int usecPerFrame = 1_000_000 / fps;

        // Exact byte accounting: every declared size must match the bytes
        // actually written, otherwise decoders lose sync in the header
        // (ffprobe: "tag [0][0][0][0] has size ..." and no video stream).
        int strlSize = 4                                  // "strl"
                      + 8 + StreamHeaderSize              // strh
                      + 8 + BitmapInfoHeaderSize;         // strf
        int hdrlSize = 4                                  // "hdrl"
                      + 8 + MainHeaderSize                // avih
                      + 8 + strlSize;                     // strl LIST
        int idxSize = 8 + frames.Count * 16;
        int riffSize = 4                                  // "AVI "
                      + 8 + hdrlSize                      // hdrl LIST
                      + 8 + moviSize + 4                  // movi LIST ("movi" + frames)
                      + idxSize;

        using var avi = new MemoryStream();
        WriteAscii(avi, "RIFF");
        WriteInt(avi, riffSize);
        WriteAscii(avi, "AVI ");

        // hdrl
        WriteAscii(avi, "LIST");
        WriteInt(avi, hdrlSize);
        WriteAscii(avi, "hdrl");
        WriteAscii(avi, "avih");
        WriteInt(avi, MainHeaderSize);
        WriteInt(avi, usecPerFrame);        // dwMicroSecPerFrame
        WriteInt(avi, frameSize * fps);     // dwMaxBytesPerSec
        WriteInt(avi, 0);                   // dwPaddingGranularity
        WriteInt(avi, 0x10);                // dwFlags (AVIF_HASINDEX)
        WriteInt(avi, frames.Count);        // dwTotalFrames
        WriteInt(avi, 0);                   // dwInitialFrames
        WriteInt(avi, 1);                   // dwStreams
        WriteInt(avi, frameSize);           // dwSuggestedBufferSize
        WriteInt(avi, width);               // dwWidth
        WriteInt(avi, height);              // dwHeight
        WriteInt(avi, 0); WriteInt(avi, 0); WriteInt(avi, 0); WriteInt(avi, 0); // reserved

        // strl: stream header + format
        WriteAscii(avi, "LIST");
        WriteInt(avi, strlSize);
        WriteAscii(avi, "strl");
        WriteAscii(avi, "strh");
        WriteInt(avi, StreamHeaderSize);
        WriteAscii(avi, "vids");
        WriteAscii(avi, "DIB ");
        WriteInt(avi, 0);                   // dwFlags
        WriteShort(avi, 0); WriteShort(avi, 0); // wPriority, wLanguage
        WriteInt(avi, 0);                   // dwInitialFrames
        WriteInt(avi, 1);                   // dwScale
        WriteInt(avi, fps);                 // dwRate
        WriteInt(avi, 0);                   // dwStart
        WriteInt(avi, frames.Count);        // dwLength
        WriteInt(avi, frameSize);           // dwSuggestedBufferSize
        WriteInt(avi, -1);                  // dwQuality
        WriteInt(avi, 0);                   // dwSampleSize
        WriteShort(avi, 0); WriteShort(avi, 0); // rcFrame (left, top)
        WriteShort(avi, (short)width); WriteShort(avi, (short)height); // (right, bottom)

        WriteAscii(avi, "strf");
        WriteInt(avi, BitmapInfoHeaderSize);
        WriteInt(avi, BitmapInfoHeaderSize); // biSize
        WriteInt(avi, width);                // biWidth
        WriteInt(avi, height);               // biHeight (positive: bottom-up rows)
        WriteShort(avi, 1);                  // biPlanes
        WriteShort(avi, 24);                 // biBitCount
        WriteInt(avi, 0);                    // biCompression = BI_RGB
        WriteInt(avi, frameSize);            // biSizeImage
        WriteInt(avi, 0);                    // biXPelsPerMeter
        WriteInt(avi, 0);                    // biYPelsPerMeter
        WriteInt(avi, 0);                    // biClrUsed
        WriteInt(avi, 0);                    // biClrImportant

        // movi
        WriteAscii(avi, "LIST");
        WriteInt(avi, moviSize + 4);
        WriteAscii(avi, "movi");
        foreach (var frame in frameBytes)
        {
            WriteAscii(avi, "00db");
            WriteInt(avi, frame.Length);
            avi.Write(frame);
        }

        // idx1 — offsets are relative to the start of the "movi" fourcc.
        WriteAscii(avi, "idx1");
        WriteInt(avi, frames.Count * 16);
        int offset = 4;
        foreach (var frame in frameBytes)
        {
            WriteAscii(avi, "00db");
            WriteInt(avi, 0x10);            // AVIIF_KEYFRAME
            WriteInt(avi, offset);
            WriteInt(avi, frame.Length);
            offset += frame.Length + 8;
        }

        // Odd-sized frames would need a pad byte; every DIB frame here is a
        // multiple of 4 bytes (rows are padded), so the accounting holds.
        if (avi.Length - 8 != riffSize)
            throw new InvalidOperationException($"AVI size accounting failed: wrote {avi.Length - 8}, declared {riffSize}");
        return avi.ToArray();
    }

    /// <summary>One frame as a bottom-up BGR DIB (rows padded to 4 bytes).</summary>
    private static byte[] FrameData(PixelBuffer frame)
    {
        // DIB rows always occupy a multiple of 4 bytes; the pad bytes stay 0.
        int stride = DibStride(frame.Width);
        var data = new byte[stride * frame.Height];
        for (int y = 0; y < frame.Height; y++)
        {
            var srcRow = y * frame.Width * 3;
            var dstRow = (frame.Height - 1 - y) * stride;
            for (int x = 0; x < frame.Width; x++)
            {
                var s = srcRow + x * 3;
                var d = dstRow + x * 3;
                data[d] = frame.Rgb[s + 2];
                data[d + 1] = frame.Rgb[s + 1];
                data[d + 2] = frame.Rgb[s];
            }
        }
        return data;
    }

    /// <summary>Bytes in one 24-bit DIB row of the given width (4-byte aligned).</summary>
    internal static int DibStride(int width) => (width * 3 + 3) & ~3;

    private static void WriteAscii(Stream stream, string text) =>
        stream.Write(Encoding.ASCII.GetBytes(text));

    private static void WriteInt(Stream stream, int value)
    {
        stream.WriteByte((byte)value);
        stream.WriteByte((byte)(value >> 8));
        stream.WriteByte((byte)(value >> 16));
        stream.WriteByte((byte)(value >> 24));
    }

    private static void WriteShort(Stream stream, short value)
    {
        stream.WriteByte((byte)value);
        stream.WriteByte((byte)(value >> 8));
    }
}

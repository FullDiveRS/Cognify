using System.Globalization;
using System.Text;

namespace Cognify.Imaging;

/// <summary>
/// One-stop image loading: sniffs the byte stream and dispatches to the
/// right codec. Supported: PNG (all bit depths, interlaced), JPEG (baseline
/// and progressive), BMP (1/4/8/24/32-bit), GIF (first frame) and PNM
/// (P1-P6). Everything else is refused with a clear message instead of a
/// mystery error.
/// </summary>
public static class ImageIO
{
    /// <summary>Decodes a still image from its bytes.</summary>
    public static PixelBuffer Decode(byte[] data)
    {
        if (data is null || data.Length < 8)
            throw new ImageDecodeException("no image data");
        if (data[0] == 0x89 && data[1] == 0x50)
            return PngCodec.Decode(data);
        if (data[0] == (byte)'B' && data[1] == (byte)'M')
            return BmpCodec.Decode(data);
        if (data[0] == (byte)'G' && data[1] == (byte)'I' && data[2] == (byte)'F')
            return GifCodec.DecodeFirstFrame(data).Pixels;
        if (data[0] == (byte)'P' && data[1] is >= (byte)'1' and <= (byte)'6')
            return PnmCodec.Decode(data);
        if (JpegCodec.LooksLikeJpeg(data))
            return JpegCodec.Decode(data);
        throw new ImageDecodeException(
            $"unsupported image format (starts {DescribeMagic(data)}); " +
            "supported: PNG, JPEG, BMP, GIF, PNM. WebP is not built in.");
    }

    /// <summary>Loads and decodes an image file.</summary>
    public static PixelBuffer Load(string path) =>
        Decode(File.ReadAllBytes(path));

    /// <summary>Encodes a buffer in the given format (JPEG at the default quality of 85).</summary>
    public static byte[] Encode(PixelBuffer image, ImageFormat format) => format switch
    {
        ImageFormat.Png => PngCodec.Encode(image),
        ImageFormat.Jpeg => JpegCodec.Encode(image),
        ImageFormat.Bmp => BmpCodec.Encode(image),
        ImageFormat.Ppm => PnmCodec.EncodePpm(image),
        _ => throw new ArgumentOutOfRangeException(nameof(format)),
    };

    /// <summary>Encodes a buffer as a JPEG with the given quality (1..100).</summary>
    public static byte[] EncodeJpeg(PixelBuffer image, int quality) => JpegCodec.Encode(image, quality);

    /// <summary>The canonical file extension for a format (with dot).</summary>
    public static string ExtensionOf(ImageFormat format) => format switch
    {
        ImageFormat.Png => ".png",
        ImageFormat.Jpeg => ".jpg",
        ImageFormat.Bmp => ".bmp",
        ImageFormat.Ppm => ".ppm",
        _ => ".bin",
    };

    /// <summary>True when the bytes look like one of the supported formats.</summary>
    public static bool IsSupported(byte[] data) =>
        data is not null && data.Length >= 8 &&
        ((data[0] == 0x89 && data[1] == 0x50) || (data[0] == (byte)'B' && data[1] == (byte)'M') ||
         (data[0] == (byte)'G' && data[1] == (byte)'I' && data[2] == (byte)'F') ||
         (data[0] == (byte)'P' && data[1] is >= (byte)'1' and <= (byte)'6') ||
         JpegCodec.LooksLikeJpeg(data));

    private static string DescribeMagic(byte[] data) =>
        string.Join(" ", data.Take(4).Select(b => b.ToString("X2", CultureInfo.InvariantCulture)));
}

/// <summary>PNM codec: binary and ASCII PPM/PGM/PBM with any maxval up to 65535.</summary>
public static class PnmCodec
{
    /// <summary>Decodes P1-P6 (PBM, PGM, PPM; ASCII and binary).</summary>
    public static PixelBuffer Decode(byte[] data)
    {
        if (data.Length < 3 || data[0] != (byte)'P' || data[1] < (byte)'1' || data[1] > (byte)'6')
            throw new ImageDecodeException("not a PNM stream");
        int kind = data[1] - (byte)'0';
        bool binary = kind >= 4;
        int channels = kind is 3 or 6 ? 3 : 1;

        // Header: ASCII tokens separated by whitespace, '#' comments allowed.
        int pos = 2;
        var values = new int[3];
        int tokenCount = kind is 1 or 4 ? 2 : 3; // PBM has no maxval
        for (int t = 0; t < tokenCount; t++)
        {
            int value;
            (value, pos) = NextToken(data, pos);
            if (value < 0) throw new ImageDecodeException("malformed PNM header");
            values[t] = value;
        }
        int width = values[0], height = values[1];
        int maxval = tokenCount == 3 ? values[2] : 1;
        if (maxval < 1 || maxval > 65535) throw new ImageDecodeException($"unsupported PNM maxval {maxval}");
        if (width < 1 || height < 1) throw new ImageDecodeException("empty PNM");
        if (binary)
        {
            // Exactly one whitespace byte separates the maxval from the raster.
            if (pos >= data.Length || !IsSpace(data[pos])) throw new ImageDecodeException("malformed PNM header");
            pos++;
        }

        var image = new PixelBuffer(width, height);
        bool twoBytes = binary && maxval > 255;
        int samples = width * height * channels;
        if (binary)
        {
            int bytes = kind == 4 ? ((width + 7) / 8) * height : samples * (twoBytes ? 2 : 1);
            if (pos + (long)bytes > data.Length) throw new ImageDecodeException("truncated PNM pixel data");
        }

        for (int y = 0; y < height; y++)
        {
            for (int x = 0; x < width; x++)
            {
                int r, g, b;
                if (kind == 4)
                {
                    // PBM: 1 bit per pixel, 1 = black; rows are padded to whole bytes.
                    int bit = (data[pos + y * ((width + 7) / 8) + (x >> 3)] >> (7 - (x & 7))) & 1;
                    r = g = b = bit == 1 ? 0 : 255;
                }
                else
                {
                    if (binary)
                    {
                        int p = pos + ((y * width + x) * channels) * (twoBytes ? 2 : 1);
                        if (channels == 3)
                        {
                            r = ReadSample(data, p, twoBytes, maxval);
                            g = ReadSample(data, p + (twoBytes ? 2 : 1), twoBytes, maxval);
                            b = ReadSample(data, p + (twoBytes ? 4 : 2), twoBytes, maxval);
                        }
                        else r = g = b = ReadSample(data, p, twoBytes, maxval);
                    }
                    else
                    {
                        int sample;
                        (sample, pos) = NextToken(data, pos);
                        if (sample < 0) throw new ImageDecodeException("truncated PNM pixel data");
                        r = g = b = Scale(sample, maxval);
                        if (channels == 3)
                        {
                            (sample, pos) = NextToken(data, pos);
                            if (sample < 0) throw new ImageDecodeException("truncated PNM pixel data");
                            g = Scale(sample, maxval);
                            (sample, pos) = NextToken(data, pos);
                            if (sample < 0) throw new ImageDecodeException("truncated PNM pixel data");
                            b = Scale(sample, maxval);
                        }
                    }
                }
                image.SetPixel(x, y, (byte)r, (byte)g, (byte)b);
            }
        }
        return image;
    }

    /// <summary>Binary PPM (P6), maxval 255.</summary>
    public static byte[] EncodePpm(PixelBuffer image)
    {
        var header = Encoding.ASCII.GetBytes($"P6\n{image.Width} {image.Height}\n255\n");
        var ppm = new byte[header.Length + image.Rgb.Length];
        Array.Copy(header, ppm, header.Length);
        Array.Copy(image.Rgb, 0, ppm, header.Length, image.Rgb.Length);
        return ppm;
    }

    private static int ReadSample(byte[] data, int p, bool twoBytes, int maxval) =>
        Scale(twoBytes ? (data[p] << 8) | data[p + 1] : data[p], maxval);

    private static int Scale(int sample, int maxval) =>
        maxval == 255 ? Math.Clamp(sample, 0, 255) : sample * 255 / maxval;

    private static bool IsSpace(byte b) => b is (byte)' ' or (byte)'\t' or (byte)'\r' or (byte)'\n' or 0x0B or 0x0C;

    /// <summary>Next unsigned integer token, skipping whitespace and '#' comments; -1 when none is left.</summary>
    private static (int Value, int Position) NextToken(byte[] data, int pos)
    {
        while (pos < data.Length)
        {
            if (IsSpace(data[pos])) { pos++; continue; }
            if (data[pos] == (byte)'#')
            {
                while (pos < data.Length && data[pos] != (byte)'\n') pos++;
                continue;
            }
            break;
        }
        int start = pos;
        while (pos < data.Length && data[pos] is >= (byte)'0' and <= (byte)'9') pos++;
        if (pos == start) return (-1, pos);
        int value = 0;
        for (int i = start; i < pos; i++) value = value * 10 + (data[i] - (byte)'0');
        return (value, pos);
    }
}

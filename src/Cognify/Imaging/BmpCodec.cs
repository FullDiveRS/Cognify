namespace Cognify.Imaging;

/// <summary>
/// Windows Bitmap (BMP) codec: encodes 24-bit and decodes 24/32-bit
/// uncompressed bottom-up (and top-down) BMPs.
/// </summary>
public static class BmpCodec
{
    /// <summary>Encodes a buffer as a 24-bit uncompressed BMP.</summary>
    public static byte[] Encode(PixelBuffer image)
    {
        int stride = (image.Width * 3 + 3) & ~3; // rows padded to 4 bytes
        int dataSize = stride * image.Height;
        int fileSize = 54 + dataSize;
        var bmp = new byte[fileSize];

        // BITMAPFILEHEADER
        bmp[0] = (byte)'B';
        bmp[1] = (byte)'M';
        WriteInt(bmp, 2, fileSize);
        WriteInt(bmp, 10, 54);
        // BITMAPINFOHEADER
        WriteInt(bmp, 14, 40);
        WriteInt(bmp, 18, image.Width);
        WriteInt(bmp, 22, image.Height);
        bmp[26] = 1;                    // planes
        bmp[28] = 24;                   // bits per pixel
        WriteInt(bmp, 34, dataSize);

        for (int y = 0; y < image.Height; y++)
        {
            var srcRow = y * image.Width * 3;
            var dstRow = 54 + (image.Height - 1 - y) * stride;
            for (int x = 0; x < image.Width; x++)
            {
                var s = srcRow + x * 3;
                var d = dstRow + x * 3;
                bmp[d] = image.Rgb[s + 2];     // BGR order
                bmp[d + 1] = image.Rgb[s + 1];
                bmp[d + 2] = image.Rgb[s];
            }
        }
        return bmp;
    }

    /// <summary>Decodes an uncompressed BMP (1/4/8-bit palette, 24 or 32-bit; BITMAPCOREHEADER or BITMAPINFOHEADER and later) into RGB.</summary>
    public static PixelBuffer Decode(byte[] data)
    {
        if (data.Length < 26 || data[0] != (byte)'B' || data[1] != (byte)'M')
            throw new ImageDecodeException("not a BMP stream");
        int pixelOffset = ReadInt(data, 10);
        int headerSize = ReadInt(data, 14);
        int width, rawHeight, bpp, compression = 0, colorsUsed = 0, paletteOffset;
        bool core = headerSize == 12;
        if (core)
        {
            width = ReadU16(data, 18);
            rawHeight = ReadU16(data, 20);
            bpp = ReadU16(data, 24);
            paletteOffset = 26;
        }
        else
        {
            if (headerSize < 40) throw new ImageDecodeException($"unsupported BMP header size {headerSize}");
            width = ReadInt(data, 18);
            rawHeight = ReadInt(data, 22);
            bpp = ReadU16(data, 28);
            compression = ReadInt(data, 30);
            colorsUsed = ReadInt(data, 46);
            paletteOffset = 14 + headerSize;
        }
        bool topDown = !core && rawHeight < 0;
        int height = Math.Abs(rawHeight);
        if (width < 1 || height < 1)
            throw new ImageDecodeException("empty BMP");
        if (bpp is not (1 or 4 or 8 or 24 or 32))
            throw new ImageDecodeException($"unsupported BMP bit depth {bpp}");
        if (compression != 0)
            throw new ImageDecodeException($"unsupported BMP compression {compression} — only uncompressed (BI_RGB)");
        if (bpp < 24 && pixelOffset < paletteOffset)
            throw new ImageDecodeException("BMP palette overlaps its pixel data");

        // Colour table: BGRA quads (BITMAPINFOHEADER) or BGR triples (BITMAPCOREHEADER).
        byte[]? palette = null;
        if (bpp < 24)
        {
            int entrySize = core ? 3 : 4;
            int entries = colorsUsed > 0 ? colorsUsed : 1 << bpp;
            if (paletteOffset + (long)entries * entrySize > data.Length)
                throw new ImageDecodeException("truncated BMP colour table");
            palette = new byte[entries * 3];
            for (int i = 0; i < entries; i++)
            {
                palette[3 * i] = data[paletteOffset + i * entrySize + 2];
                palette[3 * i + 1] = data[paletteOffset + i * entrySize + 1];
                palette[3 * i + 2] = data[paletteOffset + i * entrySize];
            }
        }

        int stride = ((width * bpp + 31) / 32) * 4;
        var image = new PixelBuffer(width, height);
        for (int y = 0; y < height; y++)
        {
            int srcRow = pixelOffset + y * stride;
            if (srcRow + stride > data.Length)
                throw new ImageDecodeException("truncated BMP pixel data");
            int dstY = topDown ? y : height - 1 - y;
            for (int x = 0; x < width; x++)
            {
                byte r, g, b;
                if (bpp >= 24)
                {
                    int s = srcRow + x * (bpp / 8);
                    r = data[s + 2];
                    g = data[s + 1];
                    b = data[s];
                }
                else
                {
                    int index = bpp == 8 ? data[srcRow + x]
                        : (data[srcRow + x * bpp / 8] >> (8 - bpp - (x * bpp & 7))) & ((1 << bpp) - 1);
                    if (palette is null || index * 3 + 3 > palette.Length) throw new ImageDecodeException("BMP pixel outside its colour table");
                    r = palette[3 * index];
                    g = palette[3 * index + 1];
                    b = palette[3 * index + 2];
                }
                image.SetPixel(x, dstY, r, g, b);
            }
        }
        return image;
    }

    private static int ReadInt(byte[] b, int offset) =>
        b[offset] | (b[offset + 1] << 8) | (b[offset + 2] << 16) | (b[offset + 3] << 24);

    private static int ReadU16(byte[] b, int offset) => b[offset] | (b[offset + 1] << 8);

    private static void WriteInt(byte[] b, int offset, int value)
    {
        b[offset] = (byte)value;
        b[offset + 1] = (byte)(value >> 8);
        b[offset + 2] = (byte)(value >> 16);
        b[offset + 3] = (byte)(value >> 24);
    }
}

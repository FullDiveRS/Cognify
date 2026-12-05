using Cognify.Imaging;

namespace Cognify.Tests;

/// <summary>Codec compatibility checks: formats produced by other tools and our own encoders.</summary>
public class ImagingCompatibilityTests
{
    private static PixelBuffer Sample(int width = 97, int height = 61)
    {
        var image = new PixelBuffer(width, height);
        for (int y = 0; y < height; y++)
            for (int x = 0; x < width; x++)
                image.SetPixel(x, y, (byte)((x * 255 / (width - 1) + y) % 256), (byte)(y * 255 / (height - 1)), (byte)((x * 7 + y * 13) * 31 % 256));
        return image;
    }

    [Fact]
    public void Png_AdaptiveFiltering_NeverMakesTheFileLarger()
    {
        var image = Sample();
        byte[] adaptive = PngCodec.Encode(image, adaptive: true);
        byte[] plain = PngCodec.Encode(image, adaptive: false);
        Assert.True(adaptive.Length <= plain.Length, $"adaptive {adaptive.Length} bytes, plain {plain.Length} bytes");
        Assert.True(adaptive.Length < plain.Length / 4, $"adaptive {adaptive.Length} bytes should be far smaller than plain {plain.Length}");
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Png_EncodeDecode_RoundTripsExactly(bool adaptive)
    {
        var image = Sample();
        var decoded = PngCodec.Decode(PngCodec.Encode(image, adaptive));
        Assert.Equal(image.Width, decoded.Width);
        Assert.Equal(image.Height, decoded.Height);
        Assert.Equal(image.Rgb, decoded.Rgb);
    }

    [Fact]
    public void Pnm_DecodesAsciiAndSixteenBitSamples()
    {
        var ascii = PnmCodec.Decode("P3\n2 1\n255\n255 0 0 0 255 0\n"u8.ToArray());
        Assert.Equal(((byte)255, (byte)0, (byte)0), ascii.GetPixel(0, 0));
        Assert.Equal(((byte)0, (byte)255, (byte)0), ascii.GetPixel(1, 0));

        // Two 16-bit gray samples scaled by maxval: 65535 is white, 0x8000 is 32768*255/65535 = 127.
        var sixteen = PnmCodec.Decode("P5\n2 1\n65535\n"u8.ToArray().Concat(new byte[] { 0xFF, 0xFF, 0x80, 0x00 }).ToArray());
        Assert.Equal(((byte)255, (byte)255, (byte)255), sixteen.GetPixel(0, 0));
        Assert.Equal(((byte)127, (byte)127, (byte)127), sixteen.GetPixel(1, 0));
    }

    [Fact]
    public void Bmp_DecodesCoreHeaderWithPalette()
    {
        // BITMAPCOREHEADER (12 bytes), 2x1 at 1 bit per pixel, two BGR palette entries.
        var bytes = new List<byte>();
        bytes.AddRange("BM"u8);
        const int fileSize = 14 + 12 + 6 + 4;
        bytes.AddRange(BitConverter.GetBytes(fileSize));
        bytes.AddRange(new byte[4]); // reserved
        bytes.AddRange(BitConverter.GetBytes(14 + 12 + 6)); // pixel offset
        bytes.AddRange(BitConverter.GetBytes(12)); // header size
        bytes.AddRange(BitConverter.GetBytes((ushort)2));
        bytes.AddRange(BitConverter.GetBytes((ushort)1));
        bytes.AddRange(BitConverter.GetBytes((ushort)1)); // planes
        bytes.AddRange(BitConverter.GetBytes((ushort)1)); // bits per pixel
        bytes.AddRange(new byte[] { 0, 0, 255, 255, 0, 0 }); // palette: red, blue
        bytes.AddRange(new byte[] { 0x40, 0, 0, 0 }); // indices 0 and 1 in the top bits, padded to 4 bytes
        var image = BmpCodec.Decode(bytes.ToArray());
        Assert.Equal(2, image.Width);
        Assert.Equal(1, image.Height);
        Assert.Equal(((byte)255, (byte)0, (byte)0), image.GetPixel(0, 0));
        Assert.Equal(((byte)0, (byte)0, (byte)255), image.GetPixel(1, 0));
    }

    [Fact]
    public void ImageIO_RecognisesJpegAndMapsItsExtension()
    {
        byte[] jpeg = JpegCodec.Encode(Sample(16, 16), 85);
        Assert.True(JpegCodec.LooksLikeJpeg(jpeg));
        Assert.Equal(new byte[] { 0xFF, 0xD8, 0xFF }, jpeg.Take(3));
        Assert.True(ImageIO.IsSupported(jpeg));
        Assert.Equal(".jpg", ImageIO.ExtensionOf(ImageFormat.Jpeg));
        Assert.Equal(jpeg.Length, ImageIO.EncodeJpeg(Sample(16, 16), 85).Length);
    }

    [Theory]
    [InlineData(85)]
    [InlineData(50)]
    public void Jpeg_EncodeDecode_KeepsDimensionsAndStaysClose(int quality)
    {
        var image = Sample();
        byte[] jpeg = JpegCodec.Encode(image, quality);
        var decoded = JpegCodec.Decode(jpeg);
        Assert.Equal(image.Width, decoded.Width);
        Assert.Equal(image.Height, decoded.Height);
        long error = 0;
        for (int i = 0; i < image.Rgb.Length; i++) error += Math.Abs(image.Rgb[i] - decoded.Rgb[i]);
        double mean = (double)error / image.Rgb.Length;
        Assert.True(mean < 40, $"mean absolute error {mean:F1} at quality {quality}");
    }

    [Fact]
    public void CorruptInputs_AreRejectedWithAClearError()
    {
        Assert.Throws<ImageDecodeException>(() => ImageIO.Decode(new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A }.Concat(new byte[40]).ToArray()));
        byte[] jpeg = JpegCodec.Encode(Sample(32, 32), 80);
        Assert.Throws<ImageDecodeException>(() => ImageIO.Decode(jpeg.Take(jpeg.Length / 2).ToArray()));
        Assert.Throws<ImageDecodeException>(() => ImageIO.Decode(new byte[] { 1, 2, 3, 4, 5 }));
    }
}

using System.Text;

namespace Cognify.Imaging;

/// <summary>
/// Pure-C# JPEG codec. Decodes baseline and progressive Huffman-coded JPEGs
/// (gray, YCbCr with any chroma subsampling, restart markers, EXIF
/// orientation) and encodes baseline JPEGs with 4:2:0 chroma subsampling and
/// the standard Huffman tables. No native dependencies.
/// </summary>
public static class JpegCodec
{
    /// <summary>True when the bytes start with the JPEG SOI marker.</summary>
    public static bool LooksLikeJpeg(byte[] data) =>
        data.Length >= 4 && data[0] == 0xFF && data[1] == 0xD8;

    /// <summary>Decodes a JPEG into RGB.</summary>
    public static PixelBuffer Decode(byte[] data) => new Decoder(data).Decode();

    /// <summary>Encodes a buffer as a baseline JPEG (quality 1..100).</summary>
    public static byte[] Encode(PixelBuffer image, int quality = 85) => new Encoder(image, quality).Encode();

    /// <summary>Zigzag position k → natural (row-major) position.</summary>
    private static readonly int[] Zigzag =
    [
        0, 1, 8, 16, 9, 2, 3, 10,
        17, 24, 32, 25, 18, 11, 4, 5,
        12, 19, 26, 33, 40, 48, 41, 34,
        27, 20, 13, 6, 7, 14, 21, 28,
        35, 42, 49, 56, 57, 50, 43, 36,
        29, 22, 15, 23, 30, 37, 44, 51,
        58, 59, 52, 45, 38, 31, 39, 46,
        53, 60, 61, 54, 47, 55, 62, 63,
    ];

    /// <summary>C(u)/2 · cos((2x+1)uπ/16): the IDCT kernel, shared by both passes.</summary>
    private static readonly double[,] Kernel = BuildKernel();

    /// <summary>Builds the shared DCT kernel: C(u)/2 · cos((2x+1)uπ/16), with C(0) scaled by 1/√2.</summary>
    private static double[,] BuildKernel()
    {
        var k = new double[8, 8];
        for (int u = 0; u < 8; u++)
        {
            double c = u == 0 ? Math.Sqrt(0.5) : 1.0;
            for (int x = 0; x < 8; x++)
                k[u, x] = c / 2.0 * Math.Cos((2 * x + 1) * u * Math.PI / 16.0);
        }
        return k;
    }

    /// <summary>Inverse DCT of 64 dequantized coefficients (natural order) into 8x8 samples with level shift.</summary>
    private static void Idct(Span<short> coefficients, Span<byte> output)
    {
        Span<double> rows = stackalloc double[64];
        for (int v = 0; v < 8; v++)
            for (int x = 0; x < 8; x++)
            {
                double sum = 0;
                for (int u = 0; u < 8; u++)
                    sum += coefficients[v * 8 + u] * Kernel[u, x];
                rows[v * 8 + x] = sum;
            }
        for (int y = 0; y < 8; y++)
            for (int x = 0; x < 8; x++)
            {
                double sum = 0;
                for (int v = 0; v < 8; v++)
                    sum += rows[v * 8 + x] * Kernel[v, y];
                output[y * 8 + x] = (byte)Math.Clamp(sum + 128.0, 0.0, 255.0);
            }
    }

    /// <summary>Forward DCT of 8x8 level-shifted samples (natural order).</summary>
    private static void Fdct(Span<double> samples, Span<double> output)
    {
        Span<double> rows = stackalloc double[64];
        for (int y = 0; y < 8; y++)
            for (int u = 0; u < 8; u++)
            {
                double sum = 0;
                for (int x = 0; x < 8; x++)
                    sum += samples[y * 8 + x] * Kernel[u, x];
                rows[y * 8 + u] = sum;
            }
        for (int v = 0; v < 8; v++)
            for (int u = 0; u < 8; u++)
            {
                double sum = 0;
                for (int y = 0; y < 8; y++)
                    sum += rows[y * 8 + u] * Kernel[v, y];
                output[v * 8 + u] = sum;
            }
    }

    /// <summary>Huffman table in the JPEG Appendix F form: per-length code ranges.</summary>
    private sealed class Huffman
    {
        private readonly int[] _minCode = new int[17];
        private readonly int[] _maxCode = new int[17];
        private readonly int[] _valPtr = new int[17];
        private readonly byte[] _values;

        /// <summary>Sets the symbol values shared by every code-length range.</summary>
        private Huffman(byte[] values) => _values = values;

        /// <summary>
        /// Builds the decode ranges from a DHT segment: <paramref name="counts"/> holds the
        /// number of codes of each length 1..16 and <paramref name="values"/> the symbols in
        /// canonical order. Throws when the counts overflow a code length or the symbol list.
        /// </summary>
        public static Huffman Build(ReadOnlySpan<byte> counts, byte[] values)
        {
            var table = new Huffman(values);
            int code = 0, k = 0;
            for (int length = 1; length <= 16; length++)
            {
                int count = counts[length - 1];
                table._valPtr[length] = k;
                table._minCode[length] = code;
                code += count;
                k += count;
                table._maxCode[length] = count > 0 ? code - 1 : -1;
                if (code > 1 << length) throw new ImageDecodeException("corrupt JPEG: invalid Huffman table");
                code <<= 1;
            }
            if (k > values.Length) throw new ImageDecodeException("corrupt JPEG: Huffman table overruns its symbols");
            return table;
        }

        /// <summary>
        /// Decodes one symbol, extending the code one bit at a time until it falls inside a
        /// length's min/max range (16 bits maximum); throws on undecodable or out-of-range codes.
        /// </summary>
        public int Decode(BitReader bits)
        {
            int code = bits.ReadBit(), length = 1;
            while (code > _maxCode[length])
            {
                code = (code << 1) | bits.ReadBit();
                if (++length > 16) throw new ImageDecodeException("corrupt JPEG: undecodable Huffman code");
            }
            int index = _valPtr[length] + code - _minCode[length];
            if (index >= _values.Length) throw new ImageDecodeException("corrupt JPEG: Huffman symbol out of range");
            return _values[index];
        }
    }

    /// <summary>MSB-first bit reader over entropy-coded data: unstuffs FF00, stops at markers, pads zeros when truncated.</summary>
    private sealed class BitReader
    {
        private readonly byte[] _data;
        private int _position;
        private uint _buffer;
        private int _count;
        private bool _outOfData;
        /// <summary>Bits were requested after the entropy data ran out (the stream is truncated).</summary>
        public bool Truncated { get; private set; }

        /// <summary>Starts reading MSB-first at byte offset <paramref name="position"/> in the entropy-coded segment.</summary>
        public BitReader(byte[] data, int position)
        {
            _data = data;
            _position = position;
        }

        /// <summary>Returns the next bit, MSB of each byte first; past the end of the data it returns 0 and flags <see cref="Truncated"/>.</summary>
        public int ReadBit()
        {
            if (_count == 0) Fill();
            if (_count == 0)
            {
                // Past the end of the data: zeros keep decoding benign, but the caller is told.
                if (_outOfData) Truncated = true;
                return 0;
            }
            _count--;
            return (int)((_buffer >> _count) & 1);
        }

        /// <summary>Reads <paramref name="n"/> bits MSB-first as an unsigned integer (the JPEG "Receive" operation).</summary>
        public int Receive(int n)
        {
            int value = 0;
            for (int i = 0; i < n; i++) value = (value << 1) | ReadBit();
            return value;
        }

        /// <summary>Refills the 32-bit bit buffer from the stream, unstuffing FF00 and stopping at markers.</summary>
        private void Fill()
        {
            while (_count <= 24)
            {
                if (_position >= _data.Length) { _outOfData = true; return; }
                byte b = _data[_position];
                if (b == 0xFF)
                {
                    if (_position + 1 >= _data.Length) { _outOfData = true; return; }
                    byte next = _data[_position + 1];
                    if (next == 0x00)
                    {
                        _position += 2;
                        b = 0xFF;
                    }
                    else
                    {
                        // A marker (restart or end of scan): leave it for the caller.
                        return;
                    }
                }
                else _position++;
                _buffer = (_buffer << 8) | b;
                _count += 8;
            }
        }

        /// <summary>Restart interval boundary: drop padding bits and consume the RSTn marker.</summary>
        public void Reset()
        {
            _count = 0;
            if (_position + 1 < _data.Length && _data[_position] == 0xFF &&
                _data[_position + 1] is >= 0xD0 and <= 0xD7)
                _position += 2;
        }

        /// <summary>End of a scan: the reader stops at the next marker.</summary>
        public int Position => _position;
    }

    /// <summary>Extend a received value of <paramref name="n"/> bits to a signed coefficient.</summary>
    private static int Extend(int value, int n) =>
        value < (1 << (n - 1)) ? value - (1 << n) + 1 : value;

    // ==================================================================
    // Decoder
    // ==================================================================

    /// <summary>One color component (channel) of the frame, kept at its own subsampled resolution.</summary>
    private sealed class Component
    {
        /// <summary>Component identifier from the SOF/SOS segments (1 = Y, 2 = Cb, 3 = Cr).</summary>
        public int Id;
        /// <summary>Horizontal and vertical sampling factors (1..4), relative to the largest component.</summary>
        public int H = 1, V = 1;
        /// <summary>Index of this component's quantization table among the decoder's four DQT slots.</summary>
        public int QuantId;
        /// <summary>DC and AC Huffman table selectors assigned by the scan header (0..3).</summary>
        public int DcTable, AcTable;
        /// <summary>Size of the coefficient block grid allocated for this component (whole MCUs when interleaved).</summary>
        public int BlocksX, BlocksY;
        /// <summary>Decoded, still quantized coefficients — 64 per block in natural (row-major) order.</summary>
        public short[] Coefs = Array.Empty<short>();
        /// <summary>Spatial samples of the component plane, filled by the IDCT pass after all scans.</summary>
        public byte[] Plane = Array.Empty<byte>();
        /// <summary>Width of the component's sample plane in pixels (already scaled by its sampling factor).</summary>
        public int PlaneWidth;
        /// <summary>DC predictor carried from block to block; reset at every restart interval and scan.</summary>
        public int Pred;
    }

    /// <summary>Marker-level parser and entropy decoder for one JPEG stream.</summary>
    private sealed class Decoder
    {
        private const int SOI = 0xD8, EOI = 0xD9, SOF0 = 0xC0, SOF1 = 0xC1, SOF2 = 0xC2, DHT = 0xC4, DQT = 0xDB, DRI = 0xDD, SOS = 0xDA, APP1 = 0xE1, APP14 = 0xEE;

        private readonly byte[] _data;
        private int _position;
        private readonly Huffman?[] _dcTables = new Huffman[4];
        private readonly Huffman?[] _acTables = new Huffman[4];
        private readonly short[][] _quant = new short[4][];
        private readonly List<Component> _components = new();
        private int _width, _height, _hMax = 1, _vMax = 1, _mcusX, _mcusY;
        private int _restartInterval;
        private bool _progressive;
        private bool _scanSeen;
        private int _orientation = 1;
        private bool _adobe;
        private int _adobeTransform;

        // Current scan parameters.
        private Component[] _scanComponents = Array.Empty<Component>();
        private int _spectralStart, _spectralEnd, _successiveHigh, _successiveLow;
        private int _eobRun;
        private BitReader _bits = null!;

        /// <summary>Checks the SOI signature and keeps the stream for decoding.</summary>
        public Decoder(byte[] data)
        {
            if (!LooksLikeJpeg(data)) throw new ImageDecodeException("not a JPEG stream");
            _data = data;
        }

        /// <summary>
        /// Walks the marker segments (SOF, DQT, DHT, DRI, EXIF, Adobe, SOS), decodes every
        /// scan, then dequantizes, inverse-transforms and color-converts into an RGB
        /// <see cref="PixelBuffer"/>. Throws <see cref="ImageDecodeException"/> on unsupported
        /// or corrupt streams.
        /// </summary>
        public PixelBuffer Decode()
        {
            _position = 2;
            while (_position + 1 < _data.Length)
            {
                int marker = ReadMarker();
                if (marker < 0) break;
                if (marker == EOI) break;
                if (marker == SOI || marker == 0x01 || marker is >= 0xD0 and <= 0xD7) continue;

                if (_position + 2 > _data.Length) throw new ImageDecodeException("truncated JPEG marker");
                int length = ReadU16() - 2;
                _position += 2;
                if (length < 0 || _position + length > _data.Length)
                    throw new ImageDecodeException($"truncated JPEG segment (marker 0x{marker:X2} at offset {_position - 2}, length {length + 2}, file size {_data.Length})");

                bool consumed = false; // set when a parser already advanced past the segment
                switch (marker)
                {
                    case SOF0:
                    case SOF1:
                    case SOF2:
                        ParseFrame(length, marker == SOF2);
                        break;
                    case 0xC3 or 0xC5 or 0xC6 or 0xC7 or 0xC9 or 0xCA or 0xCB or 0xCD or 0xCE or 0xCF:
                        throw new ImageDecodeException($"JPEG SOF marker 0x{marker:X2} (lossless, hierarchical or arithmetic coding) is not supported");
                    case DHT:
                        ParseHuffmanTables(length);
                        consumed = true;
                        break;
                    case DQT:
                        ParseQuantTables(length);
                        consumed = true;
                        break;
                    case DRI:
                        if (length >= 2) _restartInterval = ReadU16();
                        break;
                    case APP1:
                        ParseExif(length);
                        break;
                    case APP14:
                        if (length >= 12 && _data[_position] == (byte)'A' && _data[_position + 1] == (byte)'d' &&
                            _data[_position + 2] == (byte)'o' && _data[_position + 3] == (byte)'b' && _data[_position + 4] == (byte)'e')
                        {
                            _adobe = true;
                            _adobeTransform = _data[_position + 11];
                        }
                        break;
                    case SOS:
                        ParseScan(length);
                        DecodeScan();
                        continue; // DecodeScan already positioned us at the next marker
                }
                if (!consumed) _position += length;
            }

            if (!_scanSeen || _components.Count == 0)
                throw new ImageDecodeException("JPEG without image data");
            return Colorize();
        }

        /// <summary>Reads a marker (FF xx, skipping fill bytes); -1 when no marker is left.</summary>
        private int ReadMarker()
        {
            while (_position < _data.Length && _data[_position] != 0xFF) _position++;
            while (_position + 1 < _data.Length && _data[_position + 1] == 0xFF) _position++;
            if (_position + 1 >= _data.Length) return -1;
            int marker = _data[_position + 1];
            _position += 2;
            return marker;
        }

        /// <summary>Reads the big-endian 16-bit value at the cursor (segment lengths and header fields).</summary>
        private int ReadU16() => (_data[_position] << 8) | _data[_position + 1];

        /// <summary>
        /// Parses an SOF0/1/2 segment: 8-bit precision only, gray (1) or YCbCr (3) components,
        /// sampling factors 1..4 and a 100-megapixel size limit. Sizes each component's block
        /// grid so every block of an interleaved scan has a home.
        /// </summary>
        /// <param name="length">Segment payload length in bytes, excluding the two length bytes.</param>
        /// <param name="progressive">True for SOF2 (progressive DCT), false for baseline SOF0/SOF1.</param>
        private void ParseFrame(int length, bool progressive)
        {
            if (_components.Count > 0) throw new ImageDecodeException("JPEG with several frames is not supported");
            if (length < 6) throw new ImageDecodeException("short SOF segment");
            int precision = _data[_position];
            _height = (_data[_position + 1] << 8) | _data[_position + 2];
            _width = (_data[_position + 3] << 8) | _data[_position + 4];
            int count = _data[_position + 5];
            if (precision != 8) throw new ImageDecodeException($"unsupported JPEG precision {precision} (only 8-bit)");
            if (_width <= 0 || _height <= 0) throw new ImageDecodeException("JPEG without dimensions");
            if (count is not (1 or 3)) throw new ImageDecodeException($"{count}-component JPEG is not supported (gray and YCbCr only)");
            if ((long)_width * _height > 100_000_000) throw new ImageDecodeException($"JPEG too large ({_width}x{_height})");

            _progressive = progressive;
            for (int i = 0; i < count; i++)
            {
                int p = _position + 6 + i * 3;
                if (p + 2 >= _data.Length) throw new ImageDecodeException("truncated SOF segment");
                var component = new Component
                {
                    Id = _data[p],
                    H = _data[p + 1] >> 4,
                    V = _data[p + 1] & 15,
                    QuantId = _data[p + 2],
                };
                if (component.H < 1 || component.H > 4 || component.V < 1 || component.V > 4)
                    throw new ImageDecodeException("invalid JPEG sampling factors");
                _components.Add(component);
                _hMax = Math.Max(_hMax, component.H);
                _vMax = Math.Max(_vMax, component.V);
            }

            _mcusX = (_width + 8 * _hMax - 1) / (8 * _hMax);
            _mcusY = (_height + 8 * _vMax - 1) / (8 * _vMax);
            foreach (var component in _components)
            {
                component.PlaneWidth = (_width * component.H + _hMax - 1) / _hMax;
                int planeHeight = (_height * component.V + _vMax - 1) / _vMax;
                // Block grid: whole MCUs when interleaved so every block has a home.
                component.BlocksX = count == 1
                    ? (component.PlaneWidth + 7) / 8
                    : _mcusX * component.H;
                component.BlocksY = count == 1
                    ? (planeHeight + 7) / 8
                    : _mcusY * component.V;
                component.Coefs = new short[component.BlocksX * component.BlocksY * 64];
            }
        }

        /// <summary>
        /// Parses a DHT segment — for each table a class/id byte, 16 per-length counts and
        /// the symbol values — into the decoder's DC or AC slots (ids 0..3).
        /// </summary>
        /// <param name="length">Segment payload length in bytes, excluding the two length bytes.</param>
        private void ParseHuffmanTables(int length)
        {
            int end = _position + length;
            while (_position + 17 <= end && _position + 17 <= _data.Length)
            {
                int info = _data[_position++];
                var counts = _data.AsSpan(_position, 16);
                _position += 16;
                int total = 0;
                foreach (var c in counts) total += c;
                if (total > 256 || _position + total > _data.Length)
                    throw new ImageDecodeException("corrupt JPEG: Huffman table too long");
                var values = _data.AsSpan(_position, total).ToArray();
                _position += total;
                var table = Huffman.Build(counts, values);
                int index = info & 15;
                if (index > 3) throw new ImageDecodeException("corrupt JPEG: Huffman table id");
                if ((info & 0x10) != 0) _acTables[index] = table;
                else _dcTables[index] = table;
            }
        }

        /// <summary>
        /// Parses a DQT segment into the four quantization-table slots: 8- or 16-bit entries
        /// in zigzag order, with zero entries clamped to 1 so division never fails.
        /// </summary>
        /// <param name="length">Segment payload length in bytes, excluding the two length bytes.</param>
        private void ParseQuantTables(int length)
        {
            int end = _position + length;
            while (_position < end && _position < _data.Length)
            {
                int info = _data[_position++];
                int id = info & 15;
                int unit = (info & 0x10) != 0 ? 2 : 1;
                if (id > 3 || _position + 64 * unit > _data.Length)
                    throw new ImageDecodeException("corrupt JPEG: quantization table");
                var table = new short[64];
                for (int i = 0; i < 64; i++)
                {
                    table[i] = unit == 2
                        ? (short)((_data[_position + 2 * i] << 8) | _data[_position + 2 * i + 1])
                        : _data[_position + i];
                    if (table[i] == 0) table[i] = 1;
                }
                _position += 64 * unit;
                _quant[id] = table;
            }
        }

        /// <summary>
        /// Looks for tag 0x0112 (orientation, values 1..8) in an APP1 EXIF/TIFF block and
        /// records it so Colorize can rotate the output; non-EXIF APP1 segments are ignored.
        /// </summary>
        /// <param name="length">Segment payload length in bytes, excluding the two length bytes.</param>
        private void ParseExif(int length)
        {
            const int exifHeader = 6;
            if (length < exifHeader + 8 || _data[_position] != (byte)'E' || _data[_position + 1] != (byte)'x' ||
                _data[_position + 2] != (byte)'i' || _data[_position + 3] != (byte)'f')
                return;
            int tiff = _position + exifHeader;
            bool little = _data[tiff] == (byte)'I' && _data[tiff + 1] == (byte)'I';
            if (!little && !(_data[tiff] == (byte)'M' && _data[tiff + 1] == (byte)'M')) return;
            int U16(int p) => little ? _data[p] | (_data[p + 1] << 8) : (_data[p] << 8) | _data[p + 1];
            int U32(int p) => little
                ? _data[p] | (_data[p + 1] << 8) | (_data[p + 2] << 16) | (_data[p + 3] << 24)
                : (_data[p] << 24) | (_data[p + 1] << 16) | (_data[p + 2] << 8) | _data[p + 3];

            int ifd = tiff + U32(tiff + 4);
            if (ifd + 2 > _data.Length) return;
            int entries = U16(ifd);
            for (int i = 0; i < entries; i++)
            {
                int entry = ifd + 2 + i * 12;
                if (entry + 12 > _data.Length) break;
                if (U16(entry) == 0x0112 && U16(entry + 2) == 3 && U32(entry + 4) == 1)
                {
                    int orientation = U16(entry + 8);
                    if (orientation is >= 1 and <= 8) _orientation = orientation;
                }
            }
        }

        /// <summary>
        /// Parses SOS: maps each scan component to its DC/AC tables and reads the spectral
        /// selection (Ss..Se) and successive-approximation bits (Ah/Al) that define a
        /// progressive scan, then starts the bit reader at the entropy-coded data.
        /// </summary>
        /// <param name="length">Segment payload length in bytes, excluding the two length bytes.</param>
        private void ParseScan(int length)
        {
            if (_components.Count == 0) throw new ImageDecodeException("JPEG scan before frame header");
            if (length < 4) throw new ImageDecodeException("short SOS segment");
            int count = _data[_position];
            if (count < 1 || count > _components.Count) throw new ImageDecodeException("corrupt JPEG: scan component count");
            _scanComponents = new Component[count];
            for (int i = 0; i < count; i++)
            {
                int p = _position + 1 + i * 2;
                if (p + 1 >= _data.Length) throw new ImageDecodeException("truncated SOS segment");
                int id = _data[p];
                var component = _components.FirstOrDefault(c => c.Id == id)
                    ?? throw new ImageDecodeException("JPEG scan names an unknown component");
                component.DcTable = _data[p + 1] >> 4;
                component.AcTable = _data[p + 1] & 15;
                if (component.DcTable > 3 || component.AcTable > 3) throw new ImageDecodeException("corrupt JPEG: table selector");
                _scanComponents[i] = component;
            }
            int p0 = _position + 1 + count * 2;
            _spectralStart = _data[p0];
            _spectralEnd = _data[p0 + 1];
            _successiveHigh = _data[p0 + 2] >> 4;
            _successiveLow = _data[p0 + 2] & 15;
            if (_progressive && (_spectralStart > _spectralEnd || _spectralEnd > 63 ||
                                 _successiveHigh > 13 || _successiveLow > 13 || _successiveHigh + _successiveLow > 15))
                throw new ImageDecodeException("corrupt JPEG: progressive scan parameters");
            _position += length;
            _bits = new BitReader(_data, _position);
            _eobRun = 0;
            foreach (var component in _components) component.Pred = 0;
        }

        /// <summary>
        /// Huffman-decodes a whole scan into the components' coefficient blocks — block by
        /// block for single-component scans, MCU by MCU when interleaved — honoring restart
        /// intervals. Throws if the entropy data ends before the last block.
        /// </summary>
        private void DecodeScan()
        {
            foreach (var component in _scanComponents)
            {
                if (_quant[component.QuantId] is null) throw new ImageDecodeException("JPEG scan without a quantization table");
                if (_dcTables[component.DcTable] is null) throw new ImageDecodeException("JPEG scan without a DC Huffman table");
                if (_spectralEnd > 0 && _acTables[component.AcTable] is null) throw new ImageDecodeException("JPEG scan without an AC Huffman table");
            }

            int total;
            if (_scanComponents.Length == 1)
            {
                var component = _scanComponents[0];
                total = component.BlocksX * component.BlocksY;
                for (int i = 0; i < total; i++)
                {
                    if (DueForRestart(i)) Restart();
                    DecodeBlock(component, i % component.BlocksX, i / component.BlocksX);
                }
            }
            else
            {
                total = _mcusX * _mcusY;
                for (int i = 0; i < total; i++)
                {
                    if (DueForRestart(i)) Restart();
                    int mx = i % _mcusX, my = i / _mcusX;
                    foreach (var component in _scanComponents)
                        for (int v = 0; v < component.V; v++)
                            for (int h = 0; h < component.H; h++)
                                DecodeBlock(component, mx * component.H + h, my * component.V + v);
                }
            }
            if (_bits.Truncated)
                throw new ImageDecodeException("truncated JPEG: the scan data ends before its last block");
            _position = _bits.Position;
            _scanSeen = true;
        }

        /// <summary>True when block/MCU <paramref name="index"/> lands on a restart interval boundary (DRI defined and nonzero).</summary>
        private bool DueForRestart(int index) => _restartInterval > 0 && index > 0 && index % _restartInterval == 0;

        /// <summary>Clears the bit buffer at a restart marker and resets the DC predictors and EOB run.</summary>
        private void Restart()
        {
            _bits.Reset();
            _eobRun = 0;
            foreach (var component in _components) component.Pred = 0;
        }

        /// <summary>
        /// Decodes one 8x8 block of a component: the DC term (or progressive DC refinement)
        /// when the scan covers Ss = 0, then first-order or successive AC refinement for
        /// the selected spectral range.
        /// </summary>
        /// <param name="blockX">Block column within the component's block grid.</param>
        /// <param name="blockY">Block row within the component's block grid.</param>
        private void DecodeBlock(Component component, int blockX, int blockY)
        {
            var block = new Span<short>(component.Coefs, (blockY * component.BlocksX + blockX) * 64, 64);

            // DC part (every scan that starts at Ss = 0). A progressive DC scan
            // stops at Se = 0; a baseline scan continues with the AC coefficients.
            if (_spectralStart == 0)
            {
                if (_successiveHigh == 0)
                {
                    int bits = _dcTables[component.DcTable]!.Decode(_bits);
                    int difference = bits == 0 ? 0 : Extend(_bits.Receive(bits), bits);
                    component.Pred += difference;
                    block[0] = (short)(component.Pred << _successiveLow);
                }
                else if (_bits.ReadBit() != 0 && (block[0] & (1 << _successiveLow)) == 0)
                    block[0] += (short)(block[0] >= 0 ? 1 << _successiveLow : -(1 << _successiveLow));
                if (_spectralEnd == 0) return;
            }

            if (_successiveHigh == 0) DecodeAcFirst(component, block);
            else DecodeAcRefine(component, block);
        }

        /// <summary>
        /// Baseline / progressive first AC pass: run-length and magnitude pairs from the AC
        /// table place coefficients into the block, with ZRL (sixteen zeros) and EOB-run
        /// handling; placed values are shifted left by Al for successive approximation.
        /// </summary>
        private void DecodeAcFirst(Component component, Span<short> block)
        {
            if (_eobRun > 0)
            {
                _eobRun--;
                return;
            }
            var table = _acTables[component.AcTable]!;
            int k = Math.Max(_spectralStart, 1); // a baseline scan has Ss = 0 but its AC run starts at coefficient 1
            while (k <= _spectralEnd)
            {
                int rs = table.Decode(_bits);
                int run = rs >> 4, size = rs & 15;
                if (size == 0)
                {
                    if (run == 15)
                    {
                        k += 16; // ZRL: sixteen zeros
                        continue;
                    }
                    int extra = run > 0 ? _bits.Receive(run) : 0;
                    _eobRun = (1 << run) + extra - 1; // the current block is done; the run covers the next ones
                    return;
                }
                k += run;
                if (k > 63) throw new ImageDecodeException("corrupt JPEG: AC coefficient index");
                block[Zigzag[k]] = (short)(Extend(_bits.Receive(size), size) << _successiveLow);
                k++;
            }
        }

        /// <summary>
        /// Progressive AC refinement pass: correction bits sharpen already-nonzero
        /// coefficients and may promote still-zero ones by ±2^Al; EOB runs skip whole
        /// coefficient ranges without per-symbol codes.
        /// </summary>
        private void DecodeAcRefine(Component component, Span<short> block)
        {
            int p1 = 1 << _successiveLow, m1 = -1 << _successiveLow;
            var table = _acTables[component.AcTable]!;
            int k = Math.Max(_spectralStart, 1);

            if (_eobRun == 0)
            {
                while (k <= _spectralEnd)
                {
                    int rs = table.Decode(_bits);
                    int run = rs >> 4, size = rs & 15;
                    int newValue = 0;
                    if (size != 0)
                    {
                        if (size != 1) throw new ImageDecodeException("corrupt JPEG: refinement coefficient size");
                        newValue = _bits.ReadBit() != 0 ? p1 : m1;
                    }
                    else if (run != 15)
                    {
                        int extra = run > 0 ? _bits.Receive(run) : 0;
                        _eobRun = (1 << run) + extra; // decremented below, after the correction bits
                        break; // the rest of the block only carries correction bits
                    }
                    // else ZRL: skip sixteen zeros

                    // Advance over already-nonzero coefficients (reading their
                    // correction bits) and the still-zero ones up to the target.
                    while (k <= _spectralEnd)
                    {
                        ref short coefficient = ref block[Zigzag[k]];
                        if (coefficient != 0)
                        {
                            if (_bits.ReadBit() != 0 && (coefficient & p1) == 0)
                                coefficient += (short)(coefficient >= 0 ? p1 : m1);
                        }
                        else if (--run < 0)
                            break;
                        k++;
                    }
                    if (newValue != 0)
                    {
                        if (k > _spectralEnd) throw new ImageDecodeException("corrupt JPEG: AC coefficient index");
                        block[Zigzag[k]] = (short)newValue;
                    }
                    k++;
                }
            }

            if (_eobRun > 0)
            {
                for (; k <= _spectralEnd; k++)
                {
                    ref short coefficient = ref block[Zigzag[k]];
                    if (coefficient != 0 && _bits.ReadBit() != 0 && (coefficient & p1) == 0)
                        coefficient += (short)(coefficient >= 0 ? p1 : m1);
                }
                _eobRun--;
            }
        }

        /// <summary>Runs the IDCT over every block and converts the components to RGB.</summary>
        private PixelBuffer Colorize()
        {
            foreach (var component in _components)
            {
                int stride = component.BlocksX * 8;
                component.Plane = new byte[stride * component.BlocksY * 8];
                var block = new short[64];
                var samples = new byte[64];
                var quant = _quant[component.QuantId]!;
                for (int b = 0; b < component.BlocksX * component.BlocksY; b++)
                {
                    Array.Copy(component.Coefs, b * 64, block, 0, 64);
                    for (int i = 0; i < 64; i++) block[Zigzag[i]] = (short)(block[Zigzag[i]] * quant[i]);
                    Idct(block, samples);
                    int bx = b % component.BlocksX, by = b / component.BlocksX;
                    for (int y = 0; y < 8; y++)
                        Array.Copy(samples, y * 8, component.Plane, (by * 8 + y) * stride + bx * 8, 8);
                }
            }

            bool rotated = _orientation is >= 5 and <= 8;
            int outWidth = rotated ? _height : _width;
            int outHeight = rotated ? _width : _height;
            var image = new PixelBuffer(outWidth, outHeight);
            bool gray = _components.Count == 1;

            // Bring every component to full resolution (the luma plane too, if a
            // stream samples it below another component).
            var planes = new byte[_components.Count][];
            var strides = new int[_components.Count];
            for (int i = 0; i < _components.Count; i++)
            {
                var component = _components[i];
                int stride = component.BlocksX * 8;
                int height = (_height * component.V + _vMax - 1) / _vMax;
                if (component.H == _hMax && component.V == _vMax)
                {
                    planes[i] = component.Plane;
                    strides[i] = stride;
                }
                else
                {
                    planes[i] = Upsample(component.Plane, stride, component.PlaneWidth, height, _hMax / component.H, _vMax / component.V);
                    strides[i] = component.PlaneWidth * (_hMax / component.H);
                }
            }
            byte[] yPlane = planes[0];
            byte[] cbPlane = gray ? yPlane : planes[1];
            byte[] crPlane = gray ? yPlane : planes[2];
            int yStride = strides[0], cbStride = gray ? yStride : strides[1], crStride = gray ? yStride : strides[2];
            // 3 components: YCbCr unless an Adobe marker says they are already RGB.
            bool ycbcr = !gray && !(_adobe && _adobeTransform == 0);

            byte[] rgb = image.Rgb;
            for (int y = 0; y < outHeight; y++)
            {
                for (int x = 0; x < outWidth; x++)
                {
                    // EXIF orientation: where the output pixel comes from in the stored image.
                    int u = _orientation switch
                    {
                        2 => _width - 1 - x,
                        3 => _width - 1 - x,
                        4 => x,
                        5 => y,
                        6 => y,
                        7 => _width - 1 - y,
                        8 => _width - 1 - y,
                        _ => x,
                    };
                    int v = _orientation switch
                    {
                        2 => y,
                        3 => _height - 1 - y,
                        4 => _height - 1 - y,
                        5 => x,
                        6 => _height - 1 - x,
                        7 => _height - 1 - x,
                        8 => x,
                        _ => y,
                    };

                    int luma = yPlane[v * yStride + u];
                    int r, g, b;
                    if (gray)
                    {
                        r = g = b = luma;
                    }
                    else
                    {
                        int c1 = cbPlane[v * cbStride + u];
                        int c2 = crPlane[v * crStride + u];
                        if (!ycbcr)
                        {
                            r = c1;
                            g = c2;
                            b = luma;
                        }
                        else
                        {
                            c1 -= 128;
                            c2 -= 128;
                            // Fixed-point BT.601 conversion (the constants libjpeg uses).
                            r = Math.Clamp(luma + ((91881 * c2 + 32768) >> 16), 0, 255);
                            g = Math.Clamp(luma - ((22554 * c1 + 46802 * c2) + 32768 >> 16), 0, 255);
                            b = Math.Clamp(luma + ((116130 * c1 + 32768) >> 16), 0, 255);
                        }
                    }
                    int o = (y * outWidth + x) * 3;
                    rgb[o] = (byte)r;
                    rgb[o + 1] = (byte)g;
                    rgb[o + 2] = (byte)b;
                }
            }
            return image;
        }

        /// <summary>
        /// Expands a component plane to full resolution. Horizontal and 2x2 halving use the
        /// triangle filter (weights 3/4 and 1/4) that libjpeg-based viewers apply, so chroma
        /// edges look the same as in other tools; other ratios replicate samples.
        /// </summary>
        private static byte[] Upsample(byte[] plane, int stride, int width, int height, int hx, int vy)
        {
            int outWidth = width * hx, outHeight = height * vy;
            var result = new byte[outWidth * outHeight];
            if (hx == 2 && vy == 1)
            {
                for (int y = 0; y < height; y++)
                {
                    int src = y * stride, dst = y * outWidth;
                    for (int x = 0; x < width; x++)
                    {
                        int c = plane[src + x];
                        int left = plane[src + Math.Max(0, x - 1)];
                        int right = plane[src + Math.Min(width - 1, x + 1)];
                        result[dst + 2 * x] = (byte)((3 * c + left + 1) >> 2);
                        result[dst + 2 * x + 1] = (byte)((3 * c + right + 2) >> 2);
                    }
                }
            }
            else if (hx == 2 && vy == 2)
            {
                // Vertical pass first (3/4 near row + 1/4 far row), then the horizontal pass
                // over the column sums: effective weights 9/16, 3/16, 3/16 and 1/16.
                var sums = new int[width];
                for (int y = 0; y < height; y++)
                {
                    for (int half = 0; half < 2; half++)
                    {
                        int far = (half == 0 ? Math.Max(0, y - 1) : Math.Min(height - 1, y + 1)) * stride;
                        for (int x = 0; x < width; x++) sums[x] = 3 * plane[y * stride + x] + plane[far + x];
                        int dst = (2 * y + half) * outWidth;
                        for (int x = 0; x < width; x++)
                        {
                            int last = sums[Math.Max(0, x - 1)], next = sums[Math.Min(width - 1, x + 1)];
                            result[dst + 2 * x] = (byte)((3 * sums[x] + last + 8) >> 4);
                            result[dst + 2 * x + 1] = (byte)((3 * sums[x] + next + 7) >> 4);
                        }
                    }
                }
            }
            else
            {
                for (int y = 0; y < outHeight; y++)
                {
                    int src = (y / vy) * stride, dst = y * outWidth;
                    for (int x = 0; x < outWidth; x++) result[dst + x] = plane[src + x / hx];
                }
            }
            return result;
        }
    }

    // ==================================================================
    // Encoder (baseline, 4:2:0)
    // ==================================================================

    /// <summary>Baseline JPEG encoder: 4:2:0 chroma subsampling, standard Huffman tables and JFIF framing.</summary>
    private sealed class Encoder
    {
        private const int DcLuma = 0, AcLuma = 0, DcChroma = 1, AcChroma = 1;

        private static readonly byte[] DcLumaBits = [0, 1, 5, 1, 1, 1, 1, 1, 1, 0, 0, 0, 0, 0, 0, 0];
        private static readonly byte[] DcLumaValues = [0, 1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11];
        private static readonly byte[] DcChromaBits = [0, 3, 1, 1, 1, 1, 1, 1, 1, 1, 1, 0, 0, 0, 0, 0];
        private static readonly byte[] DcChromaValues = [0, 1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11];
        private static readonly byte[] AcLumaBits = [0, 2, 1, 3, 3, 2, 4, 3, 5, 5, 4, 4, 0, 0, 1, 0x7d];
        private static readonly byte[] AcLumaValues =
        [
            0x01, 0x02, 0x03, 0x00, 0x04, 0x11, 0x05, 0x12, 0x21, 0x31, 0x41, 0x06, 0x13, 0x51, 0x61, 0x07,
            0x22, 0x71, 0x14, 0x32, 0x81, 0x91, 0xa1, 0x08, 0x23, 0x42, 0xb1, 0xc1, 0x15, 0x52, 0xd1, 0xf0,
            0x24, 0x33, 0x62, 0x72, 0x82, 0x09, 0x0a, 0x16, 0x17, 0x18, 0x19, 0x1a, 0x25, 0x26, 0x27, 0x28,
            0x29, 0x2a, 0x34, 0x35, 0x36, 0x37, 0x38, 0x39, 0x3a, 0x43, 0x44, 0x45, 0x46, 0x47, 0x48, 0x49,
            0x4a, 0x53, 0x54, 0x55, 0x56, 0x57, 0x58, 0x59, 0x5a, 0x63, 0x64, 0x65, 0x66, 0x67, 0x68, 0x69,
            0x6a, 0x73, 0x74, 0x75, 0x76, 0x77, 0x78, 0x79, 0x7a, 0x83, 0x84, 0x85, 0x86, 0x87, 0x88, 0x89,
            0x8a, 0x92, 0x93, 0x94, 0x95, 0x96, 0x97, 0x98, 0x99, 0x9a, 0xa2, 0xa3, 0xa4, 0xa5, 0xa6, 0xa7,
            0xa8, 0xa9, 0xaa, 0xb2, 0xb3, 0xb4, 0xb5, 0xb6, 0xb7, 0xb8, 0xb9, 0xba, 0xc2, 0xc3, 0xc4, 0xc5,
            0xc6, 0xc7, 0xc8, 0xc9, 0xca, 0xd2, 0xd3, 0xd4, 0xd5, 0xd6, 0xd7, 0xd8, 0xd9, 0xda, 0xe1, 0xe2,
            0xe3, 0xe4, 0xe5, 0xe6, 0xe7, 0xe8, 0xe9, 0xea, 0xf1, 0xf2, 0xf3, 0xf4, 0xf5, 0xf6, 0xf7, 0xf8,
            0xf9, 0xfa,
        ];
        private static readonly byte[] AcChromaBits = [0, 2, 1, 2, 4, 4, 3, 4, 7, 5, 4, 4, 0, 1, 2, 0x77];
        private static readonly byte[] AcChromaValues =
        [
            0x00, 0x01, 0x02, 0x03, 0x11, 0x04, 0x05, 0x21, 0x31, 0x06, 0x12, 0x41, 0x51, 0x07, 0x61, 0x71,
            0x13, 0x22, 0x32, 0x81, 0x08, 0x14, 0x42, 0x91, 0xa1, 0xb1, 0xc1, 0x09, 0x23, 0x33, 0x52, 0xf0,
            0x15, 0x62, 0x72, 0xd1, 0x0a, 0x16, 0x24, 0x34, 0xe1, 0x25, 0xf1, 0x17, 0x18, 0x19, 0x1a, 0x26,
            0x27, 0x28, 0x29, 0x2a, 0x35, 0x36, 0x37, 0x38, 0x39, 0x3a, 0x43, 0x44, 0x45, 0x46, 0x47, 0x48,
            0x49, 0x4a, 0x53, 0x54, 0x55, 0x56, 0x57, 0x58, 0x59, 0x5a, 0x63, 0x64, 0x65, 0x66, 0x67, 0x68,
            0x69, 0x6a, 0x73, 0x74, 0x75, 0x76, 0x77, 0x78, 0x79, 0x7a, 0x82, 0x83, 0x84, 0x85, 0x86, 0x87,
            0x88, 0x89, 0x8a, 0x92, 0x93, 0x94, 0x95, 0x96, 0x97, 0x98, 0x99, 0x9a, 0xa2, 0xa3, 0xa4, 0xa5,
            0xa6, 0xa7, 0xa8, 0xa9, 0xaa, 0xb2, 0xb3, 0xb4, 0xb5, 0xb6, 0xb7, 0xb8, 0xb9, 0xba, 0xc2, 0xc3,
            0xc4, 0xc5, 0xc6, 0xc7, 0xc8, 0xc9, 0xca, 0xd2, 0xd3, 0xd4, 0xd5, 0xd6, 0xd7, 0xd8, 0xd9, 0xda,
            0xe2, 0xe3, 0xe4, 0xe5, 0xe6, 0xe7, 0xe8, 0xe9, 0xea, 0xf2, 0xf3, 0xf4, 0xf5, 0xf6, 0xf7, 0xf8,
            0xf9, 0xfa,
        ];

        private static readonly int[] LumaQuant =
        [
            16, 11, 10, 16, 24, 40, 51, 61,
            12, 12, 14, 19, 26, 58, 60, 55,
            14, 13, 16, 24, 40, 57, 69, 56,
            14, 17, 22, 29, 51, 87, 80, 62,
            18, 22, 37, 56, 68, 109, 103, 77,
            24, 35, 55, 64, 81, 104, 113, 92,
            49, 64, 78, 87, 103, 121, 120, 101,
            72, 92, 95, 98, 112, 100, 103, 99,
        ];

        private static readonly int[] ChromaQuant =
        [
            17, 18, 24, 47, 99, 99, 99, 99,
            18, 21, 26, 66, 99, 99, 99, 99,
            24, 26, 56, 99, 99, 99, 99, 99,
            47, 66, 99, 99, 99, 99, 99, 99,
            99, 99, 99, 99, 99, 99, 99, 99,
            99, 99, 99, 99, 99, 99, 99, 99,
            99, 99, 99, 99, 99, 99, 99, 99,
            99, 99, 99, 99, 99, 99, 99, 99,
        ];

        private readonly PixelBuffer _image;
        private readonly int _quality;
        private readonly HuffmanCodes _dcLuma = new(DcLumaBits, DcLumaValues);
        private readonly HuffmanCodes _acLuma = new(AcLumaBits, AcLumaValues);
        private readonly HuffmanCodes _dcChroma = new(DcChromaBits, DcChromaValues);
        private readonly HuffmanCodes _acChroma = new(AcChromaBits, AcChromaValues);

        /// <summary>Saves the image and clamps the requested quality to 1..100.</summary>
        public Encoder(PixelBuffer image, int quality)
        {
            _image = image;
            _quality = Math.Clamp(quality, 1, 100);
        }

        /// <summary>
        /// Scales a base quantization table by the quality setting (the libjpeg formula:
        /// steep below 50, linear above), clamping every entry to 1..255.
        /// </summary>
        private int[] ScaleQuant(int[] table)
        {
            int scale = _quality < 50 ? 5000 / _quality : 200 - _quality * 2;
            var result = new int[64];
            for (int i = 0; i < 64; i++)
                result[i] = Math.Clamp((table[i] * scale + 50) / 100, 1, 255);
            return result;
        }

        /// <summary>
        /// Converts RGB to 4:2:0 YCbCr planes (2x2-averaged chroma, edge-replicated padding),
        /// writes the SOI/JFIF/DQT/SOF/DHT/SOS segments, DCT-encodes every MCU with DC
        /// prediction, and appends EOI.
        /// </summary>
        public byte[] Encode()
        {
            int width = _image.Width, height = _image.Height;
            int mcusX = (width + 15) / 16, mcusY = (height + 15) / 16;
            int lumaStride = mcusX * 16;
            int chromaStride = mcusX * 8;
            var luma = new double[lumaStride * mcusY * 16];
            var cb = new double[chromaStride * mcusY * 8];
            var cr = new double[chromaStride * mcusY * 8];

            // RGB → YCbCr with the chroma averaged over 2x2 blocks (4:2:0).
            var chromaCounts = new int[chromaStride * mcusY * 8];
            for (int y = 0; y < height; y++)
            {
                for (int x = 0; x < width; x++)
                {
                    var (r, g, b) = _image.GetPixel(x, y);
                    luma[y * lumaStride + x] = 0.299 * r + 0.587 * g + 0.114 * b - 128.0;
                    int chromaIndex = (y / 2) * chromaStride + x / 2;
                    cb[chromaIndex] += -0.168736 * r - 0.331264 * g + 0.5 * b;
                    cr[chromaIndex] += 0.5 * r - 0.418688 * g - 0.081312 * b;
                    chromaCounts[chromaIndex]++;
                }
            }
            for (int i = 0; i < cb.Length; i++)
            {
                if (chromaCounts[i] == 0) chromaCounts[i] = 1;
                cb[i] /= chromaCounts[i];
                cr[i] /= chromaCounts[i];
            }

            // Edge replication for the padding blocks of the last MCU row/column.
            int chromaRows = (height + 1) / 2, chromaCols = (width + 1) / 2;
            for (int y = 0; y < height; y++)
                for (int x = width; x < lumaStride; x++)
                    luma[y * lumaStride + x] = luma[y * lumaStride + width - 1];
            for (int y = height; y < mcusY * 16; y++)
                Array.Copy(luma, (height - 1) * lumaStride, luma, y * lumaStride, lumaStride);
            foreach (var plane in new[] { cb, cr })
            {
                for (int y = 0; y < chromaRows; y++)
                    for (int x = chromaCols; x < chromaStride; x++)
                        plane[y * chromaStride + x] = plane[y * chromaStride + chromaCols - 1];
                for (int y = chromaRows; y < mcusY * 8; y++)
                    Array.Copy(plane, (chromaRows - 1) * chromaStride, plane, y * chromaStride, chromaStride);
            }

            int[] lumaQuant = ScaleQuant(LumaQuant);
            int[] chromaQuant = ScaleQuant(ChromaQuant);
            var output = new List<byte>(width * height / 4 + 1024);
            var bits = new BitWriter(output);

            output.AddRange(new byte[] { 0xFF, 0xD8 }); // SOI
            WriteApp0(output);
            WriteDqt(output, lumaQuant, chromaQuant);
            WriteSof(output, width, height);
            WriteDht(output, 0x00, DcLumaBits, DcLumaValues);
            WriteDht(output, 0x10, AcLumaBits, AcLumaValues);
            WriteDht(output, 0x01, DcChromaBits, DcChromaValues);
            WriteDht(output, 0x11, AcChromaBits, AcChromaValues);
            output.AddRange(new byte[] { 0xFF, 0xDA, 0x00, 0x0C, 0x03, 0x01, 0x00, 0x02, 0x11, 0x03, 0x11, 0x00, 0x3F, 0x00 });

            int lumaDc = 0, cbDc = 0, crDc = 0;
            var samples = new double[64];
            var coefficients = new double[64];
            var quantized = new int[64];
            for (int my = 0; my < mcusY; my++)
            {
                for (int mx = 0; mx < mcusX; mx++)
                {
                    for (int v = 0; v < 2; v++)
                        for (int h = 0; h < 2; h++)
                        {
                            Load(luma, (my * 16 + v * 8) * lumaStride + mx * 16 + h * 8, lumaStride, samples);
                            lumaDc = EncodeBlock(bits, samples, coefficients, quantized, lumaQuant, lumaDc, _dcLuma, _acLuma);
                        }
                    Load(cb, (my * 8) * chromaStride + mx * 8, chromaStride, samples);
                    cbDc = EncodeBlock(bits, samples, coefficients, quantized, chromaQuant, cbDc, _dcChroma, _acChroma);
                    Load(cr, (my * 8) * chromaStride + mx * 8, chromaStride, samples);
                    crDc = EncodeBlock(bits, samples, coefficients, quantized, chromaQuant, crDc, _dcChroma, _acChroma);
                }
            }
            bits.Flush();
            output.AddRange(new byte[] { 0xFF, 0xD9 }); // EOI
            return output.ToArray();
        }

        /// <summary>Copies the 8x8 sample block starting at plane offset <paramref name="offset"/> into <paramref name="samples"/>.</summary>
        /// <param name="stride">Plane row stride in samples.</param>
        private static void Load(double[] plane, int offset, int stride, Span<double> samples)
        {
            for (int y = 0; y < 8; y++)
                for (int x = 0; x < 8; x++)
                    samples[y * 8 + x] = plane[offset + y * stride + x];
        }

        /// <summary>
        /// Forward-DCTs one 8x8 block, quantizes against <paramref name="quant"/>, and emits
        /// the DC difference and AC run-length symbols on <paramref name="bits"/>.
        /// </summary>
        /// <param name="previousDc">Quantized DC term of the previous block in the same component (DC prediction).</param>
        /// <returns>The block's quantized DC term, for the next block's prediction.</returns>
        private static int EncodeBlock(BitWriter bits, Span<double> samples, Span<double> coefficients, Span<int> quantized,
            int[] quant, int previousDc, HuffmanCodes dc, HuffmanCodes ac)
        {
            Fdct(samples, coefficients);
            for (int i = 0; i < 64; i++)
                quantized[i] = Math.Clamp((int)Math.Round(coefficients[i] / quant[i]), -1023, 1023);

            int difference = quantized[0] - previousDc;
            int size = Category(difference);
            bits.Write(dc.Code(size), dc.Length(size));
            if (size > 0) bits.Write(difference < 0 ? difference - 1 : difference, size);

            int run = 0;
            for (int k = 1; k < 64; k++)
            {
                int value = quantized[Zigzag[k]];
                if (value == 0)
                {
                    run++;
                    continue;
                }
                while (run >= 16)
                {
                    bits.Write(ac.Code(0xF0), ac.Length(0xF0)); // ZRL
                    run -= 16;
                }
                size = Category(value);
                bits.Write(ac.Code((run << 4) | size), ac.Length((run << 4) | size));
                bits.Write(value < 0 ? value - 1 : value, size);
                run = 0;
            }
            if (run > 0) bits.Write(ac.Code(0x00), ac.Length(0x00)); // EOB
            return quantized[0];
        }

        /// <summary>Bit length of a nonzero value (the JPEG "size" category).</summary>
        private static int Category(int value)
        {
            int magnitude = Math.Abs(value), size = 0;
            while (magnitude > 0)
            {
                magnitude >>= 1;
                size++;
            }
            return size;
        }

        /// <summary>Writes the APP0 JFIF header: version 1.01, no density units, square pixel aspect.</summary>
        private static void WriteApp0(List<byte> output)
        {
            output.AddRange(new byte[]
            {
                0xFF, 0xE0, 0x00, 0x10, (byte)'J', (byte)'F', (byte)'I', (byte)'F', 0x00,
                0x01, 0x01, 0x00, 0x00, 0x01, 0x00, 0x01, 0x00, 0x00,
            });
        }

        /// <summary>Writes the DQT segment: luma table 0 and chroma table 1, 8-bit entries in zigzag order.</summary>
        private static void WriteDqt(List<byte> output, int[] lumaQuant, int[] chromaQuant)
        {
            output.AddRange(new byte[] { 0xFF, 0xDB, 0x00, 0x84, 0x00 });
            for (int i = 0; i < 64; i++) output.Add((byte)lumaQuant[Zigzag[i]]);
            output.Add(0x01);
            for (int i = 0; i < 64; i++) output.Add((byte)chromaQuant[Zigzag[i]]);
        }

        /// <summary>Writes the SOF0 frame header: 8-bit precision, 3 components, luma sampled 2x2 (4:2:0).</summary>
        private static void WriteSof(List<byte> output, int width, int height)
        {
            output.AddRange(new byte[]
            {
                0xFF, 0xC0, 0x00, 0x11, 0x08, (byte)(height >> 8), (byte)height,
                (byte)(width >> 8), (byte)width, 0x03,
                0x01, 0x22, 0x00, // Y: 2x2 sampling, quant table 0
                0x02, 0x11, 0x01, // Cb: 1x1, quant table 1
                0x03, 0x11, 0x01, // Cr: 1x1, quant table 1
            });
        }

        /// <summary>Writes one DHT segment from its 16 per-length counts and symbol values.</summary>
        /// <param name="info">Class/id byte, e.g. 0x00 DC-luma, 0x10 AC-luma, 0x01 DC-chroma, 0x11 AC-chroma.</param>
        private static void WriteDht(List<byte> output, int info, byte[] bits, byte[] values)
        {
            output.AddRange(new byte[] { 0xFF, 0xC4, (byte)((19 + values.Length) >> 8), (byte)(19 + values.Length), (byte)info });
            output.AddRange(bits);
            output.AddRange(values);
        }

        /// <summary>Canonical Huffman codes for the encoder: code and length per symbol.</summary>
        private sealed class HuffmanCodes
        {
            private readonly int[] _codes = new int[256];
            private readonly byte[] _lengths = new byte[256];

            /// <summary>Builds the canonical code table from the standard-table counts and symbol values.</summary>
            public HuffmanCodes(byte[] bits, byte[] values)
            {
                int code = 0, k = 0;
                for (int length = 1; length <= 16; length++)
                {
                    for (int i = 0; i < bits[length - 1]; i++, k++)
                    {
                        _codes[values[k]] = code;
                        _lengths[values[k]] = (byte)length;
                        code++;
                    }
                    code <<= 1;
                }
            }

            /// <summary>Huffman code word for a symbol.</summary>
            public int Code(int symbol) => _codes[symbol];
            /// <summary>Bit length of that symbol's code word.</summary>
            public int Length(int symbol) => _lengths[symbol];
        }

        /// <summary>MSB-first bit writer with FF00 byte stuffing.</summary>
        private sealed class BitWriter
        {
            private readonly List<byte> _output;
            private uint _buffer;
            private int _count;

            /// <summary>Appends to the caller's byte list; 0xFF bytes are byte-stuffed as they are emitted.</summary>
            public BitWriter(List<byte> output) => _output = output;

            /// <summary>Appends the low <paramref name="length"/> bits of <paramref name="value"/>, MSB first.</summary>
            public void Write(int value, int length)
            {
                _buffer = (_buffer << length) | (uint)(value & ((1 << length) - 1));
                _count += length;
                while (_count >= 8)
                {
                    _count -= 8;
                    byte b = (byte)(_buffer >> _count);
                    _output.Add(b);
                    if (b == 0xFF) _output.Add(0x00);
                }
            }

            /// <summary>Pads the final partial byte with 1-bits so trailing data cannot be misread as a marker.</summary>
            public void Flush()
            {
                if (_count > 0) Write(0x7F, 8 - _count); // pad with ones
            }
        }
    }
}

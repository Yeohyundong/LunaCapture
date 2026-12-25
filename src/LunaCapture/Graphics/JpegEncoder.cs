namespace LunaCapture.Graphics;

/// <summary>
/// 의존성 없는 JPG 인코더(baseline, 4:4:4). GDI+의 JPG는 색 정보를 절반으로 줄여
/// 화면 캡처의 색 글자가 번지므로 색 해상도를 그대로 유지해 직접 저장한다.
/// JPG에는 투명도가 없어 투명한 부분은 흰색 위에 합친다.
/// </summary>
internal static class JpegEncoder
{
    public const int MaxSide = 65535;

    static readonly byte[] ZigZag =
    [
        0, 1, 8, 16, 9, 2, 3, 10, 17, 24, 32, 25, 18, 11, 4, 5, 12, 19, 26, 33, 40, 48, 41, 34, 27, 20, 13, 6, 7, 14, 21, 28,
        35, 42, 49, 56, 57, 50, 43, 36, 29, 22, 15, 23, 30, 37, 44, 51, 58, 59, 52, 45, 38, 31, 39, 46, 53, 60, 61, 54, 47, 55, 62, 63,
    ];

    // 아래 표는 모두 JPEG 표준(ITU-T T.81) 부속서 K의 권장값이다.
    static readonly byte[] LumaQuant =
    [
        16, 11, 10, 16, 24, 40, 51, 61, 12, 12, 14, 19, 26, 58, 60, 55, 14, 13, 16, 24, 40, 57, 69, 56, 14, 17, 22, 29, 51, 87, 80, 62,
        18, 22, 37, 56, 68, 109, 103, 77, 24, 35, 55, 64, 81, 104, 113, 92, 49, 64, 78, 87, 103, 121, 120, 101, 72, 92, 95, 98, 112, 100, 103, 99,
    ];
    static readonly byte[] ChromaQuant =
    [
        17, 18, 24, 47, 99, 99, 99, 99, 18, 21, 26, 66, 99, 99, 99, 99, 24, 26, 56, 99, 99, 99, 99, 99, 47, 66, 99, 99, 99, 99, 99, 99,
        99, 99, 99, 99, 99, 99, 99, 99, 99, 99, 99, 99, 99, 99, 99, 99, 99, 99, 99, 99, 99, 99, 99, 99, 99, 99, 99, 99, 99, 99, 99, 99,
    ];

    sealed class Huffman
    {
        public readonly byte[] Counts, Symbols;
        public readonly ushort[] Codes = new ushort[256];
        public readonly byte[] Lengths = new byte[256];

        public Huffman(byte[] counts, byte[] symbols)
        {
            (Counts, Symbols) = (counts, symbols);
            int code = 0, k = 0;
            for (int length = 1; length <= 16; length++, code <<= 1)
                for (int i = 0; i < counts[length - 1]; i++, k++)
                    (Codes[symbols[k]], Lengths[symbols[k]]) = ((ushort)code++, (byte)length);
        }
    }

    static readonly byte[] DcSymbols = [0, 1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11];
    static readonly Huffman LumaDc = new([0, 1, 5, 1, 1, 1, 1, 1, 1, 0, 0, 0, 0, 0, 0, 0], DcSymbols);
    static readonly Huffman ChromaDc = new([0, 3, 1, 1, 1, 1, 1, 1, 1, 1, 1, 0, 0, 0, 0, 0], DcSymbols);
    static readonly Huffman LumaAc = new([0, 2, 1, 3, 3, 2, 4, 3, 5, 5, 4, 4, 0, 0, 1, 0x7D], Convert.FromHexString(
        "01020300041105122131410613516107227114328191A1082342B1C11552D1F02433627282090A161718191A25262728292A3435363738393A" +
        "434445464748494A535455565758595A636465666768696A737475767778797A838485868788898A92939495969798999AA2A3A4A5A6A7A8A9AA" +
        "B2B3B4B5B6B7B8B9BAC2C3C4C5C6C7C8C9CAD2D3D4D5D6D7D8D9DAE1E2E3E4E5E6E7E8E9EAF1F2F3F4F5F6F7F8F9FA"));
    static readonly Huffman ChromaAc = new([0, 2, 1, 2, 4, 4, 3, 4, 7, 5, 4, 4, 0, 1, 2, 0x77], Convert.FromHexString(
        "000102031104052131061241510761711322328108144291A1B1C109233352F0156272D10A162434E125F11718191A262728292A35363738393A" +
        "434445464748494A535455565758595A636465666768696A737475767778797A82838485868788898A92939495969798999AA2A3A4A5A6A7A8A9AA" +
        "B2B3B4B5B6B7B8B9BAC2C3C4C5C6C7C8C9CAD2D3D4D5D6D7D8D9DAE2E3E4E5E6E7E8E9EAF2F3F4F5F6F7F8F9FA"));

    static readonly float[] Cosine = BuildCosine();

    static float[] BuildCosine()
    {
        var table = new float[64]; // [주파수 * 8 + 위치]
        for (int u = 0; u < 8; u++)
            for (int x = 0; x < 8; x++)
                table[u * 8 + x] = (float)(Math.Cos((2 * x + 1) * u * Math.PI / 16) * (u == 0 ? Math.Sqrt(0.125) : 0.5));
        return table;
    }

    public static void Write(PixelImage img, Stream output, int quality = 92)
    {
        if (img.Width > MaxSide || img.Height > MaxSide)
            throw new IOException(T($"JPG는 한 변이 {MaxSide}픽셀을 넘을 수 없어요. PNG로 저장해 주세요.", $"JPG images can't be larger than {MaxSide} pixels per side. Save as PNG instead."));
        int scale = quality < 50 ? 5000 / quality : 200 - quality * 2;
        int[] luma = Scale(LumaQuant, scale), chroma = Scale(ChromaQuant, scale);

        output.Write([0xFF, 0xD8]);
        Segment(output, 0xE0, [(byte)'J', (byte)'F', (byte)'I', (byte)'F', 0, 1, 1, 0, 0, 1, 0, 1, 0, 0]);
        Segment(output, 0xDB, [0, .. ZigZag.Select(i => (byte)luma[i]), 1, .. ZigZag.Select(i => (byte)chroma[i])]);
        Segment(output, 0xC0, [8, (byte)(img.Height >> 8), (byte)img.Height, (byte)(img.Width >> 8), (byte)img.Width,
            3, 1, 0x11, 0, 2, 0x11, 1, 3, 0x11, 1]);
        Segment(output, 0xC4, [0x00, .. LumaDc.Counts, .. LumaDc.Symbols, 0x10, .. LumaAc.Counts, .. LumaAc.Symbols,
            0x01, .. ChromaDc.Counts, .. ChromaDc.Symbols, 0x11, .. ChromaAc.Counts, .. ChromaAc.Symbols]);
        Segment(output, 0xDA, [3, 1, 0x00, 2, 0x11, 3, 0x11, 0, 63, 0]);

        var bits = new BitWriter(output);
        float[] y = new float[64], cb = new float[64], cr = new float[64], work = new float[64];
        var levels = new int[64];
        int dcY = 0, dcCb = 0, dcCr = 0;
        for (int top = 0; top < img.Height; top += 8)
            for (int left = 0; left < img.Width; left += 8)
            {
                ReadBlock(img, left, top, y, cb, cr);
                dcY = Block(bits, y, work, levels, luma, LumaDc, LumaAc, dcY);
                dcCb = Block(bits, cb, work, levels, chroma, ChromaDc, ChromaAc, dcCb);
                dcCr = Block(bits, cr, work, levels, chroma, ChromaDc, ChromaAc, dcCr);
            }
        bits.Finish();
        output.Write([0xFF, 0xD9]);
    }

    static int[] Scale(byte[] table, int scale) =>
        table.Select(q => Math.Clamp((q * scale + 50) / 100, 1, 255)).ToArray();

    static void Segment(Stream s, byte marker, byte[] data)
    {
        int length = data.Length + 2;
        s.Write([0xFF, marker, (byte)(length >> 8), (byte)length]);
        s.Write(data);
    }

    // 8로 나누어떨어지지 않는 가장자리는 마지막 픽셀을 이어서 채운다.
    static void ReadBlock(PixelImage img, int left, int top, float[] y, float[] cb, float[] cr)
    {
        var src = img.Bgra;
        for (int row = 0, i = 0; row < 8; row++)
        {
            int line = Math.Min(top + row, img.Height - 1) * img.Stride;
            for (int col = 0; col < 8; col++, i++)
            {
                int o = line + Math.Min(left + col, img.Width - 1) * 4, a = src[o + 3];
                float b = src[o], g = src[o + 1], r = src[o + 2];
                if (a != 255)
                {
                    float white = 255 - a, alpha = a / 255f;
                    b = b * alpha + white;
                    g = g * alpha + white;
                    r = r * alpha + white;
                }
                y[i] = 0.299f * r + 0.587f * g + 0.114f * b - 128;
                cb[i] = -0.168736f * r - 0.331264f * g + 0.5f * b;
                cr[i] = 0.5f * r - 0.418688f * g - 0.081312f * b;
            }
        }
    }

    static int Block(BitWriter bits, float[] block, float[] work, int[] levels, int[] quant, Huffman dc, Huffman ac, int previous)
    {
        Transform(block, work); // 가로
        Transform(work, block); // 세로
        for (int i = 0; i < 64; i++)
        {
            int at = ZigZag[i];
            levels[i] = (int)MathF.Round(block[at] / quant[at]);
        }

        int diff = levels[0] - previous, size = Size(diff);
        bits.Put(dc.Codes[size], dc.Lengths[size]);
        bits.Value(diff, size);

        int last = 63;
        while (last > 0 && levels[last] == 0) last--;
        for (int i = 1, run = 0; i <= last; i++)
        {
            if (levels[i] == 0) { run++; continue; }
            for (; run > 15; run -= 16) bits.Put(ac.Codes[0xF0], ac.Lengths[0xF0]);
            size = Size(levels[i]);
            int symbol = run << 4 | size;
            bits.Put(ac.Codes[symbol], ac.Lengths[symbol]);
            bits.Value(levels[i], size);
            run = 0;
        }
        if (last < 63) bits.Put(ac.Codes[0], ac.Lengths[0]);
        return levels[0];
    }

    /// <summary>각 행을 변환하면서 행과 열을 바꿔 쓴다. 두 번 부르면 2차원 변환이 원래 방향으로 끝난다.</summary>
    static void Transform(float[] from, float[] to)
    {
        for (int row = 0; row < 8; row++)
        {
            var line = from.AsSpan(row * 8, 8);
            for (int u = 0; u < 8; u++)
            {
                var c = Cosine.AsSpan(u * 8, 8);
                to[u * 8 + row] = line[0] * c[0] + line[1] * c[1] + line[2] * c[2] + line[3] * c[3] +
                    line[4] * c[4] + line[5] * c[5] + line[6] * c[6] + line[7] * c[7];
            }
        }
    }

    static int Size(int value) => 32 - System.Numerics.BitOperations.LeadingZeroCount((uint)Math.Abs(value));

    sealed class BitWriter(Stream output)
    {
        readonly byte[] _buffer = new byte[1 << 16];
        int _count, _held;
        uint _bits;

        public void Value(int value, int size)
        {
            if (size > 0) Put((uint)(value < 0 ? value + (1 << size) - 1 : value), size);
        }

        public void Put(uint value, int length)
        {
            _bits = _bits << length | value; // 남은 비트는 항상 8개 미만이고 length는 16 이하
            _held += length;
            while (_held >= 8)
            {
                _held -= 8;
                byte b = (byte)(_bits >> _held);
                Add(b);
                if (b == 0xFF) Add(0); // 마커와 구분
            }
        }

        void Add(byte b)
        {
            if (_count == _buffer.Length) Flush();
            _buffer[_count++] = b;
        }

        void Flush()
        {
            output.Write(_buffer, 0, _count);
            _count = 0;
        }

        public void Finish()
        {
            if (_held > 0) Put((1u << 8 - _held) - 1, 8 - _held);
            Flush();
        }
    }
}

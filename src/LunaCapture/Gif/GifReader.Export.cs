using System.Buffers.Binary;

namespace LunaCapture.Gif;

internal readonly record struct GifCrop(int X, int Y, int Width, int Height);

internal sealed unsafe partial class GifReader
{
    // 미리보기 스레드를 멈춘 뒤 호출한다. 중간부터 자르면 첫 장은 앞선 프레임까지 합성한 화면이 필요하다.
    public void SaveSelection(string path, int first, int last, GifCrop crop, ReadOnlySpan<uint> canvas)
    {
        if (first < 0 || last < first || last >= Frames.Count ||
            (first > 0 && (DecodedIndex != first || canvas.Length != checked(Width * Height))))
            throw new ArgumentException(T("저장할 GIF 구간을 확인하세요.", "Check the GIF range to save."));
        bool cropped = crop != default;
        if (cropped && (crop.X < 0 || crop.Y < 0 || crop.Width <= 0 || crop.Height <= 0 ||
            crop.X > Width - crop.Width || crop.Y > Height - crop.Height))
            throw new ArgumentException(T("크롭 영역을 확인하세요.", "Check the crop area."));

        string temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            using (var output = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None, 65536))
            {
                var header = Bytes(0, HeaderEnd).ToArray();
                if (cropped)
                {
                    Put16(header, 6, crop.Width);
                    Put16(header, 8, crop.Height);
                }
                output.Write(header);
                if (first > 0)
                {
                    WriteFirst(output, Frames[first].DelayCs, crop, canvas);
                    first++;
                }
                if (first <= last)
                {
                    if (cropped) WriteCrop(output, first, last, crop);
                    else output.Write(Bytes(Frames[first].Start, Frames[last].End));
                }
                output.WriteByte(0x3B);
            }
            DetachSource();
            File.Move(temp, path, overwrite: true);
        }
        finally
        {
            try { File.Delete(temp); } catch (IOException) { }
        }
    }

    void WriteFirst(Stream output, int delay, GifCrop crop, ReadOnlySpan<uint> canvas)
    {
        if (crop != default)
        {
            var pixels = new uint[checked(crop.Width * crop.Height)];
            for (int row = 0; row < crop.Height; row++)
                canvas.Slice((crop.Y + row) * Width + crop.X, crop.Width)
                    .CopyTo(pixels.AsSpan(row * crop.Width));
            canvas = pixels;
        }
        else crop = new(0, 0, Width, Height);
        var encoder = new FrameEncoder();
        fixed (uint* src = canvas) encoder.Encode(src, null, crop.Width, crop.Height);
        Control(output, delay, false, 0);
        encoder.Output.WriteTo(output);
    }

    // 녹화 GIF는 바뀐 사각형만 기록한다. 교집합의 색상 인덱스와 투명색을 유지해 재양자화를 피한다.
    void WriteCrop(Stream output, int first, int last, GifCrop crop)
    {
        var lzw = new LzwEncoder();
        byte[] pixels = new byte[checked(crop.Width * crop.Height)];
        Span<byte> descriptor = stackalloc byte[10];
        Span<byte> palette = stackalloc byte[768];
        for (int i = first; i <= last; i++)
        {
            var f = Frames[i];
            if (f.Disposal > 1 || f.PaletteOffset < 0)
                throw new InvalidDataException(T("이 GIF는 크롭을 지원하지 않습니다.", "Cropping isn't supported for this GIF."));
            int left = Math.Max(crop.X, f.X), top = Math.Max(crop.Y, f.Y);
            int w = Math.Min(crop.X + crop.Width, f.X + f.W) - left;
            int h = Math.Min(crop.Y + crop.Height, f.Y + f.H) - top;
            if (w <= 0 || h <= 0)
            {
                // 영역 밖에서만 바뀐 프레임도 표시 시간을 유지한다.
                left = crop.X;
                top = crop.Y;
                w = h = 1;
                pixels[0] = 0;
                Control(output, f.DelayCs, true, 0);
            }
            else
            {
                int n = checked(f.W * f.H);
                if (_indices.Length < n) _indices = new byte[n];
                if (DecodeLzw(f, _indices, n) != n) throw new InvalidDataException(T("GIF 프레임이 손상되었습니다.", "A GIF frame is damaged."));
                for (int row = 0; row < f.H; row++)
                {
                    int dy = f.Y + (f.Interlaced ? InterlacedRow(row, f.H) : row) - top;
                    if (dy >= 0 && dy < h)
                        _indices.AsSpan(row * f.W + left - f.X, w).CopyTo(pixels.AsSpan(dy * w, w));
                }
                Control(output, f.DelayCs, f.Transparent, f.TransparentIndex);
            }
            descriptor[0] = 0x2C;
            Put16(descriptor, 1, left - crop.X);
            Put16(descriptor, 3, top - crop.Y);
            Put16(descriptor, 5, w);
            Put16(descriptor, 7, h);
            descriptor[9] = 0x87;
            output.Write(descriptor);
            palette.Clear();
            Bytes(f.PaletteOffset, f.PaletteOffset + 3 * f.PaletteSize).CopyTo(palette);
            output.Write(palette);
            lzw.Encode(output, pixels.AsSpan(0, w * h));
        }
    }

    static void Put16(Span<byte> bytes, int offset, int value) =>
        BinaryPrimitives.WriteUInt16LittleEndian(bytes[offset..], checked((ushort)value));

    static void Control(Stream stream, int delay, bool transparent, byte index) =>
        stream.Write([0x21, 0xF9, 4, (byte)(transparent ? 5 : 4), (byte)delay, (byte)(delay >> 8), index, 0]);
}

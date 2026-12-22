using System.Runtime.InteropServices;
using LunaCapture.Graphics;

namespace LunaCapture.Editor;

internal readonly record struct CanvasSpec(bool New, int Width, int Height, int Left, int Top, uint Color)
{
    public bool Resize { get; init; }
    public bool Flatten { get; init; }
    public static bool Fits(int width, int height) =>
        width is > 0 and <= 32767 && height is > 0 and <= 32767 && (long)width * height <= ObjectTransfer.MaxImagePixels;

    public PixelImage Build(PixelImage? source)
    {
        if (!Fits(Width, Height) || New != (source == null) || Left < 0 || Top < 0 ||
            Left > Width - (source?.Width ?? 0) || Top > Height - (source?.Height ?? 0))
            throw new ArgumentOutOfRangeException(nameof(Width));

        var result = new PixelImage(Width, Height);
        if (Color != 0) MemoryMarshal.Cast<byte, uint>(result.Bgra.AsSpan()).Fill(Color);
        if (source != null)
            for (int y = 0; y < source.Height; y++)
                Buffer.BlockCopy(source.Bgra, y * source.Stride, result.Bgra,
                    (Top + y) * result.Stride + Left * 4, source.Stride);
        return result;
    }
}

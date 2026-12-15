using System.Runtime.InteropServices;

namespace LunaCapture.Interop;

/// <summary>내장 이모지를 필요할 때만 디코딩한다. GDI+ 이미지가 살아 있는 동안 원본 스트림도 유지한다.</summary>
internal static unsafe partial class EmbeddedPng
{
    [LibraryImport("shlwapi.dll")] private static partial nint SHCreateMemStream(byte* data, uint length);
    [LibraryImport("gdiplus.dll")] private static partial int GdipLoadImageFromStream(nint stream, nint* image);
    [LibraryImport("gdiplus.dll")] private static partial int GdipDrawImageRect(nint graphics, nint image, float x, float y, float width, float height);
    [LibraryImport("gdiplus.dll")] private static partial int GdipSetInterpolationMode(nint graphics, int mode);

    // 화면에 표시되는 두 페이지 정도만 보관한다.
    const int Limit = 128;
    static readonly Dictionary<int, (nint Image, nint Stream)> Cache = new();
    static readonly Queue<int> Order = new();

    static void DropOldest()
    {
        if (!Cache.Remove(Order.Dequeue(), out var entry)) return;
        GdiPlus.GdipDisposeImage(entry.Image);
        Marshal.Release(entry.Stream);
    }

    public static void Clear()
    {
        lock (Cache)
            while (Order.Count != 0) DropOldest();
    }

    public static bool Draw(Gfx g, int code, float cx, float cy, float size)
    {
        lock (Cache)
        {
            if (!Cache.TryGetValue(code, out var entry))
            {
                using var png = typeof(EmbeddedPng).Assembly.GetManifestResourceStream($"Emoji.emoji_u{code:x4}.png");
                if (png == null) return false;
                byte[] bytes = new byte[png.Length];
                png.ReadExactly(bytes);
                nint stream, image;
                fixed (byte* p = bytes) stream = SHCreateMemStream(p, (uint)bytes.Length);
                if (stream == 0) return false;
                if (GdipLoadImageFromStream(stream, &image) != 0)
                {
                    Marshal.Release(stream);
                    return false;
                }
                if (Cache.Count == Limit) DropOldest();
                Order.Enqueue(code);
                Cache.Add(code, entry = (image, stream));
            }
            GdipSetInterpolationMode(g.Handle, 7); // HighQualityBicubic
            return GdipDrawImageRect(g.Handle, entry.Image, cx - size / 2, cy - size / 2, size, size) == 0;
        }
    }
}

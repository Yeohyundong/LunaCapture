using System.Buffers;
using LunaCapture.Graphics;
using LunaCapture.Interop;

namespace LunaCapture.Editor;

internal static unsafe class BlurFilter
{
    // Two separable box filters. Sliding sums keep the work independent of the radius.
    public static void Apply(GdiSurface target, RECT area, int radius)
    {
        int stride = area.Width * 4;
        byte[] scratch = ArrayPool<byte>.Shared.Rent(checked(stride * area.Height));
        try
        {
            fixed (byte* intermediate = scratch)
            {
                byte* pixels = target.Bits + area.Top * target.Stride + area.Left * 4;
                if (target.PreserveAlpha)
                {
                    // 가중 평균에는 이웃의 알파를 사용하고 결과는 원래 픽셀의 불투명도를 유지한다.
                    for (int y = 0; y < area.Height; y++)
                        FilterAlpha(pixels + y * target.Stride, intermediate + y * stride, area.Width, radius, 4, 4, true);
                    for (int x = 0; x < stride; x += 4)
                        FilterAlpha(intermediate + x, pixels + x, area.Height, radius, stride, target.Stride, false);
                    return;
                }
                for (int y = 0; y < area.Height; y++)
                    FilterLine(pixels + y * target.Stride, intermediate + y * stride, area.Width, radius, 4, 4);
                for (int x = 0; x < stride; x += 4)
                    FilterLine(intermediate + x, pixels + x, area.Height, radius, stride, target.Stride);
            }
        }
        finally { ArrayPool<byte>.Shared.Return(scratch); }
    }

    static void FilterAlpha(byte* source, byte* dest, int length, int radius, int sourceStep, int destStep, bool intermediate)
    {
        int b = 0, g = 0, r = 0, a = 0;
        void Add(int index, int sign)
        {
            byte* p = source + Math.Clamp(index, 0, length - 1) * sourceStep;
            int weight = p[3] * sign;
            b += p[0] * weight; g += p[1] * weight; r += p[2] * weight; a += weight;
        }
        for (int i = -radius; i <= radius; i++) Add(i, 1);
        for (int i = 0; i < length; i++, dest += destStep)
        {
            dest[0] = a == 0 ? (byte)0 : (byte)(b / a);
            dest[1] = a == 0 ? (byte)0 : (byte)(g / a);
            dest[2] = a == 0 ? (byte)0 : (byte)(r / a);
            if (intermediate) dest[3] = (byte)((a + radius) / (radius * 2 + 1));
            Add(i - radius, -1);
            Add(i + radius + 1, 1);
        }
    }

    static void FilterLine(byte* source, byte* dest, int length, int radius, int sourceStep, int destStep)
    {
        int b = source[0] * radius, g = source[1] * radius, r = source[2] * radius;
        int last = Math.Min(radius, length - 1);
        for (int i = 0; i <= last; i++)
        {
            byte* pixel = source + i * sourceStep;
            b += pixel[0]; g += pixel[1]; r += pixel[2];
        }
        byte* edge = source + last * sourceStep;
        b += edge[0] * (radius - last);
        g += edge[1] * (radius - last);
        r += edge[2] * (radius - last);
        int count = radius * 2 + 1;
        for (int i = 0; i < length; i++, dest += destStep)
        {
            dest[0] = (byte)(b / count); dest[1] = (byte)(g / count); dest[2] = (byte)(r / count);
            byte* leave = source + Math.Max(0, i - radius) * sourceStep;
            byte* enter = source + Math.Min(length - 1, i + radius + 1) * sourceStep;
            b += enter[0] - leave[0];
            g += enter[1] - leave[1];
            r += enter[2] - leave[2];
        }
    }
}

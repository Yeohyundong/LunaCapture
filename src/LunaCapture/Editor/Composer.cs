using System.Buffers;
using LunaCapture.Graphics;
using LunaCapture.Interop;

namespace LunaCapture.Editor;

/// <summary>원본 이미지 + 주석들 → 완성 이미지. 편집기와 캡처 기록이 같이 쓴다.</summary>
internal static unsafe class Composer
{
    /// <summary>주석 하나를 서피스에 그린다.</summary>
    public static void Draw(GdiSurface target, Annotation a)
    {
        // 주석마다 Graphics를 새로 만들어야 모자이크(픽셀 직접 수정) 전에 앞의 그리기가 반영된다.
        using var g = Gfx.ForSurface(target);
        a.Draw(target, g);
    }

    /// <summary>
    /// 주석 목록 전체를 순서대로 그린다. 강조(스포트라이트)는 여러 개여도 첫 강조 자리에서 한 번만,
    /// 모든 강조 영역을 밝게 남기고 어둡게 한다 (강조끼리 서로 어둡게 덮지 않도록).
    /// </summary>
    public static void DrawAll(GdiSurface target, IReadOnlyList<Annotation> items, bool applyOutsideMask = true)
    {
        // 자른 원본이 불투명해져도 투명하게 오려낸 자리가 주석으로 남을 수 있다.
        if (items.Any(a => a is PatchAnnotation { Color: 0 })) target.PreserveAlpha = true;
        bool dimmed = false;
        foreach (var a in items)
        {
            if (a is MosaicAnnotation { Outside: true }) continue;
            if (a is SpotlightAnnotation)
            {
                if (dimmed) continue;
                dimmed = true;
                var holes = new List<RectF>();
                foreach (var s in items) if (s is SpotlightAnnotation sp) holes.Add(sp.Box);
                SpotlightAnnotation.DimOutside(target, holes);
                continue;
            }
            Draw(target, a);
        }
        if (applyOutsideMask) DrawOutsideMask(target, items);
    }

    static void DrawOutsideMask(GdiSurface target, IReadOnlyList<Annotation> items)
    {
        var holes = items.OfType<MosaicAnnotation>().Where(m => m.Outside).ToArray();
        if (holes.Length == 0) return;
        var effect = holes[0];
        int bytes = checked(target.Stride * target.Height);
        byte[] original = ArrayPool<byte>.Shared.Rent(bytes);
        try
        {
            Gdi32.GdiFlush();
            fixed (byte* source = original)
            {
                Buffer.MemoryCopy(target.Bits, source, bytes, bytes);
                effect.Apply(target, new RECT(0, 0, target.Width, target.Height));
                foreach (var hole in holes)
                {
                    var box = MosaicAnnotation.PixelBounds(target, hole.Box);
                    int rowBytes = box.Width * 4;
                    for (int y = box.Top; rowBytes > 0 && y < box.Bottom; y++)
                    {
                        int offset = y * target.Stride + box.Left * 4;
                        Buffer.MemoryCopy(source + offset, target.Bits + offset, rowBytes, rowBytes);
                    }
                }
            }
        }
        finally { ArrayPool<byte>.Shared.Return(original); }

        if (!effect.Highlight) return;
        foreach (var hole in holes) MaskGlow.DrawOutside(target, hole);
        using var g = Gfx.ForSurface(target);
        foreach (var hole in holes)
            if (hole.Box.Width > 0 && hole.Box.Height > 0) hole.DrawHighlight(g);
    }

    public static PixelImage Compose(PixelImage original, IReadOnlyList<Annotation> items)
    {
        using var surf = new GdiSurface(original.Width, original.Height) { PreserveAlpha = original.HasTransparency() };
        fixed (byte* src = original.Bgra)
            Buffer.MemoryCopy(src, surf.Bits, (long)surf.Stride * surf.Height, original.Bgra.Length);
        DrawAll(surf, items);
        Gdi32.GdiFlush();
        return surf.Crop(new RECT(0, 0, surf.Width, surf.Height));
    }

    /// <summary>이미지의 일부(r)를 잘라 새 이미지로.</summary>
    public static PixelImage Crop(PixelImage image, RECT r)
    {
        var img = new PixelImage(r.Width, r.Height);
        for (int y = 0; y < r.Height; y++)
            Buffer.BlockCopy(image.Bgra, ((r.Top + y) * image.Width + r.Left) * 4, img.Bgra, y * img.Stride, img.Stride);
        return img;
    }

    // 격자는 화면과 기록 썸네일에만 그린다. 원본과 편집 서피스에는 섞지 않는다.
    public static void DrawPreview(GdiSurface source, GdiSurface display, int x, int y, int width, int height, int tile, bool interactive = false)
    {
        Gdi32.GdiFlush();
        int left = Math.Max(0, x), right = Math.Min(display.Width, x + width);
        int top = Math.Max(0, y), bottom = Math.Min(display.Height, y + height);
        if (right <= left || bottom <= top) return;
        for (int py = top; py < bottom; py++)
        {
            uint* row = (uint*)(display.Bits + py * display.Stride);
            int band = (py - y) / tile;
            for (int px = left; px < right;)
            {
                int column = (px - x) / tile;
                int end = Math.Min(right, x + (column + 1) * tile);
                new Span<uint>(row + px, end - px).Fill(((band + column) & 1) == 0 ? 0xFFE6E6EBu : 0xFFC3C3CCu);
                px = end;
            }
        }
        using var g = new Gfx(display.Dc);
        g.DrawSurface(source, x, y, width, height, interactive);
    }

    /// <summary>긴 변이 maxSide 이하가 되게 줄인 미리보기 (부드럽게 축소).</summary>
    public static PixelImage Thumbnail(PixelImage image, int maxSide)
    {
        float k = MathF.Min(1f, maxSide / (float)Math.Max(image.Width, image.Height));
        int w = Math.Max(1, (int)(image.Width * k)), h = Math.Max(1, (int)(image.Height * k));
        using var src = new GdiSurface(image.Width, image.Height);
        fixed (byte* p = image.Bgra)
            Buffer.MemoryCopy(p, src.Bits, image.Bgra.Length, image.Bgra.Length);
        using var dst = new GdiSurface(w, h);
        if (image.HasTransparency())
        {
            DrawPreview(src, dst, 0, 0, w, h, 6);
            return dst.Crop(new RECT(0, 0, w, h));
        }
        Gdi32.SetStretchBltMode(dst.Dc, Win.HALFTONE);
        Gdi32.SetBrushOrgEx(dst.Dc, 0, 0, null);
        Gdi32.StretchBlt(dst.Dc, 0, 0, w, h, src.Dc, 0, 0, image.Width, image.Height, Win.SRCCOPY);
        Gdi32.GdiFlush();
        return dst.Crop(new RECT(0, 0, w, h));
    }
}

using LunaCapture.Graphics;
using LunaCapture.Interop;

namespace LunaCapture.Editor;

internal enum JoinLayout { Vertical, Horizontal, Pairs }
internal readonly record struct JoinSize(int Width, int Height);

// 같은 픽셀 좌표를 미리보기와 실제 합성에 사용한다. 길이를 먼저 검사한 뒤에만 이미지를 할당한다.
internal sealed record ImageJoin(int Width, int Height, RECT[] Cells)
{
    public static ImageJoin? Arrange(IReadOnlyList<JoinSize> images, JoinLayout layout,
        int gap, int align, int? match = null)
    {
        if (images.Count < 2 || gap is < 0 or > 32767 || align is < 0 or > 2 ||
            match is <= 0 or > 32767) return null;
        bool horizontal = layout == JoinLayout.Horizontal;
        int cols = layout == JoinLayout.Pairs ? 2 : horizontal ? images.Count : 1;
        var sizes = new JoinSize[images.Count];
        int widest = 0;
        for (int i = 0; i < images.Count; i++)
        {
            var (w,h) = images[i];
            if (!CanvasSpec.Fits(w,h)) return null;
            if (match is int side)
            {
                static int Scale(int value, int side, int basis) =>
                    Math.Max(1, (int)(((long)value * side + basis/2) / basis));
                if (horizontal) (w,h) = (Scale(w,side,h),side);
                else (w,h) = (side,Scale(h,side,w));
                if (!CanvasSpec.Fits(w,h)) return null;
            }
            sizes[i] = new(w,h);
            widest = Math.Max(widest,w);
        }

        var cells = new RECT[sizes.Length];
        int width = 0, bottom = 0;
        for (int i = 0; i < sizes.Length; i += cols)
        {
            int end = Math.Min(sizes.Length, i + cols), rowHeight = 0;
            for (int j = i; j < end; j++) rowHeight = Math.Max(rowHeight, sizes[j].Height);
            long top = i == 0 ? 0 : (long)bottom + gap;
            if (top + rowHeight > 32767) return null;
            bottom = (int)top + rowHeight;
            long x = 0;
            for (int j = i; j < end; j++)
            {
                var (w,h) = sizes[j];
                int cellWidth = horizontal ? w : widest;
                if (x + cellWidth > 32767) return null;
                int l = (int)x + (cellWidth - w) * align / 2;
                int t = (int)top + (rowHeight - h) * (horizontal ? align : 1) / 2;
                cells[j] = new(l,t,l+w,t+h);
                width = Math.Max(width,(int)x + cellWidth);
                x += cellWidth + gap;
            }
        }
        return CanvasSpec.Fits(width,bottom) ? new(width,bottom,cells) : null;
    }

    public PixelImage Build(Func<int,PixelImage> load, bool white)
    {
        var result = new CanvasSpec(true,Width,Height,0,0,white ? 0xFFFFFFFF : 0).Build(null);
        for (int i = 0; i < Cells.Length; i++) Draw(result,load(i),Cells[i],white);
        return result;
    }

    // 원본 크기에서는 알파를 포함해 그대로 복사한다. 보간할 때 가장자리 바깥도 이미지로 채워 흐린 선을 막는다.
    internal static unsafe void Draw(PixelImage target, PixelImage source, RECT r, bool white)
    {
        if (r.Width == source.Width && r.Height == source.Height && (!white || !source.HasTransparency()))
        {
            for (int y = 0; y < r.Height; y++)
                Buffer.BlockCopy(source.Bgra,y*source.Stride,target.Bgra,(r.Top+y)*target.Stride+r.Left*4,source.Stride);
            return;
        }

        static void Check(int status)
        {
            if (status != 0) throw new InvalidOperationException(T("이미지 크기를 바꾸지 못했어요.", "Couldn't resize the image."));
        }
        nint src = 0, dst = 0, attr = 0;
        fixed (byte* pixels = source.Bgra, output = target.Bgra)
        {
            try
            {
                Check(GdiPlus.GdipCreateBitmapFromScan0(source.Width,source.Height,source.Stride,0x26200A,pixels,&src));
                Check(GdiPlus.GdipCreateBitmapFromScan0(target.Width,target.Height,target.Stride,0x26200A,output,&dst));
                Check(GdiPlus.GdipCreateImageAttributes(&attr));
                Check(GdiPlus.GdipSetImageAttributesWrapMode(attr,3 /* TileFlipXY */,0,0));
                using var g = Gfx.FromImage(dst);
                Check(GdiPlus.GdipSetInterpolationMode(g.Handle,7));
                Check(GdiPlus.GdipDrawImageRectRectI(g.Handle,src,r.Left,r.Top,r.Width,r.Height,0,0,
                    source.Width,source.Height,2 /* UnitPixel */,attr,0,0));
            }
            finally
            {
                if (attr != 0) GdiPlus.GdipDisposeImageAttributes(attr);
                if (src != 0) GdiPlus.GdipDisposeImage(src);
                if (dst != 0) GdiPlus.GdipDisposeImage(dst);
            }
        }
    }
}

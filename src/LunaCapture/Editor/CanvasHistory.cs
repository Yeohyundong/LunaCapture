using System.Runtime.InteropServices;
using LunaCapture.Graphics;

namespace LunaCapture.Editor;

// 자르기와 여백 추가는 픽셀 이동과 단색 채우기뿐이다. 중간 이미지 없이 각 단계의
// 크기와 이전 화면의 위치만 남긴다. 자르기에서 잘린 부분은 다음 확장 때 다시 보이면 안 된다.
internal sealed class CanvasHistory(CanvasHistory? previous, int width, int height, int left, int top, uint color)
{
    readonly CanvasHistory? _previous = previous;
    readonly int _width = width, _height = height, _left = left, _top = top;
    readonly uint _color = color;

    // 크기 변경도 중간 비트맵을 쌓지 않는다. 합쳐야 하는 경우에만 변경 전 주석을 참조한다.
    readonly IReadOnlyList<Annotation>? _bake;
    // 다시 실행할 때 모델을 다시 돌리지 않도록 편집기에 적용한 픽셀을 그대로 참조한다.
    readonly PixelImage? _processed;
    // 화질 개선은 저장할 픽셀 수만 늘린다. 자르기와 여백 변경도 같은 표시 기준을 쓴다.
    public float PreviewScale { get; } = previous?.PreviewScale ?? 1f;
    bool IsTranslation => _bake == null && _processed == null;
    public CanvasHistory(PixelImage processed, float previewScale)
        : this(null,processed.Width,processed.Height,0,0,0)
    {
        _processed=processed;
        PreviewScale=previewScale;
    }
    public CanvasHistory(CanvasHistory? previous, int width, int height, IReadOnlyList<Annotation> bake)
        : this(previous,width,height,0,0,0)
    {
        _bake = bake;
        PreviewScale = 1f;
    }

    public PixelImage Resize(PixelImage original)
    {
        var source = _bake is { Count: > 0 } ? Composer.Compose(original,_bake) : original;
        var image = new PixelImage(_width,_height);
        ImageJoin.Draw(image,source,new(0,0,_width,_height),false);
        return image;
    }

    public PixelImage Restore(PixelImage original)
    {
        var steps = new Stack<CanvasHistory>();
        for (CanvasHistory? step = this; step != null;)
        {
            steps.Push(step);
            if (step.IsTranslation)
                while (step._previous is { IsTranslation: true } previous) step = previous;
            step = step._previous;
        }
        var result = original;
        foreach (var step in steps)
            result = step._processed ?? (step._bake != null ? step.Resize(result) : step.Translate(result));
        return result;
    }

    PixelImage Translate(PixelImage original)
    {
        var image = new PixelImage(_width, _height);
        // 가장 최근 단계부터 거슬러 올라가며 남아 있는 영역의 바깥 띠만 채운다.
        int x = 0, y = 0, l = 0, t = 0, r = _width, b = _height;
        for (CanvasHistory? step = this; step != null && step.IsTranslation; step = step._previous)
        {
            x += step._left;
            y += step._top;
            int nl = Math.Clamp(x, l, r), nt = Math.Clamp(y, t, b);
            int nr = Math.Clamp(x + (step._previous?._width ?? original.Width), l, r);
            int nb = Math.Clamp(y + (step._previous?._height ?? original.Height), t, b);
            if (step._color != 0)
            {
                Fill(l, t, r, nt, step._color);
                Fill(l, nb, r, b, step._color);
                Fill(l, nt, nl, nb, step._color);
                Fill(nr, nt, r, nb, step._color);
            }
            (l,t,r,b) = (nl,nt,nr,nb);
            if (l == r || t == b) return image;
        }
        for (int row = t; row < b; row++)
            Buffer.BlockCopy(original.Bgra, (row-y)*original.Stride + (l-x)*4,
                image.Bgra, row*image.Stride + l*4, (r-l)*4);
        return image;

        void Fill(int x0, int y0, int x1, int y1, uint value)
        {
            if (x0 >= x1 || y0 >= y1) return;
            var pixels = MemoryMarshal.Cast<byte, uint>(image.Bgra.AsSpan());
            for (int row = y0; row < y1; row++)
                pixels.Slice(row * image.Width + x0, x1-x0).Fill(value);
        }
    }
}

using LunaCapture.Graphics;
using LunaCapture.Interop;

namespace LunaCapture.Editor;

internal static class ImagePlacement
{
    // 원본 픽셀은 보존하고 표시 좌표만 바꾼다. 영역을 지정했을 때만 작은 이미지도 확대한다.
    public static ImageAnnotation Fit(PixelImage image, RECT box, bool enlarge, PointF? center = null)
    {
        double scale = Math.Min((double)box.Width / image.Width, (double)box.Height / image.Height);
        if (!enlarge) scale = Math.Min(1, scale);
        int w = Math.Clamp((int)Math.Round(image.Width * scale), 1, box.Width);
        int h = Math.Clamp((int)Math.Round(image.Height * scale), 1, box.Height);
        int x = center.HasValue ? (int)MathF.Round(center.Value.X - w / 2f) : box.Left + (box.Width - w) / 2;
        int y = center.HasValue ? (int)MathF.Round(center.Value.Y - h / 2f) : box.Top + (box.Height - h) / 2;
        x = Math.Clamp(x, box.Left, box.Right - w);
        y = Math.Clamp(y, box.Top, box.Bottom - h);
        return new ImageAnnotation { Image = image, A = new(x, y), B = new(x + w, y + h) };
    }

    public static List<ImageAnnotation> Arrange(IReadOnlyList<PixelImage> images, RECT target, bool enlarge, PointF? center)
    {
        int count = images.Count;
        if (count == 0 || (long)target.Width * target.Height < count) return [];
        if (count == 1) return [Fit(images[0], target, enlarge, center)];

        // 파일 여러 개는 겹치지 않게 놓는다. 나머지 픽셀도 마지막 칸까지 분배한다.
        int minCols = (int)Math.Ceiling((double)count / target.Height);
        int cols = Math.Clamp((int)Math.Round(Math.Sqrt((double)count * target.Width / target.Height)),
            minCols, Math.Min(count, target.Width));
        int rows = (count + cols - 1) / cols;
        var result = new List<ImageAnnotation>(count);
        for (int i = 0; i < count; i++)
        {
            int col = i % cols, row = i / cols;
            int X(int n) => target.Left + (int)((long)n * target.Width / cols);
            int Y(int n) => target.Top + (int)((long)n * target.Height / rows);
            var box = new RECT(X(col), Y(row), X(col + 1), Y(row + 1));
            result.Add(Fit(images[i], box, enlarge));
        }
        return result;
    }

    // 편집 가능한 그림 묶음은 타일로 재배치하지 않고 기존 배치와 상대 크기를 유지한다.
    public static bool FitGroup(IReadOnlyList<Annotation> items, RectF bounds, RECT target, bool enlarge)
    {
        if (bounds.Width <= 0 || bounds.Height <= 0) return false;
        float factor = MathF.Min(target.Width / bounds.Width, target.Height / bounds.Height);
        if (!enlarge && factor >= 1) return true;
        if (items is [ImageAnnotation single])
        {
            var fitted = Fit(single.Image, target, true);
            (single.A, single.B) = (fitted.A, fitted.B);
            return true;
        }
        // 1픽셀 미만인 그림은 그려지지 않으므로 묶음 일부가 사라지기 전에 중단한다.
        foreach (ImageAnnotation item in items)
            if (item.Box.Width * factor < 1 || item.Box.Height * factor < 1) return false;
        float x = target.Left + (target.Width - bounds.Width * factor) / 2;
        float y = target.Top + (target.Height - bounds.Height * factor) / 2;
        PointF Map(PointF p) => new(x + (p.X - bounds.X) * factor, y + (p.Y - bounds.Y) * factor);
        foreach (var item in items)
        {
            var image = (ImageAnnotation)item;
            image.A = Map(image.A);
            image.B = Map(image.B);
        }
        return true;
    }
}

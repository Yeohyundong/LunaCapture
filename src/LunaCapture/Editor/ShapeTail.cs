using LunaCapture.Interop;

namespace LunaCapture.Editor;

// 몸통 변을 따라 붙는 위치는 비율, 폭과 끝점은 이미지 좌표다.
internal readonly record struct ShapeTail(TailDir Side, float Position, float Width, PointF Tip)
{
    public bool Vertical => Side is TailDir.Left or TailDir.Right;
    public bool Top => Side is TailDir.TopLeft or TailDir.TopRight;

    public bool PointsOutward(RectF b, PointF tip) => Side switch
    {
        TailDir.Left => tip.X <= b.X,
        TailDir.Right => tip.X >= b.X + b.Width,
        TailDir.TopLeft or TailDir.TopRight => tip.Y <= b.Y,
        _ => tip.Y >= b.Y + b.Height
    };
}

internal sealed partial class RectAnnotation
{
    public ShapeTail? Tail;

    public void SetTail(TailDir side, float scale)
    {
        if (side == TailDir.None) { Tail = null; return; }
        var b = Box;
        float pos = side switch
        {
            TailDir.Left or TailDir.Right => 0.5f,
            TailDir.TopRight or TailDir.BottomRight => 0.72f,
            _ => 0.28f
        };
        float length = side is TailDir.Left or TailDir.Right ? b.Height : b.Width;
        float width = MathF.Min(length * 0.32f, 24 * scale);
        var tip = Stickers.TipFor(b, side, Math.Clamp(MathF.Min(b.Width, b.Height) * 0.45f, 22 * scale, 52 * scale));
        Tail = new(side, pos, width, tip);
    }

    // 타원은 밑변의 양 끝을 실제 곡선 위로 투영한다.
    (PointF A, PointF B) BasePoints(ShapeTail tail, RectF body, float radius)
    {
        var (a, b) = Stickers.BubbleBase(body, radius, tail.Side, tail.Position, tail.Width, DetailScale);
        if (Shape != ShapeKind.Ellipse || body.Width <= 0 || body.Height <= 0) return (a, b);
        float rx = body.Width / 2, ry = body.Height / 2, x = body.X + rx, y = body.Y + ry;
        static float Unit(float v) => MathF.Sqrt(MathF.Max(0, 1 - v * v));
        PointF Project(PointF p) => tail.Vertical
            ? new(x + (tail.Side == TailDir.Left ? -rx : rx) * Unit((p.Y - y) / ry), p.Y)
            : new(p.X, y + (tail.Top ? -ry : ry) * Unit((p.X - x) / rx));
        return (Project(a), Project(b));
    }

    public (PointF Start, PointF End, PointF BaseA, PointF BaseB) TailHandles()
    {
        var tail = Tail!.Value;
        var (a, b) = BasePoints(tail, Box, Radius);
        return (new((a.X + b.X) / 2, (a.Y + b.Y) / 2), tail.Tip, a, b);
    }

    public void DragTail(int handle, PointF p)
    {
        if (Tail is not { } tail || !IsMeaningful) return;
        var b = Box;
        float right = b.X + b.Width, bottom = b.Y + b.Height;
        if (handle == 2)
        {
            var start = TailHandles().Start;
            float length = tail.Vertical ? b.Height : b.Width;
            float center = tail.Vertical ? start.Y - b.Y : start.X - b.X;
            float width = 2 * MathF.Abs(tail.Vertical ? p.Y - start.Y : p.X - start.X);
            float max = MathF.Max(0, 2 * (MathF.Min(center, length - center) - Radius));
            Tail = tail with { Position = center / length, Width = Math.Clamp(width, Math.Min(2 * DetailScale, max), max) };
            return;
        }
        // 끝을 몸통 반대편까지 끌면 꼬리가 몸통을 가로지르지 않게 붙는 변도 바꾼다.
        if (handle == 1)
        {
            Tail = tail with { Tip = p };
            if (ContainsInside(p) || tail.PointsOutward(b, p)) return;
        }
        float x = Math.Clamp((p.X - b.X) / b.Width, 0, 1), y = Math.Clamp((p.Y - b.Y) / b.Height, 0, 1);
        bool vertical = MathF.Min(p.X - b.X, right - p.X) < MathF.Min(p.Y - b.Y, bottom - p.Y);
        TailDir side = vertical ? (x < 0.5f ? TailDir.Left : TailDir.Right)
            : y < 0.5f ? (x < 0.5f ? TailDir.TopLeft : TailDir.TopRight)
            : x < 0.5f ? TailDir.BottomLeft : TailDir.BottomRight;
        var tip = handle == 1 ? p : tail.Tip;
        var updated = tail with { Side = side, Position = vertical ? y : x };
        if (handle == 0 && side != tail.Side && !updated.PointsOutward(b, tip))
        {
            var start = TailHandles().Start;
            tip = Stickers.TipFor(b, side, Geo.SegmentDistance(tail.Tip, start, start));
        }
        Tail = updated with { Tip = tip };
    }

    bool HitTail(ShapeTail tail, PointF p, float tolerance)
    {
        var (a, b) = BasePoints(tail, Box, Radius);
        float reach = tolerance + Width / 2;
        if (Geo.SegmentDistance(p, a, tail.Tip) <= reach || Geo.SegmentDistance(p, b, tail.Tip) <= reach) return true;
        if ((Interior >> 24) == 0 || Geo.SegmentDistance(a, b, b) < 0.01f) return false;
        float Cross(PointF l, PointF r) => (p.X - l.X) * (r.Y - l.Y) - (p.Y - l.Y) * (r.X - l.X);
        float d = Cross(a, b), e = Cross(b, tail.Tip), f = Cross(tail.Tip, a);
        return (d >= 0 && e >= 0 && f >= 0) || (d <= 0 && e <= 0 && f <= 0);
    }

    void DrawCallout(Gfx g, ShapeTail tail)
    {
        // 하나의 닫힌 경로를 사용해 반투명 채우기나 테두리에 이음새가 남지 않는다.
        nint Path(float inset)
        {
            var b = Geo.Inflate(Box, -inset);
            if (Shape != ShapeKind.Ellipse)
                return Stickers.BubblePath(b, tail.Tip, MathF.Max(0, Radius - inset), tail.Side, tail.Position, tail.Width, DetailScale);
            var (a, z) = BasePoints(tail, b, 0);
            if (tail.Side == TailDir.Left || (!tail.Vertical && !tail.Top)) (a, z) = (z, a);
            var path = Gfx.NewPath();
            GdiPlus.GdipAddPathLine(path, a.X, a.Y, tail.Tip.X, tail.Tip.Y);
            GdiPlus.GdipAddPathLine(path, tail.Tip.X, tail.Tip.Y, z.X, z.Y);
            float rx = b.Width / 2, ry = b.Height / 2, cx = b.X + rx, cy = b.Y + ry;
            float Angle(PointF pt) => MathF.Atan2((pt.Y - cy) / ry, (pt.X - cx) / rx);
            float start = Angle(z), sweep = Angle(a) - start;
            if (sweep <= 0) sweep += MathF.Tau;
            // 타원의 남은 호를 90도 이하 베지어 구간으로 연결한다.
            int count = (int)MathF.Ceiling(sweep / (MathF.PI / 2));
            float delta = sweep / count, k = 4f / 3 * MathF.Tan(delta / 4);
            for (int i = 0; i < count; i++)
            {
                float t = start + i * delta;
                var (s0, c0) = MathF.SinCos(t);
                var (s1, c1) = MathF.SinCos(t + delta);
                GdiPlus.GdipAddPathBezier(path, cx + rx*c0, cy + ry*s0, cx + rx*(c0-k*s0), cy + ry*(s0+k*c0),
                    cx + rx*(c1+k*s1), cy + ry*(s1-k*c1), cx + rx*c1, cy + ry*s1);
            }
            GdiPlus.GdipClosePathFigure(path);
            return path;
        }
        if ((Interior >> 24) > 0)
        {
            var path = Path(0);
            g.FillPath(path, Interior);
            Gfx.DeletePath(path);
        }
        if ((Stroke >> 24) > 0 && Width > 0)
        {
            var path = Path(StrokeInset);
            g.DrawPath(path, Stroke, Width);
            Gfx.DeletePath(path);
        }
    }
}

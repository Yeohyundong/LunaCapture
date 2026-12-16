using LunaCapture.Graphics;
using LunaCapture.Interop;

namespace LunaCapture.Editor;

// 양 끝의 중점 기준으로, 중간 선분의 위치를 진행 순서대로 보관한다.
internal readonly record struct ElbowBends(float First, float? Second = null, float? Third = null)
{
    public ElbowBends Scale(float factor) => new(First * factor, Second * factor, Third * factor);
    public bool Valid() => MathF.Abs(First) <= 10000000 && MathF.Abs(Second ?? 0) <= 10000000 &&
        MathF.Abs(Third ?? 0) <= 10000000 && (Third == null || Second != null);
}

// 기존 arrow 주석은 직선 + 끝 화살표로 읽는다.
internal sealed class ArrowAnnotation : Annotation
{
    public PointF From, To;
    public LineRoute Route;
    public LineEnd Start, End = LineEnd.Arrow;
    public Attachment? StartLink, EndLink;
    public ElbowBends? Bends;

    static float Dist(PointF a, PointF b) => float.Hypot(a.X - b.X, a.Y - b.Y);
    static PointF Mix(PointF a, PointF b, float t) => new(a.X + (b.X - a.X) * t, a.Y + (b.Y - a.Y) * t);
    public override bool IsMeaningful => Dist(From, To) > 4;

    public void Detach()
    {
        StartLink = StartLink?.Detached;
        EndLink = EndLink?.Detached;
    }

    public override void Offset(float dx, float dy)
    {
        From = new(From.X + dx, From.Y + dy);
        To = new(To.X + dx, To.Y + dy);
    }

    static bool Horizontal(Port side) => side is Port.Left or Port.Right;
    static float Sign(Port side) => side is Port.Left or Port.Top ? -1 : 1;

    bool VerticalStart => StartLink is { } start ? !Horizontal(start.Side) : EndLink is { } end && Horizontal(end.Side);

    // 첫 구간을 가로로 놓고 계산한 뒤, 세로 출발이면 축을 되돌린다.
    PointF[] Elbow()
    {
        Port? start = StartLink?.Side, end = EndLink?.Side;
        bool flip = VerticalStart;
        PointF Xy(float x, float y) => flip ? new(y, x) : new(x, y);
        var a = Xy(From.X, From.Y);
        var b = Xy(To.X, To.Y);
        if (Bends is { } bends)
        {
            float first = (a.X + b.X) / 2 + bends.First;
            if (bends.Second is not float dy)
                return [From, Xy(first, a.Y), Xy(first, b.Y), To];
            float second = (a.Y + b.Y) / 2 + dy;
            if (bends.Third is not float dx)
                return [From, Xy(first, a.Y), Xy(first, second), Xy(b.X, second), To];
            float third = (a.X + b.X) / 2 + dx;
            return [From, Xy(first, a.Y), Xy(first, second), Xy(third, second), Xy(third, b.Y), To];
        }
        float gap = MathF.Max(22 * DetailScale, Width * 5);
        float sx = start.HasValue ? Sign(start.Value) : b.X >= a.X ? 1 : -1;
        float sy = end.HasValue ? Sign(end.Value) : a.Y >= b.Y ? 1 : -1;
        if (end.HasValue && Horizontal(end.Value) != flip)
        {
            // 평행한 두 접점이 같은 쪽을 보면 바깥에서 꺾는다.
            float x = (a.X + b.X) / 2;
            if (sx == sy) x = (sx > 0 ? MathF.Max(a.X, b.X) : MathF.Min(a.X, b.X)) + sx * gap;
            else if ((b.X - a.X) * sx <= 0)
            {
                float y = (a.Y + b.Y) / 2;
                if (MathF.Abs(a.Y - b.Y) < gap) y = MathF.Min(a.Y, b.Y) - gap;
                return [From, Xy(a.X + sx * gap, a.Y), Xy(a.X + sx * gap, y),
                    Xy(b.X + sy * gap, y), Xy(b.X + sy * gap, b.Y), To];
            }
            return [From, Xy(x, a.Y), Xy(x, b.Y), To];
        }
        bool forward = (b.X - a.X) * sx >= 0;
        bool inward = (a.Y - b.Y) * sy >= 0;
        if (forward && inward) return [From, Xy(b.X, a.Y), To];
        float bendX = forward ? (a.X + b.X) / 2 : a.X + sx * gap;
        float bendY = inward ? (a.Y + b.Y) / 2 : b.Y + sy * gap;
        if (a.Y == b.Y && !end.HasValue) bendY = a.Y - gap;
        return [From, Xy(bendX, a.Y), Xy(bendX, bendY), Xy(b.X, bendY), To];
    }

    // 마주 보는 접점이 일직선이면 길이가 0인 중간 구간 대신 선 자체를 수직으로 끈다.
    bool Flat(PointF[] path) => path.Length == 4 && path[1].Equals(path[2]) &&
        path[1].Equals(Mix(From, To, 0.5f));

    // 한 번 꺾인 선이 일직선이면 끝점과 겹치지 않게 가운데에서 끈다.
    PointF Corner(PointF[] path) => From.X == To.X || From.Y == To.Y ? Mix(From, To, 0.5f) : path[1];

    // 길이가 0인 구간도 편집 중에는 유지해야 손잡이 번호가 바뀌지 않는다.
    internal PointF[] Handles()
    {
        if (Route != LineRoute.Elbow) return [From, To];
        var path = Elbow();
        if (path.Length == 3) return [From, To, Corner(path)];
        var handles = new PointF[path.Length - 1];
        handles[0] = From;
        handles[1] = To;
        for (int i = 2; i < handles.Length; i++) handles[i] = Mix(path[i - 1], path[i], 0.5f);
        return handles;
    }

    // 한 번만 꺾이면 모서리 자체를 두 축으로 끌어 중간 구간을 만든다.
    internal bool? MovesAlongX(int handle)
    {
        var path = Elbow();
        if (path.Length == 3) return null;
        if (Flat(path)) return VerticalStart;
        return (handle % 2 == 0) != VerticalStart;
    }

    internal ElbowBends DragBend(int handle, float dx, float dy)
    {
        var path = Elbow();
        var mid = Mix(From, To, 0.5f);
        bool flip = VerticalStart;
        float X(PointF p) => flip ? p.Y - mid.Y : p.X - mid.X;
        float Y(PointF p) => flip ? p.X - mid.X : p.Y - mid.Y;
        if (flip) (dx, dy) = (dy, dx);
        if (Flat(path)) return new(X(From) / 2, dy, X(To) / 2);
        if (path.Length == 3) return new(X(Corner(path)) + dx, Y(Corner(path)) + dy);
        return new(X(path[1]) + (handle == 2 ? dx : 0),
            path.Length >= 5 ? Y(path[2]) + (handle == 3 ? dy : 0) : null,
            path.Length >= 6 ? X(path[3]) + (handle == 4 ? dx : 0) : null);
    }

    static PointF Control(PointF p, Port side, float distance) => Horizontal(side)
        ? new(p.X + Sign(side) * distance, p.Y) : new(p.X, p.Y + Sign(side) * distance);

    // 그리기, 클릭 판정, 그룹 외곽선에 동일한 경로를 쓴다.
    internal PointF[] Path()
    {
        if (Route == LineRoute.Straight) return [From, To];
        if (Route == LineRoute.Elbow)
        {
            var points = Elbow();
            int n = 1;
            for (int i = 1; i < points.Length; i++)
                if (Dist(points[n - 1], points[i]) > 0.001f) points[n++] = points[i];
            return points[..n];
        }
        float dx = To.X - From.X, dy = To.Y - From.Y;
        Port direction = MathF.Abs(dx) >= MathF.Abs(dy)
            ? (dx >= 0 ? Port.Right : Port.Left) : (dy >= 0 ? Port.Bottom : Port.Top);
        var start = StartLink?.Side ?? direction;
        var end = EndLink?.Side ?? (Port)(((int)direction + 2) % 4);
        float reach = Dist(From, To) * 0.48f;
        var c1 = Control(From, start, reach);
        var c2 = Control(To, end, reach);
        int count = Math.Clamp((int)MathF.Sqrt(reach * 4), 20, 160);
        var curve = new PointF[count + 1];
        curve[0] = From;
        curve[count] = To;
        for (int i = 1; i < count; i++)
        {
            float t = (float)i / count, u = 1 - t;
            curve[i] = new(u*u*u*From.X + 3*u*u*t*c1.X + 3*u*t*t*c2.X + t*t*t*To.X,
                           u*u*u*From.Y + 3*u*u*t*c1.Y + 3*u*t*t*c2.Y + t*t*t*To.Y);
        }
        return curve;
    }

    float Size(LineEnd end, PointF[] path, bool first)
    {
        if (end == LineEnd.Plain || path.Length < 2) return 0;
        float limit = Dist(From, To) * 0.5f;
        if (Route == LineRoute.Elbow && path.Length > 2)
            limit = MathF.Min(limit, first ? Dist(path[0], path[1]) : Dist(path[^1], path[^2]));
        return MathF.Min(MathF.Max(Width * 4.2f, 12 * DetailScale), limit) * (end == LineEnd.Arrow ? 1 : 0.65f);
    }

    // 같은 화살촉 꼭짓점을 그리기와 클릭 판정에 사용한다. 몸통은 화살촉 안쪽에서 끝낸다.
    static (PointF Left, PointF Right, PointF Cut) Head(PointF[] path, float size, ref int index, int step)
    {
        PointF tip = path[index];
        float trim = size * 0.7f;
        while (index + step > 0 && index + step < path.Length - 1 && Dist(tip, path[index + step]) < trim)
            index += step;
        var inside = path[index + step];
        float length = MathF.Max(0.001f, Dist(tip, inside));
        var b = Mix(tip, inside, size / length);
        float nx = (b.Y - tip.Y) * 0.48f, ny = (tip.X - b.X) * 0.48f;
        return (new(b.X + nx, b.Y + ny), new(b.X - nx, b.Y - ny), Mix(tip, inside, trim / length));
    }

    void Marker(Gfx g, LineEnd end, float size, PointF[] path, ref int index, int step)
    {
        if (size <= 0) return;
        PointF tip = path[index];
        float r = size / 2;
        if (end == LineEnd.Dot) g.FillEllipse(Color, tip.X - r, tip.Y - r, size, size);
        if (end == LineEnd.Square) g.FillRect(Color, tip.X - r, tip.Y - r, size, size);
        if (end != LineEnd.Arrow) return;
        var (left, right, cut) = Head(path, size, ref index, step);
        path[index] = cut;
        g.FillPolygon(Color, [tip, left, Mix(Mix(left, right, 0.5f), tip, 0.12f), right]);
    }

    public override void Draw(GdiSurface target, Gfx g)
    {
        if (Dist(From, To) < 1) return;
        var path = Path();
        int first = 0, last = path.Length - 1;
        float head = Size(Start, path, true), tail = Size(End, path, false);
        Marker(g, Start, head, path, ref first, 1);
        Marker(g, End, tail, path, ref last, -1);
        if (last > first) g.Lines(Color, Width, path.AsSpan(first, last - first + 1));
    }

    public override RectF Bounds(Gfx g)
    {
        var path = Path();
        float r = MathF.Max(Width / 2, MathF.Max(Size(Start, path, true), Size(End, path, false)) / 2);
        return Geo.Inflate(Geo.FromPoints(new(path.Min(p => p.X), path.Min(p => p.Y)),
            new(path.Max(p => p.X), path.Max(p => p.Y))), r);
    }

    public override bool HitTest(PointF p, float tol, Gfx g)
    {
        var path = Path();
        for (int i = 1; i < path.Length; i++)
            if (Geo.SegmentDistance(p, path[i - 1], path[i]) <= tol + Width / 2) return true;
        return NearEnd(Start, From, true) || NearEnd(End, To, false);

        bool NearEnd(LineEnd end, PointF tip, bool first)
        {
            float size = Size(end, path, first);
            if (end == LineEnd.Square) return MathF.Max(MathF.Abs(tip.X - p.X), MathF.Abs(tip.Y - p.Y)) <= size / 2 + tol;
            if (end != LineEnd.Arrow || size <= 0) return Dist(p, tip) <= tol + size / 2;
            int index = first ? 0 : path.Length - 1;
            var (left, right, _) = Head(path, size, ref index, first ? 1 : -1);
            float Cross(PointF a, PointF b) => (b.X - a.X) * (p.Y - a.Y) - (b.Y - a.Y) * (p.X - a.X);
            return (Cross(tip, left) >= 0 && Cross(left, right) >= 0 && Cross(right, tip) >= 0)
                || Geo.SegmentDistance(p, tip, left) <= tol || Geo.SegmentDistance(p, tip, right) <= tol
                || Geo.SegmentDistance(p, left, right) <= tol;
        }
    }
}

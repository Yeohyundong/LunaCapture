using LunaCapture.Interop;

namespace LunaCapture.Capture;

// 화면을 기준으로 한 직전 사진의 위치만 메모리에 보관한다.
internal readonly record struct CaptureArea(RECT Bounds, RECT Desktop)
{
    public static RECT VirtualDesktop()
    {
        int x = User32.GetSystemMetrics(Win.SM_XVIRTUALSCREEN), y = User32.GetSystemMetrics(Win.SM_YVIRTUALSCREEN);
        return new(x, y, x + User32.GetSystemMetrics(Win.SM_CXVIRTUALSCREEN), y + User32.GetSystemMetrics(Win.SM_CYVIRTUALSCREEN));
    }

    public bool Fits(RECT desktop) => Desktop.Equals(desktop) && Bounds.Width >= 2 && Bounds.Height >= 2 &&
        Bounds.Left >= desktop.Left && Bounds.Top >= desktop.Top && Bounds.Right <= desktop.Right && Bounds.Bottom <= desktop.Bottom;

    public unsafe bool Available
    {
        get
        {
            var rect = Bounds;
            return Fits(VirtualDesktop()) && User32.MonitorFromRect(&rect, 0) != 0;
        }
    }

    public static RECT Move(RECT r, int dx, int dy, int w, int h)
    {
        int x = Math.Clamp(r.Left + dx, 0, w - r.Width);
        int y = Math.Clamp(r.Top + dy, 0, h - r.Height);
        return new(x, y, x + r.Width, y + r.Height);
    }

    // 모서리의 가로, 세로 방향은 -1 또는 1, 변의 중점은 한 축이 0이다.
    public static (int X, int Y) HandleAt(RECT box, POINT p, int radius)
    {
        int Axis(int value, int start, int end)
        {
            if (value < start - radius || value > end + radius) return 2;
            int reach = Math.Min(radius, (end - start) / 3);
            return value <= start + reach ? -1 : value >= end - reach ? 1 : 0;
        }
        int x = Axis(p.X, box.Left, box.Right), y = Axis(p.Y, box.Top, box.Bottom);
        return x == 2 || y == 2 ? default : (x, y);
    }

    public static RECT Adjust(RECT r, (int X, int Y) edge, int dx, int dy, int w, int h)
    {
        if (edge == default) return Move(r, dx, dy, w, h);
        if (edge.X < 0) r.Left = Math.Clamp(r.Left + dx, 0, r.Right - 2);
        if (edge.X > 0) r.Right = Math.Clamp(r.Right + dx, r.Left + 2, w);
        if (edge.Y < 0) r.Top = Math.Clamp(r.Top + dy, 0, r.Bottom - 2);
        if (edge.Y > 0) r.Bottom = Math.Clamp(r.Bottom + dy, r.Top + 2, h);
        return r;
    }

    public static RECT Drag(ref POINT start, ref POINT end, POINT pointer, bool move, int width, int height)
    {
        if (move)
        {
            int dx = Math.Clamp(pointer.X - end.X, -Math.Min(start.X, end.X), width - Math.Max(start.X, end.X));
            int dy = Math.Clamp(pointer.Y - end.Y, -Math.Min(start.Y, end.Y), height - Math.Max(start.Y, end.Y));
            start.X += dx; start.Y += dy;
            end.X += dx; end.Y += dy;
        }
        else
        {
            end.X = Math.Clamp(pointer.X, 0, width);
            end.Y = Math.Clamp(pointer.Y, 0, height);
        }
        return new(Math.Min(start.X, end.X), Math.Min(start.Y, end.Y), Math.Max(start.X, end.X), Math.Max(start.Y, end.Y));
    }
}

using LunaCapture.Interop;

namespace LunaCapture.Capture;

// 포커스를 옮기지 않아 사용자가 다른 앱에서 메뉴나 도움말을 열 수 있다.
internal sealed unsafe class CaptureCountdown : NativeWindow
{
    readonly Action<bool> _done;
    readonly long _deadline;
    int _remaining;
    bool _ended, _escapeRegistered;
    readonly bool _fixedArea;

    public static bool ValidDelay(int seconds) => seconds is 3 or 5 or 10;
    public static int Remaining(long deadline, long now) => (int)Math.Max(0, (deadline - now + 999) / 1000);

    public static nint CreateMenu()
    {
        nint menu = User32.CreatePopupMenu();
        if (menu != 0)
            foreach (int seconds in new[] { 3, 5, 10 })
                User32.AppendMenuW(menu, Win.MF_STRING, (nuint)seconds, T($"{seconds}초 후 캡처", $"Capture in {seconds} seconds"));
        return menu;
    }

    public CaptureCountdown(int seconds, bool fixedArea, Action<bool> done)
    {
        if (!ValidDelay(seconds)) throw new ArgumentOutOfRangeException(nameof(seconds));
        _remaining = seconds;
        _deadline = Environment.TickCount64 + seconds * 1000;
        _done = done;
        _fixedArea = fixedArea;
        POINT cursor;
        User32.GetCursorPos(&cursor);
        var info = new MONITORINFO { cbSize = (uint)sizeof(MONITORINFO) };
        User32.GetMonitorInfoW(User32.MonitorFromPoint(cursor, Win.MONITOR_DEFAULTTONEAREST), &info);
        var work = info.rcWork;
        CreateHandle(Win.WS_EX_TOPMOST | Win.WS_EX_TOOLWINDOW | Win.WS_EX_NOACTIVATE, Win.WS_POPUP,
            work.Left + work.Width / 2, work.Top, 1, 1, "LunaCapture Timer");
        float scale = User32.GetDpiForWindow(Handle) / 96f;
        int width = (int)(286 * scale), height = (int)(50 * scale);
        User32.SetWindowPos(Handle, 0, work.Left + (work.Width - width) / 2, work.Top + (int)(16 * scale),
            width, height, Win.SWP_NOACTIVATE | Win.SWP_NOZORDER);
        User32.SetWindowDisplayAffinity(Handle, Win.WDA_EXCLUDEFROMCAPTURE);
        _escapeRegistered = User32.RegisterHotKey(Handle, 1, Win.MOD_NOREPEAT, Win.VK_ESCAPE) != 0;
        if (User32.SetTimer(Handle, 1, 30, 0) == 0)
        {
            Destroy();
            throw new InvalidOperationException(T("타이머를 시작하지 못했어요.", "Couldn't start the timer."));
        }
        User32.ShowWindow(Handle, 4 /* SW_SHOWNOACTIVATE */);
    }

    public void Cancel() => End(false);

    void End(bool capture)
    {
        if (_ended) return;
        _ended = true;
        Destroy();
        if (capture && !_fixedArea) Dwmapi.DwmFlush();
        _done(capture);
    }

    protected override nint WndProc(uint msg, nint wParam, nint lParam)
    {
        switch (msg)
        {
            case Win.WM_HOTKEY:
            case Win.WM_LBUTTONDOWN:
            case Win.WM_CLOSE:
            case Win.WM_DISPLAYCHANGE:
                End(false);
                return 0;
            case Win.WM_TIMER:
                if (!_escapeRegistered && User32.GetAsyncKeyState(Win.VK_ESCAPE) < 0) { End(false); return 0; }
                int left = Remaining(_deadline, Environment.TickCount64);
                if (left == 0) End(true);
                else if (left != _remaining)
                {
                    _remaining = left;
                    User32.InvalidateRect(Handle, null, 0);
                }
                return 0;
            case Win.WM_ERASEBKGND: return 1;
            case Win.WM_PAINT:
                PAINTSTRUCT ps;
                nint dc = User32.BeginPaint(Handle, &ps);
                try
                {
                    using var g = new Gfx(dc);
                    Draw(g, User32.GetDpiForWindow(Handle) / 96f, _remaining, _fixedArea);
                }
                finally { User32.EndPaint(Handle, &ps); }
                return 0;
            case Win.WM_DESTROY:
                if (_escapeRegistered) User32.UnregisterHotKey(Handle, 1);
                User32.KillTimer(Handle, 1);
                return 0;
        }
        return base.WndProc(msg, wParam, lParam);
    }

    internal static void Draw(Gfx g, float s, int seconds, bool fixedArea)
    {
        using var title = new GdiFont(UiFonts.Family, 15 * s, true);
        using var hint = new GdiFont(UiFonts.Medium, 13 * s, false);
        g.FillRect(0xFF25252D, 0, 0, 286 * s, 50 * s);
        g.FillRoundRect(0xFF705EDC, 8 * s, 8 * s, 46 * s, 34 * s, 9 * s);
        g.CenterText(T($"{seconds}초", $"{seconds}s"), title, 0xFFFFFFFF, 8 * s, 8 * s, 46 * s, 34 * s);
        g.CenterText(fixedArea ? T("후 선택 영역 캡처", "until capture") : T("후 화면이 멈춰요", "until freeze"), title, 0xFFFFFFFF, 58 * s, 0, 124 * s, 50 * s);
        g.FillRoundRect(0xFF41414E, 187 * s, 9 * s, 90 * s, 32 * s, 8 * s);
        g.CenterText(T("취소 (Esc)", "Cancel (Esc)"), hint, 0xFFE6E6EC, 187 * s, 9 * s, 90 * s, 32 * s);
    }
}

using System.Runtime.InteropServices;
using LunaCapture.Graphics;
using LunaCapture.Interop;

namespace LunaCapture.Editor;

/// <summary>
/// 앱 디자인으로 그리는 팝업 메뉴. 항목은 지금처럼 CreatePopupMenu와 AppendMenuW로 만들고, TrackPopupMenu 대신 Track으로 띄운다.
/// 포커스를 가져오지 않으므로 아래 창의 편집 상태와 제목 표시줄은 그대로다.
/// </summary>
internal sealed unsafe class LunaMenu : NativeWindow
{
    const uint Bg = 0xFF2A2A33, Border = 0xFF484856, HoverBg = 0xFF463D69, Separator = 0xFF40404D;
    const uint Ink = 0xFFF5F5FA, Sub = 0xFFA9ABBC, Disabled = 0xFF72747F, Lilac = 0xFFC3B8FF;
    const nuint PollTimer = 1, HoverTimer = 2;

    internal sealed record Item(string Text, string Keys, int Id, bool Enabled, bool Checked, bool Line, Item[]? Children);

    /// <summary>열려 있는 메뉴 한 벌. 하위 메뉴까지 같은 상태를 쓴다.</summary>
    sealed class Session
    {
        public readonly List<LunaMenu> Levels = [];
        public bool Done, Moved;
        public int Result;
        public POINT Start = Cursor();

        public bool Owns(nint hwnd) => Levels.Any(level => level.Handle == hwnd);

        public bool CursorInside()
        {
            var p = Cursor();
            return Levels.Any(level => level.Bounds is var r && p.X >= r.Left && p.X < r.Right && p.Y >= r.Top && p.Y < r.Bottom);
        }

        public void Key(int key)
        {
            var level = Levels[^1];
            // 마우스로 막 펼쳐진 하위 메뉴는 아직 고른 항목이 없으므로 부모가 키를 받는다.
            if (level._hot < 0 && level._depth > 0) level = Levels[level._depth - 1];
            switch (key)
            {
                case Win.VK_ESCAPE:
                case 0x25: // Left
                    if (level._depth > 0) Levels[level._depth - 1].CloseChild();
                    else if (key == Win.VK_ESCAPE) Done = true;
                    break;
                case 0x26: level.SetHot(level.Next(level._hot, -1), true); break;
                case 0x28: level.SetHot(level.Next(level._hot, 1), true); break;
                case 0x24: level.SetHot(level.Next(-1, 1), true); break;
                case 0x23: level.SetHot(level.Next(0, -1), true); break;
                case 0x27: // Right
                    if (level._hot >= 0 && level._items[level._hot].Children != null) level.Choose(level._hot, true);
                    break;
                case Win.VK_RETURN:
                case 0x20: level.Choose(level._hot, true); break;
                case 0x12: // Alt
                case 0x79: Done = true; break; // F10
            }
        }
    }

    static Session? s_active;

    readonly Session _session;
    readonly Item[] _items;
    readonly int _depth;
    readonly int[] _tops;
    float _s;
    int _width, _height, _content, _row, _scroll, _hot = -1, _openChild = -1;
    bool _tracking;

    /// <summary>메뉴를 띄우고 고른 항목의 번호를 돌려준다. 고르지 않으면 0.</summary>
    public static int Track(nint menu, int x, int y, nint owner)
    {
        if (s_active is { } previous) previous.Done = true;
        var items = Read(menu);
        if (items.Length == 0) return 0;
        var session = new Session();
        s_active = session;
        MSG msg, repost = default;
        try
        {
            nint foreground = User32.GetForegroundWindow();
            // 메뉴를 연 클릭이 바깥 클릭으로 잡히지 않게 버튼을 뗄 때까지 기다린다.
            bool held = ButtonDown();
            var root = new LunaMenu(session, items, 0, new RECT(x, y, x, y));
            User32.SetTimer(root.Handle, PollTimer, 30, 0);
            while (!session.Done && root.Handle != 0)
            {
                int n = User32.GetMessageW(&msg, 0, 0, 0);
                if (n <= 0)
                {
                    if (n == 0) User32.PostQuitMessage((int)msg.wParam);
                    break;
                }
                bool inside = session.Owns(msg.hwnd);
                if (msg.message == Win.WM_TIMER && msg.hwnd == root.Handle && msg.wParam == (nint)PollTimer)
                {
                    bool down = ButtonDown();
                    if (held) held = down;
                    else if (down && !session.CursorInside()) session.Done = true;
                    if (foreground == 0) foreground = User32.GetForegroundWindow();
                    if (User32.GetForegroundWindow() != foreground || IsWindow(owner) == 0) session.Done = true;
                    continue;
                }
                if (msg.message is >= 0x0100 and <= 0x0109) // 키보드
                {
                    if (msg.message is Win.WM_KEYDOWN or 0x0104 /* WM_SYSKEYDOWN */) session.Key((int)msg.wParam);
                    continue;
                }
                if (msg.message == 0x020A && !inside) { session.Levels[^1].Wheel(msg.wParam); continue; }
                if (!inside && msg.message is (>= 0x0200 and <= 0x020E) or (>= 0x00A0 and <= 0x00A9))
                {
                    // 바깥을 누르면 메뉴를 닫고, 그 클릭은 원래 창에 전달한다.
                    if (msg.message is 0x0201 or 0x0203 or 0x0204 or 0x0206 or 0x0207 or 0x00A1 or 0x00A3 or 0x00A4 or 0x00A7)
                    {
                        repost = msg;
                        session.Done = true;
                    }
                    continue;
                }
                User32.TranslateMessage(&msg);
                User32.DispatchMessageW(&msg);
            }
        }
        finally
        {
            for (int i = session.Levels.Count - 1; i >= 0; i--) session.Levels[i].Destroy();
            if (s_active == session) s_active = null;
        }
        if (repost.hwnd != 0) User32.PostMessageW(repost.hwnd, repost.message, repost.wParam, repost.lParam);
        return IsWindow(owner) != 0 ? session.Result : 0;
    }

    static POINT Cursor()
    {
        POINT p;
        User32.GetCursorPos(&p);
        return p;
    }

    static bool ButtonDown()
    {
        bool down = false;
        foreach (int button in new[] { 1, 2, 4 }) down |= User32.GetAsyncKeyState(button) != 0;
        return down;
    }

    // ── 항목 읽기 ──

    [StructLayout(LayoutKind.Sequential)]
    struct MENUITEMINFOW
    {
        public uint cbSize, fMask, fType, fState, wID;
        public nint hSubMenu, hbmpChecked, hbmpUnchecked;
        public nuint dwItemData;
        public char* dwTypeData;
        public uint cch;
        public nint hbmpItem;
    }

    [DllImport("user32.dll")] static extern int GetMenuItemCount(nint menu);
    [DllImport("user32.dll")] static extern int GetMenuItemInfoW(nint menu, uint index, int byPosition, MENUITEMINFOW* info);
    [DllImport("user32.dll")] static extern int IsWindow(nint hwnd);

    internal static Item[] Read(nint menu)
    {
        var items = new List<Item>();
        char* buffer = stackalloc char[512];
        int count = GetMenuItemCount(menu);
        for (int i = 0; i < count; i++)
        {
            var info = new MENUITEMINFOW
            {
                cbSize = (uint)sizeof(MENUITEMINFOW),
                fMask = 0x1 | 0x2 | 0x4 | 0x40 | 0x100, // STATE | ID | SUBMENU | STRING | FTYPE
                dwTypeData = buffer,
                cch = 512,
            };
            if (GetMenuItemInfoW(menu, (uint)i, 1, &info) == 0) continue;
            if ((info.fType & Win.MF_SEPARATOR) != 0) { items.Add(new("", "", 0, false, false, true, null)); continue; }
            string[] parts = new string(buffer, 0, (int)info.cch).Split('\t', 2);
            items.Add(new(Plain(parts[0]), parts.Length > 1 ? Plain(parts[1]) : "", (int)info.wID, (info.fState & 0x3) == 0,
                (info.fState & Win.MF_CHECKED) != 0, false, info.hSubMenu != 0 ? Read(info.hSubMenu) : null));
        }
        return items.ToArray();
    }

    // 메뉴 문자열 규칙: &는 단축 글자 표시, &&는 & 한 글자.
    static string Plain(string text) => text.Replace("&&", "\0").Replace("&", "").Replace('\0', '&');

    // ── 창 ──

    /// <param name="anchor">첫 메뉴는 띄울 점, 하위 메뉴는 부모 항목의 화면 좌표.</param>
    LunaMenu(Session session, Item[] items, int depth, RECT anchor)
    {
        _session = session;
        _items = items;
        _depth = depth;
        _tops = new int[items.Length + 1];
        CreateHandle(Win.WS_EX_TOPMOST | Win.WS_EX_TOOLWINDOW | Win.WS_EX_NOACTIVATE, Win.WS_POPUP,
            anchor.Left, anchor.Top, 10, 10, "LunaCapture Menu");
        session.Levels.Add(this);
        int round = 3; // DWMWCP_ROUNDSMALL
        Dwmapi.DwmSetWindowAttribute(Handle, Win.DWMWA_WINDOW_CORNER_PREFERENCE, &round, sizeof(int));

        var info = new MONITORINFO { cbSize = (uint)sizeof(MONITORINFO) };
        User32.GetMonitorInfoW(User32.MonitorFromPoint(new POINT { X = anchor.Left, Y = anchor.Top }, Win.MONITOR_DEFAULTTONEAREST), &info);
        var work = info.rcWork;
        _s = User32.GetDpiForWindow(Handle) / 96f;
        Measure(work.Height);

        int x, y;
        if (depth == 0)
        {
            x = anchor.Left + _width <= work.Right ? anchor.Left : anchor.Left - _width;
            y = anchor.Top + _height <= work.Bottom ? anchor.Top : anchor.Top - _height;
        }
        else
        {
            x = anchor.Right + _width <= work.Right ? anchor.Right - Px(3) : anchor.Left - _width + Px(3);
            y = anchor.Top - Px(6);
        }
        x = Math.Clamp(x, work.Left, Math.Max(work.Left, work.Right - _width));
        y = Math.Clamp(y, work.Top, Math.Max(work.Top, work.Bottom - _height));
        User32.SetWindowPos(Handle, -1 /* HWND_TOPMOST */, x, y, _width, _height, Win.SWP_NOACTIVATE);
        User32.ShowWindow(Handle, 4 /* SW_SHOWNOACTIVATE */);
    }

    int Px(float v) => (int)MathF.Round(v * _s);
    GdiFont TextFont() => new(UiFonts.Medium, 14 * _s, false);
    GdiFont KeyFont() => new(UiFonts.Medium, 13 * _s, false);
    int TextLeft => Px(_items.Any(item => item.Checked) ? 34 : 16);

    void Measure(int available)
    {
        using var surface = new GdiSurface(1, 1);
        using var g = new Gfx(surface.Dc);
        using var font = TextFont();
        using var keyFont = KeyFont();
        float text = 0, keys = 0;
        foreach (var item in _items)
        {
            text = MathF.Max(text, g.MeasureWidth(item.Text, font));
            keys = MathF.Max(keys, item.Children != null ? Px(12) : g.MeasureWidth(item.Keys, keyFont));
        }
        _width = Math.Max(Px(120), TextLeft + (int)MathF.Ceiling(text + (keys > 0 ? Px(30) + keys : 0)) + Px(16));

        // 화면보다 길면 먼저 줄 간격을 좁히고, 그래도 길면 스크롤한다.
        int lines = _items.Count(item => item.Line), rows = _items.Length - lines;
        int gap = Px(9), chrome = 2 * Px(6);
        _row = rows == 0 ? Px(28) : Math.Clamp((available - chrome - lines * gap) / rows, Px(22), Px(28));
        int y = Px(6);
        for (int i = 0; i < _items.Length; i++)
        {
            _tops[i] = y;
            y += _items[i].Line ? gap : _row;
        }
        _tops[^1] = y;
        _content = y + Px(6);
        _height = Math.Min(_content, available);
    }

    RECT Bounds
    {
        get { RECT r; User32.GetWindowRect(Handle, &r); return r; }
    }

    int ItemAt(int x, int y)
    {
        if (x < 0 || x >= _width || y < 0 || y >= _height) return -1;
        y += _scroll;
        for (int i = 0; i < _items.Length; i++)
            if (y >= _tops[i] && y < _tops[i + 1]) return _items[i].Line ? -1 : i;
        return -1;
    }

    void SetHot(int index, bool keyboard)
    {
        if (_hot == index) return;
        _hot = index;
        if (keyboard)
        {
            if (index >= 0)
                _scroll = Math.Clamp(_scroll, Math.Max(0, _tops[index + 1] + Px(6) - _height), Math.Max(0, _tops[index] - Px(6)));
            if (_openChild != index) CloseChild();
        }
        else User32.SetTimer(Handle, HoverTimer, 180, 0);
        User32.InvalidateRect(Handle, null, 0);
    }

    void CloseChild()
    {
        User32.KillTimer(Handle, HoverTimer);
        _openChild = -1;
        for (int i = _session.Levels.Count - 1; i > _depth; i--)
        {
            var level = _session.Levels[i];
            _session.Levels.RemoveAt(i);
            level.Destroy();
        }
    }

    void OpenChild(int index, bool keyboard)
    {
        if (_openChild == index)
        {
            if (keyboard) _session.Levels[_depth + 1].SetHot(_session.Levels[_depth + 1].Next(-1, 1), true);
            return;
        }
        CloseChild();
        if (index < 0 || _items[index] is not { Enabled: true, Children.Length: > 0 } item) return;
        var own = Bounds;
        var child = new LunaMenu(_session, item.Children, _depth + 1,
            new RECT(own.Left, own.Top + _tops[index] - _scroll, own.Right, own.Top + _tops[index + 1] - _scroll));
        _openChild = index;
        if (keyboard) child.SetHot(child.Next(-1, 1), true);
    }

    void Choose(int index, bool keyboard)
    {
        if (index < 0 || !_items[index].Enabled) return;
        if (_items[index].Children != null) { OpenChild(index, keyboard); return; }
        _session.Result = _items[index].Id;
        _session.Done = true;
    }

    int Next(int from, int step)
    {
        int n = _items.Length;
        int i = from < 0 && step < 0 ? 0 : from;
        for (int tried = 0; tried < n; tried++)
        {
            i = ((i + step) % n + n) % n;
            if (!_items[i].Line && _items[i].Enabled) return i;
        }
        return -1;
    }

    void Wheel(nint wParam)
    {
        int next = Math.Clamp(_scroll - Win.HiWord(wParam) * 3 * _row / 120, 0, _content - _height);
        if (next == _scroll) return;
        CloseChild();
        _scroll = next;
        User32.InvalidateRect(Handle, null, 0);
    }

    protected override nint WndProc(uint msg, nint wParam, nint lParam)
    {
        int x = Win.LoWord(lParam), y = Win.HiWord(lParam);
        switch (msg)
        {
            case 0x0021: return 3; // WM_MOUSEACTIVATE → MA_NOACTIVATE
            case Win.WM_ERASEBKGND: return 1;
            case Win.WM_PAINT: Paint(); return 0;
            case Win.WM_SETCURSOR:
                User32.SetCursor(User32.LoadCursorW(0, Win.IDC_ARROW));
                return 1;
            case Win.WM_CLOSE: _session.Done = true; return 0;
            case 0x020A: Wheel(wParam); return 0;
            case Win.WM_TIMER when wParam == (nint)HoverTimer:
                User32.KillTimer(Handle, HoverTimer);
                OpenChild(_hot, false);
                return 0;
            case Win.WM_MOUSEMOVE:
                var now = Cursor();
                // 메뉴가 커서 아래에 생기거나 키보드로 움직일 때 오는 이동 메시지는 무시한다.
                if (!_session.Moved && Math.Abs(now.X - _session.Start.X) + Math.Abs(now.Y - _session.Start.Y) < 3) return 0;
                _session.Moved = true;
                _session.Start = now;
                if (!_tracking)
                {
                    var track = new TRACKMOUSEEVENT { cbSize = (uint)sizeof(TRACKMOUSEEVENT), dwFlags = 2 /* TME_LEAVE */, hwndTrack = Handle };
                    User32.TrackMouseEvent(&track);
                    _tracking = true;
                }
                // 하위 메뉴로 건너가는 동안 스친 항목은 되돌린다.
                for (int i = 0; i < _depth; i++)
                {
                    var parent = _session.Levels[i];
                    User32.KillTimer(parent.Handle, HoverTimer);
                    if (parent._hot == parent._openChild) continue;
                    parent._hot = parent._openChild;
                    User32.InvalidateRect(parent.Handle, null, 0);
                }
                SetHot(ItemAt(x, y), false);
                return 0;
            case Win.WM_MOUSELEAVE:
                _tracking = false;
                if (_hot != _openChild) SetHot(_openChild, false);
                return 0;
            case Win.WM_LBUTTONDOWN:
            case 0x0204: // WM_RBUTTONDOWN
                _session.Moved = true;
                return 0;
            case Win.WM_LBUTTONUP:
            case Win.WM_RBUTTONUP:
                if (_session.Moved) Choose(ItemAt(x, y), false);
                return 0;
        }
        return base.WndProc(msg, wParam, lParam);
    }

    void Paint()
    {
        PAINTSTRUCT ps;
        nint dc = User32.BeginPaint(Handle, &ps);
        try
        {
            using var back = new GdiSurface(_width, _height);
            using (var g = new Gfx(back.Dc)) Draw(g);
            Gdi32.BitBlt(dc, 0, 0, _width, _height, back.Dc, 0, 0, Win.SRCCOPY);
        }
        finally { User32.EndPaint(Handle, &ps); }
    }

    void Draw(Gfx g)
    {
        using var font = TextFont();
        using var keyFont = KeyFont();
        g.FillRect(Bg, 0, 0, _width, _height);
        for (int i = 0; i < _items.Length; i++)
        {
            var item = _items[i];
            int top = _tops[i] - _scroll, height = _tops[i + 1] - _tops[i];
            if (top + height <= 0 || top >= _height) continue;
            float center = top + height / 2f;
            if (item.Line) { g.FillRect(Separator, Px(12), MathF.Floor(center), _width - Px(24), Math.Max(1, Px(1))); continue; }
            if (i == _hot && item.Enabled) g.FillRoundRect(HoverBg, Px(5), top, _width - Px(10), height, Px(6));
            if (item.Checked) Icons.Draw(g, IconKind.Check, Px(20), center, Px(13), Lilac);
            g.Text(item.Text, font, item.Enabled ? Ink : Disabled, TextLeft, center - g.LineHeight(font) / 2);
            if (item.Children != null)
                Icons.Draw(g, IconKind.Chevron, _width - Px(19), center, Px(14), item.Enabled ? Sub : Disabled);
            else if (item.Keys.Length > 0)
                g.Text(item.Keys, keyFont, item.Enabled ? Sub : Disabled, _width - Px(16) - g.MeasureWidth(item.Keys, keyFont),
                    center - g.LineHeight(keyFont) / 2);
        }
        if (_content > _height)
        {
            float thumb = MathF.Max(Px(24), (float)_height * _height / _content);
            g.FillRoundRect(Sub, _width - Px(5), (_height - thumb) * _scroll / (_content - _height), Px(3), thumb, Px(1.5f));
        }
        g.Rect(Border, 1, 0.5f, 0.5f, _width - 1, _height - 1);
    }
}

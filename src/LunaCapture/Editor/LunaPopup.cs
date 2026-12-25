using LunaCapture.Graphics;
using LunaCapture.Interop;
using LunaCapture.Recording;

namespace LunaCapture.Editor;

/// <summary>사용자 결정을 기다리는 대화상자와 포커스를 가져오지 않는 짧은 알림.</summary>
internal sealed unsafe partial class LunaPopup : PanelWindow
{
    readonly string _title, _action;
    readonly string? _cancel;
    readonly bool _warning, _danger, _toast;
    readonly List<string> _lines = new();
    Action? _onClick;
    string? _link;
    int _first, _visible, _lineHeight, _actionWidth, _cancelWidth;
    bool _accepted, _focusAction;
    static int s_modalCount;
    public static bool ModalOpen => s_modalCount > 0;

    public static void Alert(nint owner, string text, string title, bool warning = false)
        => new LunaPopup(title, warning).ShowModal(owner, text);

    public static bool Confirm(nint owner, string text, string title, string action, string? cancel = null, bool danger = false)
        => new LunaPopup(title, danger, action, cancel ?? T("취소", "Cancel"), danger).ShowModal(owner, text);

    public static LunaPopup? Toast(string title, string text, bool warning, Action? onClick, string? link)
    {
        var popup = new LunaPopup(title, warning, toast: true) { _onClick = onClick, _link = onClick == null ? null : link };
        try
        {
            popup.Layout(0, text);
            User32.ShowWindow(popup.Handle, 4 /* SW_SHOWNOACTIVATE */);
            if (User32.SetTimer(popup.Handle, 1, warning ? 8000u : 5000u, 0) != 0) return popup;
        }
        catch (Exception ex) { Log.Error(ex); }
        popup.Destroy();
        return null;
    }

    LunaPopup(string title, bool warning, string? action = null, string? cancel = null, bool danger = false, bool toast = false)
    {
        _title = title;
        _warning = warning;
        _action = action ?? T("확인", "OK");
        _cancel = cancel;
        _danger = danger;
        _toast = toast;
        _focusAction = cancel == null;
    }

    bool ShowModal(nint owner, string text)
    {
        return RunModal(this, owner, o => Layout(o, text)) && _accepted;
    }

    internal static bool RunModal(PanelWindow panel, nint owner, Action<nint> layout, Func<MSG, bool>? filter = null)
    {
        if (User32.IsWindowVisible(owner) == 0) owner = 0;
        bool disable = owner != 0 && User32.IsWindowEnabled(owner) != 0;
        s_modalCount++;
        try
        {
            layout(owner);
            if (owner != 0) User32.SetWindowLongPtrW(panel.Handle, -8 /* GWLP_HWNDPARENT */, owner);
            if (disable) User32.EnableWindow(owner, 0);
            User32.ShowWindow(panel.Handle, Win.SW_SHOW);
            User32.ForceForeground(panel.Handle);
            MSG msg;
            while (panel.Handle != 0)
            {
                int n = User32.GetMessageW(&msg, 0, 0, 0);
                if (n <= 0)
                {
                    if (n == 0) User32.PostQuitMessage((int)msg.wParam);
                    break;
                }
                if (filter?.Invoke(msg) == true) continue;
                User32.TranslateMessage(&msg);
                User32.DispatchMessageW(&msg);
            }
        }
        catch (Exception ex) { Log.Error(ex); return false; }
        finally
        {
            if (disable) User32.EnableWindow(owner, 1);
            panel.Destroy();
            if (disable && User32.IsWindowVisible(owner) != 0) User32.ForceForeground(owner);
            s_modalCount--;
        }
        return true;
    }

    void Layout(nint owner, string text)
    {
        POINT center;
        RECT bounds = default;
        bool anchored = owner != 0 && User32.GetWindowRect(owner, &bounds) != 0;
        if (anchored) center = new POINT { X = bounds.Left + bounds.Width / 2, Y = bounds.Top + bounds.Height / 2 };
        else User32.GetCursorPos(&center);
        var mi = new MONITORINFO { cbSize = (uint)sizeof(MONITORINFO) };
        User32.GetMonitorInfoW(User32.MonitorFromPoint(center, Win.MONITOR_DEFAULTTONEAREST), &mi);
        var work = mi.rcWork;
        if (!anchored) center = new POINT { X = work.Left + work.Width / 2, Y = work.Top + work.Height / 2 };
        CreatePanel(center.X, center.Y, _toast, _title);
        if (_removal != null) S = Math.Min(S, Math.Min(work.Width / 500f, work.Height / 460f));
        int gap = Px(14), width = Math.Min(Px(_toast ? 390 : 460), work.Width - gap * 2);
        using var surface = new GdiSurface(1, 1);
        using var g = new Gfx(surface.Dc);
        using var font = BodyFont();
        using var button = ButtonFont();
        int ButtonWidth(string label) => Math.Max(Px(82), (int)Math.Ceiling(g.MeasureWidth(label, button)) + Px(32));
        _actionWidth = ButtonWidth(_action);
        if (_cancel != null) _cancelWidth = ButtonWidth(_cancel);
        _lineHeight = Math.Max(Px(_toast ? 21 : 24), (int)Math.Ceiling(g.LineHeight(font)));
        Wrap(g, font, text, width - 2 * Padding - Px(10), _lines);
        int chrome = BodyTop + (_removal == null ? 0 : Px(204)) + Px(!_toast ? 86 : _link == null ? 16 : 46);
        _visible = Math.Clamp((work.Height - 2 * gap - chrome) / _lineHeight, 1, _lines.Count);
        int height = chrome + _visible * _lineHeight;
        int right = work.Right - gap - width, bottom = work.Bottom - gap - height;
        int x = _toast ? right : Math.Clamp(center.X - width / 2, work.Left + gap, right);
        int y = _toast ? bottom : Math.Clamp(center.Y - height / 2, work.Top + gap, Math.Max(work.Top + gap, bottom));
        SetBounds(x, y, width, height);
    }

    int Padding => Px(_toast ? 18 : 24);
    int BodyTop => Px(_toast ? 48 : 64);
    GdiFont BodyFont() => new(UiFonts.Medium, Px(_toast ? 14 : 15), false);
    GdiFont ButtonFont() => new(UiFonts.BoldFamily, Px(14), false);

    internal static void Wrap(Gfx g, GdiFont font, string text, int width, List<string> lines)
    {
        foreach (string paragraph in text.ReplaceLineEndings("\n").Split('\n'))
        {
            string line = paragraph;
            while (line.Length > 1 && g.MeasureWidth(line, font) > width)
            {
                int lo = 1, hi = line.Length;
                while (lo + 1 < hi)
                {
                    int mid = (lo + hi) / 2;
                    if (g.MeasureWidth(line[..mid], font) <= width) lo = mid;
                    else hi = mid;
                }
                int space = line.LastIndexOf(' ', lo);
                int split = space > lo / 2 ? space : lo;
                if (char.IsLowSurrogate(line[split])) split = split == 1 ? 2 : split - 1;
                lines.Add(line[..split].TrimEnd());
                line = line[split..].TrimStart();
            }
            lines.Add(line);
        }
    }

    protected override void Render(Gfx g)
    {
        using var title = new GdiFont(UiFonts.BoldFamily, Px(_toast ? 16 : 18), false);
        using var body = BodyFont();
        int pad = Padding, cy = Px(_toast ? 25 : 33), size = Px(_toast ? 22 : 26);
        uint tint = _danger ? 0xFFFF8995 : _warning ? 0xFFFFC56A : AccentHover;
        g.FillEllipse(tint, pad, cy - size / 2, size, size);
        if (_warning)
            g.CenterText("!", title, PanelBg, pad, cy - size / 2, size, size);
        else
            g.FillEllipse(PanelBg, pad + size * .35f, cy - size * .58f, size * .75f, size * .75f);
        g.Text(_title, title, TextMain, pad + size + Px(10), cy - g.LineHeight(title) / 2);
        int cx = Width - Px(26);
        var close = new RECT(cx - Px(15), cy - Px(15), cx + Px(15), cy + Px(15));
        AddItem("close", close, Destroy);
        if (IsHover("close")) g.FillRoundRect(ItemHover, close.Left, close.Top, close.Width, close.Height, Px(7));
        Icons.Draw(g, IconKind.Close, cx, cy, Px(13), IsHover("close") ? TextMain : TextSub);

        for (int i = 0; i < _visible; i++)
            g.Text(_lines[_first + i], body, 0xFFDEDFE9, pad, BodyTop + i * _lineHeight);
        if (_visible < _lines.Count)
        {
            float track = _visible * _lineHeight, thumb = Math.Max(Px(14), track * _visible / _lines.Count);
            float top = BodyTop + (track - thumb) * _first / (_lines.Count - _visible);
            g.FillRoundRect(TextSub, Width - Px(12), top, Px(4), thumb, Px(2));
        }

        if (_toast)
        {
            AddItem("body", new RECT(0, 0, Width, Height), () =>
            {
                var click = _onClick;
                Destroy();
                if (!ModalOpen) click?.Invoke();
            });
            if (_link != null)
            {
                using var link = ButtonFont();
                int y = Height - Px(24);
                uint color = IsHover("body") ? TextMain : 0xFFB8ADFF;
                g.Text(_link, link, color, pad, y - g.LineHeight(link) / 2);
                float x = pad + g.MeasureWidth(_link, link) + Px(7);
                g.Line(color, 1.6f * S, x, y - Px(4), x + Px(4), y);
                g.Line(color, 1.6f * S, x, y + Px(4), x + Px(4), y);
            }
            return;
        }

        if (_removal != null) RenderRemoval(g, _removal);
        using var button = ButtonFont();
        int right = Width - pad, bottom = Height - Px(20);
        var action = new RECT(right - _actionWidth, bottom - Px(36), right, bottom);
        AddItem("action", action, Accept);
        uint bg = _danger ? (IsHover("action") ? 0xFFE05B68 : 0xFFC33E52) : (IsHover("action") ? AccentHover : Accent);
        g.FillRoundRect(bg, action.Left, action.Top, action.Width, action.Height, Px(6));
        Icons.Label(g, action, IconKind.None, 0, 0, _action, button, 0xFFFFFFFF);
        if (_cancel == null) return;
        int end = action.Left - Px(10);
        var cancel = new RECT(end - _cancelWidth, action.Top, end, bottom);
        Button(g, "cancel", cancel, _cancel, button, Destroy);
        if (_focusedOption >= 0) return;
        RECT focus = _focusAction ? action : cancel;
        int offset = Px(3);
        g.RoundRect(AccentHover, S, focus.Left - offset, focus.Top - offset,
            focus.Width + 2 * offset, focus.Height + 2 * offset, Px(9));
    }

    void Accept() { _accepted = true; Destroy(); }

    protected override nint WndProc(uint msg, nint wParam, nint lParam)
    {
        switch (msg)
        {
            case Win.WM_TIMER when _toast && wParam == 1:
                if (HoverId == null) Destroy();
                return 0;
            case Win.WM_CLOSE:
                Destroy();
                return 0;
            case 0x020A: // WM_MOUSEWHEEL
                Scroll(-Math.Sign(Win.HiWord(wParam)) * 3);
                return 0;
            case Win.WM_KEYDOWN when !_toast:
                if (_removal != null && RemovalKey((int)wParam)) return 0;
                switch ((int)wParam)
                {
                    case Win.VK_ESCAPE: Destroy(); break;
                    case Win.VK_RETURN:
                    case 0x20: // Space
                        if (_focusAction) Accept(); else Destroy();
                        break;
                    case 0x09: // Tab
                    case 0x25: // Left
                    case 0x27: // Right
                        if (_cancel != null) _focusAction = !_focusAction;
                        Invalidate();
                        break;
                    case 0x21: Scroll(-_visible); break;
                    case 0x22: Scroll(_visible); break;
                    case 0x26: Scroll(-1); break;
                    case 0x28: Scroll(1); break;
                }
                return 0;
        }
        return base.WndProc(msg, wParam, lParam);
    }

    void Scroll(int count)
    {
        _first = Math.Clamp(_first + count, 0, _lines.Count - _visible);
        Invalidate();
    }

    protected override void OnDestroyed() => _onClick = null;
}

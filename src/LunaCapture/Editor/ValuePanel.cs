using System.Runtime.InteropServices;
using LunaCapture.Interop;
using LunaCapture.Recording;

namespace LunaCapture.Editor;

internal abstract unsafe class ValuePanel : PanelWindow
{
    readonly nint _owner;
    protected nint Owner => _owner;
    readonly Action _closed;
    protected readonly List<nint> Fields = [];

    [DllImport("user32.dll")] static extern int EnableWindow(nint hwnd, int enable);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetWindowTextW(nint hwnd, char* text, int count);
    [DllImport("user32.dll")] static extern int GetWindowTextLengthW(nint hwnd);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int SetWindowTextW(nint hwnd, string text);
    [DllImport("user32.dll")] static extern nint SetFocus(nint hwnd);
    [DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW")] static extern nint SetWindowLongPtrW(nint hwnd, int index, nint value);

    protected ValuePanel(nint owner, int width, int height, Action closed, POINT? center = null, bool fit = false)
    {
        _owner = owner; _closed = closed;
        RECT bounds;
        User32.GetWindowRect(owner, &bounds);
        CreatePanel(center?.X ?? bounds.Left + 30, center?.Y ?? bounds.Top + 60, false);
        SetWindowLongPtrW(Handle, -8 /* GWLP_HWNDPARENT */, owner);
        SetWindowLongPtrW(Handle, -20 /* GWL_EXSTYLE */, 8 /* WS_EX_TOPMOST */);
        var mi = new MONITORINFO { cbSize = (uint)sizeof(MONITORINFO) };
        User32.GetMonitorInfoW(User32.MonitorFromPoint(center ?? new POINT { X = bounds.Left + bounds.Width / 2, Y = bounds.Top + bounds.Height / 2 }, Win.MONITOR_DEFAULTTONEAREST), &mi);
        if (fit) S = MathF.Min(S, MathF.Min(mi.rcWork.Width / (float)width, mi.rcWork.Height / (float)height));
        int x = center is { } point ? point.X - Px(width) / 2 : bounds.Left + 30;
        int y = center is { } position ? position.Y - Px(height) / 2 : bounds.Top + 60;
        SetBounds(Math.Clamp(x, mi.rcWork.Left, Math.Max(mi.rcWork.Left, mi.rcWork.Right - Px(width))),
            Math.Clamp(y, mi.rcWork.Top, Math.Max(mi.rcWork.Top, mi.rcWork.Bottom - Px(height))), Px(width), Px(height));
        // 바탕을 다시 그릴 때 입력칸 위를 덮어 깜빡이지 않게 한다.
        SetWindowLongPtrW(Handle, -16 /* GWL_STYLE */, User32.GetWindowLongPtrW(Handle, -16) | 0x02000000 /* WS_CLIPCHILDREN */);
        EnableWindow(owner, 0);
    }

    protected void Show()
    {
        User32.ShowWindow(Handle, Win.SW_SHOW);
        User32.ForceForeground(Handle);
        if (Fields.Count > 0) SetFocus(Fields[0]);
    }

    // ── 입력칸: 글자 입력은 Windows 편집 컨트롤에 맡기고, 테두리와 배경은 앱 디자인으로 그린다 ──

    const uint FieldBg = 0xFF1B1B20, FieldBorder = 0xFF484856;
    sealed record FieldBox(nint Handle, RECT Frame, bool Multiline);
    readonly List<FieldBox> _boxes = [];
    nint _fieldFont, _fieldBrush;
    int _fieldLine;
    (FieldBox Box, int Offset)? _scrollGrab;

    protected nint Edit(string text, int x, int y, int width, int id) => AddField(text, x, y, width, 32, id, 0x50010080);

    /// <summary>여러 줄 입력칸. readOnly면 선택과 복사만 된다.</summary>
    protected nint MultilineEdit(string text, int x, int y, int width, int height, int id, bool readOnly = false)
    {
        nint field = AddField("", x, y, width, height, id, 0x50010044u | (readOnly ? 0x800u : 0x1000u));
        if (field == 0) return 0;
        SetWindowSubclass(field, &MultilineProc, 2, Handle);
        SendMessageW(field, 0xC5 /* EM_SETLIMITTEXT */, Math.Max(32767, text.Length + 1), 0);
        Write(field, text);
        return field;
    }

    nint AddField(string text, int x, int y, int width, int height, int id, uint style)
    {
        if (_fieldFont == 0)
        {
            _fieldFont = Gdi32.CreateFontW(-Px(15), 0, 0, 0, 400, 0, 0, 0, 1, 0, 0, 5, 0, "맑은 고딕");
            _fieldBrush = Gdi32.CreateSolidBrush(Bgr(FieldBg));
            _fieldLine = LineHeight(_fieldFont);
        }
        bool multiline = (style & 4) != 0;
        var frame = new RECT(Px(x), Px(y), Px(x + width), Px(y + height));
        int left = frame.Left + Px(10), right = frame.Right - Px(multiline ? 22 : 10);
        int top = multiline ? frame.Top + Px(9) : frame.Top + (frame.Height - _fieldLine) / 2;
        // 여러 줄 칸은 줄 단위로 맞춰 마지막 줄이 잘려 보이지 않게 한다.
        int inner = multiline ? Math.Max(1, (frame.Height - Px(18)) / _fieldLine) * _fieldLine : _fieldLine;
        nint field = User32.CreateWindowExW(0, "EDIT", text, style, left, top, right - left, inner, Handle, id, Kernel32.GetModuleHandleW(0), 0);
        if (field == 0) return 0;
        SendMessageW(field, 0x30 /* WM_SETFONT */, _fieldFont, 1);
        SendMessageW(field, 0xD3 /* EM_SETMARGINS */, 3, 0);
        Fields.Add(field);
        _boxes.Add(new(field, frame, multiline));
        return field;
    }

    static uint Bgr(uint argb) => Win.Rgb((byte)(argb >> 16), (byte)(argb >> 8), (byte)argb);

    static int LineHeight(nint font)
    {
        nint dc = Gdi32.CreateCompatibleDC(0);
        nint old = Gdi32.SelectObject(dc, font);
        int* metrics = stackalloc int[16]; // TEXTMETRICW. 첫 값이 tmHeight.
        int height = GetTextMetricsW(dc, metrics) != 0 ? metrics[0] : 20;
        Gdi32.SelectObject(dc, old);
        Gdi32.DeleteDC(dc);
        return Math.Max(1, height);
    }

    HistoryPanel.Scrollbar? FieldBar(FieldBox box)
    {
        if (!box.Multiline) return null;
        RECT inner;
        User32.GetClientRect(box.Handle, &inner);
        int lines = (int)SendMessageW(box.Handle, 0xBA /* EM_GETLINECOUNT */, 0, 0);
        int first = (int)SendMessageW(box.Handle, 0xCE /* EM_GETFIRSTVISIBLELINE */, 0, 0);
        int hidden = Math.Max(0, lines - inner.Height / _fieldLine);
        return HistoryPanel.GetScrollbar(box.Frame, 0, box.Frame.Height + hidden * _fieldLine, first * _fieldLine, S);
    }

    void ScrollField(nint field, int lines)
    {
        SendMessageW(field, 0xB6 /* EM_LINESCROLL */, 0, lines);
        Invalidate();
    }

    protected override void RenderBase(Gfx g)
    {
        nint focused = GetFocus();
        foreach (var box in _boxes)
        {
            var (field, r) = (box.Handle, box.Frame);
            g.FillRoundRect(FieldBg, r.Left, r.Top, r.Width, r.Height, Px(7));
            g.RoundRect(field == focused ? Accent : FieldBorder, MathF.Max(1, S), r.Left + 0.5f, r.Top + 0.5f, r.Width - 1, r.Height - 1, Px(7));
            string id = "field" + field;
            if (FieldBar(box) is { } bar)
            {
                AddItem(id + "bar", bar.Track, () => { });
                uint color = _scrollGrab?.Box == box ? Accent : IsHover(id + "bar") ? 0xFFAAA8C1 : 0xFF66677A;
                g.FillRoundRect(color, bar.Track.Right - Px(8), bar.Thumb.Top, Px(6), bar.Thumb.Height, Px(3));
            }
            AddItem(id, r, () => SetFocus(field));
        }
    }

    bool FieldMessage(uint msg, nint wParam, nint lParam, out nint result)
    {
        result = 0;
        switch (msg)
        {
            case 0x0133: // WM_CTLCOLOREDIT
            case 0x0138: // WM_CTLCOLORSTATIC (읽기 전용이거나 전송 중일 때)
                Gdi32.SetTextColor(wParam, Bgr(TextMain));
                Gdi32.SetBkColor(wParam, Bgr(FieldBg));
                result = _fieldBrush;
                return true;
            case Win.WM_COMMAND when Win.HiWord(wParam) is 0x100 or 0x200 or 0x300 or 0x602: // EN_SETFOCUS, KILLFOCUS, CHANGE, VSCROLL
                Invalidate();
                return false;
            case Win.WM_LBUTTONDOWN:
                int x = Win.LoWord(lParam), y = Win.HiWord(lParam);
                foreach (var box in _boxes)
                {
                    if (FieldBar(box) is not { } bar || x < bar.Track.Left || x >= bar.Track.Right || y < bar.Track.Top || y >= bar.Track.Bottom) continue;
                    if (y >= bar.Thumb.Top && y < bar.Thumb.Bottom)
                    {
                        _scrollGrab = (box, y - bar.Thumb.Top);
                        User32.SetCapture(Handle);
                        Invalidate();
                    }
                    else ScrollField(box.Handle, (y < bar.Thumb.Top ? -1 : 1) * Math.Max(1, box.Frame.Height / _fieldLine - 2));
                    return true;
                }
                return false;
            case Win.WM_MOUSEMOVE when _scrollGrab is { } grab:
                if (FieldBar(grab.Box) is { } moving)
                {
                    int line = (int)Math.Round(moving.ScrollAt(Win.HiWord(lParam) - grab.Offset) / (double)_fieldLine);
                    ScrollField(grab.Box.Handle, line - (int)SendMessageW(grab.Box.Handle, 0xCE, 0, 0));
                }
                return true;
            case Win.WM_LBUTTONUP when _scrollGrab != null:
                User32.ReleaseCapture();
                return true;
            case 0x0215 when _scrollGrab != null: // WM_CAPTURECHANGED
                _scrollGrab = null;
                Invalidate();
                return true;
        }
        return false;
    }

    [UnmanagedCallersOnly]
    static nint MultilineProc(nint field, uint message, nint wParam, nint lParam, nuint id, nint panel)
    {
        if (message == 0x020A) // WM_MOUSEWHEEL: 기본 스크롤 막대가 없어 직접 넘긴다
        {
            SendMessageW(field, 0xB6, 0, -Win.HiWord(wParam) * 3 / 120);
            User32.InvalidateRect(panel, null, 0);
            return 0;
        }
        if (message == Win.WM_KEYDOWN && wParam == Win.VK_ESCAPE)
        {
            User32.PostMessageW(panel, message, wParam, 0);
            return 0;
        }
        nint result = DefSubclassProc(field, message, wParam, lParam);
        if (message == Win.WM_KEYDOWN || message == Win.WM_MOUSEMOVE && (wParam & 1) != 0) User32.InvalidateRect(panel, null, 0);
        return result;
    }

    [DllImport("user32.dll")] static extern nint SendMessageW(nint hwnd, uint message, nint wParam, nint lParam);
    [DllImport("user32.dll")] static extern nint GetFocus();
    [DllImport("gdi32.dll")] static extern int GetTextMetricsW(nint dc, int* metrics);
    [DllImport("comctl32.dll")] static extern int SetWindowSubclass(nint hwnd,
        delegate* unmanaged<nint, uint, nint, nint, nuint, nint, nint> callback, nuint id, nint data);
    [DllImport("comctl32.dll")] static extern nint DefSubclassProc(nint hwnd, uint msg, nint wParam, nint lParam);

    protected string Read(nint field)
    {
        int capacity = Math.Clamp(GetWindowTextLengthW(field) + 1, 1, 10001);
        char[] text = new char[capacity];
        fixed (char* buffer = text)
        {
            int length = GetWindowTextW(field, buffer, capacity);
            return new string(buffer, 0, length);
        }
    }
    protected void Write(nint field, string value) => SetWindowTextW(field, value);
    protected void Label(Gfx g, string text, float x, float y, float size = 13, uint color = TextMain)
    {
        using var font = new GdiFont(size >= 18 ? UiFonts.Family : UiFonts.Medium, size * S, bold: size >= 18);
        g.Text(text, font, color, x * S, y * S);
    }
    protected void Button(Gfx g, string id, string text, int x, int y, int width, Action click, bool primary = false)
    {
        var rect = new RECT(Px(x), Px(y), Px(x + width), Px(y + 30));
        uint background = primary ? (IsHover(id) ? AccentHover : Accent) : (IsHover(id) ? ItemHover : ItemBg);
        g.FillRoundRect(background, rect.Left, rect.Top, rect.Width, rect.Height, Px(7));
        using var font = new GdiFont(UiFonts.Medium, 14 * S, false);
        g.CenterText(text, font, TextMain, rect.Left, rect.Top, rect.Width, rect.Height);
        AddItem(id, rect, click);
    }
    /// <summary>창 오른쪽 위 닫기 버튼.</summary>
    protected void CloseButton(Gfx g, int panelWidth, Action? click = null)
    {
        int x = panelWidth - 56;
        AddItem("close", new RECT(Px(x), Px(15), Px(x + 34), Px(49)), click ?? Destroy);
        if (IsHover("close")) g.FillRoundRect(ItemHover, Px(x), Px(15), Px(34), Px(34), Px(9));
        Icons.Draw(g, IconKind.Close, Px(x + 17), Px(32), Px(18), IsHover("close") ? TextMain : TextSub);
    }

    protected void CheckBox(Gfx g, string id, string text, bool on, int x, int y, int width, Action click)
    {
        AddItem(id, new RECT(Px(x), Px(y), Px(x + width), Px(y + 30)), click);
        float top = Px(y + 6), size = Px(18);
        g.FillRoundRect(on ? Accent : IsHover(id) ? ItemHover : ItemBg, Px(x), top, size, size, Px(4));
        if (on) Icons.Draw(g, IconKind.Check, Px(x) + size / 2, top + size / 2, Px(12), 0xFFFFFFFF);
        else g.RoundRect(0xFF5A5A66, 1, Px(x), top, size, size, Px(4));
        using var font = new GdiFont(UiFonts.Medium, 13 * S, false);
        g.Text(text, font, TextMain, Px(x + 26), Px(y + 15) - g.LineHeight(font) / 2);
    }
    protected override nint WndProc(uint msg, nint wParam, nint lParam)
    {
        if (_boxes.Count > 0 && FieldMessage(msg, wParam, lParam, out nint handled)) return handled;
        if (msg == 0x10 || (msg == Win.WM_KEYDOWN && wParam == Win.VK_ESCAPE)) { Destroy(); return 0; }
        return base.WndProc(msg, wParam, lParam);
    }
    protected override void OnDestroyed()
    {
        if (_fieldFont != 0) Gdi32.DeleteObject(_fieldFont);
        if (_fieldBrush != 0) Gdi32.DeleteObject(_fieldBrush);
        EnableWindow(_owner, 1);
        if (User32.IsWindowVisible(_owner) != 0) User32.ForceForeground(_owner);
        _closed();
        base.OnDestroyed();
    }
}

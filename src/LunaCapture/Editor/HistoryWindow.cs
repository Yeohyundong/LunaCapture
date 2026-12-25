using LunaCapture.Graphics;
using LunaCapture.Interop;
using LunaCapture.Services;

namespace LunaCapture.Editor;

/// <summary>
/// 캡처 기록 창: 최근 캡처·녹화를 미리보기 격자로 보여 준다.
/// 미리보기는 창을 열 때만 디스크에서 읽고, 창을 닫으면 메모리를 바로 돌려준다.
/// 더블클릭/Enter = 사진은 다시 편집, GIF·동영상은 열기 · Ctrl+C 복사 · Del 기록에서 삭제 · 오른쪽 클릭 메뉴
/// </summary>
internal sealed unsafe partial class HistoryWindow : NativeWindow
{
    const uint Bg = 0xFF1C1C20, CellBg = 0xFF26262C, CellHover = 0xFF2F2F37, Accent = 0xFF8B7CF6;
    const uint TextMain = 0xFFECECF1, TextSub = 0xFF9A9AA6;
    const nuint StatusTimer = 1, DateTimer = 2;
    const uint WM_MOUSEWHEEL = 0x020A;

    readonly Action<HistoryEntry> _onEdit, _onCopy;
    internal Action<HistoryEntry>? PinImage { get; init; }
    internal required Action<HistoryEntry[]> JoinImages { get; init; }
    readonly Action _onClosed, _onChanged;
    readonly Func<string?> _editing;
    internal bool Confirming { get; private set; }
    List<HistoryEntry> _all = [];
    readonly Dictionary<string, long> _sizes = [];
    readonly HashSet<string> _selection = [];
    int _anchor = -1;
    HistoryPeriod _period;
    int _kind;
    string _periodLabel = T("전체 기간", "Any time");
    long _totalBytes, _visibleBytes;
    int? _thumbGrab;

    List<HistoryEntry> _entries = new();
    readonly Dictionary<string, GdiSurface> _thumbs = new();

    float _s = 1f;
    int _cw, _ch;
    int _scroll, _contentH;
    int _selected = -1, _hover = -1, _deleteHover = -1;
    long _lastClickTick;
    int _lastClickIndex = -1;
    string _status = "";
    GdiSurface? _back;
    GdiFont? _title, _body, _small, _badge;

    public HistoryWindow(Action<HistoryEntry> onEdit, Action<HistoryEntry> onCopy, Action onClosed, Action onChanged, Func<string?> editing, bool show = true)
    {
        _onEdit = onEdit;
        _onCopy = onCopy;
        _onClosed = onClosed;
        _onChanged = onChanged;
        _editing = editing;

        POINT cursor;
        User32.GetCursorPos(&cursor);
        var mi = new MONITORINFO { cbSize = (uint)sizeof(MONITORINFO) };
        User32.GetMonitorInfoW(User32.MonitorFromPoint(cursor, Win.MONITOR_DEFAULTTONEAREST), &mi);
        var work = mi.rcWork;

        CreateHandle(0, Win.WS_OVERLAPPEDWINDOW, work.Left, work.Top, 200, 200, T("LunaCapture 캡처 기록", "LunaCapture History"));
        int dark = 1;
        Dwmapi.DwmSetWindowAttribute(Handle, Dwmapi.DWMWA_USE_IMMERSIVE_DARK_MODE, &dark, sizeof(int));
        ApplyScale(User32.GetDpiForWindow(Handle) / 96f);
        User32.SetTimer(Handle, DateTimer, 60000, 0);
        Reload();

        int w = Math.Min(work.Width - Px(80), CellW * 4 + Gap * 3 + Px(48)), h = Math.Min(work.Height - Px(80), Px(760));
        var r = new RECT(0, 0, w, h);
        User32.AdjustWindowRectExForDpi(&r, Win.WS_OVERLAPPEDWINDOW, 0, 0, User32.GetDpiForWindow(Handle));
        User32.SetWindowPos(Handle, 0, work.Left + (work.Width - r.Width) / 2, work.Top + (work.Height - r.Height) / 2,
            r.Width, r.Height, Win.SWP_NOZORDER | Win.SWP_NOACTIVATE);
        if (!show) return;
        User32.ShowWindow(Handle, Win.SW_SHOW);
        User32.ForceForeground(Handle);
    }

    int Px(float v) => (int)MathF.Round(v * _s);
    void ApplyScale(float scale)
    {
        _s = scale;
        _title?.Dispose(); _body?.Dispose(); _small?.Dispose(); _badge?.Dispose();
        _title = new GdiFont(UiFonts.Family, 19 * _s, true);
        _body = new GdiFont(UiFonts.Medium, 14 * _s, false);
        _small = new GdiFont(UiFonts.Medium, 13 * _s, false);
        _badge = new GdiFont(UiFonts.Family, 11 * _s, true);
    }

    bool Narrow => _cw < Px(830);
    int HeaderH => Px(Narrow ? 186 : 142);
    int CellW => Px(HistoryStore.ThumbSide + 24);
    int CellH => Px(150 + 70);
    int Gap => Px(12);
    int Columns => Math.Max(1, (_cw - Px(22) * 2 + Gap) / (CellW + Gap));

    /// <summary>기록 목록과 미리보기를 다시 읽는다 (편집 후 갱신용).</summary>
    public void Reload()
    {
        foreach (var t in _thumbs.Values) t.Dispose();
        _thumbs.Clear();
        _all = HistoryStore.LoadAll();
        _sizes.Clear();
        foreach (var entry in _all) _sizes[entry.Id] = HistoryStore.SizeOf(entry);
        _totalBytes = _sizes.Values.Sum();
        foreach (var e in _all)
        {
            var img = GdiPlus.LoadImage(HistoryStore.Thumb(e.Id));
            if (img == null) continue;
            var surf = new GdiSurface(img.Width, img.Height);
            fixed (byte* p = img.Bgra) Buffer.MemoryCopy(p, surf.Bits, img.Bgra.Length, img.Bgra.Length);
            _thumbs[e.Id] = surf;
        }
        ApplyFilter(reset: false);
    }

    void ApplyFilter(bool reset = true)
    {
        if (_preset >= 0) _period = PresetPeriod(_preset, DateTime.Today);
        string? focus = Selected?.Id;
        string? anchor = _anchor >= 0 && _anchor < _entries.Count ? _entries[_anchor].Id : null;
        _entries = HistoryStore.Filter(_all, Kinds[_kind], _period);
        _visibleBytes = _entries.Sum(e => _sizes[e.Id]);
        if (reset)
        {
            _selection.Clear();
            _scroll = 0;
            _status = "";
        }
        // 새 기록이 추가되어 순서가 달라져도 선택한 ID만 유지한다.
        _selection.IntersectWith(_entries.Select(e => e.Id));
        _selected = reset ? -1 : _entries.FindIndex(e => e.Id == focus);
        if (_selected < 0) _selected = _entries.FindIndex(e => _selection.Contains(e.Id));
        _anchor = reset ? -1 : _entries.FindIndex(e => e.Id == anchor);
        _hover = _deleteHover = _lastClickIndex = -1;
        Layout();
    }

    public void BringToFront() => User32.ForceForeground(Handle);

    // ───────────────────────── 메시지 ─────────────────────────

    protected override nint WndProc(uint msg, nint wParam, nint lParam)
    {
        switch (msg)
        {
            case Win.WM_ERASEBKGND: return 1;
            case Win.WM_PAINT: Paint(); return 0;
            case Win.WM_GETMINMAXINFO:
            {
                var min = (POINT*)((byte*)lParam + sizeof(POINT) * 3);
                min->X = Px(610); min->Y = Px(432);
                return 0;
            }
            case Win.WM_DPICHANGED:
            {
                ApplyScale(Win.HiWord(wParam) / 96f);
                var r = (RECT*)lParam;
                User32.SetWindowPos(Handle, 0, r->Left, r->Top, r->Width, r->Height, Win.SWP_NOZORDER | Win.SWP_NOACTIVATE);
                Layout();
                return 0;
            }
            case Win.WM_SIZE:
                _cw = Win.LoWord(lParam) & 0xFFFF;
                _ch = Win.HiWord(lParam) & 0xFFFF;
                Layout();
                return 0;
            case WM_MOUSEWHEEL:
                ScrollBy(-Win.HiWord(wParam) * Px(120) / 120);
                return 0;
            case Win.WM_MOUSEMOVE:
            {
                int x = Win.LoWord(lParam), y = Win.HiWord(lParam);
                if (_thumbGrab is int grab && Scrollbar is { } bar)
                {
                    ScrollBy(bar.ScrollAt(y - grab) - _scroll);
                    return 0;
                }
                var hover = HitControl(x, y);
                if (hover != _controlHover) { _controlHover = hover; Invalidate(); }
                int h = HitCell(x, y);
                int d = h >= 0 && HistoryDeleteButton.Contains(CellRect(h), _s, Win.LoWord(lParam), Win.HiWord(lParam)) ? h : -1;
                if (h != _hover || d != _deleteHover) { _hover = h; _deleteHover = d; Invalidate(); }
                return 0;
            }
            case Win.WM_LBUTTONDOWN:
                OnClick(Win.LoWord(lParam), Win.HiWord(lParam));
                return 0;
            case Win.WM_LBUTTONUP:
                if (_thumbGrab.HasValue) { _thumbGrab = null; User32.ReleaseCapture(); }
                return 0;
            case 0x0215: _thumbGrab = null; return 0; // WM_CAPTURECHANGED
            case Win.WM_RBUTTONUP:
            {
                int i = HitCell(Win.LoWord(lParam), Win.HiWord(lParam));
                if (i >= 0)
                {
                    if (!_selection.Contains(_entries[i].Id)) Select(i);
                    else _selected = i;
                    ShowMenu(Win.LoWord(lParam), Win.HiWord(lParam));
                }
                return 0;
            }
            case Win.WM_KEYDOWN:
                OnKey((int)wParam);
                return 0;
            case Win.WM_TIMER:
                if (wParam == (nint)DateTimer && _preset > 0 && !Confirming && _period != PresetPeriod(_preset, DateTime.Today))
                    ApplyFilter();
                if (wParam == (nint)StatusTimer) { User32.KillTimer(Handle, StatusTimer); _status = ""; Invalidate(); }
                return 0;
            case Win.WM_DESTROY:
                User32.KillTimer(Handle, DateTimer);
                User32.KillTimer(Handle, StatusTimer);
                foreach (var t in _thumbs.Values) t.Dispose();
                _thumbs.Clear();
                _back?.Dispose(); _back = null;
                _title?.Dispose(); _body?.Dispose(); _small?.Dispose(); _badge?.Dispose();
                _onClosed();
                return 0;
        }
        return base.WndProc(msg, wParam, lParam);
    }

    void OnClick(int x, int y)
    {
        if (y < HeaderH)
        {
            _lastClickIndex = -1;
            OnControl(HitControl(x, y));
            return;
        }
        if (Scrollbar is { } bar && Inside(bar.Track, x, y))
        {
            if (Inside(bar.Thumb, x, y))
            {
                _thumbGrab = y - bar.Thumb.Top;
                User32.SetCapture(Handle);
            }
            else ScrollBy((y < bar.Thumb.Top ? -1 : 1) * (_ch - HeaderH));
            return;
        }
        int i = HitCell(x, y);
        if (i < 0) { ClearSelection(); return; }
        var cell = CellRect(i);
        if (HistoryDeleteButton.Contains(cell, _s, x, y))
        {
            _lastClickIndex = -1;
            DeleteEntries([_entries[i]], T("이 기록을 삭제할까요?", "Delete this capture?"));
            return;
        }
        bool toggle = Win.IsKeyDown(Win.VK_CONTROL) || Inside(CheckRect(cell), x, y);
        bool range = Win.IsKeyDown(Win.VK_SHIFT);
        long now = Environment.TickCount64;
        bool dbl = !toggle && !range && i == _lastClickIndex && now - _lastClickTick <= User32.GetDoubleClickTime();
        _lastClickTick = now;
        _lastClickIndex = toggle || range || dbl ? -1 : i;
        Select(i, toggle, range);
        if (dbl) OpenSelected();
    }

    void OnKey(int vk)
    {
        bool ctrl = Win.IsKeyDown(Win.VK_CONTROL);
        if (ctrl && vk == 'A') { SelectAll(); return; }
        if (ctrl && vk == 'C') { CopySelected(); return; }
        int cols = Columns;
        switch (vk)
        {
            case Win.VK_ESCAPE: if (_selection.Count > 0) ClearSelection(); else Destroy(); return;
            case Win.VK_RETURN: OpenSelected(); return;
            case Win.VK_DELETE: DeleteSelected(); return;
            case 32: Select(Math.Max(0, _selected), toggle: true); return;
            case 0x25: case 0x27: case 0x26: case 0x28:
                int delta = vk switch { 0x25 => -1, 0x27 => 1, 0x26 => -cols, _ => cols };
                Select(_selected < 0 ? 0 : _selected + delta, range: Win.IsKeyDown(Win.VK_SHIFT));
                if (_selected >= 0) EnsureVisible(_selected);
                return;
        }
    }

    void Select(int i, bool toggle = false, bool range = false)
    {
        if (_entries.Count == 0) return;
        _selected = Math.Clamp(i, 0, _entries.Count - 1);
        var id = _entries[_selected].Id;
        if (!toggle) _selection.Clear();
        if (range && _anchor >= 0)
        {
            for (int k = Math.Min(_anchor, _selected); k <= Math.Max(_anchor, _selected); k++)
                _selection.Add(_entries[k].Id);
        }
        else
        {
            _anchor = _selected;
            if (!_selection.Add(id)) _selection.Remove(id);
        }
        if (!_selection.Contains(id)) _selected = _entries.FindIndex(e => _selection.Contains(e.Id));
        _status = "";
        Invalidate();
    }

    void ClearSelection()
    {
        _selection.Clear();
        _selected = _anchor = _lastClickIndex = -1;
        Invalidate();
    }

    void SelectAll()
    {
        _selection.UnionWith(_entries.Select(e => e.Id));
        if (_selected < 0 && _entries.Count > 0) _selected = _anchor = 0;
        _status = "";
        Invalidate();
    }

    HistoryEntry? Selected => _selected >= 0 && _selected < _entries.Count ? _entries[_selected] : null;

    /// <summary>사진은 편집기로, GIF·동영상은 기본 프로그램으로 연다.</summary>
    void OpenSelected()
    {
        if (Selected is not { } e) return;
        if (e.Kind == "image") _onEdit(e);
        else if (e.FilePath != null && File.Exists(e.FilePath))
            Shell32.ShellExecuteW(0, "open", e.FilePath, null, null, Win.SW_SHOW);
        else ShowStatus(T("파일이 없어요 (지워졌거나 옮겨졌어요)", "The file is missing (deleted or moved)"));
    }

    void CopySelected()
    {
        if (_selection.Count > 1) { ShowStatus(T("복사할 기록 한 개만 선택해 주세요.", "Select just one capture to copy.")); return; }
        if (Selected is not { } e) return;
        _onCopy(e);
        ShowStatus(e.Kind == "image" ? T("이미지를 클립보드에 복사했어요", "Image copied to the clipboard") : T("파일을 클립보드에 복사했어요", "File copied to the clipboard"));
    }

    void JoinSelected()
    {
        if (Confirming || _selection.Count < 2) return;
        var selected = _entries.Where(e => _selection.Contains(e.Id)).ToArray();
        if (selected.Length != _selection.Count || selected.Any(e => e.Kind != "image"))
        {
            ShowStatus(T("사진만 선택하면 이어 붙일 수 있어요.", "Select only pictures to join them."));
            return;
        }
        Confirming = true;
        try { JoinImages(selected); }
        finally { Confirming = false; }
    }

    void DeleteSelected() => DeleteEntries(_entries.Where(e => _selection.Contains(e.Id)).ToList(),
        T($"선택한 기록 {_selection.Count}개를 삭제할까요?", $"Delete the {Qty(_selection.Count, "selected capture")}?"));

    void DeleteEntries(List<HistoryEntry> entries, string question)
    {
        if (entries.Count == 0 || Confirming) return;
        Confirming = true;
        try
        {
            if (!HistoryDeleteButton.Confirm(Handle, question, HistoryStore.Summarize(entries)) || Handle == 0) return;
            var result = HistoryStore.Remove(entries);
            Reload();
            _onChanged();
            ShowStatus(result.Status);
        }
        finally { Confirming = false; }
    }

    void ShowMenu(int x, int y)
    {
        if (Selected is not { } e) return;
        bool image = e.Kind == "image";
        bool exists = e.FilePath != null && File.Exists(e.FilePath);
        nint menu = User32.CreatePopupMenu();
        User32.AppendMenuW(menu, Win.MF_STRING, 1, image ? T("다시 편집하기\tEnter", "Edit again\tEnter") : T("열기\tEnter", "Open\tEnter"));
        User32.AppendMenuW(menu, Win.MF_STRING | (_selection.Count > 1 ? 1u : 0u), 2, T("복사\tCtrl+C", "Copy\tCtrl+C"));
        if (image && _selection.Count == 1 && PinImage != null)
            User32.AppendMenuW(menu, Win.MF_STRING, 6, T("화면에 고정", "Pin to screen"));
        if (_selection.Count >= 2) User32.AppendMenuW(menu, Win.MF_STRING, 5, T("이어 붙이기…", "Join images…"));
        User32.AppendMenuW(menu, Win.MF_STRING | (exists ? 0u : 0x1u), 3, T("파일 위치 열기", "Show in folder"));
        User32.AppendMenuW(menu, Win.MF_SEPARATOR, 0, null);
        User32.AppendMenuW(menu, Win.MF_STRING, 4, T($"선택 {_selection.Count}개 삭제\tDel", $"Delete {_selection.Count} selected\tDel"));
        POINT pt = new() { X = x, Y = y };
        User32.ClientToScreen(Handle, &pt);
        int cmd = LunaMenu.Track(menu, pt.X, pt.Y, Handle);
        User32.DestroyMenu(menu);
        switch (cmd)
        {
            case 1: OpenSelected(); break;
            case 2: CopySelected(); break;
            case 3: Shell32.ShellExecuteW(0, "open", "explorer.exe", $"/select,\"{e.FilePath}\"", null, Win.SW_SHOW); break;
            case 4: DeleteSelected(); break;
            case 5: JoinSelected(); break;
            case 6: PinImage?.Invoke(e); break;
        }
    }

    void ShowStatus(string text)
    {
        _status = text;
        User32.SetTimer(Handle, StatusTimer, 4500, 0);
        Invalidate();
    }

    // ───────────────────────── 배치 / 스크롤 ─────────────────────────

    void Layout()
    {
        if (_cw <= 0 || _ch <= 0) return;
        if (_back == null || _back.Width != _cw || _back.Height != _ch)
        {
            _back?.Dispose();
            _back = new GdiSurface(_cw, _ch);
        }
        int rows = (_entries.Count + Columns - 1) / Columns;
        _contentH = rows * (CellH + Gap) + Px(20);
        ScrollBy(0);
    }

    HistoryPanel.Scrollbar? Scrollbar => HistoryPanel.GetScrollbar(new RECT(0, 0, _cw, _ch), HeaderH,
        _contentH + HeaderH, _scroll, _s);

    void ScrollBy(int dy)
    {
        if (dy != 0) _hover = _deleteHover = _lastClickIndex = -1;
        int max = Math.Max(0, _contentH - (_ch - HeaderH));
        _scroll = Math.Clamp(_scroll + dy, 0, max);
        Invalidate();
    }

    RECT CellRect(int i)
    {
        int cols = Columns;
        int gridW = cols * CellW + (cols - 1) * Gap;
        int x0 = (_cw - gridW) / 2;
        int col = i % cols, row = i / cols;
        int x = x0 + col * (CellW + Gap), y = HeaderH + Px(8) + row * (CellH + Gap) - _scroll;
        return new RECT(x, y, x + CellW, y + CellH);
    }

    void EnsureVisible(int i)
    {
        var r = CellRect(i);
        if (r.Top < HeaderH) ScrollBy(r.Top - HeaderH - Px(8));
        else if (r.Bottom > _ch) ScrollBy(r.Bottom - _ch + Px(8));
    }

    int HitCell(int x, int y)
    {
        if (y < HeaderH) return -1;
        for (int i = 0; i < _entries.Count; i++)
        {
            var r = CellRect(i);
            if (x >= r.Left && x < r.Right && y >= r.Top && y < r.Bottom) return i;
        }
        return -1;
    }

    // ───────────────────────── 그리기 ─────────────────────────

    void Invalidate()
    {
        if (Handle != 0) User32.InvalidateRect(Handle, null, 0);
    }

    static string When(DateTime t)
    {
        var today = DateTime.Today;
        if (t.Date == today) return T($"오늘 {t:HH:mm}", $"Today {t:HH:mm}");
        if (t.Date == today.AddDays(-1)) return T($"어제 {t:HH:mm}", $"Yesterday {t:HH:mm}");
        return T($"{t.Month}월 {t.Day}일 {t:HH:mm}", $"{t:MMM d HH:mm}");
    }

    void Paint()
    {
        PAINTSTRUCT ps;
        nint hdc = User32.BeginPaint(Handle, &ps);
        if (_back == null) { User32.EndPaint(Handle, &ps); return; }
        nint dc = _back.Dc;

        using (var g = new Gfx(dc))
        {
            g.FillRect(Bg, 0, 0, _cw, _ch);
            if (_entries.Count == 0)
                g.CenterText(Filtered ? T("조건에 맞는 기록이 없어요. 종류나 기간을 바꿔 보세요.", "Nothing matches. Try another type or period.") : T($"아직 기록이 없어요 · {AppSettings.Current.CaptureShortcut}로 캡처해 보세요", $"No captures yet · Press {AppSettings.Current.CaptureShortcut} to capture"), _body!, TextSub, 0, HeaderH, _cw, _ch - HeaderH);

            // 셀 배경·글자 (미리보기 그림은 아래에서 GDI로)
            for (int i = 0; i < _entries.Count; i++)
            {
                var r = CellRect(i);
                if (r.Bottom < HeaderH || r.Top > _ch) continue;
                var e = _entries[i];
                g.FillRoundRect(i == _hover ? CellHover : CellBg, r.Left, r.Top, r.Width, r.Height, Px(10));
                if (_selection.Contains(e.Id)) g.RoundRect(Accent, Px(2), r.Left + 1, r.Top + 1, r.Width - 2, r.Height - 2, Px(10));

                float ty = r.Top + Px(12) + Px(150) + Px(10);
                g.Text(When(e.Created), _body!, TextMain, r.Left + Px(12), ty);
                string info = $"{e.Width}×{e.Height}" + (e.EditedFrom != null ? T(" 수정본", " Edited") : "") + (e.Kind == "image" && e.Items.Count > 0 ? T($" · 편집 {e.Items.Count}개", $" · {Qty(e.Items.Count, "edit")}") : "");
                g.Text(info, _small!, TextSub, r.Left + Px(12), ty + Px(22));
                HistoryDeleteButton.Draw(g, r, _s, i == _deleteHover);

                if (e.Kind != "image")
                {
                    string badge = e.Kind == "gif" ? "GIF" : "MP4";
                    float bw = g.MeasureWidth(badge, _badge!) + Px(12), bh = Px(20);
                    float bx = r.Right - Px(12) - bw;
                    g.FillRoundRect(e.Kind == "gif" ? 0xFFE5484D : 0xFF0090FF, bx, ty, bw, bh, Px(5));
                    g.CenterText(badge, _badge!, 0xFFFFFFFF, bx, ty, bw, bh);
                }
            }
        }

        // 미리보기 그림 (원래 크기 그대로, 칸 가운데)
        for (int i = 0; i < _entries.Count; i++)
        {
            var r = CellRect(i);
            if (r.Bottom < HeaderH || r.Top > _ch) continue;
            int areaX = r.Left + Px(12), areaY = r.Top + Px(12), areaW = r.Width - Px(24), areaH = Px(150);
            if (_thumbs.TryGetValue(_entries[i].Id, out var t))
            {
                float k = MathF.Min(1f, MathF.Min(areaW / (float)t.Width, areaH / (float)t.Height));
                int w = (int)(t.Width * k), h = (int)(t.Height * k);
                int x = areaX + (areaW - w) / 2, y = areaY + (areaH - h) / 2;
                if (k >= 0.999f) Gdi32.BitBlt(dc, x, y, w, h, t.Dc, 0, 0, Win.SRCCOPY);
                else
                {
                    Gdi32.SetStretchBltMode(dc, Win.HALFTONE);
                    Gdi32.SetBrushOrgEx(dc, 0, 0, null);
                    Gdi32.StretchBlt(dc, x, y, w, h, t.Dc, 0, 0, t.Width, t.Height, Win.SRCCOPY);
                }
            }
        }

        using (var g = new Gfx(dc))
        {
            for (int i = 0; i < _entries.Count; i++)
            {
                var r = CellRect(i);
                if (r.Bottom <= HeaderH || r.Top >= _ch) continue;
                bool selected = _selection.Contains(_entries[i].Id);
                var box = CheckRect(r);
                g.FillRoundRect(selected ? Accent : 0xE0272732, box.Left, box.Top, box.Width, box.Height, Px(6));
                g.RoundRect(selected ? Accent : 0xFFBCBDCC, Px(1), box.Left, box.Top, box.Width, box.Height, Px(6));
                if (selected) Icons.Draw(g, IconKind.Check, box.Left + box.Width / 2f, box.Top + box.Height / 2f, Px(15), 0xFFFFFFFF);
            }
            DrawHeader(g);
            if (Scrollbar is { } bar)
            {
                var t = bar.Thumb;
                g.FillRoundRect(_thumbGrab.HasValue ? Accent : 0xFF626272, t.Left + Px(3), t.Top, t.Width - Px(6), t.Height, Px(5));
            }
        }

        Gdi32.BitBlt(hdc, 0, 0, _cw, _ch, dc, 0, 0, Win.SRCCOPY);
        User32.EndPaint(Handle, &ps);
    }
}

using LunaCapture.Graphics;
using LunaCapture.Interop;
using LunaCapture.Services;

namespace LunaCapture.Capture;

internal enum CaptureMode { Image, Record }

/// <summary>오버레이 결과: 고른 모드, 화면 좌표 영역, (이미지 모드면) 잘라낸 이미지.</summary>
internal sealed record AudioApp(nint Window, uint ProcessId, string Name);
internal sealed record OverlayResult(CaptureMode Mode, RECT ScreenRect, PixelImage? Image, string? AppName, AudioApp[] AudioApps, CaptureArea? Area = null, int DelaySeconds = 0);

/// <summary>
/// 화면을 정지시킨 뒤 어둡게 덮고, 드래그(영역) 또는 클릭(창)으로 캡처 범위를 고르게 하는 전체화면 오버레이.
/// 위쪽의 모드 버튼(사진 · 녹화)은 Tab / 숫자키 / 클릭으로 바꾼다. 녹화 형식(GIF/동영상)은 영역을 고른 뒤 설정 창에서 정한다.
/// 결과는 콜백으로 전달되고, 큰 버퍼는 즉시 해제된다.
/// </summary>
internal sealed unsafe partial class RegionOverlay : NativeWindow
{
    const int DragThreshold = 4;
    static readonly uint AccentColor = Win.Rgb(0x8B, 0x7C, 0xF6);
    static readonly uint RecordColor = Win.Rgb(0xE5, 0x48, 0x4D);
    static string[] ModeLabels => [T("사진", "Photo"), T("녹화", "Record")];
    const int ModeCount = 2;

    readonly Action<OverlayResult?> _onDone;
    CaptureMode _mode;
    readonly int _originX, _originY;
    readonly List<(nint Handle, RECT Bounds, RECT ScreenBounds)> _windows;
    readonly RECT _homeMonitor; // 모드 버튼을 띄울 모니터 (열 때 커서가 있던 곳)
    readonly RECT[] _modeRects = new RECT[ModeCount];

    GdiSurface? _frozen, _dim, _back;
    nint _accentBrush, _recordBrush, _labelBrush, _guideBrush, _font, _crossCursor;
    GdiFont? _modeFont, _hintFont, _loupeFont;
    readonly string? _repeatKey;
    readonly bool _showKeys = AppSettings.Current.ShowToolbarShortcuts;
    float _scale = 1f;

    bool _mouseDown, _dragging;
    POINT _start, _cursor;
    RECT? _selection;
    bool _finished;

    RegionOverlay(CaptureMode mode, Action<OverlayResult?> onDone, CaptureArea? previous, string? repeatKey)
    {
        _repeatKey = repeatKey;
        _mode = mode;
        _onDone = onDone;
        _previous = previous is { Available: true } ? previous : null;
        _originX = User32.GetSystemMetrics(Win.SM_XVIRTUALSCREEN);
        _originY = User32.GetSystemMetrics(Win.SM_YVIRTUALSCREEN);
        int w = User32.GetSystemMetrics(Win.SM_CXVIRTUALSCREEN);
        int h = User32.GetSystemMetrics(Win.SM_CYVIRTUALSCREEN);

        // 오버레이를 띄우기 전에 화면과 창 목록을 먼저 얼려둔다.
        _windows = CollectWindows(w, h);
        _frozen = GdiSurface.CaptureScreen(_originX, _originY, w, h);
        _dim = MakeDimmed(_frozen);
        _back = new GdiSurface(w, h);

        _accentBrush = Gdi32.CreateSolidBrush(AccentColor);
        _recordBrush = Gdi32.CreateSolidBrush(RecordColor);
        _labelBrush = Gdi32.CreateSolidBrush(Win.Rgb(0x1E, 0x1E, 0x24));
        _guideBrush = Gdi32.CreateSolidBrush(Win.Rgb(0xB0, 0xA8, 0xFF));
        _crossCursor = User32.LoadCursorW(0, Win.IDC_CROSS);

        CreateHandle(Win.WS_EX_TOPMOST | Win.WS_EX_TOOLWINDOW, Win.WS_POPUP, _originX, _originY, w, h, "LunaCapture Overlay");
        _scale = User32.GetDpiForWindow(Handle) / 96f;
        POINT pt;
        User32.GetCursorPos(&pt);
        _cursor = ToLocal(pt);
        _selection = HitWindow(_cursor)?.Bounds;
        _homeMonitor = MonitorAt(_cursor);
        _scale = Math.Min(_scale, _homeMonitor.Width / (_showKeys ? 638f : 590f));
        _font = Gdi32.CreateFontW(-(int)(14 * _scale), 0, 0, 0, 400, 0, 0, 0, 1, 0, 0, 5, 0, UiFonts.BoldFamily);
        _modeFont = new GdiFont(UiFonts.Family, 14 * _scale, bold: true);
        _hintFont = new GdiFont(UiFonts.Family, 13 * _scale, bold: false);
        _loupeFont = new GdiFont(UiFonts.Family, 12 * _scale, bold: false);

        LayoutModeButtons();

        User32.ShowWindow(Handle, Win.SW_SHOW);
        User32.ForceForeground(Handle); // PrtSc를 키보드 훅으로 받았어도 Tab·Esc가 이 창으로 오게
    }

    public static void Start(CaptureMode mode, Action<OverlayResult?> onDone, CaptureArea? previous, string? repeatKey) =>
        _ = new RegionOverlay(mode, onDone, previous, repeatKey);

    bool IsRecordingMode => _mode == CaptureMode.Record;

    void SetMode(CaptureMode mode)
    {
        _mode = mode;
        LayoutModeButtons();
        Invalidate();
    }

    /// <summary>모드 버튼들을 기준 모니터 위쪽 가운데에 배치.</summary>
    void LayoutModeButtons()
    {
        int gap = (int)(4 * _scale), height = (int)(34 * _scale);
        bool timer = !IsRecordingMode && !_creatingRegion;
        bool recall = _previous != null && !_creatingRegion;
        int mode = (int)((_showKeys ? Lang.Korean ? 74 : 90 : 70) * _scale), menu = (int)(104 * _scale);
        int previous = recall ? (int)((_showKeys ? 102 : 94) * _scale) + gap : 0;
        int delay = timer ? (int)((_showKeys ? 116 : 108) * _scale) + gap : 0;
        int confirm = Adjusting ? (int)((_showKeys ? 120 : 84) * _scale) + gap : 0;
        int total = (mode + gap) * ModeCount + menu + previous + delay + confirm;
        int x = _homeMonitor.Left + (_homeMonitor.Width - total) / 2;
        int y = _homeMonitor.Top + (int)(28 * _scale);
        if (Adjusting && _selection is { } r && r.Top < y + (int)(82 * _scale) &&
            r.Bottom < _homeMonitor.Bottom - (int)(115 * _scale))
            y = _homeMonitor.Bottom - (int)(98 * _scale);
        RECT Next(int pixels)
        {
            var box = new RECT(x, y, x + pixels, y + height);
            x += pixels + gap;
            return _lastButton = box;
        }
        for (int i = 0; i < ModeCount; i++) _modeRects[i] = Next(mode);
        _regionButton = Next(menu);
        _previousButton = recall ? Next(previous - gap) : default;
        _delayButton = timer ? Next(delay - gap) : default;
        _confirmButton = Adjusting ? Next(confirm - gap) : default;
    }

    int HitModeButton(POINT p)
    {
        for (int i = 0; i < ModeCount; i++)
        {
            var r = _modeRects[i];
            if (p.X >= r.Left && p.X < r.Right && p.Y >= r.Top && p.Y < r.Bottom) return i;
        }
        return -1;
    }

    protected override nint WndProc(uint msg, nint wParam, nint lParam)
    {
        switch (msg)
        {
            case Win.WM_ERASEBKGND:
                return 1;

            case Win.WM_PAINT:
                Paint();
                return 0;

            case Win.WM_SETCURSOR:
                User32.SetCursor(OverlayCursor());
                return 1;

            case Win.WM_MOUSEMOVE:
                _cursor = new POINT { X = Win.LoWord(lParam), Y = Win.HiWord(lParam) };
                if (_mouseDown)
                {
                    if (!_dragging && (Math.Abs(_cursor.X - _start.X) > DragThreshold || Math.Abs(_cursor.Y - _start.Y) > DragThreshold))
                        _dragging = true;
                    if (Adjusting) AdjustSelection(_cursor);
                    else if (_dragging) DragSelection(_cursor);
                }
                else if (!Adjusting)
                {
                    _selection = _creatingRegion ? null : HitWindow(_cursor)?.Bounds;
                }
                Invalidate();
                return 0;

            case Win.WM_LBUTTONDOWN:
            {
                var p = new POINT { X = Win.LoWord(lParam), Y = Win.HiWord(lParam) };
                int modeHit = HitModeButton(p);
                if (modeHit >= 0) { SetMode((CaptureMode)modeHit); return 0; }
                if (Contains(_regionButton, p)) { OpenRegionMenu(); return 0; }
                if (Contains(_previousButton, p)) { RecallArea(); return 0; }
                if (Contains(_delayButton, p)) { OpenDelayMenu(); return 0; }
                if (Adjusting)
                {
                    if (Contains(_confirmButton, p)) { Finish(_selection, area: true); return 0; }
                    if (_selection is not { } selected) return 0;
                    _edge = CaptureArea.HandleAt(selected, p, GripRadius);
                    if (_edge == default && !Contains(selected, p)) return 0;
                    _moveOrigin = selected;
                }
                _mouseDown = true;
                _dragging = false;
                _start = _end = p;
                if (Handle != 0) User32.SetCapture(Handle);
                return 0;
            }

            case Win.WM_LBUTTONUP:
            {
                if (!_mouseDown) return 0;
                _mouseDown = false;
                if (Handle != 0) User32.ReleaseCapture();
                // 드래그했으면 그 영역, 클릭만 했으면 커서 아래 창.
                var end = new POINT { X = Win.LoWord(lParam), Y = Win.HiWord(lParam) };
                if (Adjusting)
                {
                    AdjustSelection(end);
                    LayoutModeButtons();
                    _dragging = false;
                    Invalidate();
                }
                else if (_dragging || Math.Abs(end.X - _start.X) > DragThreshold || Math.Abs(end.Y - _start.Y) > DragThreshold)
                {
                    DragSelection(end);
                    var bounds = _selection!.Value;
                    _dragging = false;
                    if (bounds.Width > 1 && bounds.Height > 1)
                    {
                        if (_creatingRegion) EditRegion(bounds);
                        else if ((wParam & 4) != 0 || AppSettings.Current.AdjustCaptureArea) PreviewArea(bounds);
                        else Finish(bounds, area: true);
                    }
                    else Invalidate();
                }
                else if (!_creatingRegion && HitWindow(end) is { } window)
                    Finish(window.Bounds, window.Handle);
                return 0;
            }

            case 0x0215: // WM_CAPTURECHANGED
                if (_mouseDown)
                {
                    _mouseDown = _dragging = false;
                    if (Adjusting) _selection = _moveOrigin;
                    else _selection = null;
                    Invalidate();
                }
                return 0;

            case Win.WM_DISPLAYCHANGE: // 화면 배치가 바뀌면 이전 영역을 그대로 적용하지 않는다.
            case Win.WM_RBUTTONUP:
            case Win.WM_CLOSE:
                Finish(null);
                return 0;

            case Win.WM_KEYDOWN:
                if (HandleRegionKey((int)wParam)) return 0;
                if (_mouseDown && (int)wParam != Win.VK_ESCAPE) return 0;
                switch ((int)wParam)
                {
                    case Win.VK_ESCAPE: Finish(null); break;
                    case Win.VK_RETURN: Finish(IsRecordingMode ? MonitorAt(_cursor) : new RECT(0, 0, _frozen!.Width, _frozen.Height)); break;
                    case 0x09: // Tab: 사진 ↔ 녹화
                        SetMode(IsRecordingMode ? CaptureMode.Image : CaptureMode.Record);
                        break;
                    case '1': SetMode(CaptureMode.Image); break;
                    case '2': SetMode(CaptureMode.Record); break;
                }
                return 0;

            case Win.WM_DESTROY:
                ReleaseResources();
                return 0;
        }
        return base.WndProc(msg, wParam, lParam);
    }

    void Finish(RECT? rect, nint window = 0, bool area = false)
    {
        if (_finished) return;
        _finished = true;
        if (_mouseDown && Handle != 0) { _mouseDown = false; User32.ReleaseCapture(); }

        RECT? clipped = null;
        if (rect is { } r && _frozen != null)
        {
            r = Clip(r, _frozen.Width, _frozen.Height);
            if (r.Width > 0 && r.Height > 0) clipped = r;
        }

        OverlayResult? result = null;
        if (clipped is { } c)
        {
            var screen = ScreenRect(c);
            var selectedWindow = window;
            if (area)
            {
                var center = new POINT { X = c.Left + c.Width / 2, Y = c.Top + c.Height / 2 };
                var monitor = MonitorAt(center);
                bool fullDesktop = c.Width == _frozen!.Width && c.Height == _frozen.Height;
                bool fullMonitor = c.Left == monitor.Left && c.Top == monitor.Top &&
                    c.Right == monitor.Right && c.Bottom == monitor.Bottom;
                if (!fullDesktop && !fullMonitor) window = HitWindow(center)?.Handle ?? 0;
            }
            result = new OverlayResult(_mode, screen, _mode == CaptureMode.Image ? _frozen!.Crop(c) : null,
                CaptureFileName.AppName(window), IsRecordingMode ? AudioApps(c, selectedWindow, window) : [],
                area && !IsRecordingMode ? new CaptureArea(screen, Desktop) : null);
        }
        Destroy();
        _onDone(result);
    }

    AudioApp[] AudioApps(RECT region, nint selected, nint preferred)
    {
        var apps = new List<AudioApp>();
        var seen = new HashSet<uint>();
        Add(preferred);
        if (selected == 0)
        {
            foreach (var (window, bounds, _) in _windows)
            {
                if (bounds.Left < region.Right && bounds.Right > region.Left &&
                    bounds.Top < region.Bottom && bounds.Bottom > region.Top)
                    Add(window);
            }
        }
        return apps.ToArray();

        void Add(nint window)
        {
            uint pid = CaptureFileName.AppProcessId(window);
            if (pid == 0 || pid == Environment.ProcessId || !seen.Add(pid)) return;
            if (CaptureFileName.ProcessName(pid) is { } name) apps.Add(new AudioApp(window, pid, name));
        }
    }

    /// <summary>지점이 속한 모니터 전체 (오버레이 좌표). 녹화의 "Enter"는 이 모니터만 — 여러 모니터를 한 영상으로 묶는 건 의미가 없어서.</summary>
    RECT MonitorAt(POINT local)
    {
        if (Handle == 0) return _homeMonitor;
        var mi = new MONITORINFO { cbSize = (uint)sizeof(MONITORINFO) };
        User32.GetMonitorInfoW(User32.MonitorFromPoint(new POINT { X = local.X + _originX, Y = local.Y + _originY },
            Win.MONITOR_DEFAULTTONEAREST), &mi);
        var m = mi.rcMonitor;
        return new RECT(m.Left - _originX, m.Top - _originY, m.Right - _originX, m.Bottom - _originY);
    }

    void Paint()
    {
        PAINTSTRUCT ps;
        nint hdc = User32.BeginPaint(Handle, &ps);
        if (_back == null || _dim == null || _frozen == null) { User32.EndPaint(Handle, &ps); return; }

        nint dc = _back.Dc;
        int w = _back.Width, h = _back.Height;
        Gdi32.BitBlt(dc, 0, 0, w, h, _dim.Dc, 0, 0, Win.SRCCOPY);

        nint frameBrush = IsRecordingMode ? _recordBrush : _accentBrush;
        if (_selection is { } s)
        {
            Gdi32.BitBlt(dc, s.Left, s.Top, s.Width, s.Height, _frozen.Dc, s.Left, s.Top, Win.SRCCOPY);
            var outer = new RECT(s.Left - 1, s.Top - 1, s.Right + 1, s.Bottom + 1);
            User32.FrameRect(dc, &outer, frameBrush);
            outer = new RECT(s.Left - 2, s.Top - 2, s.Right + 2, s.Bottom + 2);
            User32.FrameRect(dc, &outer, frameBrush);
        }

        if (!_dragging && !Adjusting)
        {
            // 정밀하게 맞출 수 있도록 커서 위치에 가이드 라인.
            var hLine = new RECT(0, _cursor.Y, w, _cursor.Y + 1);
            var vLine = new RECT(_cursor.X, 0, _cursor.X + 1, h);
            User32.FillRect(dc, &hLine, _guideBrush);
            User32.FillRect(dc, &vLine, _guideBrush);
        }

        Gdi32.SelectObject(dc, _font);
        Gdi32.SetBkMode(dc, Win.TRANSPARENT);
        Gdi32.SetTextColor(dc, Win.Rgb(0xFF, 0xFF, 0xFF));

        if (_selection is { } sel)
        {
            if (Adjusting) DrawGrips(dc, sel);
            DrawLabel(dc, $"{sel.Width} × {sel.Height}", sel.Left, sel.Top - (int)(30 * _scale), sel.Top + 4);
        }
        DrawModeButtons(dc);
        if (!Adjusting && !_editingRegion && !OverButtons(_cursor)) DrawLoupe(dc);

        var pr = ps.rcPaint;
        Gdi32.BitBlt(hdc, pr.Left, pr.Top, pr.Width, pr.Height, dc, pr.Left, pr.Top, Win.SRCCOPY);
        User32.EndPaint(Handle, &ps);
    }

    /// <summary>위쪽 가운데의 [사진 | 녹화] 모드 버튼. 녹화 모드는 빨간색으로 강조.</summary>
    void DrawModeButtons(nint dc)
    {
        using var g = new Gfx(dc);
        float pad = 4 * _scale;
        var first = _modeRects[0];
        var last = _lastButton;
        g.FillRoundRect(0xF01E1E24, first.Left - pad, first.Top - pad, last.Right - first.Left + pad * 2, first.Height + pad * 2, 10 * _scale);

        for (int i = 0; i < ModeCount; i++)
        {
            var r = _modeRects[i];
            bool selected = (int)_mode == i;
            if (selected)
                g.FillRoundRect(i == 0 ? 0xFF8B7CF6 : 0xFFE5484D, r.Left, r.Top, r.Width, r.Height, 7 * _scale);
            DrawKeyButton(g, r, ModeLabels[i], i == 0 ? "1" : "2", selected ? 0xFFFFFFFF : 0xFFCACAD6);
        }

        DrawRegionButtons(g);
        string hint = CaptureHint();
        if (g.MeasureWidth(hint, _hintFont!) + 20 * _scale > _homeMonitor.Width)
            hint = _mouseDown ? T("Space로 이동하고 Shift를 누른 채 놓으면 크기를 조정해요.", "Space to move, release with Shift held to adjust the size.") : T("드래그로 영역을 선택하고 Esc로 취소해요.", "Drag to select an area. Esc to cancel.");
        float hw = g.MeasureWidth(hint, _hintFont!), hh = g.LineHeight(_hintFont!);
        float hx = (first.Left + last.Right - hw) / 2, hy = last.Bottom + 14 * _scale;
        g.FillRoundRect(0xD01E1E24, hx - 10 * _scale, hy - 5 * _scale, hw + 20 * _scale, hh + 10 * _scale, 8 * _scale);
        g.Text(hint, _hintFont!, 0xFFE6E6EC, hx, hy);

        if (RepeatHint is not { } key) return;
        string label = T("캡처 화면을 열기 전에 이 키를 누르면 직전 영역을 다시 찍어요.", "Press this key before the capture screen opens to capture the last area again.");
        float title = g.MeasureWidth(label, _hintFont!), badge = g.MeasureWidth(key, _hintFont!) + 14 * _scale;
        float width = title + badge + 30 * _scale;
        if (width > _homeMonitor.Width) return;
        float x = (first.Left + last.Right - width) / 2, y = hy + hh + 10 * _scale;
        g.FillRoundRect(0xF01E1E24, x, y, width, hh + 12 * _scale, 8 * _scale);
        g.Text(label, _hintFont!, 0xFFE6E6EC, x + 10 * _scale, y + 6 * _scale);
        g.FillRoundRect(0xFF52457F, x + width - badge - 6 * _scale, y + 3 * _scale, badge, hh + 6 * _scale, 5 * _scale);
        g.CenterText(key, _hintFont!, 0xFFFFFFFF, x + width - badge - 6 * _scale, y, badge, hh + 12 * _scale);
    }

    string? RepeatHint => !IsRecordingMode && !_creatingRegion && !_mouseDown && !Adjusting &&
        (_showKeys || Contains(_previousButton, _cursor)) ? _repeatKey : null;

    void DrawKeyButton(Gfx g, RECT r, string label, string key, uint color)
    {
        if (!_showKeys)
        {
            g.CenterText(label, _modeFont!, color, r.Left, r.Top, r.Width, r.Height);
            return;
        }
        float w = Math.Max(19 * _scale, g.MeasureWidth(key, _hintFont!) + 9 * _scale);
        float text = g.MeasureWidth(label, _modeFont!);
        float x = r.Left + (r.Width - text - w - 6 * _scale) / 2;
        g.CenterText(label, _modeFont!, color, x, r.Top, text, r.Height);
        x += text + 6 * _scale;
        g.FillRoundRect(0x80101019, x, r.Top + 7 * _scale, w, r.Height - 14 * _scale, 5 * _scale);
        g.CenterText(key, _hintFont!, 0xFFF3F0FF, x, r.Top, w, r.Height);
    }

    /// <summary>
    /// 확대경: 커서 주변 15×15 픽셀을 크게 보여 주어 경계선을 1픽셀 단위로 맞출 수 있게 한다.
    /// 가운데 칸 = 지금 커서가 가리키는 픽셀. 아래에 화면 좌표와 그 픽셀의 색을 표시.
    /// </summary>
    void DrawLoupe(nint dc)
    {
        const int Cells = 15, Half = Cells / 2;
        int cell = Math.Max(6, (int)(8 * _scale));
        int view = Cells * cell;
        int pad = (int)(5 * _scale), footer = (int)(24 * _scale), off = (int)(28 * _scale);
        // 큰 화면에서도 좌표가 색 표시와 겹치지 않게, 이 화면의 가장 긴 좌표에 맞춰 상자를 넓힌다.
        int text;
        using (var g = new Gfx(dc))
        {
            float Widest(int first, int length) => Math.Max(g.MeasureTabular($"{first}", _loupeFont!), g.MeasureTabular($"{first + length - 1}", _loupeFont!));
            float longest = Widest(_originX, _back!.Width) + Widest(_originY, _back.Height) + g.MeasureTabular(", ", _loupeFont!);
            text = (int)MathF.Ceiling(longest + g.MeasureTabular("#DDDDDD", _loupeFont!) + 28 * _scale);
        }
        int side = Math.Max(0, (text - view + 1) / 2);
        int boxW = view + (pad + side) * 2, boxH = view + pad * 2 + footer;

        // 커서 오른쪽 아래, 화면 밖으로 나가면 반대쪽으로
        int bx = _cursor.X + off, by = _cursor.Y + off;
        if (bx + boxW > _back!.Width) bx = _cursor.X - off - boxW;
        if (by + boxH > _back.Height) by = _cursor.Y - off - boxH;
        bx = Math.Max(0, bx); by = Math.Max(0, by);
        int vx = bx + pad + side, vy = by + pad;

        using (var g = new Gfx(dc))
        {
            g.FillRoundRect(0xF2141418, bx, by, boxW, boxH, 9 * _scale);
            g.FillRect(0xFF000000, vx, vy, view, view);
        }

        // 확대된 픽셀 (가장자리에서는 화면 밖 부분을 빼고 그림). 부드럽게 하지 않고 픽셀 그대로.
        int sx = _cursor.X - Half, sy = _cursor.Y - Half;
        int sx0 = Math.Max(0, sx), sy0 = Math.Max(0, sy);
        int sx1 = Math.Min(_frozen!.Width, sx + Cells), sy1 = Math.Min(_frozen.Height, sy + Cells);
        if (sx1 > sx0 && sy1 > sy0)
        {
            Gdi32.SetStretchBltMode(dc, 3 /* COLORONCOLOR: 최근접 */);
            Gdi32.StretchBlt(dc, vx + (sx0 - sx) * cell, vy + (sy0 - sy) * cell, (sx1 - sx0) * cell, (sy1 - sy0) * cell,
                _frozen.Dc, sx0, sy0, sx1 - sx0, sy1 - sy0, Win.SRCCOPY);
        }

        using (var g = new Gfx(dc))
        {
            uint guide = IsRecordingMode ? 0xB0E5484D : 0xB08B7CF6;
            float c0 = Half * cell;
            float mid = cell / 2f;
            // 가운데 칸을 지나는 가로·세로 안내선 (가운데 칸은 비워 둠)
            g.FillRect(guide, vx, vy + c0 + mid - 0.5f, c0, 1);
            g.FillRect(guide, vx + c0 + cell, vy + c0 + mid - 0.5f, view - c0 - cell, 1);
            g.FillRect(guide, vx + c0 + mid - 0.5f, vy, 1, c0);
            g.FillRect(guide, vx + c0 + mid - 0.5f, vy + c0 + cell, 1, view - c0 - cell);
            // 가운데 칸 테두리 (밝은 화면·어두운 화면 모두에서 보이게 흰색 + 검정)
            g.Rect(0xFF000000, 1, vx + c0 - 1, vy + c0 - 1, cell + 2, cell + 2);
            g.Rect(0xFFFFFFFF, 1, vx + c0, vy + c0, cell, cell);
            g.Rect(0xFF3A3A44, 1, vx - 0.5f, vy - 0.5f, view + 1, view + 1);

            // 좌표와 색
            uint px = 0;
            if (_cursor.X >= 0 && _cursor.Y >= 0 && _cursor.X < _frozen.Width && _cursor.Y < _frozen.Height)
                px = ((uint*)_frozen.Bits)[_cursor.Y * _frozen.Width + _cursor.X] & 0xFFFFFF;
            float ty = vy + view + (footer - g.LineHeight(_loupeFont!)) / 2 + 1;
            g.TextTabular($"{_cursor.X + _originX}, {_cursor.Y + _originY}", _loupeFont!, 0xFFE6E6EC, vx - side + 2, ty);
            string hex = $"#{px:X6}";
            float hexW = g.MeasureTabular(hex, _loupeFont!);
            float sw = 10 * _scale, right = vx + view + side;
            g.TextTabular(hex, _loupeFont!, 0xFFB4B4BE, right - hexW - 2, ty);
            float swY = vy + view + (footer - sw) / 2 + 1;
            g.FillRoundRect(0xFF000000 | px, right - hexW - sw - 8 * _scale, swY, sw, sw, 2 * _scale);
            g.RoundRect(0x66FFFFFF, 1, right - hexW - sw - 8 * _scale, swY, sw, sw, 2 * _scale);
        }
    }

    /// <summary>둥근 느낌의 어두운 배지에 텍스트를 그린다. 화면 밖으로 나가면 안쪽으로 밀어 넣는다.</summary>
    void DrawLabel(nint dc, string text, int x, int y, int? fallbackY)
    {
        var measure = new RECT(0, 0, 0, 0);
        User32.DrawTextW(dc, text, text.Length, &measure, Win.DT_SINGLELINE | Win.DT_CALCRECT);
        int padX = (int)(8 * _scale), padY = (int)(4 * _scale);
        int bw = measure.Width + padX * 2, bh = measure.Height + padY * 2;

        if (y < 0 && fallbackY is { } fy) y = fy;
        x = Math.Clamp(x, 0, Math.Max(0, _back!.Width - bw));
        y = Math.Clamp(y, 0, Math.Max(0, _back.Height - bh));

        var box = new RECT(x, y, x + bw, y + bh);
        User32.FillRect(dc, &box, _labelBrush);
        User32.DrawTextW(dc, text, text.Length, &box, Win.DT_SINGLELINE | Win.DT_CENTER | Win.DT_VCENTER | Win.DT_NOCLIP);
    }

    void Invalidate() { if (Handle != 0) User32.InvalidateRect(Handle, null, 0); }

    (nint Handle, RECT Bounds, RECT ScreenBounds)? HitWindow(POINT p)
    {
        foreach (var window in _windows)
        {
            if (Contains(window.Bounds, p)) return window;
        }
        return null;
    }

    POINT ToLocal(POINT screen) => new() { X = screen.X - _originX, Y = screen.Y - _originY };

    static RECT Clip(RECT r, int w, int h) =>
        new(Math.Max(0, r.Left), Math.Max(0, r.Top), Math.Min(w, r.Right), Math.Min(h, r.Bottom));

    /// <summary>보이는 최상위 창들의 실제 경계(그림자 제외)를 z-order 순서로 모은다.</summary>
    List<(nint Handle, RECT Bounds, RECT ScreenBounds)> CollectWindows(int w, int h)
    {
        var list = new List<(nint Handle, RECT Bounds, RECT ScreenBounds)>();
        for (nint hwnd = User32.GetTopWindow(0); hwnd != 0; hwnd = User32.GetWindow(hwnd, Win.GW_HWNDNEXT))
        {
            if (User32.IsWindowVisible(hwnd) == 0 || User32.IsIconic(hwnd) != 0) continue;
            if (((ulong)User32.GetWindowLongPtrW(hwnd, Win.GWL_EXSTYLE) & Win.WS_EX_TRANSPARENT) != 0) continue;

            int cloaked = 0;
            Dwmapi.DwmGetWindowAttribute(hwnd, Dwmapi.DWMWA_CLOAKED, &cloaked, sizeof(int));
            if (cloaked != 0) continue;

            RECT r;
            if (Dwmapi.DwmGetWindowAttribute(hwnd, Dwmapi.DWMWA_EXTENDED_FRAME_BOUNDS, &r, (uint)sizeof(RECT)) != 0)
                User32.GetWindowRect(hwnd, &r);

            var visible = Clip(LocalRect(r), w, h);
            if (visible.Width > 8 && visible.Height > 8) list.Add((hwnd, visible, r));
        }
        return list;
    }

    static GdiSurface MakeDimmed(GdiSurface src)
    {
        var dim = new GdiSurface(src.Width, src.Height);
        uint* s = (uint*)src.Bits;
        uint* d = (uint*)dim.Bits;
        long n = (long)src.Width * src.Height;
        for (long i = 0; i < n; i++)
        {
            // 각 채널을 약 45%로 (비트 연산으로 빠르게: x/2 - x/16)
            uint p = s[i];
            uint half = (p >> 1) & 0x7F7F7F;
            uint sixteenth = (p >> 4) & 0x0F0F0F;
            d[i] = half - sixteenth;
        }
        return dim;
    }

    void ReleaseResources()
    {
        _frozen?.Dispose(); _frozen = null;
        _dim?.Dispose(); _dim = null;
        _back?.Dispose(); _back = null;
        if (_accentBrush != 0) Gdi32.DeleteObject(_accentBrush);
        if (_recordBrush != 0) Gdi32.DeleteObject(_recordBrush);
        _modeFont?.Dispose(); _modeFont = null;
        _hintFont?.Dispose(); _hintFont = null;
        _loupeFont?.Dispose(); _loupeFont = null;
        if (_labelBrush != 0) Gdi32.DeleteObject(_labelBrush);
        if (_guideBrush != 0) Gdi32.DeleteObject(_guideBrush);
        if (_font != 0) Gdi32.DeleteObject(_font);
        _accentBrush = _recordBrush = _labelBrush = _guideBrush = _font = 0;
    }
}

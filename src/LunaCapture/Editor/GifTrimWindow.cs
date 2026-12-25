using LunaCapture.Gif;
using LunaCapture.Graphics;
using LunaCapture.Interop;

namespace LunaCapture.Editor;

/// <summary>
/// 녹화 GIF의 시간 구간과 화면 영역을 자르는 창.
/// - 미리보기 디코딩은 별도 스레드에서 하고, 가장 최근 요청만 처리한다(타임라인을 끌어도 버벅이지 않게).
/// - 중간 상태(체크포인트)를 메모리 예산 안에서 몇 장 저장해 두어 되감기를 빠르게 한다.
/// - 저장 후에도 창을 닫기 전까지 촬영 원본으로 다시 편집한다.
/// </summary>
internal sealed unsafe class GifTrimWindow : NativeWindow
{
    const uint MsgFrameReady = Win.WM_APP + 10;
    const uint MsgSaved = Win.WM_APP + 11;
    const int PanelHeight = 142;
    const nuint PlayTimer = 1;
    const long CheckpointBudget = 48L * 1024 * 1024;

    const uint Bg = 0xFF1C1C20, PanelBg = 0xFF232329, Track = 0xFF34343E, Accent = 0xFF8B7CF6, AccentHover = 0xFF9D90FF;
    const uint TextMain = 0xFFECECF1, TextSub = 0xFF9A9AA6, ItemBg = 0xFF2F2F37, ItemHover = 0xFF3B3B45;

    readonly string _path;
    readonly Action _onSaved, _openFolder;
    GifReader? _gif;

    // 디코딩 스레드 소유
    uint[] _canvas;
    readonly Dictionary<int, uint[]> _checkpoints = new();
    readonly int _checkpointEvery;
    Thread? _worker;
    readonly AutoResetEvent _wake = new(false);
    volatile int _requested;
    volatile bool _stopWorker;

    // 화면 표시용 (UI 스레드 ↔ 디코딩 스레드 공유)
    readonly object _displayLock = new();
    GdiSurface? _display;
    volatile int _displayedIndex = -1;

    // UI 상태
    int _start, _end, _playhead;
    bool _playing, _selectingCrop;
    GifCrop _crop, _beforeDrag;
    int _anchorX, _anchorY;
    Task? _saving;
    bool _saveFailed;
    (int Start, int End, GifCrop Crop) _saved;
    bool Changed => (_start, _end, _crop) != _saved;
    enum Drag { None, Start, End, Playhead, Crop }
    Drag _drag;
    string? _hover, _pressedButton;
    readonly List<(string id, RECT r, Action act)> _buttons = new();

    float _s = 1f;
    int _cw, _ch;
    RECT _preview, _track;
    GdiSurface? _back;
    GdiFont? _body, _small, _mono;
    string _status = "";

    public GifTrimWindow(string path, Action onSaved, Action openFolder)
    {
        _path = path;
        _onSaved = onSaved;
        _openFolder = openFolder;
        _gif = new GifReader(path);
        _canvas = new uint[_gif.Width * _gif.Height];
        _display = new GdiSurface(_gif.Width, _gif.Height);

        long frameBytes = (long)_gif.Width * _gif.Height * 4;
        int maxCheckpoints = (int)Math.Max(1, CheckpointBudget / frameBytes);
        _checkpointEvery = Math.Max(4, (_gif.Frames.Count + maxCheckpoints - 1) / maxCheckpoints);

        _start = 0;
        _end = _gif.Frames.Count - 1;
        _saved = (_start, _end, default);

        POINT cursor;
        User32.GetCursorPos(&cursor);
        var mi = new MONITORINFO { cbSize = (uint)sizeof(MONITORINFO) };
        User32.GetMonitorInfoW(User32.MonitorFromPoint(cursor, Win.MONITOR_DEFAULTTONEAREST), &mi);
        var work = mi.rcWork;

        const uint style = 0x00C00000 | 0x00080000 | 0x00020000; // CAPTION | SYSMENU | MINIMIZEBOX
        CreateHandle(0, style, work.Left, work.Top, 200, 200,
            T($"LunaCapture GIF 자르기 — 원본 {_gif.Width}×{_gif.Height} · {FormatTime(_gif.TotalCs)} · {FormatSize(_gif.FileLength)}", $"LunaCapture GIF trim — original {_gif.Width}×{_gif.Height} · {FormatTime(_gif.TotalCs)} · {FormatSize(_gif.FileLength)}"));
        int dark = 1;
        Dwmapi.DwmSetWindowAttribute(Handle, Dwmapi.DWMWA_USE_IMMERSIVE_DARK_MODE, &dark, sizeof(int));
        _s = User32.GetDpiForWindow(Handle) / 96f;
        _body = new GdiFont(UiFonts.Medium, 14 * _s, false);
        _small = new GdiFont(UiFonts.Medium, 13 * _s, false);
        _mono = new GdiFont(UiFonts.Family, 14 * _s, false); // 시간 표시: 숫자 폭 고정

        // 미리보기 크기: 화면의 70% 안, 원본보다 크게는 안 함
        int maxW = (int)(work.Width * 0.7), maxH = Math.Max(1, (int)(work.Height * 0.7) - Px(PanelHeight + 8));
        float zoom = MathF.Min(1f, MathF.Min(maxW / (float)_gif.Width, maxH / (float)_gif.Height));
        int pw = Math.Max(Px(580), (int)(_gif.Width * zoom) + Px(32));
        int ph = (int)(_gif.Height * zoom) + Px(32) + Px(PanelHeight);
        var r = new RECT(0, 0, pw, ph);
        User32.AdjustWindowRectExForDpi(&r, style, 0, 0, User32.GetDpiForWindow(Handle));
        User32.SetWindowPos(Handle, 0, work.Left + (work.Width - r.Width) / 2, work.Top + (work.Height - r.Height) / 2,
            r.Width, r.Height, Win.SWP_NOZORDER | Win.SWP_NOACTIVATE);

        StartWorkerAgain();

        User32.ShowWindow(Handle, Win.SW_SHOW);
        User32.ForceForeground(Handle);
    }

    int Px(float v) => (int)MathF.Round(v * _s);
    int FrameCount => _gif!.Frames.Count;

    // ───────────────────────── 디코딩 스레드 ─────────────────────────

    void Request(int index)
    {
        _requested = Math.Clamp(index, 0, FrameCount - 1);
        _wake.Set();
    }

    void WorkerLoop()
    {
        var gif = _gif!;
        fixed (uint* canvas = _canvas)
        {
            gif.Reset(canvas);
            while (!_stopWorker)
            {
                _wake.WaitOne();
                if (_stopWorker) break;
                try
                {
                    SeekTo(gif, canvas);
                }
                catch (Exception ex)
                {
                    Log.Error(ex);
                }
            }
        }
    }

    /// <summary>요청된 프레임까지 디코딩해서 표시용 서피스에 복사. 도중에 요청이 바뀌면 바로 따라간다.</summary>
    void SeekTo(GifReader gif, uint* canvas)
    {
        while (!_stopWorker)
        {
            int target = _requested;
            int cur = gif.DecodedIndex;

            // 뒤로 가야 하거나, 가까운 체크포인트가 더 앞서 있으면 거기서 시작
            int best = -1;
            foreach (var k in _checkpoints.Keys)
                if (k <= target && k > best) best = k;
            if (target < cur || best > cur)
            {
                if (best >= 0)
                {
                    fixed (uint* cp = _checkpoints[best]) Buffer.MemoryCopy(cp, canvas, _canvas.Length * 4L, _canvas.Length * 4L);
                    gif.RestoreState(best);
                }
                else
                {
                    gif.Reset(canvas);
                }
            }

            while (gif.DecodedIndex < target && _requested == target && !_stopWorker)
            {
                gif.DecodeNext(canvas);
                int idx = gif.DecodedIndex;
                if (idx % _checkpointEvery == 0 && !_checkpoints.ContainsKey(idx))
                    _checkpoints[idx] = (uint[])_canvas.Clone();
            }

            if (_requested != target) continue; // 그새 다른 곳을 요청함

            lock (_displayLock)
            {
                if (_display != null)
                    Buffer.MemoryCopy(canvas, _display.Bits, _canvas.Length * 4L, _canvas.Length * 4L);
            }
            _displayedIndex = target;
            User32.PostMessageW(Handle, MsgFrameReady, target, 0);
            return;
        }
    }

    // ───────────────────────── 메시지 ─────────────────────────

    protected override nint WndProc(uint msg, nint wParam, nint lParam)
    {
        if (_saving != null && msg is (Win.WM_KEYDOWN or Win.WM_LBUTTONDOWN or Win.WM_LBUTTONUP
            or Win.WM_MOUSEMOVE or Win.WM_CLOSE)) return 0;
        switch (msg)
        {
            case MsgSaved:
                FinishSave();
                return 0;
            case Win.WM_ERASEBKGND:
                return 1;

            case Win.WM_PAINT:
                Paint();
                return 0;

            case Win.WM_SIZE:
                _cw = Win.LoWord(lParam) & 0xFFFF;
                _ch = Win.HiWord(lParam) & 0xFFFF;
                Layout();
                return 0;

            case MsgFrameReady:
                Invalidate();
                if (_playing) ScheduleNextFrame((int)wParam);
                return 0;

            case Win.WM_TIMER:
                if (wParam == (nint)PlayTimer)
                {
                    User32.KillTimer(Handle, PlayTimer);
                    if (_playing)
                    {
                        _playhead = _playhead >= _end ? _start : _playhead + 1;
                        Request(_playhead);
                    }
                }
                return 0;

            case Win.WM_SETCURSOR:
                if (Win.LoWord(lParam) == Win.HTCLIENT)
                {
                    POINT p;
                    User32.GetCursorPos(&p);
                    User32.ScreenToClient(Handle, &p);
                    bool hand = HitButton(p.X, p.Y) != null || HitHandle(p.X, p.Y) != Drag.None;
                    User32.SetCursor(User32.LoadCursorW(0, hand ? Win.IDC_HAND :
                        _selectingCrop && InPreview(p.X, p.Y) ? Win.IDC_CROSS : Win.IDC_ARROW));
                    return 1;
                }
                break;

            case Win.WM_MOUSEMOVE:
                OnMouseMove(Win.LoWord(lParam), Win.HiWord(lParam));
                return 0;

            case Win.WM_LBUTTONDOWN:
                OnMouseDown(Win.LoWord(lParam), Win.HiWord(lParam));
                return 0;

            case Win.WM_LBUTTONUP:
                if (_drag != Drag.None)
                {
                    if (_drag == Drag.Crop && UpdateCrop(Win.LoWord(lParam), Win.HiWord(lParam)))
                        _selectingCrop = false;
                    _drag = Drag.None;
                    User32.ReleaseCapture();
                    Invalidate();
                }
                else if (_pressedButton is { } pressed)
                {
                    _pressedButton = null;
                    User32.ReleaseCapture();
                    if (HitButton(Win.LoWord(lParam), Win.HiWord(lParam)) is { } b && b.id == pressed) b.act();
                }
                return 0;

            case 0x0215: // WM_CAPTURECHANGED
                _pressedButton = null;
                if (_drag == Drag.Crop) _crop = _beforeDrag;
                _drag = Drag.None;
                Invalidate();
                return 0;

            case Win.WM_KEYDOWN:
                OnKey((int)wParam);
                return 0;

            case Win.WM_CLOSE:
                Close();
                return 0;

            case Win.WM_DESTROY:
                Shutdown();
                return 0;
        }
        return base.WndProc(msg, wParam, lParam);
    }

    void ScheduleNextFrame(int shown)
    {
        int delay = _gif!.Frames[shown].DelayCs;
        User32.SetTimer(Handle, PlayTimer, (uint)Math.Max(20, (delay < 2 ? 10 : delay) * 10), 0);
    }

    void OnKey(int vk)
    {
        if (vk == Win.VK_ESCAPE && _selectingCrop)
        {
            _selectingCrop = false;
            if (_drag != Drag.None || _pressedButton != null) User32.ReleaseCapture();
            Invalidate();
            return;
        }
        if (_drag != Drag.None)
        {
            if (vk == Win.VK_ESCAPE) User32.ReleaseCapture();
            return;
        }
        switch (vk)
        {
            case 0x20: TogglePlay(); break;                                   // Space
            case 0x25: SetPlayhead(_playhead - 1); break;                     // ←
            case 0x27: SetPlayhead(_playhead + 1); break;                     // →
            case 0x24: SetPlayhead(_start); break;                            // Home
            case 0x23: SetPlayhead(_end); break;                              // End
            case 0xDB: _start = Math.Min(_playhead, _end); Invalidate(); break; // [
            case 0xDD: _end = Math.Max(_playhead, _start); Invalidate(); break; // ]
            case Win.VK_RETURN: Save(); break;
            case Win.VK_ESCAPE: Close(); break;
        }
    }

    void ToggleCrop()
    {
        _selectingCrop = !_selectingCrop;
        if (_selectingCrop && _playing) TogglePlay();
        Invalidate();
    }

    void OnMouseDown(int x, int y)
    {
        if (HitButton(x, y) is { } button)
        {
            _pressedButton = button.id;
            User32.SetCapture(Handle);
            return;
        }
        if (_selectingCrop && InPreview(x, y))
        {
            if (_playing) TogglePlay();
            _anchorX = x;
            _anchorY = y;
            _beforeDrag = _crop;
            _drag = Drag.Crop;
            User32.SetCapture(Handle);
            return;
        }
        var h = HitHandle(x, y);
        if (h != Drag.None)
        {
            _drag = h;
            User32.SetCapture(Handle);
            return;
        }
        if (y >= _track.Top - Px(10) && y <= _track.Bottom + Px(10))
        {
            _drag = Drag.Playhead;
            User32.SetCapture(Handle);
            OnMouseMove(x, y);
        }
    }

    void OnMouseMove(int x, int y)
    {
        string? hover = HitButton(x, y)?.id;
        if (hover != _hover) { _hover = hover; Invalidate(); }

        if (_drag == Drag.None) return;
        if (_drag == Drag.Crop) { UpdateCrop(x, y); return; }
        int f = FrameAtX(x);
        switch (_drag)
        {
            case Drag.Start:
                _start = Math.Min(f, _end);
                SetPlayhead(_start);
                break;
            case Drag.End:
                _end = Math.Max(f, _start);
                SetPlayhead(_end);
                break;
            case Drag.Playhead:
                SetPlayhead(f);
                break;
        }
    }

    bool InPreview(int x, int y) => x >= _preview.Left && x < _preview.Right && y >= _preview.Top && y < _preview.Bottom;

    bool UpdateCrop(int x, int y)
    {
        var p = _preview;
        x = Math.Clamp(x, p.Left, p.Right - 1);
        y = Math.Clamp(y, p.Top, p.Bottom - 1);
        if (x == _anchorX && y == _anchorY) { _crop = _beforeDrag; Invalidate(); return false; }
        int w = _gif!.Width, h = _gif.Height;
        int left = (Math.Min(x, _anchorX) - p.Left) * w / p.Width;
        int top = (Math.Min(y, _anchorY) - p.Top) * h / p.Height;
        int right = ((Math.Max(x, _anchorX) + 1 - p.Left) * w + p.Width - 1) / p.Width;
        int bottom = ((Math.Max(y, _anchorY) + 1 - p.Top) * h + p.Height - 1) / p.Height;
        _crop = right - left == w && bottom - top == h ? default : new(left, top, right - left, bottom - top);
        Invalidate();
        return true;
    }

    void SetPlayhead(int frame)
    {
        _playhead = Math.Clamp(frame, 0, FrameCount - 1);
        Request(_playhead);
        Invalidate();
    }

    void TogglePlay()
    {
        _playing = !_playing;
        if (_playing)
        {
            if (_playhead < _start || _playhead >= _end) _playhead = _start;
            Request(_playhead);
        }
        else
        {
            User32.KillTimer(Handle, PlayTimer);
        }
        Invalidate();
    }

    // ───────────────────────── 타임라인 좌표 ─────────────────────────

    float XAtCs(int cs) => _track.Left + _track.Width * (cs / (float)Math.Max(1, _gif!.TotalCs));

    float XOfFrameStart(int f) => XAtCs(_gif!.Frames[f].StartCs);

    float XOfFrameEnd(int f)
    {
        var fr = _gif!.Frames[f];
        return XAtCs(fr.StartCs + (fr.DelayCs < 2 ? 10 : fr.DelayCs));
    }

    int FrameAtX(int x)
    {
        int cs = (int)((x - _track.Left) / (float)Math.Max(1, _track.Width) * _gif!.TotalCs);
        var frames = _gif.Frames;
        int lo = 0, hi = frames.Count - 1;
        while (lo < hi)
        {
            int mid = (lo + hi + 1) / 2;
            if (frames[mid].StartCs <= cs) lo = mid; else hi = mid - 1;
        }
        return lo;
    }

    Drag HitHandle(int x, int y)
    {
        if (y < _track.Top - Px(14) || y > _track.Bottom + Px(14)) return Drag.None;
        float sx = XOfFrameStart(_start), ex = XOfFrameEnd(_end);
        if (Math.Abs(x - sx) <= Px(9)) return Drag.Start;
        if (Math.Abs(x - ex) <= Px(9)) return Drag.End;
        return Drag.None;
    }

    (string id, RECT r, Action act)? HitButton(int x, int y)
    {
        foreach (var b in _buttons)
            if (x >= b.r.Left && x < b.r.Right && y >= b.r.Top && y < b.r.Bottom) return b;
        return null;
    }

    // ───────────────────────── 그리기 ─────────────────────────

    void Layout()
    {
        if (_cw <= 0 || _ch <= 0) return;
        if (_back == null || _back.Width != _cw || _back.Height != _ch)
        {
            _back?.Dispose();
            _back = new GdiSurface(_cw, _ch);
        }
        int panelH = Px(PanelHeight), pad = Px(16);
        int availW = _cw - pad * 2, availH = _ch - panelH - pad * 2;
        float zoom = MathF.Min(1f, MathF.Min(availW / (float)_gif!.Width, availH / (float)_gif.Height));
        int pw = Math.Max(1, (int)(_gif.Width * zoom)), ph = Math.Max(1, (int)(_gif.Height * zoom));
        int px = (_cw - pw) / 2, py = pad + (availH - ph) / 2;
        _preview = new RECT(px, py, px + pw, py + ph);

        int ty = _ch - panelH + Px(22);
        _track = new RECT(pad + Px(8), ty, _cw - pad - Px(8), ty + Px(8));
        Invalidate();
    }

    void Paint()
    {
        PAINTSTRUCT ps;
        nint hdc = User32.BeginPaint(Handle, &ps);
        if (_back == null || _gif == null) { User32.EndPaint(Handle, &ps); return; }

        nint dc = _back.Dc;
        int panelTop = _ch - Px(PanelHeight);
        using (var g = new Gfx(dc))
        {
            g.FillRect(Bg, 0, 0, _cw, _ch);
            g.FillRect(PanelBg, 0, panelTop, _cw, _ch - panelTop);
            g.FillRect(0xFF3A3A44, _preview.Left - 1, _preview.Top - 1, _preview.Width + 2, _preview.Height + 2);
        }

        lock (_displayLock)
        {
            if (_display != null)
            {
                Gdi32.SetStretchBltMode(dc, Win.HALFTONE);
                Gdi32.SetBrushOrgEx(dc, 0, 0, null);
                Gdi32.StretchBlt(dc, _preview.Left, _preview.Top, _preview.Width, _preview.Height,
                    _display.Dc, 0, 0, _display.Width, _display.Height, Win.SRCCOPY);
            }
        }

        using (var g = new Gfx(dc))
        {
            if (_selectingCrop && _drag != Drag.Crop)
            {
                int inset = Px(2);
                g.Rect(AccentHover, Px(2), _preview.Left - inset, _preview.Top - inset,
                    _preview.Width + 2 * inset, _preview.Height + 2 * inset);
            }
            else if (_crop != default) DrawCrop(g);
            DrawTimeline(g);
            DrawControls(g, panelTop);
        }

        Gdi32.BitBlt(hdc, 0, 0, _cw, _ch, dc, 0, 0, Win.SRCCOPY);
        User32.EndPaint(Handle, &ps);
    }

    void DrawCrop(Gfx g)
    {
        var p = _preview;
        float sx = p.Width / (float)_gif!.Width, sy = p.Height / (float)_gif.Height;
        float x = p.Left + _crop.X * sx, y = p.Top + _crop.Y * sy;
        float w = _crop.Width * sx, h = _crop.Height * sy;
        const uint shade = 0x99000000;
        g.FillRect(shade, p.Left, p.Top, p.Width, y - p.Top);
        g.FillRect(shade, p.Left, y + h, p.Width, Math.Max(0, p.Bottom - y - h));
        g.FillRect(shade, p.Left, y, x - p.Left, h);
        g.FillRect(shade, x + w, y, Math.Max(0, p.Right - x - w), h);
        float line = Math.Min(Px(2), Math.Min(w, h));
        g.FillRect(AccentHover, x, y, w, line);
        g.FillRect(AccentHover, x, y + h - line, w, line);
        g.FillRect(AccentHover, x, y, line, h);
        g.FillRect(AccentHover, x + w - line, y, line, h);
    }

    void DrawTimeline(Gfx g)
    {
        var t = _track;
        g.FillRoundRect(Track, t.Left, t.Top, t.Width, t.Height, t.Height / 2f);

        float sx = XOfFrameStart(_start), ex = XOfFrameEnd(_end);
        g.FillRect(Accent, sx, t.Top, Math.Max(2, ex - sx), t.Height);

        // 잘려 나갈 부분 표시
        g.FillRect(0x66000000, t.Left, t.Top, sx - t.Left, t.Height);
        g.FillRect(0x66000000, ex, t.Top, t.Right - ex, t.Height);

        // 손잡이
        float hw = Px(6), hh = Px(22);
        foreach (var (x, id) in new[] { (sx, "start"), (ex, "end") })
        {
            g.FillRoundRect(0xFFFFFFFF, x - hw / 2, t.Top + t.Height / 2f - hh / 2, hw, hh, hw / 2);
        }

        // 재생 위치
        float px = XOfFrameStart(_playhead);
        g.FillRect(0xFFFFC53D, px - 1, t.Top - Px(7), 2, t.Height + Px(14));
    }

    void DrawControls(Gfx g, int panelTop)
    {
        _buttons.Clear();
        int pad = Px(16), bh = Px(32), y = _ch - pad - bh;

        var play = new RECT(pad, y, pad + bh, y + bh);
        Button(g, "play", play, "", TogglePlay, icon: _playing ? IconKind.Pause : IconKind.Play);

        var gif = _gif!;
        int selCs = gif.Frames[_end].StartCs + Delay(_end) - gif.Frames[_start].StartCs;
        string size = _crop == default ? T($"{gif.Width}×{gif.Height} · 약 {FormatSize(EstimateSize())}", $"{gif.Width}×{gif.Height} · about {FormatSize(EstimateSize())}") :
            T($"크롭 {_crop.Width}×{_crop.Height} px", $"Crop {_crop.Width}×{_crop.Height} px");
        string info = T($"{FormatTime(gif.Frames[_playhead].StartCs)}   ·   선택 {FormatTime(gif.Frames[_start].StartCs)} – {FormatTime(gif.Frames[_end].StartCs + Delay(_end))}  ({FormatTime(selCs)})   ·   {size}", $"{FormatTime(gif.Frames[_playhead].StartCs)}   ·   Selected {FormatTime(gif.Frames[_start].StartCs)} – {FormatTime(gif.Frames[_end].StartCs + Delay(_end))}  ({FormatTime(selCs)})   ·   {size}");
        g.TextTabular(info, _mono!, TextMain, pad, panelTop + Px(41));

        var crop = new RECT(play.Right + Px(8), y, play.Right + Px(Services.Lang.Korean ? 112 : 122), y + bh);
        var reset = new RECT(crop.Right + Px(8), y, crop.Right + Px(Services.Lang.Korean ? 92 : 72), y + bh);
        var save = new RECT(_cw - pad - Px(110), y, _cw - pad, y + bh);
        var cancel = new RECT(save.Left - Px(80), y, save.Left - Px(8), y + bh);
        var folder = new RECT(cancel.Left - Px(100), y, cancel.Left - Px(8), y + bh);
        Button(g, "crop", crop, _selectingCrop ? T("선택 취소", "Cancel crop") : _crop == default ? T("크롭", "Crop") : T("크롭 변경", "Edit crop"),
            ToggleCrop, primary: _selectingCrop, icon: _selectingCrop ? IconKind.Close : IconKind.Crop);
        if (_crop != default && !_selectingCrop)
            Button(g, "reset", reset, T("크롭 해제", "Reset"), () => { _crop = default; Invalidate(); });
        Button(g, "folder", folder, T("저장 폴더", "Open folder"), _openFolder);
        Button(g, "cancel", cancel, T("닫기", "Close"), Close);
        Button(g, "save", save, T("잘라서 저장", "Save GIF"), Save, primary: true, enabled: Changed && !_selectingCrop);

        string hint = _saving != null ? T("GIF 저장 중…", "Saving GIF…") :
            _selectingCrop ? T("크롭 모드 · 미리보기에서 남길 영역을 드래그하세요.   Esc로 취소", "Drag over the part you want to keep.   Esc to cancel") :
            _saveFailed || (!Changed && _status.Length > 0) ? _status :
            _crop != default ? T("선택한 영역만 저장돼요. ‘크롭 변경’으로 다시 선택할 수 있어요.", "Only the selected area is saved. Use “Edit crop” to select again.") :
            T("크롭 버튼으로 화면 선택 · 손잡이로 구간 선택 · Space 재생 · ←→ 한 장씩 · [ ] 시작/끝", "Drag the handles to trim · Space to play · ←→ one frame · [ ] start/end");
        g.Text(hint, _small!, _selectingCrop ? 0xFFC5BDFF : _saveFailed ? 0xFFFF8686 : TextSub, pad, panelTop + Px(66));
    }

    int Delay(int f) => _gif!.Frames[f].DelayCs < 2 ? 10 : _gif.Frames[f].DelayCs;

    long EstimateSize()
    {
        var gif = _gif!;
        // 시작 프레임은 전체 화면으로 다시 압축(대략 첫 프레임 크기), 나머지는 원본 그대로
        long first = gif.Frames[0].End - gif.Frames[0].Start;
        long rest = _end > _start ? gif.Frames[_end].End - gif.Frames[_start + 1].Start : 0;
        return gif.HeaderEnd + first + rest + 1;
    }

    void Button(Gfx g, string id, RECT r, string text, Action act, bool primary = false, bool enabled = true, IconKind icon = IconKind.None)
    {
        enabled &= _saving == null;
        if (enabled) _buttons.Add((id, r, act));
        uint bg = primary ? (enabled ? (_hover == id ? AccentHover : Accent) : ItemBg) : (_hover == id ? ItemHover : ItemBg);
        g.FillRoundRect(bg, r.Left, r.Top, r.Width, r.Height, Px(6));
        uint fg = enabled ? (primary ? 0xFFFFFFFF : TextMain) : TextSub;
        if (icon != IconKind.None && text.Length > 0)
        {
            float offset = Px(22), labelWidth = g.MeasureWidth(text, _body!);
            float left = r.Left + (r.Width - labelWidth - offset) / 2;
            Icons.Draw(g, icon, left + Px(7), r.Top + r.Height / 2f, Px(14), fg);
            g.CenterText(text, _body!, fg, left + offset, r.Top, labelWidth, r.Height);
        }
        else if (icon != IconKind.None) Icons.Draw(g, icon, r.Left + r.Width / 2f, r.Top + r.Height / 2f, Px(12), fg);
        else g.CenterText(text, _body!, fg, r.Left, r.Top, r.Width, r.Height);
    }

    void Invalidate()
    {
        if (Handle != 0) User32.InvalidateRect(Handle, null, 0);
    }

    static string FormatTime(int cs) => $"{cs / 6000:00}:{cs / 100 % 60:00}.{cs / 10 % 10}";

    static string FormatSize(long bytes) => bytes >= 1024 * 1024 ? $"{bytes / 1048576.0:0.0}MB" : $"{bytes / 1024}KB";

    // ───────────────────────── 저장 ─────────────────────────

    void Save()
    {
        if (!Changed || _selectingCrop || _saving != null || _drag != Drag.None) return;
        if (_playing) TogglePlay();
        _saveFailed = false;
        _saving = Task.Run(WriteSelection);
        Invalidate();
    }

    void WriteSelection()
    {
        try
        {
            StopWorker();
            var gif = _gif!;
            fixed (uint* canvas = _canvas)
            {
                if (_start > 0)
                {
                    PrepareStart(gif, canvas);
                }
                gif.SaveSelection(_path, _start, _end, _crop, _canvas);
            }
        }
        finally
        {
            User32.PostMessageW(Handle, MsgSaved, 0, 0);
        }
    }

    void PrepareStart(GifReader gif, uint* canvas)
    {
        int best = -1;
        foreach (var k in _checkpoints.Keys) if (k <= _start && k > best) best = k;
        if (gif.DecodedIndex > _start || best > gif.DecodedIndex)
        {
            if (best >= 0)
            {
                fixed (uint* cp = _checkpoints[best]) Buffer.MemoryCopy(cp, canvas, _canvas.Length * 4L, _canvas.Length * 4L);
                gif.RestoreState(best);
            }
            else gif.Reset(canvas);
        }
        while (gif.DecodedIndex < _start) gif.DecodeNext(canvas);
    }

    void FinishSave()
    {
        if (_saving == null) return;
        var task = _saving;
        _saving = null;
        try
        {
            task.GetAwaiter().GetResult();
            _saved = (_start, _end, _crop);
            _status = T("저장 완료 · 창을 닫기 전까지 녹화 원본에서 다시 편집할 수 있어요.", "Saved · You can keep editing the original recording until you close this window.");
        }
        catch (Exception ex)
        {
            Log.Error(ex);
            _saveFailed = true;
            _status = T("저장 실패 · " + ex.Message, "Couldn't save · " + ex.Message);
        }
        StartWorkerAgain();
        Invalidate();
        if (!_saveFailed)
        {
            try { _onSaved(); } catch (Exception ex) { Log.Error(ex); }
        }
    }

    void StartWorkerAgain()
    {
        _stopWorker = false;
        _worker = new Thread(WorkerLoop) { Name = "GIF preview", IsBackground = true };
        _worker.Start();
        Request(_playhead);
    }

    bool _closed;

    void Close()
    {
        if (_closed) return;
        _closed = true;
        Destroy();
        Services.MemoryTrimmer.Trim();
    }

    void StopWorker()
    {
        _stopWorker = true;
        _wake.Set();
        _worker?.Join();
        _worker = null;
    }

    void Shutdown()
    {
        User32.KillTimer(Handle, PlayTimer);
        try { _saving?.GetAwaiter().GetResult(); } catch (Exception ex) { Log.Error(ex); }
        StopWorker();
        _wake.Dispose();
        _gif?.Dispose();
        _gif = null;
        lock (_displayLock)
        {
            _display?.Dispose();
            _display = null;
        }
        _back?.Dispose();
        _back = null;
        _checkpoints.Clear();
        _canvas = [];
        _body?.Dispose(); _small?.Dispose(); _mono?.Dispose();
    }
}

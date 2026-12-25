using LunaCapture.Graphics;
using LunaCapture.Interop;
using LunaCapture.Services;

namespace LunaCapture.Editor;

/// <summary>
/// 캡처 직후 열리는 간단 편집기. 주석은 이미지 좌표로 보관하고, 창을 닫으면 결과 이미지를 콜백으로 넘긴다.
/// (편집한 게 없으면 null)
/// </summary>
internal sealed unsafe partial class EditorWindow : NativeWindow
{
    static readonly float[] LineWidths = [2.5f, 4.5f, 8f];
    float _textSize = 24f;
    const uint CanvasBg = 0xFF1C1C20, ImageBorder = 0xFF3A3A44;
    const nuint StatusTimer = 1;

    PixelImage _base;
    bool _hasTransparency;
    EditorDocument _doc;
    internal string? CurrentHistoryId => _doc.HistoryId;
    internal Action? HistoryDeleted { get; init; }
    readonly Func<HistoryEntry, EditorDocument?>? _openEntry; // 기록 패널에서 다른 캡처를 열 때
    HistoryPanel? _panel;
    readonly Action _onClosed;
    readonly List<Annotation> _items = new();
    // 되돌리기: 바뀌기 직전의 주석 목록 전체를 복사해 둔다(주석 수가 적어 가볍다). 옮기기·수정·삭제도 모두 되돌릴 수 있다.
    // 원본과 처리한 그림의 픽셀은 제자리에서 고치지 않으므로 참조만 보관한다.
    CanvasHistory? _canvasHistory;
    readonly record struct EditState(CanvasHistory? Canvas, List<Annotation> Items, ViewPosition? View);
    readonly Stack<EditState> _undo = new(), _redo = new();

    // 선택 (그려 둔 주석을 클릭해서 옮기거나 고치기)
    enum DragMode { None, Draw, Move, BadgeMove, Handle, Marquee, MarqueeMove, ObjectMarquee, ObjectMove, ObjectResize }
    Annotation? _selected;
    DragMode _mode;
    int _handle = -1;
    PointF _dragLast;
    bool _dragChanged;
    const int MouseShift = 0x0004; // MK_SHIFT
    const int MouseCtrl = 0x0008; // MK_CONTROL
    int _straightPenStart = -1;
    bool? _penHorizontal;
    PointF _lastPenPointer;
    int _editIndex;
    bool _reEditing;            // 텍스트·말풍선·도형을 더블클릭해 다시 편집하는 중
    bool _typing;               // 글자 입력 중 (도형을 그리는 중과 구분: 도형도 TextAnnotation이라서)
    TextAnnotation? Editing => _typing ? _active as TextAnnotation : null;
    long _lastClickTick;
    POINT _lastClickPos;
    Annotation? _lastClickItem;
    readonly Toolbar _toolbar = new();
    internal Func<string?>? RepeatKey { init => _toolbar.RepeatKey = value; }
    Tool PropertyTool => _objectSelection.Count > 1 ? Tool.Objects : (_selected ?? Editing) switch
    {
        RectAnnotation or BubbleAnnotation => Tool.Rect,
        ArrowAnnotation => Tool.Arrow,
        TextAnnotation => Tool.Text,
        PenAnnotation pen => pen.Highlighter ? Tool.Highlighter : Tool.Pen,
        NumberAnnotation => Tool.Number,
        StickerAnnotation => Tool.Sticker,
        MosaicAnnotation => Tool.Mosaic,
        null => _tool,
        _ => Tool.Objects
    };

    GdiSurface? _committed, _work, _back;
    Annotation? _active;
    bool _dragging;
    bool _closing;

    Tool _tool = Tool.Rect;
    static StickerKind s_sticker = EmojiCatalog.Restore(AppSettings.Current.Sticker);
    static readonly float[] StickerSizes = [36f, 52f, 72f];
    uint _color = AppSettings.Current.SelectedColor;
    int _thickness = 1;
    float _scale = 1f;
    float _zoom = 1f;
    int _imgX, _imgY, _dispW, _dispH;
    int _clientW, _clientH;
    nint _imeContext;

    /// <param name="openEntry">캡처 기록 패널에서 항목을 눌렀을 때 그 캡처를 문서로 만들어 준다 (null이면 패널 없음)</param>
    public EditorWindow(EditorDocument doc, string status, Action onClosed, Func<HistoryEntry, EditorDocument?>? openEntry = null, Action? showSettings = null,
        Func<nint, EditorDocument?>? pickDocument = null, EditorOutput? output = null)
    {
        _output = output ?? new EditorOutput();
        _doc = doc;
        _base = doc.Original;
        _hasTransparency = _base.HasTransparency();
        _onClosed = onClosed;
        _showSettings = showSettings;
        _openEntry = openEntry;
        _pickDocument = pickDocument;
        _items.AddRange(doc.Items);
        RestoreMaskView();
        var image = _base;

        _committed = new GdiSurface(image.Width, image.Height);
        _work = new GdiSurface(image.Width, image.Height);
        CopyBaseInto(_committed);
        Composer.DrawAll(_committed, _items);

        if (openEntry != null && AppSettings.Current.HistoryMax > 0)
        {
            _panel = new HistoryPanel { CurrentId = doc.HistoryId };
            _panel.Load();
        }

        // 저장한 위치의 모니터에 복원한다. 첫 실행만 커서 위치를 따른다.
        POINT cursor;
        User32.GetCursorPos(&cursor);
        var settings = AppSettings.Current;
        bool restore = settings.EditorLeft.HasValue && settings.EditorTop.HasValue && settings.EditorWidth > 0 && settings.EditorHeight > 0;
        if (restore) cursor = new POINT { X = settings.EditorLeft!.Value, Y = settings.EditorTop!.Value };
        var mi = new MONITORINFO { cbSize = (uint)sizeof(MONITORINFO) };
        User32.GetMonitorInfoW(User32.MonitorFromPoint(cursor, Win.MONITOR_DEFAULTTONEAREST), &mi);
        var work = mi.rcWork;

        CreateHandle(Win.WS_EX_ACCEPTFILES, Win.WS_OVERLAPPEDWINDOW, work.Left, work.Top, 200, 200, DocumentTitle());
        int dark = 1;
        Dwmapi.DwmSetWindowAttribute(Handle, Dwmapi.DWMWA_USE_IMMERSIVE_DARK_MODE, &dark, sizeof(int));

        // 단축키(A, R…)가 한글 입력 상태에서도 먹도록, 텍스트 입력 중이 아닐 때는 IME를 떼어 둔다.
        _imeContext = Imm32.ImmAssociateContext(Handle, 0);

        ApplyScale(User32.GetDpiForWindow(Handle) / 96f);
        _toolbar.Status = status;
        if (restore)
        {
            int w = Math.Min(Math.Max(settings.EditorWidth, _toolbar.MinWidth + (int)(20 * _scale)), work.Width), h = Math.Min(settings.EditorHeight, work.Height);
            int x = Math.Clamp(settings.EditorLeft!.Value, work.Left, work.Right - w);
            int y = Math.Clamp(settings.EditorTop!.Value, work.Top, work.Bottom - h);
            User32.SetWindowPos(Handle, 0, x, y, w, h, Win.SWP_NOZORDER | Win.SWP_NOACTIVATE);
        }
        else PlaceWindow(work);

        if (output != null) return; // 격리 검사에서는 시스템 입력과 창 활성화를 사용하지 않는다.
        int show = restore && settings.EditorMaximized ? Win.SW_MAXIMIZE : Win.SW_SHOW;
        User32.ShowWindow(Handle, show);
        // 숨김 상태로 시작하면 Windows가 첫 ShowWindow의 표시 모드를 덮어쓸 수 있다.
        BringToFront(show);
        User32.SetTimer(Handle, StatusTimer, 3000, 0);
    }

    void ApplyScale(float scale)
    {
        _scale = scale;
        _toolbar.SetScale(scale);
        _toolbar.MixedShapes = MixedShapes;
        _toolbar.Layout((int)(1180 * scale), PropertyTool, ShapeColorsActive, ToolbarSelectionCount);
        _barFont?.Dispose();
        _barFont = new GdiFont(UiFonts.Medium, 14 * scale, bold: false);
        _panel?.SetScale(scale);
    }

    bool PanelShown => _panel != null && Services.AppSettings.Current.EditorHistoryPanel;
    int PanelWidth => PanelShown ? (int)(HistoryPanel.BaseWidth * _scale) : 0;

    /// <summary>
    /// 지금 문서를 (바뀐 게 있으면) 저장하고 다른 캡처로 바꾼다. 창은 그대로, 그림·주석·되돌리기 기록만 교체.
    /// </summary>
    bool SwitchTo(EditorDocument doc, Func<bool>? verifyJoinSources = null, string? status = null)
    {
        if (_photoJob != null) return false;
        if (MovingObjects || _dragging && (_active is ArrowAnnotation || MovingLineHandle)) OnMouseUp();
        FinishSizeInput(true);
        if (!FinishNumberEdit(true)) return false;
        CommitText();
        if (!SaveIfChanged() || verifyJoinSources?.Invoke() == false) return false;
        EnsureCanvasSurfaces(doc.Original.Width, doc.Original.Height);
        _doc = doc;
        _lastClickItem = null;
        _lastClickTick = 0;
        if (doc.OpenedFileName != null || doc.BlankCanvas || verifyJoinSources != null || status != null) _tool = Tool.Rect;
        _base = doc.Original;
        _canvasHistory = null;
        _shapeKind = ShapeKind.Rect;
        _shapeStroke = _shapeFill = null;
        _shapeWidth = _shapeFont = null;
        _paintingStyle = false;
        _items.Clear();
        _items.AddRange(doc.Items);
        _undo.Clear();
        _redo.Clear();
        ClearSelection();
        _active = null;
        _marquee = null;
        _stripOpen = false;
        RestoreMaskView();
        _drawingTail = TailDir.None;
        if (_panel != null) { _panel.CurrentId = doc.HistoryId; _panel.RevealCurrent(); }
        SetBase(_base);
        _output.Reset();
        ShowStatus(status ?? (verifyJoinSources != null ? JoinedStatus : doc.BlankCanvas ? BlankCanvasStatus :
            doc.OpenedFileName != null ? FileOpenedStatus : HistoryOpenedStatus));
        return true;
    }

    readonly EditorOutput _output;

    bool HasEdits => _undo.Count != 0 || (_redo.Count != 0 && _doc.OpenedFileName == null && !_doc.BlankCanvas);

    string CompletionTip()
    {
        bool newInput = Editing is { } text && (text.IsMeaningful || text.Composing.Length > 0);
        if (_numberEditing is { } number)
        {
            if (!int.TryParse(_numberDraft, out int n) || n < 1) return T("번호를 확인한 뒤 다시 시도해 주세요.", "Check the number and try again.");
            newInput = n != number.Number;
        }
        bool needsOutput = newInput || HasEdits || (_doc.PendingCapture && !_output.HasWholeResult);
        return _output.CompletionTip(needsOutput, newInput, Editing != null || _numberEditing != null);
    }

    bool ConfirmDiscard() => _output.HasWholeResult || _output.Confirm(Handle,
        _output.Partial
            ? T("이미지의 일부만 저장하거나 복사했어요. 지금 닫으면 전체 편집본은 남지 않아요.\n\n전체 이미지는 Ctrl+Shift+C로 복사하거나 Ctrl+Shift+S로 저장할 수 있어요. 이 작업을 버릴까요?", "You saved or copied only part of the image. If you close now, the full edited image is lost.\n\nPress Ctrl+Shift+C to copy the whole image or Ctrl+Shift+S to save it. Discard this work?")
            : T("저장하거나 복사하지 않은 이미지가 있어요. 이 작업을 버릴까요?", "This image hasn't been saved or copied. Discard this work?"),
        T("이미지 확인", "Unsaved image"), T("버리기", "Discard"));

    /// <summary>바꾼 게 있으면 문서의 저장 동작(파일·클립보드·기록 갱신)을 부른다.</summary>
    bool SaveIfChanged(bool allowDiscard = false)
    {
        // 직접 연 파일은 모든 편집을 되돌린 경우에도 별도 사본을 만들지 않는다.
        if (!HasEdits)
        {
            if (!_doc.PendingCapture || _output.HasWholeResult) return true;
            if (AppSettings.Current.ManualOnly) return ConfirmDiscard();
        }
        var settings = AppSettings.Current;
        if (!settings.AutoSaveImage && !settings.KeepHistory && (!settings.AutoCopyImage || _output.Copied))
            return ConfirmDiscard();
        string? previousId = _doc.HistoryId;
        try { _doc.Save(Composite(), _base, Snapshot(), _output.Copied); }
        catch (Exception ex)
        {
            Log.Error(ex);
            string error = T("편집한 이미지를 저장하거나 복사하는 중에 문제가 생겼어요.\n" + ex.Message, "Something went wrong while saving or copying your edited image.\n" + ex.Message);
            if (allowDiscard)
                return _output.Confirm(Handle, T(error + "\n\n저장하지 않고 닫을까요?", error + "\n\nClose without saving?"),
                    T("편집본 저장 실패", "Couldn't save your edits"), T("저장 없이 닫기", "Close without saving"));
            _output.Error(Handle, T(error + "\n계속 편집할 수 있어요.", error + "\nYou can keep editing."));
            return false;
        }
        _undo.Clear();
        _redo.Clear();
        try
        {
            if (_panel != null) _panel.CurrentId = _doc.HistoryId;
            if (previousId != null && previousId == _doc.HistoryId) _panel?.RefreshThumb(previousId);
            else _panel?.Load();
        }
        catch (Exception ex) { Log.Error(ex); }
        return true;
    }

    string DocumentTitle() => _doc.OpenedFileName is { } name
        ? T($"LunaCapture 편집 — {name} ({_base.Width}×{_base.Height}, 원본 유지)", $"LunaCapture Editor — {name} ({_base.Width}×{_base.Height}, original kept)")
        : T($"LunaCapture 편집 — {_base.Width}×{_base.Height}", $"LunaCapture Editor — {_base.Width}×{_base.Height}");

    void SetWindowTitle(string title)
    {
        fixed (char* t = title) SetWindowTextW(Handle, t);
    }

    internal void BringToFront(int show = Win.SW_SHOW)
    {
        if (User32.IsIconic(Handle) != 0)
            User32.ShowWindow(Handle, show == Win.SW_MAXIMIZE ? show : Win.SW_RESTORE);
        else if (User32.IsWindowVisible(Handle) == 0)
            User32.ShowWindow(Handle, show);
        User32.ForceForeground(Handle);
    }

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    static extern int SetWindowTextW(nint hwnd, char* text);

    void OnPanelClick(int x, int y)
    {
        if (_panel!.UseScrollbar(x, y))
        {
            if (_panel.IsScrolling) User32.SetCapture(Handle);
            Invalidate();
            return;
        }
        int deleteIndex = _panel!.HitDelete(x, y);
        if (deleteIndex >= 0)
        {
            var target = _panel.EntryAt(deleteIndex);
            if (target != null && HistoryDeleteButton.Delete(Handle, target))
            {
                _panel.Load();
                HistoryDeleted?.Invoke();
                ShowStatus(T("기록만 삭제했어요. 저장한 파일은 그대로 남아 있어요.", "Removed from history. Your saved files are still there."));
                Invalidate();
            }
            return;
        }
        var e = _panel!.EntryAt(_panel.Hit(x, y));
        if (e == null || e.Id == _doc.HistoryId) return;
        if (e.Kind != "image")
        {
            if (e.FilePath != null && File.Exists(e.FilePath)) Shell32.ShellExecuteW(0, "open", e.FilePath, null, null, Win.SW_SHOW);
            else ShowStatus(T("파일이 없어요 (지워졌거나 옮겨졌어요)", "The file is missing (deleted or moved)"));
            return;
        }
        var doc = _openEntry!(e);
        if (doc == null) { ShowStatus(T("이 캡처의 원본을 찾을 수 없어요", "Couldn't find the original of this capture")); return; }
        SwitchTo(doc);
    }

    void EndHistoryScroll(bool releaseCapture = true)
    {
        if (_panel?.IsScrolling != true) return;
        _panel.EndScrolling();
        if (releaseCapture) User32.ReleaseCapture();
        Invalidate();
    }

    void PlaceWindow(RECT work)
    {
        int pad = (int)(16 * _scale);
        int availW = (int)(work.Width * 0.9) - pad * 2 - PanelWidth;
        int availH = (int)(work.Height * 0.9) - _toolbar.Height - pad * 2;
        float zoom = MathF.Min(1f, MathF.Min((float)availW / _base.Width, (float)availH / _base.Height));

        int cw = Math.Max((int)(1180 * _scale), (int)(_base.Width * zoom) + pad * 2 + PanelWidth);
        int ch = _toolbar.Height + Math.Max((int)(_base.Height * zoom) + pad * 2, (int)(200 * _scale));

        var r = new RECT(0, 0, cw, ch);
        User32.AdjustWindowRectExForDpi(&r, Win.WS_OVERLAPPEDWINDOW, 0, 0, User32.GetDpiForWindow(Handle));
        int w = Math.Min(r.Width, work.Width), h = Math.Min(r.Height, work.Height);
        User32.SetWindowPos(Handle, 0, work.Left + (work.Width - w) / 2, work.Top + (work.Height - h) / 2, w, h,
            Win.SWP_NOZORDER | Win.SWP_NOACTIVATE);
    }

    // ───────────────────────── 메시지 처리 ─────────────────────────

    protected override nint WndProc(uint msg, nint wParam, nint lParam)
    {
        if (_photoJob != null)
        {
            // 처리 중에는 입력 원본을 고정하고 창 이동, 크기 조절과 취소만 허용한다.
            if (msg == Win.WM_KEYDOWN && wParam == Win.VK_ESCAPE ||
                msg == Win.WM_LBUTTONDOWN && HitPhotoCancel(Win.LoWord(lParam), Win.HiWord(lParam)))
            {
                CancelPhoto();
                return 0;
            }
            if (msg is >= Win.WM_MOUSEMOVE and <= 0x020E or Win.WM_KEYDOWN or Win.WM_CHAR or Win.WM_IME_COMPOSITION ||
                msg == 0x0104 && Win.IsKeyDown(Win.VK_CONTROL)) return 0;
            if (msg == Win.WM_CLOSE) CancelPhoto(notify: false);
        }
        switch (msg)
        {
            case Win.WM_DROPFILES:
                DropImages(wParam);
                return 0;
            case Win.WM_ERASEBKGND:
                return 1;

            case Win.WM_PAINT:
                Paint();
                return 0;

            case Win.WM_SIZE:
                OnResize(Win.LoWord(lParam) & 0xFFFF, Win.HiWord(lParam) & 0xFFFF);
                return 0;

            case Win.WM_GETMINMAXINFO:
            {
                var min = (POINT*)((byte*)lParam + sizeof(POINT) * 3); // MINMAXINFO.ptMinTrackSize
                min->X = _toolbar.MinWidth + (int)(20 * _scale);
                min->Y = _toolbar.Height + (int)(208 * _scale);
                return 0;
            }

            case Win.WM_DPICHANGED:
            {
                ApplyScale(Win.HiWord(wParam) / 96f);
                var r = (RECT*)lParam;
                User32.SetWindowPos(Handle, 0, r->Left, r->Top, r->Width, r->Height, Win.SWP_NOZORDER | Win.SWP_NOACTIVATE);
                return 0;
            }

            case Win.WM_SETCURSOR:
                if (Win.LoWord(lParam) == Win.HTCLIENT)
                {
                    UpdateCursor();
                    return 1;
                }
                break;

            case 0x0207: // WM_MBUTTONDOWN
                StartPan(Win.LoWord(lParam), Win.HiWord(lParam));
                return 0;
            case 0x0208: // WM_MBUTTONUP
                StopPan();
                return 0;
            case 0x020A: // WM_MOUSEWHEEL
            {
                var wp = new POINT { X = Win.LoWord(lParam), Y = Win.HiWord(lParam) };
                User32.ScreenToClient(Handle, &wp);
                if (ScrollEmoji(wp.X, wp.Y, Win.HiWord(wParam))) return 0;
                if (PanelShown && !_panel!.IsScrolling && _panel.Contains(wp.X, wp.Y))
                {
                    _panel.Scroll(-Win.HiWord(wParam) * (int)(90 * _scale) / 120);
                    Invalidate();
                }
                else if (OnCanvas(wp.X, wp.Y))
                    ZoomAt(wp.X, wp.Y, Win.HiWord(wParam) / 120f);
                return 0;
            }

            case Win.WM_MOUSELEAVE:
                _toolbar.HoverIndex = -1;
                Invalidate();
                return 0;

            case Win.WM_MOUSEMOVE:
                OnMouseMove(Win.LoWord(lParam), Win.HiWord(lParam), (wParam & MouseShift) != 0);
                return 0;

            case Win.WM_LBUTTONDOWN:
                OnMouseDown(Win.LoWord(lParam), Win.HiWord(lParam), (wParam & MouseShift) != 0, (wParam & MouseCtrl) != 0);
                return 0;

            case Win.WM_LBUTTONUP:
                if (_opacityDrag != null) { TrackOpacity(Win.LoWord(lParam)); EndOpacity(true); return 0; }
                if (_emojiDrag.HasValue) { DragEmojiScroll(Win.HiWord(lParam)); EndEmojiScroll(); return 0; }
                if (_panel?.IsScrolling == true)
                {
                    _panel.DragScrollbar(Win.HiWord(lParam));
                    EndHistoryScroll();
                }
                else if (_maskStrengthDraft.HasValue)
                {
                    TrackMaskStrength(Win.LoWord(lParam));
                    EndMaskStrength(apply: true);
                }
                else
                {
                    if (MovingObjects || _dragging && (_active is ArrowAnnotation or RectAnnotation or PenAnnotation || MovingLineHandle || MovingTail))
                        OnMouseMove(Win.LoWord(lParam), Win.HiWord(lParam),
                            (wParam & MouseShift) != 0 || (_active is PenAnnotation && _straightPenStart >= 0));
                    OnMouseUp();
                }
                return 0;
            case 0x0215: // WM_CAPTURECHANGED
                if (MovingObjects) CancelMove(release: false);
                _panOrigin = null;
                EndOpacity(false, releaseCapture: false);
                if (_dragging && (_active is ArrowAnnotation or RectAnnotation or PenAnnotation || MovingLineHandle || MovingTail)) CancelDrawingDrag(release: false);
                _emojiDrag = null;
                EndHistoryScroll(releaseCapture: false);
                EndMaskStrength(apply: false, releaseCapture: false);
                if (_dragging && _mode == DragMode.ObjectResize)
                {
                    _dragging = false;
                    _mode = DragMode.None;
                    FinishObjectResize();
                }
                return 0;

            case Win.WM_RBUTTONUP:
                if (_opacityDrag != null) EndOpacity(false);
                else if (_maskStrengthDraft.HasValue) EndMaskStrength(apply: false);
                else OnRightClick(Win.LoWord(lParam), Win.HiWord(lParam));
                return 0;

            case 0x0101 when (int)wParam == Win.VK_SHIFT && _linePointer.HasValue: // WM_KEYUP
                UpdateLineShift(false);
                return 0;
            case 0x0104 when Win.IsKeyDown(Win.VK_CONTROL) && (int)wParam is 'C' or 'V': // WM_SYSKEYDOWN
            case Win.WM_KEYDOWN:
                if (((int)wParam == Win.VK_ESCAPE || (int)wParam == MaskViewKey && ShowMaskViewControl)
                    && ((long)lParam & (1L << 30)) != 0) return 0;
                OnKeyDown((int)wParam, Win.IsKeyDown(Win.VK_CONTROL), Win.IsKeyDown(Win.VK_SHIFT), ((long)lParam & (1L << 30)) != 0, Win.IsKeyDown(0x12));
                return 0;

            case Win.WM_CHAR:
                OnChar((char)wParam);
                return 0;

            case Win.WM_IME_SETCONTEXT:
                // 기본 조합 창을 숨기고 우리가 직접 이미지 위에 그린다.
                return base.WndProc(msg, wParam, lParam & ~unchecked((nint)Imm32.ISC_SHOWUICOMPOSITIONWINDOW));

            case Win.WM_IME_STARTCOMPOSITION:
                return 0;

            case Win.WM_IME_COMPOSITION:
                OnImeComposition((uint)lParam);
                return 0;

            case Win.WM_IME_ENDCOMPOSITION:
                if (Editing is { } t) { t.Composing = ""; RenderActive(); }
                return 0;

            case Win.WM_TIMER:
                if (wParam == (nint)PhotoTimer) { TickPhoto(); return 0; }
                if (wParam == (nint)StatusTimer)
                {
                    User32.KillTimer(Handle, StatusTimer);
                    _toolbar.Status = "";
                    Invalidate();
                }
                return 0;

            case 0x0008: // WM_KILLFOCUS
                FinishSizeInput(true);
                return 0;
            case Win.WM_CLOSE:
                Close(allowDiscard: true);
                return 0;

            case Win.WM_DESTROY:
                CancelPhoto(notify: false);
                Imm32.ImmAssociateContext(Handle, _imeContext);
                User32.KillTimer(Handle, StatusTimer);
                ReleaseResources();
                return 0;
        }
        return base.WndProc(msg, wParam, lParam);
    }

    // ───────────────────────── 마우스 ─────────────────────────

    void OnMouseMove(int x, int y, bool shift)
    {
        if (_panOrigin != null) { PanTo(x, y); return; }
        if (_opacityDrag != null) { TrackOpacity(x); return; }
        if (_emojiDrag.HasValue) { DragEmojiScroll(y); return; }
        int order = HitShapeOrder(x, y);
        if (_orderHover != order) { _orderHover = order; Invalidate(); }
        if (HasStrip && StripMode == 1) HoverEmoji(HitStrip(x, y));
        if (HasStrip && (StripMode == 3 || _stylesOpen) && HitStrip(x, y) is var cell && cell != _shapeHover)
        {
            _shapeHover = cell;
            Invalidate();
        }
        if (_panel?.IsScrolling == true) { _panel.DragScrollbar(y); Invalidate(); return; }
        if (_maskStrengthDraft.HasValue) { TrackMaskStrength(x); return; }
        if (PanelShown && !_dragging && _panel!.SetHover(x, y)) Invalidate();
        int hover = y < _toolbar.Height && !_dragging ? _toolbar.HitTest(x, y) : -1;
        if (hover != _toolbar.HoverIndex)
        {
            if (hover >= 0 && _toolbar.HoverIndex < 0)
            {
                var track = new TRACKMOUSEEVENT { cbSize = (uint)sizeof(TRACKMOUSEEVENT), dwFlags = 2 /* TME_LEAVE */, hwndTrack = Handle };
                User32.TrackMouseEvent(&track);
            }
            _toolbar.HoverIndex = hover;
            Invalidate();
        }

        if (_marquee != null && !_dragging && HitBar(x, y) is var bh && bh != _barHover)
        {
            _barHover = bh;
            if (bh >= 0) ShowStatus(BarActions[bh].Tip);
            Invalidate();
        }

        if (!_dragging)
        {
            if (_tool == Tool.Arrow && y >= _toolbar.Height && !(PanelShown && _panel!.Contains(x, y)) &&
                !(HasStrip && HitStrip(x, y) >= 0))
            {
                var hoverPort = FindPort(ToImage(x, y));
                ShowPorts(hoverPort.Shape, hoverPort.Side);
            }
            else ShowPorts(null, null);
            return;
        }
        var p = ToImage(x, y);
        if (_mode == DragMode.ObjectMarquee)
        {
            _objectMarquee = ClampToImage(Geo.FromPoints(_objectAnchor, p));
            Invalidate();
            return;
        }
        if (MovingObjects) { DragObjects(p, Win.IsKeyDown(0x12 /* Alt */)); return; }
        if (_mode == DragMode.ObjectResize) { ResizeObjects(p); return; }
        if (_mode is DragMode.Marquee or DragMode.MarqueeMove)
        {
            DragMarquee(p);
            return;
        }
        if (_mode is DragMode.BadgeMove or DragMode.Handle)
        {
            DragSelected(p, shift);
            return;
        }
        if (_active == null) return;
        switch (_active)
        {
            case ArrowAnnotation a: SetEndpoint(a, false, p, shift); break;
            case RectAnnotation r:
                r.B = ShapePoint(p);
                if (_drawingTail != TailDir.None) r.SetTail(_drawingTail, _scale);
                break;
            case MosaicAnnotation m:
                m.B = new(Math.Clamp(p.X, 0, _base.Width), Math.Clamp(p.Y, 0, _base.Height));
                break;
            case NumberAnnotation n: n.End = p; n.HasBox = MathF.Abs(p.X - n.Center.X) > 4 && MathF.Abs(p.Y - n.Center.Y) > 4; break;
            case PenAnnotation pen: ExtendPen(pen, p, shift); break;
        }
        RenderActive();
    }

    void ExtendPen(PenAnnotation pen, PointF p, bool shift)
    {
        if (!shift)
        {
            // Shift만 놓았을 때는 마우스와 직선 끝 사이에 짧은 사선이 붙지 않게 한다.
            _straightPenStart = -1;
            if (p.X == _lastPenPointer.X && p.Y == _lastPenPointer.Y) return;
            _lastPenPointer = p;
            pen.Add(p);
            return;
        }

        _lastPenPointer = p;
        if (_straightPenStart < 0)
        {
            _straightPenStart = pen.Points.Count - 1;
            _penHorizontal = null;
        }
        var start = pen.Points[_straightPenStart];
        float dx = MathF.Abs(p.X - start.X), dy = MathF.Abs(p.Y - start.Y);
        // 처음 몇 픽셀의 떨림은 무시하고, 방향이 정해지면 끝점 하나만 교체한다.
        if (_penHorizontal == null && MathF.Max(dx, dy) * _zoom > 4 * _scale)
            _penHorizontal = dx >= dy;
        if (pen.Points.Count > _straightPenStart + 1) pen.Points.RemoveAt(_straightPenStart + 1);
        pen.Add((_penHorizontal ?? (dx >= dy)) ? new(p.X, start.Y) : new(start.X, p.Y));
    }

    void OnMouseDown(int x, int y, bool shift = false, bool ctrl = false)
    {
        if (_dragging || _panOrigin != null || _opacityDrag != null || !FinishNumberEdit(true)) return;
        FinishSizeInput(true);
        if (y < _toolbar.Height)
        {
            int i = _toolbar.HitTest(x, y);
            if (i >= 0)
            {
                var item = _toolbar.Items[i];
                OnToolbarClick(item);
            }
            return;
        }
        if (_paintingStyle)
        {
            if (OnCanvas(x,y)) { PaintTarget(ToImage(x,y), shift); return; }
            StopPainting();
        }
        if (HitShapeOrder(x, y) is var order and >= 0)
        {
            Reorder((ZMove)order);
            return;
        }
        if (HitStrip(x, y) is var si and >= 0)
        {
            if (_stylesOpen) { ClickStyle(si); return; }
            if (PaintOpen) { ClickPaint(si, x); return; }
            if (StripMode == 1) { ClickEmoji(si, y); return; }
            if (StripMode == 5 && si is StrengthSlider or GlowSlider)
            {
                BeginMaskStrength(x, glow: si == GlowSlider);
                return;
            }
            OnStripClick(si);
            return;
        }
        if (HasStrip && StripRect() is var strip && x >= strip.Left && x < strip.Right && y >= strip.Top && y < strip.Bottom) return;
        if (_stripOpen)
        {
            _stripOpen = false;
            Invalidate();
        }
        if (PanelShown && _panel!.Contains(x, y))
        {
            OnPanelClick(x, y);
            return;
        }
        if (_marquee != null && HitBar(x, y) is var bi and >= 0)
        {
            RunBarAction(bi);
            return;
        }

        CommitText();
        var p = ToImage(x, y);
        if ((_tool is Tool.Objects or Tool.Rect) && Win.IsKeyDown(0x12 /* Alt */) && CycleOverlap(p)) return;
        if (_tool == Tool.Objects) { OnObjectToolDown(x, y, p, shift, ctrl); return; }
        _objectSelection.Clear();
        if (_tool == Tool.Select)
        {
            OnSelectToolDown(x, y, p);
            return;
        }
        var maskOptions = _tool == Tool.Mosaic ? CurrentMaskOptions : default;
        // 바깥 가림에서는 겹치는 예외 영역도 바로 그릴 수 있다. 편집은 V로 전환한다.
        bool startAtPort = _tool == Tool.Arrow && !(_selected is ArrowAnnotation && HitHandle(x, y) >= 0)
            && FindPort(p).Side.HasValue;
        // R에서는 기존 도형 위에서도 새 도형을 그린다. 클릭과 드래그는 놓을 때 구별한다.
        bool drawShape = _tool == Tool.Rect && HitHandle(x, y) < 0;
        bool drawMask = _tool == Tool.Mosaic && HitHandle(x, y) < 0 && HitItem(p) is not MosaicAnnotation;
        // Shift 직선은 기존 주석 위에서 시작해도 아래 객체를 옮기지 않는다.
        bool drawStraight = shift && (_tool is Tool.Pen or Tool.Highlighter ||
            _tool == Tool.Arrow && LineStyle.Route == LineRoute.Straight && HitHandle(x, y) < 0);
        if (maskOptions.Outside || drawMask || startAtPort || drawShape || drawStraight) ClearSelection();
        else if (TrySelectAt(x, y, p)) return;
        if (!drawShape && !startAtPort && (p.X < 0 || p.Y < 0 || p.X >= _base.Width || p.Y >= _base.Height)) return;

        uint color = _color;
        float width = LineWidths[_thickness] * _scale;

        switch (_tool)
        {
            case Tool.Arrow:
                var style = LineStyle;
                var line = new ArrowAnnotation { Color = color, Width = width, Route = style.Route, Start = style.Start, End = style.End };
                SetEndpoint(line, true, p);
                line.To = line.From;
                _active = line;
                break;
            case Tool.Rect:
                _shapeDown = new POINT { X = x, Y = y };
                _active = NewShape(ShapePoint(p), ShapePoint(p));
                break;
            case Tool.Mosaic:
                // 기존 가림 객체에서 시작했으면 선택을 해제한 뒤에도 같은 설정으로 그린다.
                RememberMaskMode(maskOptions);
                if (maskOptions.Outside) _showMaskResult = false;
                _active = NewMask(p, maskOptions);
                break;
            case Tool.Pen:
            case Tool.Highlighter:
            {
                bool hl = _tool == Tool.Highlighter;
                var pen = new PenAnnotation
                {
                    Color = hl ? (color & 0x00FFFFFF) | ((color >> 24) * 112 / 255) << 24 : color,
                    Width = hl ? (LineWidths[_thickness] * 3 + 8) * _scale : width,
                    Highlighter = hl,
                };
                pen.Add(p);
                _straightPenStart = drawStraight ? 0 : -1;
                _penHorizontal = null;
                _lastPenPointer = p;
                _active = pen;
                break;
            }
            case Tool.Text:
                StartText(p);
                return;
            case Tool.Number:
                _active = new NumberAnnotation { Number = NextNumber(_items, new RectF(0, 0, _base.Width, _base.Height)), Center = p, End = p, Size = 32 * _scale, FontSize = Math.Clamp(AppSettings.Current.NumberFontSize, 8, 144) * _scale, Quadrant = AppSettings.Clamp(AppSettings.Current.NumberQuadrant, 4), Color = color, Width = width, Square = AppSettings.Current.NumberSquare, Glow = AppSettings.Current.NumberGlow };
                break;
            case Tool.Sticker:
                if (AppSettings.Current.RememberSticker((int)s_sticker)) AppSettings.Save();
                Commit(new StickerAnnotation { Kind = s_sticker, Center = p, Size = StickerSizes[_thickness] * _scale });
                return;
        }

        _dragging = true;
        _mode = DragMode.Draw;
        User32.SetCapture(Handle);
        RenderActive();
    }

    void OnMouseUp()
    {
        if (!_dragging) return;
        if (MovingLineHandle && _dragChanged && _selected is { IsMeaningful: false })
        {
            CancelDrawingDrag();
            return;
        }
        ShowPorts(null, null);
        _lineBeforeDrag = null;
        _angleStep = null;
        _linePointer = null;
        _dragging = false;
        User32.ReleaseCapture();
        if (_mode == DragMode.ObjectResize)
        {
            _mode = DragMode.None;
            FinishObjectResize();
            return;
        }
        if (_mode == DragMode.ObjectMarquee)
        {
            _mode = DragMode.None;
            FinishObjectMarquee();
            return;
        }
        if (_mode is DragMode.Move or DragMode.ObjectMove)
        {
            FinishMove(cancel: false);
            _mode = DragMode.None;
            Invalidate();
            return;
        }
        if (_mode == DragMode.Marquee)
        {
            _mode = DragMode.None;
            if (_marquee is { } m && (m.Width < 2 || m.Height < 2)) _marquee = null;
            if (_marquee != null) ShowStatus(T("선택한 영역을 Ctrl+C로 복사하거나 Ctrl+S로 저장할 수 있어요.", "Press Ctrl+C to copy the selected area or Ctrl+S to save it."));
            Invalidate();
            return;
        }
        if (_mode != DragMode.Draw)
        {
            _mode = DragMode.None;
            Invalidate();
            return;
        }
        _mode = DragMode.None;
        var a = _active;
        _active = null;
        if (a != null && a.IsMeaningful)
        {
            Commit(a);
            if (a is RectAnnotation { Tail: not null })
            {
                _selected = a;
                ShowStatus(TailHint);
            }
        }
        else
        {
            if (a is RectAnnotation)
                TrySelectAt(_shapeDown.X, _shapeDown.Y, ToImage(_shapeDown.X, _shapeDown.Y), clickOnly: true);
            Invalidate();
        }
    }

    void UpdateCursor()
    {
        POINT pt;
        User32.GetCursorPos(&pt);
        User32.ScreenToClient(Handle, &pt);
        int id;
        if (_photoJob != null) id = HitPhotoCancel(pt.X, pt.Y) ? Win.IDC_HAND : Win.IDC_ARROW;
        else if (_panOrigin != null) id = 32646;
        else if (MovingLineHandle && _lineBeforeDrag != null)
            id = HandleCursor(_lineBeforeDrag, _handle);
        else if (pt.Y < _toolbar.Height)
            id = _toolbar.HitTest(pt.X, pt.Y) >= 0 ? Win.IDC_HAND : Win.IDC_ARROW;
        else if (_paintingStyle && OnCanvas(pt.X, pt.Y)) id = Win.IDC_CROSS;
        else if (_panel?.IsScrolling == true || HitStrip(pt.X, pt.Y) >= 0 || HitShapeOrder(pt.X, pt.Y) >= 0 ||
            (PanelShown && (_panel!.Hit(pt.X, pt.Y) >= 0 || _panel.HitScrollbar(pt.X, pt.Y))))
            id = Win.IDC_HAND;
        else if (PanelShown && _panel!.Contains(pt.X, pt.Y))
            id = Win.IDC_ARROW;
        else if (_tool == Tool.Arrow && FindPort(ToImage(pt.X, pt.Y)).Side.HasValue)
            id = Win.IDC_CROSS;
        else if (OutsideMaskTool)
            id = Win.IDC_CROSS;
        else if (_marquee != null && HitBar(pt.X, pt.Y) >= 0)
            id = Win.IDC_HAND;
        else if (_marquee != null && HitMarqueeHandle(pt.X, pt.Y) is var mh and >= 0)
            id = mh is 1 or 2 ? 32643 : 32642;
        else if (_mode == DragMode.MarqueeMove || (!_dragging && _marquee is { } mq && Geo.Inside(mq, ToImage(pt.X, pt.Y))))
            id = 32646;
        else if (_mode == DragMode.ObjectResize)
            id = _objectResizeCorner is 1 or 2 ? 32643 : 32642;
        else if (HitObjectResizeHandle(pt.X, pt.Y) is var groupHandle and >= 0)
            id = groupHandle is 1 or 2 ? 32643 : 32642;
        else if (_selected != null && HitHandle(pt.X, pt.Y) is var h and >= 0)
            id = HandleCursor(_selected, h);
        else if (!_dragging && (_tool == Tool.Rect || (_tool == Tool.Mosaic && HitItem(ToImage(pt.X, pt.Y)) is not MosaicAnnotation)))
            id = Win.IDC_CROSS;
        else if (_mode is DragMode.Move or DragMode.BadgeMove or DragMode.ObjectMove || (_active == null && HitItem(ToImage(pt.X, pt.Y)) is { } hover && (_tool != Tool.Select || SelectToolPicks(hover))))
            id = 32646; // IDC_SIZEALL: 옮기기
        else
            id = _tool == Tool.Objects ? Win.IDC_ARROW : _tool == Tool.Text ? Win.IDC_IBEAM : Win.IDC_CROSS;
        User32.SetCursor(User32.LoadCursorW(0, id));
    }

    /// <summary>
    /// 손잡이 위치에 맞는 크기 조절 커서.
    /// 사각형·모자이크 모서리 순서: 0 왼쪽 위, 1 오른쪽 위, 2 왼쪽 아래, 3 오른쪽 아래.
    /// </summary>
    static int HandleCursor(Annotation a, int handle)
    {
        const int SizeNwse = 32642, SizeNesw = 32643, SizeWe = 32644, SizeNs = 32645, SizeAll = 32646;
        return a switch
        {
            RectAnnotation when handle >= 4 => SizeAll,
            NumberAnnotation { HasBox: true } or RectAnnotation or MosaicAnnotation or ImageAnnotation or SpotlightAnnotation => handle is 1 or 2 ? SizeNesw : SizeNwse, // ↗↙ / ↖↘
            ArrowAnnotation line when handle >= 2 => line.MovesAlongX(handle) switch
            {
                true => SizeWe, false => SizeNs, null => SizeAll
            },
            ArrowAnnotation or BubbleAnnotation => SizeAll, // 끝점·꼬리는 자유롭게 이동
            _ => SizeNwse,              // 스티커·번호: 오른쪽 아래 손잡이
        };
    }

    PointF ToImage(int x, int y) => new((x - _imgX) / _zoom, (y - _imgY) / _zoom);

    // ───────────────────────── 툴바 / 키보드 ─────────────────────────

    void OnToolbarClick(ToolbarItem item)
    {
        if (item.Kind != ItemKind.Painter) StopPainting();
        if (_stylesOpen && item.Kind != ItemKind.Styles) _stripOpen = false;
        if (PaintOpen && item.Kind != ItemKind.ShapeColor) _stripOpen = false;
        switch (item.Kind)
        {
            case ItemKind.Styles: ToggleStyles(); break;
            case ItemKind.Favorite:
                if (Presets.ElementAtOrDefault(item.Value) is { } preset) ApplyPreset(preset);
                break;
            case ItemKind.Painter:
                if (_paintingStyle) StopPainting();
                else CopyStyle(paint: true);
                break;
            case ItemKind.Duplicate: DuplicateObjects(); break;
            case ItemKind.Arrange: ArrangeObjects((Arrangement)item.Value); break;
            case ItemKind.Tool: SetTool((Tool)item.Value); break;
            case ItemKind.Options:
                _stripOpen = !_stripOpen;
                if (_stripOpen && StripMode == 1) OpenEmoji();
                Invalidate();
                break;
            case ItemKind.Line: _stripOpen = false; ChooseLineOption(item.Value); Invalidate(); break;
            case ItemKind.ShapeColor: TogglePaint(item.Inside); break;
            case ItemKind.Pin: PinPhoto(); break;
            case ItemKind.Canvas: OpenCanvas(create: false); break;
            case ItemKind.OpenImage: OpenImageFile(); break;
            case ItemKind.InsertImage: PickImages(); break;
            case ItemKind.Photo: OpenPhotoTool((PhotoTool)item.Value); break;
            case ItemKind.Color: OpenColorPalette(); break;
            case ItemKind.Thickness:
                if (SetMaskThickness(item.Value)) break;
                if (ShapeColorsActive && ShapeTarget == null) _shapeWidth = null;
                _thickness = item.Value;
                if (Editing is RectAnnotation r) { r.Width = LineWidths[_thickness] * _scale; RenderActive(); }
                RestyleSelected(color: false);
                break;
            case ItemKind.MaskView: ToggleMaskView(); break;
            case ItemKind.FontSize:
                if (item.Value == 0) BeginSizeInput();
                else ChangeTextSize(item.Value * 2);
                break;
            case ItemKind.Zoom: ZoomStep(item.Value); break;
            case ItemKind.Undo: Undo(); break;
            case ItemKind.Redo: Redo(); break;
            case ItemKind.Copy: RunOutput('C', whole: false); break;
            case ItemKind.SaveAs: RunOutput('S', whole: false); break;
            case ItemKind.OpenFolder: OpenSaveFolder(); break;
            case ItemKind.Settings: ShowSettings(); break;
            case ItemKind.Done: Close(allowDiscard: true); break;
            case ItemKind.History:
                if (_panel == null) { ShowStatus(T("이 편집 창에서는 기록을 볼 수 없어요", "History isn't available in this editor window")); break; }
                Services.AppSettings.Current.EditorHistoryPanel = !Services.AppSettings.Current.EditorHistoryPanel;
                Services.AppSettings.Save();
                OnResize(_clientW, _clientH);
                break;
        }
        Invalidate();
    }

    void OnKeyDown(int vk, bool ctrl, bool shift, bool repeat = false, bool alt = false)
    {
        if (MovingObjects)
        {
            if (vk == Win.VK_ESCAPE) CancelMove();
            return;
        }
        if (_toolbar.SizeDraft != null)
        {
            // Enter와 숫자는 WM_CHAR에서 한 번만 처리한다. 입력 중인 본문으로 전달하지 않는다.
            if (vk == Win.VK_ESCAPE) FinishSizeInput(false);
            else if (vk == 0x09) FinishSizeInput(true);
            else if (vk == Win.VK_DELETE) { _toolbar.SizeDraft = ""; _toolbar.ReplaceSize = false; Invalidate(); }
            else if (ctrl && vk == 'A') { _toolbar.ReplaceSize = true; Invalidate(); }
            return;
        }
        if (_panOrigin != null) { if (vk == Win.VK_ESCAPE) StopPan(); return; }
        if (_opacityDrag != null)
        {
            if (vk == Win.VK_ESCAPE) EndOpacity(false);
            return;
        }
        if (_emojiDrag.HasValue)
        {
            if (vk == Win.VK_ESCAPE) EndEmojiScroll();
            return;
        }
        if (_panel?.IsScrolling == true)
        {
            if (vk == Win.VK_ESCAPE) EndHistoryScroll();
            return;
        }
        if (_maskStrengthDraft.HasValue)
        {
            if (vk == Win.VK_ESCAPE) EndMaskStrength(apply: false);
            return;
        }
        if (_dragging && (_active is ArrowAnnotation or RectAnnotation or PenAnnotation || MovingLineHandle || MovingTail))
        {
            if (vk == Win.VK_ESCAPE) CancelDrawingDrag();
            else if (vk == Win.VK_SHIFT && !repeat) UpdateLineShift(true);
            return;
        }
        if (_dragging && _mode == DragMode.ObjectResize)
        {
            if (vk == Win.VK_ESCAPE) CancelObjectResize();
            return;
        }
        if (_paintingStyle && vk is not (Win.VK_SHIFT or Win.VK_CONTROL or 0x12))
        {
            StopPainting();
            if (vk == Win.VK_ESCAPE) return;
        }
        if (_stylesOpen && vk != Win.VK_ESCAPE) { _stripOpen = false; Invalidate(); }
        if (PaintOpen && vk != Win.VK_ESCAPE) { _stripOpen = false; Invalidate(); }
        if (vk == Win.VK_ESCAPE && HasStrip)
        {
            _stripOpen = false;
            Invalidate();
            return;
        }
        if (ctrl && alt && !shift && vk is 'C' or 'V')
        {
            if (!repeat && _numberEditing == null)
            {
                if (vk == 'C') CopyStyle(paint: false);
                else PasteStyle();
            }
            return;
        }
        if (ctrl && shift && vk is 'C' or 'S')
        {
            if (FinishNumberEdit(true)) RunOutput(vk, whole: true);
            return;
        }
        if (_numberEditing != null)
        {
            if (vk == Win.VK_RETURN) FinishNumberEdit(true);
            else if (vk == Win.VK_ESCAPE) FinishNumberEdit(false);
            else if (vk == 'A' && Win.IsKeyDown(Win.VK_CONTROL)) { _numberReplace = true; Invalidate(); }
            else if (vk == Win.VK_DELETE) { _numberDraft = ""; _numberReplace = false; Invalidate(); }
            return;
        }
        // Ctrl 단축키는 글자를 입력하는 중(텍스트·말풍선)에도 동작한다.
        // Ctrl+Z: 입력 중인 것을 지우고(Undo가 처리), 한 번 더 누르면 그 전 주석을 되돌린다.
        if (ctrl)
        {
            switch (vk)
            {
                case '0': case 0x60: ZoomStep(0); break;
                case 0xBB: case 0x6B: ZoomStep(1); break;
                case 0xBD: case 0x6D: ZoomStep(-1); break;
                case 'Z': if (shift) Redo(); else Undo(); break;
                case 'Y': Redo(); break;
                case 'C':
                case 'S': RunOutput(vk, whole: false); break;
                case 'X': if (_marquee != null) CutRegion(); break;
                case 'P': if (!repeat) PinPhoto(); break;
                case 'R': if (!repeat) OpenCanvas(create:false,resize:true); break;
                case 'N': if (!repeat) OpenCanvas(create: true); break;
                case 'E' when shift: if (!repeat) OpenCanvas(create: false); break;
                case 'O': OpenImageFile(); break;
                case 'D': if (!repeat) DuplicateObjects(); break;
                case 'I': if (Editing == null) PickImages(); break;
                case 'V': if (Editing == null && !ViewBusy) Paste(); break;
                case 'A':
                    if (Editing == null) { if (_tool == Tool.Objects) SelectAllObjects(); else SelectAll(); }
                    break;
                // 겹치는 순서: Ctrl+↑ 앞으로, Ctrl+↓ 뒤로, Shift와 함께면 맨 앞/맨 뒤 (Ctrl 없이 화살표만 누르면 위치 이동)
                case 0x26: Reorder(shift ? ZMove.Front : ZMove.Forward); break;   // ↑
                case 0x28: Reorder(shift ? ZMove.Back : ZMove.Backward); break;   // ↓
            }
            return;
        }

        if (Editing != null)
        {
            if (vk == Win.VK_ESCAPE) CommitText();
            else if (vk == 0x09 && (LegacyBubble != null || ShapeTarget != null))
            {
                int count = Stickers.Tails.Length;
                ChooseTail(Stickers.Tails[(Array.IndexOf(Stickers.Tails, CurrentTail) + (shift ? count - 1 : 1)) % count]);
            }
            return; // 나머지는 WM_CHAR / IME 에서 처리
        }

        if (vk == MaskViewKey && ShowMaskViewControl)
        {
            ToggleMaskView();
            return;
        }

        if (HasObjectSelection && vk is >= 0x25 and <= 0x28)
        {
            if (!ViewBusy) Nudge(vk, shift, repeat);
            return;
        }
        if (_objectSelection.Count > 1)
        {
            switch (vk)
            {
                case Win.VK_DELETE:
                case Win.VK_BACK: DeleteObjects(); return;
                case Win.VK_ESCAPE: ClearSelection(); Invalidate(); return;
            }
        }
        if (_marquee != null && _selected == null)
        {
            int mstep = shift ? 10 : 1;
            switch (vk)
            {
                case Win.VK_ESCAPE: _marquee = null; Invalidate(); return;
                case 0x25: MoveMarquee(-mstep, 0); return;
                case 0x26: MoveMarquee(0, -mstep); return;
                case 0x27: MoveMarquee(mstep, 0); return;
                case 0x28: MoveMarquee(0, mstep); return;
            }
        }

        if (_selected != null)
        {
            switch (vk)
            {
                case Win.VK_DELETE:
                case Win.VK_BACK: DeleteSelected(); return;
                case Win.VK_ESCAPE: ClearSelection(); Invalidate(); return;
            }
        }

        switch (vk)
        {
            case Win.VK_ESCAPE:
            case Win.VK_RETURN: Close(allowDiscard: true); break;
            case 'B': ToggleTail(); break;
            case '1': case '2': case '3':
                foreach (var item in _toolbar.Items)
                    if (item.Kind == ItemKind.Thickness && item.Value == vk - '1') { OnToolbarClick(item); break; }
                break;
            default:
                foreach (var shortcut in Toolbar.Tools)
                    if (vk == shortcut.Key[0]) { SetTool(shortcut.Tool); break; }
                break;
        }
    }

    void SetTool(Tool tool)
    {
        ShowPorts(null, null);
        if (PaintOpen) _stripOpen = false;
        if (tool == Tool.Arrow) ShowStatus(T("보라색 점에서 다른 도형까지 끌어 연결하세요.", "Drag from a purple dot to another shape to connect them."));
        if (_tool != tool) _showMaskResult = true;
        if (StripMode != 0 && tool == StripTool)
        {
            _tool = tool;
            _stripOpen = !_stripOpen;
            if (_stripOpen && tool == Tool.Sticker) OpenEmoji();
            Invalidate();
            return;
        }
        CommitText();
        _tool = tool;
        if (tool != Tool.Objects) ClearSelection();
        _marquee = null;
        _stripOpen = tool is not (Tool.Objects or Tool.Arrow or Tool.Rect) && StripMode != 0;
        if (tool == Tool.Sticker) OpenEmoji();
        Invalidate();
    }

    // ───────────────────────── 텍스트 입력 ─────────────────────────

    void StartText(PointF p)
    {
        float size = _textSize * _scale;
        _active = new TextAnnotation
        {
            Color = _color,
            FontSize = size,
            Position = new PointF(p.X, p.Y - size * 0.65f),
        };
        _typing = true;
        Imm32.ImmAssociateContext(Handle, _imeContext);
        RenderActive();
    }

    /// <summary>다음 번호 = 지금까지 찍은 번호 중 가장 큰 것 + 1 (되돌리기 하면 자연히 다시 줄어든다).</summary>
    internal static int NextNumber(IEnumerable<Annotation> items, RectF? canvas = null)
    {
        int max = 0;
        foreach (var a in items)
            if (a is NumberAnnotation n && n.Number > max)
            {
                if (canvas is { } image)
                {
                    var b = n.Bounds(null!);
                    if (b.X + b.Width <= image.X || b.Y + b.Height <= image.Y || b.X >= image.X + image.Width || b.Y >= image.Y + image.Height) continue;
                }
                max = n.Number;
            }
        return max == int.MaxValue ? int.MaxValue : max + 1;
    }

    // 선택된 객체의 옵션이 현재 도구보다 우선한다.
    int StripMode
    {
        get
        {
            if (_objectSelection.Count > 1) return 0;
            if (_selected is NumberAnnotation || _active is NumberAnnotation) return 4;
            if (_selected is StickerAnnotation) return 1;
            if (LegacyBubble != null) return 3;
            if (_selected is RectAnnotation || Editing is RectAnnotation) return 3;
            if (_selected is MosaicAnnotation) return 5;
            if (_selected is ArrowAnnotation) return LineStrip;
            if (_selected != null || Editing != null) return 0;
            return _tool switch { Tool.Sticker => 1, Tool.Rect => 3, Tool.Number => 4, Tool.Mosaic => 5, Tool.Arrow => LineStrip, _ => 0 };
        }
    }

    bool _stripVisible;
    bool _stripOpen
    {
        get => _stripVisible;
        set { _stripVisible = value; _stylesOpen = _removeStyle = false; _paintInside = null; _shapeHover = -1; }
    }
    bool HasStrip => _stripOpen && (_stylesOpen || StripMode != 0);
    Tool StripTool => StripMode switch { 1 => Tool.Sticker, 4 => Tool.Number, 5 => Tool.Mosaic, LineStrip => Tool.Arrow, _ => Tool.Rect };
    int StripCount => StripMode switch { 4 => 3, _ => 0 };
    int StripSelected => StripMode switch
    {
        4 => _selected is NumberAnnotation sn ? (sn.Glow ? 2 : sn.Square ? 1 : 0) : AppSettings.Current.NumberGlow ? 2 : AppSettings.Current.NumberSquare ? 1 : 0,
        _ => -1,
    };

    RECT StripRect()
    {
        if (_stylesOpen) return StyleRect();
        int cell = (int)(40 * _scale), pad = (int)(6 * _scale);
        int w = cell * StripCount + pad * 2, h = cell + pad * 2;
        if (PaintOpen) { w = (int)(PaintWidth * _scale); h = (int)(PaintHeight * _scale); }
        else if (StripMode == 3) { w = (int)(ShapeMenuWidth * _scale); h = (int)(ShapeMenuHeight * _scale); }
        if (StripMode == 1) { w = EmojiPx(346); h = EmojiPx(123 + EmojiRows * EmojiCell); }
        if (StripMode == 4) { w = (int)(220 * _scale); h = (int)(240 * _scale); }
        if (StripMode == 5) { w = (int)(328 * _scale); h = (int)(MaskStripHeight * _scale); }
        if (StripMode == LineStrip) { w = (int)(324 * _scale); h = (int)(156 * _scale); }
        int x = (int)(8 * _scale);
        var anchor = StripTool;
        foreach (var it in _toolbar.Items)
            if (it.Kind == ItemKind.Tool && it.Value == (int)anchor) x = Math.Max(x, it.Bounds.Left - w / 2 + it.Bounds.Width / 2);
        if (StripMode == 3)
        {
            foreach (var it in _toolbar.Items)
                if (PaintOpen ? it.Kind == ItemKind.ShapeColor && it.Inside == _paintInside : it.Kind == ItemKind.Options)
                    x = it.Bounds.Left;
        }
        x = Math.Min(x, Math.Max(0, _clientW - w - (int)(8 * _scale)));
        // 창이 낮으면 도구 모음과 메뉴 사이 여백부터 줄인다.
        int y = _toolbar.Height + Math.Clamp(_clientH - _toolbar.Height - h, 0, (int)(6 * _scale));
        return new RECT(x, y, x + w, y + h);
    }

    int HitStrip(int x, int y)
    {
        if (!HasStrip) return -1;
        var r = StripRect();
        if (x < r.Left || x >= r.Right || y < r.Top || y >= r.Bottom) return -1;
        if (_stylesOpen) return HitStyle(r, x, y);
        if (PaintOpen) return HitPaint(r, x, y);
        if (StripMode == 3) return HitShapeStrip(r, x, y);
        if (StripMode == LineStrip) return HitLineStrip(r, x, y);
        if (StripMode == 1) return HitEmoji(r, x, y);
        if (StripMode == 5) return HitMaskStrip(r, x, y);
        int cell = (int)(40 * _scale), pad = (int)(6 * _scale);
        if (StripMode == 4)
        {
            float lx = (x - r.Left) / _scale, ly = (y - r.Top) / _scale;
            if (ly >= 60 && ly < 144 && lx >= 80 && lx < 164)
            {
                int quadrantColumn = (int)((lx - 80) / 42), quadrantRow = (int)((ly - 60) / 42);
                return 30 + (quadrantRow == 0 ? quadrantColumn : 3 - quadrantColumn);
            }
            if (ly >= 160 && ly < 188 && lx >= 64 && lx < 202) return lx < 105 ? 20 : lx >= 160 ? 22 : 21;
        }
        int col = (x - r.Left - pad) / cell, row = (y - r.Top - pad) / cell;
        return x < r.Left + pad || y < r.Top + pad || col >= StripCount || row != 0 ? -1 : col;
    }

    void OnStripClick(int i)
    {
        if (StripMode == 3) { ChooseShapeOption(i); return; }
        if (StripMode == LineStrip) { ChooseLineOption(i); return; }
        if (StripMode == 5) { ChooseMaskOption(i); return; }
        if (StripMode != 4) _stripOpen = false;
        if (StripMode == 4 && i >= 10)
        {
            if (i is >= 20 and < 30)
            {
                if (i == 21) BeginSizeInput();
                else ChangeTextSize(i == 20 ? -2 : 2);
                return;
            }
            if (_selected is NumberAnnotation) PushUndo();
            AppSettings.Current.NumberQuadrant = i - 30;
            if (_selected is NumberAnnotation n)
            {
                n.Quadrant = i - 30;
                n.BadgePosition = null;
            }
            AppSettings.Save();
            if (_selected != null) RebuildCommitted();
            Invalidate(); return;
        }
        if (StripMode == 4)
        {
            AppSettings.Current.NumberSquare = i > 0;
            AppSettings.Current.NumberGlow = i == 2;
            if (_selected is NumberAnnotation n) { PushUndo(); n.Square = i > 0; n.Glow = i == 2; RebuildCommitted(); }
        }
        Services.AppSettings.Save();
        Invalidate();
    }

    void DrawStrip(Gfx g)
    {
        var r = StripRect();
        int cell = (int)(40 * _scale), pad = (int)(6 * _scale);
        g.FillRoundRect(0x33000000, r.Left, r.Top + 2 * _scale, r.Width, r.Height, 10 * _scale);
        g.FillRoundRect(0xF22A2A30, r.Left, r.Top, r.Width, r.Height, 10 * _scale);
        if (_stylesOpen) { DrawStyles(g, r); return; }
        if (PaintOpen) { DrawPaint(g, r); return; }
        if (StripMode == 3) { DrawShapeStrip(g, r); return; }
        if (StripMode == LineStrip) { DrawLineStrip(g, r); return; }
        if (StripMode == 1) { DrawEmoji(g, r); return; }
        if (StripMode == 5) { DrawMaskStrip(g, r); return; }
        int selected = StripSelected;
        if (StripMode == 4)
        {
            using var label = new GdiFont(UiFonts.Medium, 14 * _scale, bold: false);
            using var hint = new GdiFont(UiFonts.Medium, 12 * _scale, bold: false);
            int quadrant = _selected is NumberAnnotation ns ? ns.EffectiveQuadrant : AppSettings.Clamp(AppSettings.Current.NumberQuadrant, 4);
            void Option(string text, int x, int y, int w, bool chosen)
            {
                g.FillRoundRect(chosen ? 0xFF51477B : 0xFF383840, r.Left + x * _scale, r.Top + y * _scale, w * _scale, 28 * _scale, 5 * _scale);
                g.Text(text, label, 0xFFF0F0F5, r.Left + (x + 9) * _scale, r.Top + (y + 6) * _scale);
            }
            g.Text(T("배지 위치", "Badge"), label, 0xFFB9B9C5, r.Left + 10 * _scale, r.Top + 92 * _scale);
            for (int i = 0; i < 4; i++)
            {
                int col = i is 1 or 2 ? 1 : 0, row = i >= 2 ? 1 : 0;
                float x = r.Left + (80 + col * 42) * _scale, y = r.Top + (60 + row * 42) * _scale;
                g.FillRoundRect(i == quadrant ? 0xFF665887 : 0xFF383840, x, y, 36 * _scale, 36 * _scale, 3 * _scale);
                g.Rect(i == quadrant ? 0xFFFFFFFF : 0xFFB9B9C5, (i == quadrant ? 2 : 1) * _scale, x + 2 * _scale, y + 2 * _scale, 32 * _scale, 32 * _scale);
                g.Text("1", label, 0xFFF0F0F5, x + 14 * _scale, y + 10 * _scale);
            }
            float anchorX = r.Left + 119 * _scale, anchorY = r.Top + 99 * _scale;
            g.Line(_color | 0xFF000000, 2 * _scale, anchorX, anchorY, r.Left + 174 * _scale, anchorY);
            g.Line(_color | 0xFF000000, 2 * _scale, anchorX, anchorY, anchorX, r.Top + 148 * _scale);
            g.Text(T("글자", "Text"), label, 0xFFB9B9C5, r.Left + 12 * _scale, r.Top + 166 * _scale);
            Option("A−", 64, 160, 40, false);
            Option($"{CurrentTextSize:0.#}", 106, 160, 52, false);
            Option("A+", 160, 160, 42, false);
            g.Text(T("드래그하면 박스도 그려요.", "Drag to add a box."), hint, 0xFFE4E0FF, r.Left + 10 * _scale, r.Top + 202 * _scale);
            g.Text(T("그리는 방향에 따라 위치가 반전돼요", "Position follows the drag."), hint, 0xFFB9B9C5, r.Left + 10 * _scale, r.Top + 220 * _scale);
        }
        for (int i = 0; i < StripCount; i++)
        {
            float cx = r.Left + pad + cell * i + cell / 2f;
            float cy = r.Top + pad + cell / 2f;
            if (i == selected)
                g.FillRoundRect(0xFF3D3A5C, cx - cell / 2f + 2, cy - cell / 2f + 2, cell - 4, cell - 4, 8 * _scale);
            Stickers.Number(g, 1, cx, cy, cell * 0.65f, _color, i > 0, i == 2);
        }
    }

    void BeginSizeInput()
    {
        _stripOpen = false;
        _toolbar.SizeDraft = $"{CurrentTextSize:0.#}";
        _toolbar.ReplaceSize = true;
        if (Editing != null) Imm32.ImmAssociateContext(Handle, 0);
        Invalidate();
    }

    void FinishSizeInput(bool apply)
    {
        if (_toolbar.SizeDraft is not { } draft) return;
        bool changed = draft != $"{CurrentTextSize:0.#}";
        _toolbar.SizeDraft = null;
        if (Editing != null) Imm32.ImmAssociateContext(Handle, _imeContext);
        if (apply && changed && draft.Length > 0)
        {
            if (int.TryParse(draft, out int size) && size is >= 8 and <= 144)
            {
                if (size != CurrentTextSize) ChangeTextSize(size - CurrentTextSize);
            }
            else ShowStatus(T("글자 크기는 8부터 144까지 입력할 수 있어요.", "Text size can be from 8 to 144."));
        }
        Invalidate();
    }

    void OnChar(char c)
    {
        if (_toolbar.SizeDraft is { } size)
        {
            if (c == '\r') { FinishSizeInput(true); return; }
            if (c != '\b' && !char.IsAsciiDigit(c)) return;
            if (_toolbar.ReplaceSize) size = "";
            _toolbar.ReplaceSize = false;
            if (c == '\b') size = size.Length == 0 ? "" : size[..^1];
            else if (size.Length < 4) size += c;
            _toolbar.SizeDraft = size;
            Invalidate();
            return;
        }
        if (_numberEditing != null) { NumberChar(c); return; }
        if (Editing is not { } t) return;
        switch (c)
        {
            case '\b':
                if (t.Text.Length > 0)
                {
                    int cut = t.Text.Length >= 2 && char.IsLowSurrogate(t.Text[^1]) ? 2 : 1;
                    t.Text = t.Text[..^cut];
                }
                break;
            case '\r':
                if (Win.IsKeyDown(Win.VK_SHIFT)) t.Text += "\n";
                else { CommitText(); return; }
                break;
            default:
                if (c < 0x20) return;
                t.Text += c;
                break;
        }
        RenderActive();
    }

    void OnImeComposition(uint flags)
    {
        if (Editing is not { } t) return;
        nint himc = Imm32.ImmGetContext(Handle);
        if ((flags & Imm32.GCS_RESULTSTR) != 0)
        {
            t.Text += Imm32.GetString(himc, Imm32.GCS_RESULTSTR);
            t.Composing = "";
        }
        if ((flags & Imm32.GCS_COMPSTR) != 0)
            t.Composing = Imm32.GetString(himc, Imm32.GCS_COMPSTR);
        Imm32.ImmReleaseContext(Handle, himc);
        RenderActive();
    }

    bool NumberSizeContext => _selected is NumberAnnotation || (Editing == null && _selected == null && _tool == Tool.Number);
    float CurrentTextSize => _selected is NumberAnnotation n ? n.EffectiveFontSize / _scale : NumberSizeContext ? Math.Clamp(AppSettings.Current.NumberFontSize, 8, 144) : (Editing ?? _selected as TextAnnotation) is { FontSize: > 0 } t
        ? t.FontSize / _scale : ShapeColorsActive ? DrawingFont / _scale : _textSize;

    void ChangeTextSize(float delta)
    {
        float size = Math.Clamp(CurrentTextSize + delta, 8f, 144f);
        if (NumberSizeContext)
        {
            AppSettings.Current.NumberFontSize = size;
            AppSettings.Save();
            if (_selected is NumberAnnotation n) { PushUndo(); n.FontSize = size * _scale; RebuildCommitted(); }
            Invalidate(); return;
        }
        if (ShapeColorsActive && ShapeTarget == null) _shapeFont = null;
        _textSize = size;
        if (Editing is { } editing)
        {
            editing.FontSize = size * _scale;
            RenderActive();
        }
        else if (_selected is TextAnnotation selected && selected.FontSize != size * _scale)
        {
            PushUndo();
            selected.FontSize = size * _scale;
            RebuildCommitted();
        }
        Invalidate();
    }

    void RecolorActiveText()
    {
        if (Editing is not { } t) return;
        t.Color = _color;
        RenderActive();
    }

    void CommitText()
    {
        if (Editing is not { } t) return;
        _typing = false;
        // 조합 중이던 글자도 확정해서 넣는다.
        t.Text += t.Composing;
        t.Composing = "";
        _active = null;
        Imm32.ImmAssociateContext(Handle, 0);
        if (t.IsMeaningful) Commit(t);
        else { _reEditing = false; Invalidate(); } // 다시 편집하다 글자를 다 지우면 삭제 (되돌리기로 복구 가능)
    }

    // ───────────────────────── 문서 (주석 / 실행 취소) ─────────────────────────

    void Commit(Annotation a)
    {
        if (_reEditing)
        {
            _reEditing = false;
            _items.Insert(Math.Clamp(_editIndex, 0, _items.Count), a);
            RebuildCommitted();
            return;
        }
        PushUndo();
        _items.Add(a);
        if (OutsideMask != null) RebuildCommitted();
        else
        {
            ResetWork();
            DrawOnto(_committed!, a);
            Invalidate();
        }
    }

    List<Annotation> Snapshot() => _items.ConvertAll(a => a.Clone());

    /// <summary>바꾸기 직전에 부른다: 지금 상태를 되돌리기 목록에 넣는다.</summary>
    void PushUndo() => PushUndo(Snapshot());

    void PushUndo(List<Annotation> before)
    {
        _output.Reset();
        _undo.Push(new(_canvasHistory, before, ManualView));
        _redo.Clear();
    }

    void TransferEdit(Stack<EditState> from, Stack<EditState> to)
    {
        if (!from.TryPeek(out var state)) return;
        PixelImage? restored = null;
        EditState current;
        try
        {
            current = new(_canvasHistory, Snapshot(), ManualView);
            to.EnsureCapacity(to.Count + 1);
            _items.EnsureCapacity(state.Items.Count);
            if (state.Canvas != _canvasHistory)
            {
                restored = state.Canvas?.Restore(_doc.Original) ?? _doc.Original;
                EnsureCanvasSurfaces(restored.Width, restored.Height);
            }
        }
        catch (OutOfMemoryException)
        {
            _output.Error(Handle, CanvasDialog.MemoryError);
            return;
        }
        catch (InvalidOperationException ex)
        {
            Log.Error(ex);
            _output.Error(Handle,T("이미지를 다시 만들지 못했어요. 현재 작업을 유지해요.", "Couldn't rebuild the image. Your current work is kept."));
            return;
        }
        to.Push(current);
        RestoreFrom(from.Pop(), restored);
    }

    void RestoreFrom(EditState state, PixelImage? restored = null)
    {
        _output.Reset();
        var shapeId = (_selected as RectAnnotation)?.ShapeId;
        _items.Clear();
        _items.AddRange(state.Items);
        ClearSelection();
        if (shapeId.HasValue) _selected = _items.Find(a => a is RectAnnotation r && r.ShapeId == shapeId);
        RestoreMaskView();
        if (restored == null) RebuildCommitted();
        else
        {
            _marquee = null;
            _canvasHistory = state.Canvas;
            SetBase(restored, state.View);
        }
    }

    /// <summary>원본 그림을 바꾼다 (문서 전환·자르기·되돌리기). 크기가 다르면 그림판도 새로 만든다.</summary>
    void SetBase(PixelImage image, ViewPosition? view = null)
    {
        EnsureCanvasSurfaces(image.Width, image.Height);
        StopPan();
        _manualZoom = view.HasValue;
        if (view is { } position)
            (_zoom, _imgX, _imgY) = (position.Zoom * PreviewScale, position.X, position.Y);
        _base = image;
        _hasTransparency = image.HasTransparency();
        RebuildCommitted();
        SetWindowTitle(DocumentTitle());
        OnResize(_clientW, _clientH);
    }

    void Undo()
    {
        if (Editing != null)
        {
            _typing = false;
            // 입력 중인 텍스트·말풍선을 버린다. 한글 조합 중이던 글자도 취소해야 나중에 뒤늦게 들어오지 않는다.
            nint himc = Imm32.ImmGetContext(Handle);
            if (himc != 0)
            {
                Imm32.ImmNotifyIME(himc, Imm32.NI_COMPOSITIONSTR, Imm32.CPS_CANCEL, 0);
                Imm32.ImmReleaseContext(Handle, himc);
            }
            _active = null;
            Imm32.ImmAssociateContext(Handle, 0);
            if (_reEditing) { _reEditing = false; RestoreFrom(_undo.Pop()); } // 다시 편집 취소 → 원래대로
            Invalidate();
            return;
        }
        TransferEdit(_undo, _redo);
    }

    void Redo()
    {
        CommitText();
        TransferEdit(_redo, _undo);
    }

    // ───────────────────────── 선택 · 옮기기 · 크기 조절 ─────────────────────────

    Gfx MeasureGfx() => new(_work!.Dc, forImage: true);

    float HitTolerance => 6 * _scale / _zoom;

    /// <summary>맨 위(나중에 그린 것)부터 클릭 판정.</summary>
    Annotation? HitItem(PointF p)
    {
        if (_items.Count == 0) return null;
        using var mg = MeasureGfx();
        for (int i = _items.Count - 1; i >= 0; i--)
            if (_items[i].HitTest(p, HitTolerance, mg)) return _items[i];
        return null;
    }

    /// <summary>클릭이 주석이나 손잡이에 닿으면 선택/옮기기/크기 조절을 시작하고 true. 빈 곳이면 선택 해제 후 false(→ 새로 그리기).</summary>
    bool TrySelectAt(int x, int y, PointF p, bool clickOnly = false)
    {
        _objectSelection.Clear();
        if (_selected != null && HitHandle(x, y) is var h and >= 0)
        {
            NormalizeForHandles(_selected);
            _handle = h;
            if (TailGeometry(_selected) is { } tail && h >= TailIndex(_selected))
                _tailGrab = (h - TailIndex(_selected)) switch { 0 => tail.Start, 1 => tail.End, _ => tail.BaseB };
            if (_selected is ArrowAnnotation line)
            {
                _lineBeforeDrag = (ArrowAnnotation)line.Clone();
                ShowPorts(null, null);
            }
            BeginDrag(DragMode.Handle, p);
            return true;
        }

        var item = HitItem(p);
        if (clickOnly && item == null && Geo.Inside(new(0, 0, _base.Width, _base.Height), p))
            item = _items.FindLast(a => a is RectAnnotation r && r.ContainsInside(p));
        if (_tool == Tool.Objects && _selected != null && _selected == _overlapPick)
        {
            using var g = MeasureGfx();
            if (_selected.HitTest(p, HitTolerance, g)) item = _selected;
        }
        long now = Environment.TickCount64;
        bool quickSecondClick = now - _lastClickTick <= User32.GetDoubleClickTime()
            && Math.Abs(x - _lastClickPos.X) <= 4 * _scale && Math.Abs(y - _lastClickPos.Y) <= 4 * _scale;
        _lastClickTick = now;
        _lastClickPos = new POINT { X = x, Y = y };

        if (item == null)
        {
            bool wasEmptyClick = _lastClickItem == null;
            _lastClickItem = null;
            // 테두리만 있는 도형의 안쪽을 더블클릭 → 그 도형에 글자 넣기
            if (quickSecondClick && wasEmptyClick)
            {
                for (int i = _items.Count - 1; i >= 0; i--)
                    if (_items[i] is RectAnnotation shape && shape.ContainsInside(p)) { ReEdit(shape); return true; }
            }
            if (_selected != null) { ClearSelection(); Invalidate(); }
            return false;
        }

        bool doubleClick = quickSecondClick && item == _lastClickItem &&
            !(_tool == Tool.Objects && Win.IsKeyDown(Win.VK_CONTROL));
        _lastClickItem = item;

        if (doubleClick && item is ArrowAnnotation)
        {
            _selected = item;
            _stripOpen = true;
            Invalidate();
            return true;
        }
        if (doubleClick && item is NumberAnnotation number && number.HitBadge(p, 2 / _zoom))
        {
            _selected = number;
            OpenNumberEditor(number);
            return true;
        }
        if (doubleClick && item is TextAnnotation t)
        {
            ReEdit(t);
            return true;
        }

        if (_selected != item) ShowStatus(T("Ctrl+D로 복제하고 방향키로 옮길 수 있어요.", "Press Ctrl+D to duplicate and use the arrow keys to move."));
        bool moveBadge = _tool != Tool.Objects && item is NumberAnnotation badge && badge.HitBadge(p, 2 / _zoom);
        if (!clickOnly) BeginDrag(moveBadge ? DragMode.BadgeMove : DragMode.Move, p);
        _selected = item;
        if (item is ArrowAnnotation arrow) ShowStatus(arrow.Route == LineRoute.Elbow
            ? T("노란 마름모를 끌면 선이 꺾이는 위치가 바뀌어요.", "Drag the yellow diamond to change where the line bends.")
            : T("선을 더블클릭하면 모양을 바꿀 수 있어요.", "Double-click the line to change its look."));
        if (item is BubbleAnnotation)
            ShowStatus(T("말풍선을 끌어 옮기거나 더블클릭해서 글을 고치세요.", "Drag the bubble to move it or double-click to edit the text."));
        if (moveBadge) ShowStatus(T("테두리를 끌면 번호와 박스가 함께 움직여요.", "Drag the outline to move the number and box together."));
        if (item is RectAnnotation rect) ShowStatus(rect.Tail != null ? TailHint : T("위에서 도형 안쪽과 테두리 색을 따로 바꿀 수 있어요.", "You can change the fill and outline colors separately above."));
        Invalidate();
        return true;
    }

    enum ZMove { Front, Forward, Backward, Back }

    void Reorder(ZMove move)
    {
        if (!HasObjectSelection) return;
        var chosen = SelectedObjects().ToHashSet();
        var next = new List<Annotation>(_items);
        if (move is ZMove.Front or ZMove.Back)
        {
            next = _items.OrderBy(a => chosen.Contains(a) == (move == ZMove.Front)).ToList();
        }
        else
        {
            // 이동 방향의 앞쪽부터 한 칸씩 옮겨 선택 안팎의 상대 순서를 유지한다.
            int step = move == ZMove.Forward ? 1 : -1;
            for (int i = step == 1 ? next.Count - 2 : 1; i >= 0 && i < next.Count; i -= step)
                if (chosen.Contains(next[i]) && !chosen.Contains(next[i + step]))
                    (next[i], next[i + step]) = (next[i + step], next[i]);
        }
        if (_items.SequenceEqual(next))
        {
            ShowStatus(move is ZMove.Front or ZMove.Forward ? T("이미 맨 앞이에요", "Already at the front") : T("이미 맨 뒤예요", "Already at the back"));
            return;
        }
        PushUndo();
        _items.Clear();
        _items.AddRange(next);
        RebuildCommitted();
        ShowStatus(move switch
        {
            ZMove.Front => T("맨 앞으로 옮겼어요", "Brought to the front"),
            ZMove.Forward => T("한 칸 앞으로 옮겼어요", "Moved forward one step"),
            ZMove.Backward => T("한 칸 뒤로 옮겼어요", "Moved back one step"),
            _ => T("맨 뒤로 옮겼어요", "Sent to the back"),
        });
    }

    /// <summary>주석을 오른쪽 클릭: 선택하고 순서·삭제 메뉴를 띄운다.</summary>
    void OnRightClick(int x, int y)
    {
        if (_paintingStyle) { StopPainting(); return; }
        FinishSizeInput(true);
        if (y < _toolbar.Height || _dragging) return;
        if (!FinishNumberEdit(true)) return;
        CommitText();
        if (_active != null) return;
        if (PanelShown && _panel!.Contains(x, y)) return;
        if (_marquee is { } mq && Geo.Inside(mq, ToImage(x, y)))
        {
            ShowRegionMenu(x, y);
            return;
        }
        _stripOpen = false;
        var p = ToImage(x, y);
        var hit = HitItem(p);
        if (hit == null && _tool != Tool.Objects && !(_selected is RectAnnotation activeShape && activeShape.ContainsInside(p)))
        {
            ShowCanvasMenu(x, y);
            return;
        }
        // Alt+클릭으로 고른 아래쪽 도형도 우클릭할 때 선택을 유지한다.
        if (hit != null)
        {
            using var g = MeasureGfx();
            if (!SelectedObjects().Any(a => a.HitTest(p, HitTolerance, g) ||
                (a == _overlapPick && a is RectAnnotation shape && shape.ContainsInside(p))))
                SetObjectSelection([hit]);
        }
        Invalidate();
        ShowObjectMenu(x, y);
    }

    void BeginDrag(DragMode mode, PointF p, bool copy = false)
    {
        _mode = mode;
        _copyDrag = copy;
        _dragging = true;
        _dragLast = p;
        _dragChanged = false;
        User32.SetCapture(Handle);
    }

    void DragSelected(PointF p, bool shift)
    {
        if (_selected == null) return;
        if (MovingLineHandle && _handle >= 2 && _lineBeforeDrag != null)
        {
            var alongX = _lineBeforeDrag.MovesAlongX(_handle);
            if (alongX == true) p.Y = _dragLast.Y;
            if (alongX == false) p.X = _dragLast.X;
        }
        if (!_dragChanged)
        {
            float threshold = MovingTail ? 0.5f / _zoom : 0.5f;
            if (MathF.Abs(p.X - _dragLast.X) < threshold && MathF.Abs(p.Y - _dragLast.Y) < threshold) return;
            PushUndo(); // 실제로 움직이기 시작할 때 한 번만
            _dragChanged = true;
        }
        if (_mode == DragMode.BadgeMove && _selected is NumberAnnotation badge)
        {
            badge.MoveBadge(p.X - _dragLast.X, p.Y - _dragLast.Y);
            _dragLast = p;
        }
        else
        {
            if (MovingTail)
            {
                // 손잡이를 화면에서 벌려 놓아도 실제 꼬리는 클릭 위치에서 튀지 않는다.
                var q = new PointF(_tailGrab.X + p.X - _dragLast.X, _tailGrab.Y + p.Y - _dragLast.Y);
                if (_selected is RectAnnotation shape) shape.DragTail(_handle - 4, q);
                else if (_selected is BubbleAnnotation bubble)
                {
                    using var mg = MeasureGfx();
                    bubble.DragTail(_handle, q, mg);
                }
            }
            else ApplyHandle(_selected, _handle, p, shift);
        }
        RebuildCommitted();
    }

    /// <summary>편집 손잡이 (이미지 좌표). 선은 양 끝과 꺾임 위치, 사각형·모자이크는 네 모서리.</summary>
    PointF[] HandlePoints(Annotation a)
    {
        switch (a)
        {
            case BubbleAnnotation: return TailGrips(a);
            case RectAnnotation r: return [.. Corners(Geo.FromPoints(r.A, r.B)), .. TailGrips(r)];
            case MosaicAnnotation m: return Corners(Geo.FromPoints(m.A, m.B));
            case ImageAnnotation im: return Corners(im.Box);
            case SpotlightAnnotation sp: return Corners(sp.Box);
            case ArrowAnnotation ar: return ar.Handles();
            case StickerAnnotation st: return [new(st.Center.X + st.Size / 2, st.Center.Y + st.Size / 2)];
            case NumberAnnotation n: return n.HasBox ? Corners(Geo.FromPoints(n.Center, n.End)) : [new(n.Center.X + n.BadgeSize / 2, n.Center.Y + n.BadgeSize / 2)];
            default: return [];
        }
    }

    static PointF[] Corners(RectF r) =>
        [new(r.X, r.Y), new(r.X + r.Width, r.Y), new(r.X, r.Y + r.Height), new(r.X + r.Width, r.Y + r.Height)];

    int HitHandle(int x, int y)
    {
        if (_selected == null) return -1;
        var hs = HandlePoints(_selected);
        float reach = 7 * _scale;
        int closest = -1;
        float nearest = float.MaxValue;
        for (int i = 0; i < hs.Length; i++)
        {
            float sx = _imgX + hs[i].X * _zoom, sy = _imgY + hs[i].Y * _zoom;
            float dx = x - sx, dy = y - sy;
            float distance = dx * dx + dy * dy;
            float hit = i >= TailIndex(_selected) ? 10 * _scale : reach;
            if (MathF.Abs(dx) <= hit && MathF.Abs(dy) <= hit && distance < nearest)
            {
                closest = i;
                nearest = distance;
            }
        }
        return closest;
    }

    /// <summary>사각형·모자이크는 A = 왼쪽 위, B = 오른쪽 아래로 맞춰 둔다 (손잡이 번호가 모서리와 맞게).</summary>
    static void NormalizeForHandles(Annotation a)
    {
        if (a is RectAnnotation r) { var b = Geo.FromPoints(r.A, r.B); r.A = new(b.X, b.Y); r.B = new(b.X + b.Width, b.Y + b.Height); }
        if (a is MosaicAnnotation m) { var b = Geo.FromPoints(m.A, m.B); m.A = new(b.X, b.Y); m.B = new(b.X + b.Width, b.Y + b.Height); }
        if (a is SpotlightAnnotation s) { var b = s.Box; s.A = new(b.X, b.Y); s.B = new(b.X + b.Width, b.Y + b.Height); }
    }

    void ApplyHandle(Annotation a, int h, PointF p, bool shift)
    {
        static (PointF A, PointF B) Corner(PointF A, PointF B, int h, PointF p) => h switch
        {
            0 => (p, B),
            1 => (new(A.X, p.Y), new(p.X, B.Y)),
            2 => (new(p.X, A.Y), new(B.X, p.Y)),
            _ => (A, p),
        };
        switch (a)
        {
            case RectAnnotation r:
            {
                var before = Geo.FromPoints(r.A, r.B);
                (r.A, r.B) = Corner(r.A, r.B, h, p);
                // 몸통을 키워도 꼬리 끝이 안으로 묻히지 않도록 붙은 변의 이동량만 따라간다.
                if (r.Tail is { } tail)
                {
                    var after = Geo.FromPoints(r.A, r.B);
                    var tip = tail.Tip;
                    if (tail.Vertical) tip.X += after.X - before.X + (tail.Side == TailDir.Right ? after.Width - before.Width : 0);
                    else tip.Y += after.Y - before.Y + (tail.Top ? 0 : after.Height - before.Height);
                    r.Tail = tail with { Tip = tip };
                }
                break;
            }
            case MosaicAnnotation m: (m.A, m.B) = Corner(m.A, m.B, h, p); break;
            case SpotlightAnnotation s: (s.A, s.B) = Corner(s.A, s.B, h, p); break;
            case ImageAnnotation im:
            {
                // 그림은 비율을 지킨 채 크기만: 반대쪽 모서리를 고정하고, 뒤집히지 않게 같은 방향으로만 늘이고 줄인다
                var o = Corners(im.Box)[3 - h];
                float sx = h is 1 or 3 ? 1 : -1, sy = h >= 2 ? 1 : -1;
                float w = MathF.Max(8, (p.X - o.X) * sx), hh = MathF.Max(8, (p.Y - o.Y) * sy);
                float aspect = im.Image.Width / (float)im.Image.Height;
                if (w / hh > aspect) w = hh * aspect; else hh = w / aspect;
                (im.A, im.B) = (o, new PointF(o.X + w * sx, o.Y + hh * sy));
                break;
            }
            case ArrowAnnotation ar when h >= 2:
                ar.Bends = _lineBeforeDrag!.DragBend(h, p.X - _dragLast.X, p.Y - _dragLast.Y);
                break;
            case ArrowAnnotation ar: SetEndpoint(ar, h == 0, p, shift); break;
            case StickerAnnotation st: st.Size = MathF.Max(12, 2 * MathF.Max(MathF.Abs(p.X - st.Center.X), MathF.Abs(p.Y - st.Center.Y))); break;
            case NumberAnnotation n:
                if (n.HasBox) n.ResizeBox(h, p);
                else
                {
                    float diameter = MathF.Max(12, 2 * MathF.Max(MathF.Abs(p.X - n.Center.X), MathF.Abs(p.Y - n.Center.Y)));
                    if (n.FontSize > 0) n.FontSize = Math.Clamp(n.FontSize * diameter / n.BadgeSize, 8, 144);
                    else n.Size = diameter;
                }
                break;
        }
    }

    /// <summary>더블클릭한 텍스트·말풍선을 다시 편집: 목록에서 잠시 빼서 입력 중 상태로 만든다.</summary>
    void ReEdit(TextAnnotation t)
    {
        PushUndo();
        if (t is BubbleAnnotation bubble)
        {
            using var mg = MeasureGfx();
            bubble.AnchorBody(mg);
        }
        _editIndex = _items.IndexOf(t);
        _items.Remove(t);
        ClearSelection();
        _reEditing = true;
        _active = t;
        RebuildCommitted();
        _typing = true;
        if (t.FontSize <= 0) t.FontSize = _textSize * _scale;
        Imm32.ImmAssociateContext(Handle, _imeContext);
        RenderActive();
    }

    void DeleteSelected()
    {
        if (_selected == null) return;
        PushUndo();
        _items.Remove(_selected);
        ClearSelection();
        RebuildCommitted();
    }

    /// <summary>툴바에서 색 또는 굵기를 누르면 선택한 주석에도 적용.</summary>
    void RestyleSelected(bool color)
    {
        if (RestyleOutsideMask(color)) return;
        if (_selected == null || _selected is MosaicAnnotation) return;
        PushUndo();
        uint c = _color;
        float width = LineWidths[_thickness] * _scale * _selected.DetailScale;
        switch (_selected)
        {
            case RectAnnotation r:
                r.Width = width; // 색상은 OpenShapePalette에서 테두리와 채우기를 구분한다.
                break;
            case TextAnnotation t:
                if (color) t.Color = c;
                break;
            case PenAnnotation pen:
                if (color) pen.Color = pen.Highlighter ? (c & 0x00FFFFFF) | ((c >> 24) * 112 / 255) << 24 : c;
                else pen.Width = pen.Highlighter ? (LineWidths[_thickness] * 3 + 8) * _scale * pen.DetailScale : width;
                break;
            case ArrowAnnotation:
                if (color) _selected.Color = c; else _selected.Width = width;
                break;
            case NumberAnnotation n:
                if (color) n.Color = c; else n.Width = width;
                break;
            case StickerAnnotation st:
                if (!color) st.Size = StickerSizes[_thickness] * _scale;
                break;
        }
        RebuildCommitted();
    }

    /// <summary>선택 표시: 점선 대신 두 겹 테두리(어두운 바깥 + 보라 안쪽) + 흰 손잡이.</summary>
    void DrawSelection(Gfx g)
    {
        if (_selected == null || _active != null) return;
        RectF b;
        using (var mg = MeasureGfx()) b = _selected.Bounds(mg);
        float pad = 4 * _scale;
        float x = _imgX + b.X * _zoom - pad, y = _imgY + b.Y * _zoom - pad;
        float w = b.Width * _zoom + pad * 2, h = b.Height * _zoom + pad * 2;
        g.Rect(0x66000000, 3 * _scale, x, y, w, h);
        g.Rect(Toolbar.Accent, 1.5f * _scale, x, y, w, h);
        float hs = 8 * _scale;
        var handles = HandlePoints(_selected);
        int firstTail = TailIndex(_selected);
        if (TailGeometry(_selected) is { } tail)
        {
            void Guide(PointF a, PointF z, uint color, float width) =>
                g.Line(color, width*_scale, _imgX+a.X*_zoom, _imgY+a.Y*_zoom, _imgX+z.X*_zoom, _imgY+z.Y*_zoom);
            Guide(tail.Start, tail.End, Toolbar.Accent, 1);
            Guide(tail.BaseA, tail.BaseB, 0xFFFFC53D, 2);
            Guide(tail.BaseB, handles[firstTail + 2], 0xFFFFC53D, 1);
            Guide(tail.Start, handles[firstTail], Toolbar.Accent, 1);
            Guide(tail.End, handles[firstTail + 1], Toolbar.Accent, 1);
        }
        for (int i = 0; i < handles.Length; i++)
        {
            var hp = handles[i];
            float sx = _imgX + hp.X * _zoom, sy = _imgY + hp.Y * _zoom;
            if (_selected is ArrowAnnotation && i >= 2)
            {
                DrawBendHandle(g, sx, sy);
                continue;
            }
            if (i >= firstTail)
            {
                float r = 5.5f * _scale;
                g.FillEllipse(i == firstTail + 2 ? 0xFFFFC53D : 0xFFFFFFFF, sx-r, sy-r, 2*r, 2*r);
                g.Ellipse(Toolbar.Accent, 1.7f*_scale, sx-r, sy-r, 2*r, 2*r);
                continue;
            }
            g.FillRoundRect(0xFFFFFFFF, sx - hs / 2, sy - hs / 2, hs, hs, 2 * _scale);
            g.RoundRect(Toolbar.Accent, 1.5f * _scale, sx - hs / 2, sy - hs / 2, hs, hs, 2 * _scale);
        }
    }

    void RebuildCommitted()
    {
        Attachment.Refresh(_items, _active as RectAnnotation);
        CopyBaseInto(_committed!);
        Composer.DrawAll(_committed!, _items);
        Invalidate();
    }

    static void DrawOnto(GdiSurface target, Annotation a) => Composer.Draw(target, a);

    void CopyBaseInto(GdiSurface s)
    {
        ResetWork();
        s.PreserveAlpha = _hasTransparency;
        fixed (byte* src = _base.Bgra)
            Buffer.MemoryCopy(src, s.Bits, (long)s.Stride * s.Height, _base.Bgra.Length);
    }

    /// <summary>진행 중인 주석을 committed 위에 얹은 미리보기를 _work에 그린다.</summary>
    void RenderActive()
    {
        if (_active != null && !PreviewMask && _work != null && _committed != null)
        {
            ResetWork();
            CopyWorkSurface(_committed, _work);
            DrawOnto(_work, _active);
        }
        Invalidate();
    }

    internal Action<PixelImage>? Pin { get; init; }
    internal static string PinnedStatus => T("고정한 사진의 사본을 열었어요.", "Opened a copy of the pinned picture.");

    internal void EditPinned(PixelImage image, Func<PixelImage,EditorDocument> make)
    {
        if (!CanJoin || !FinishNumberEdit(true)) return;
        BringToFront();
        // 같은 이미지에서 고정하고 바로 돌아온 경우 기존 객체와 되돌리기 기록도 유지한다.
        if (image.Width == _base.Width && image.Height == _base.Height &&
            Composite().Bgra.AsSpan().SequenceEqual(image.Bgra)) return;
        SwitchTo(make(image),status:PinnedStatus);
    }

    void PinPhoto()
    {
        if (!CanJoin || !FinishNumberEdit(true)) return;
        if (Pin == null) { ShowStatus(T("미리보기에서는 고정할 수 없어요.", "You can't pin from the preview.")); return; }
        _stripOpen = false;
        try
        {
            var photo = RegionRect() is { } r ? RegionImage(r) : Composite();
            Pin(photo);
            ShowOutputStatus(T("화면에 고정했어요. 휠로 크기를 바꾸고 우클릭으로 설정을 열 수 있어요.", "Pinned to the screen. Scroll to resize and right-click for options."));
        }
        catch (Exception ex) { Log.Error(ex); _output.Error(Handle,T("사진을 고정하지 못했어요. 크기를 줄여 보세요.", "Couldn't pin the picture. Try a smaller size.")); }
    }

    PixelImage Composite()
    {
        CommitText();
        Gdi32.GdiFlush();
        return _committed!.Crop(new RECT(0, 0, _committed.Width, _committed.Height));
    }

    // ───────────────────────── 출력 ─────────────────────────

    OutputTarget CopyTarget => Editing != null ? OutputTarget.Whole :
        HasObjectSelection ? OutputTarget.Objects : RegionRect() != null ? OutputTarget.Region : OutputTarget.Whole;

    void RunOutput(int key, bool whole)
    {
        if (key == 'C')
        {
            switch (whole ? OutputTarget.Whole : CopyTarget)
            {
                case OutputTarget.Objects: CopyObjects(); break;
                case OutputTarget.Region: CopyRegion(); break;
                default: CopyImage(Composite(), false); break;
            }
        }
        else if (!whole && RegionRect() != null) SaveRegion();
        else SaveImageAs(Composite(), false);
    }

    void CopyImage(PixelImage image, bool region)
    {
        bool complete = image.Width == _base.Width && image.Height == _base.Height;
        string target = region ? T("선택한 영역을", "Selected area") : T("전체 이미지를", "Whole image");
        bool ok = _output.Copy(Handle, image, null, complete);
        ShowOutputStatus(ok ? T($"{target} 복사했어요. ({image.Width}×{image.Height})", $"{target} copied. ({image.Width}×{image.Height})") : T("복사하지 못했어요. 다시 시도해 주세요.", "Couldn't copy. Please try again."));
    }

    void OpenSaveFolder()
    {
        try
        {
            string folder = AppSettings.Current.ImageFolderOrDefault;
            Directory.CreateDirectory(folder);
            if (Shell32.ShellExecuteW(Handle, "open", folder, null, null, Win.SW_SHOW) <= 32)
                ShowStatus(T("저장 폴더를 열지 못했어요", "Couldn't open the save folder"));
        }
        catch (Exception ex)
        {
            Log.Error(ex);
            ShowStatus(T("저장 폴더를 열지 못했어요", "Couldn't open the save folder"));
        }
    }

    void SaveImageAs(PixelImage image, bool region)
    {
        string name = _doc.SuggestedFileName ?? Capture.CaptureFileName.Create(null, DateTime.Now, "png");
        if (region) name = T(Path.GetFileNameWithoutExtension(name) + "_영역.png", Path.GetFileNameWithoutExtension(name) + "_area.png");
        if (_pickingImages || _closing) return;
        string? path;
        _pickingImages = true;
        try { path = _output.PickFile(Handle, name); }
        finally { _pickingImages = false; }
        if (path == null) return;
        try
        {
            bool complete = image.Width == _base.Width && image.Height == _base.Height;
            if (!complete && _doc.AutomaticPath is { } auto &&
                string.Equals(Path.GetFullPath(path), Path.GetFullPath(auto), StringComparison.OrdinalIgnoreCase))
            {
                _output.Error(Handle, T("전체 이미지의 자동 저장 파일이에요. 선택 영역은 다른 이름으로 저장해 주세요.", "That is the auto-saved file of the whole image. Save the selected area under another name."));
                return;
            }
            _output.Save(image, path, complete);
            string saved = region ? T("선택한 영역을 저장했어요.", "Selected area saved.") : T("전체 이미지를 저장했어요.", "Whole image saved.");
            if (ImageSaveFormat.IsJpg(path) && image.HasTransparency()) saved = T("저장했어요. 투명한 부분은 흰색으로 채웠어요.", "Saved. Transparent parts were filled with white.");
            string file = Path.GetFileName(path);
            ShowOutputStatus(file.Length <= 36 ? $"{saved} ({file})" : saved);
        }
        catch (Exception ex)
        {
            Log.Error(ex);
            _output.Error(Handle, T("이미지를 저장하지 못했어요. 다른 위치나 이름으로 다시 시도해 주세요.\n" + ex.Message, "Couldn't save the image. Try another location or name.\n" + ex.Message));
        }
    }

    void ShowOutputStatus(string text)
    {
        ShowStatus(text);
        _toolbar.OutputStatus = true;
    }

    void ShowStatus(string text)
    {
        _toolbar.OutputStatus = false;
        _toolbar.Status = text;
        _toolbar.HoverIndex = -1;
        User32.SetTimer(Handle, StatusTimer, 3000, 0);
        Invalidate();
    }

    [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)]
    struct EditorPlacement
    {
        public uint Length, Flags, Show;
        public POINT Min, Max;
        public RECT Normal;
    }

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    static extern int GetWindowPlacement(nint hwnd, ref EditorPlacement placement);

    void SaveWindowPlacement()
    {
        var placement = new EditorPlacement { Length = (uint)sizeof(EditorPlacement) };
        if (GetWindowPlacement(Handle, ref placement) == 0) return;
        var r = placement.Normal;
        if (r.Width <= 0 || r.Height <= 0) return;
        RECT current;
        if (User32.GetWindowRect(Handle, &current) == 0) return;
        // WINDOWPLACEMENT uses workspace coordinates; settings store screen coordinates.
        var point = User32.IsIconic(Handle) != 0
            ? new POINT { X = r.Left + r.Width / 2, Y = r.Top + r.Height / 2 }
            : new POINT { X = current.Left + current.Width / 2, Y = current.Top + current.Height / 2 };
        var monitor = new MONITORINFO { cbSize = (uint)sizeof(MONITORINFO) };
        User32.GetMonitorInfoW(User32.MonitorFromPoint(point, Win.MONITOR_DEFAULTTONEAREST), &monitor);
        var settings = AppSettings.Current;
        settings.EditorLeft = r.Left + monitor.rcWork.Left - monitor.rcMonitor.Left;
        settings.EditorTop = r.Top + monitor.rcWork.Top - monitor.rcMonitor.Top;
        settings.EditorWidth = r.Width;
        settings.EditorHeight = r.Height;
        settings.EditorMaximized = placement.Show == 3 || (placement.Flags & 2) != 0;
        AppSettings.Save();
    }

    internal bool Close(bool allowDiscard = false)
    {
        if (_closing || _pickingImages || _photoJob != null) return false;
        FinishSizeInput(true);
        if (!FinishNumberEdit(true)) return false;
        _closing = true;
        EndOpacity(false);
        EndHistoryScroll();
        EndMaskStrength(apply: false);
        _options?.Destroy();
        if (User32.IsWindowVisible(Handle) != 0) SaveWindowPlacement();
        if (_dragging) OnMouseUp();
        try
        {
            CommitText();
            if (!SaveIfChanged(allowDiscard)) { _closing = false; return false; }
        }
        catch (Exception ex)
        {
            _closing = false;
            Log.Error(ex);
            _output.Error(Handle, T("편집 내용을 확정하지 못했어요. 계속 편집할 수 있어요.", "Couldn't finish your edits. You can keep editing."));
            return false;
        }
        Destroy();
        _onClosed();
        return true;
    }

    // ───────────────────────── 그리기 ─────────────────────────

    void OnResize(int w, int h)
    {
        if (w <= 0 || h <= 0) return;
        _clientW = w; _clientH = h;
        if (_back == null || _back.Width != w || _back.Height != h)
        {
            _back?.Dispose();
            _back = new GdiSurface(w, h);
        }
        EndOpacity(false);
        LayoutCanvas(w, h);
        Invalidate();
    }

    void LayoutCanvas(int w, int h)
    {
        _toolbar.MixedShapes = MixedShapes;
        _toolbar.Layout(w, PropertyTool, ShapeColorsActive, ToolbarSelectionCount);
        int pad = (int)(16 * _scale);
        int canvasW = Math.Max(1, w - PanelWidth);
        int availW = Math.Max(1, canvasW - pad * 2), availH = Math.Max(1, h - _toolbar.Height - pad * 2);
        _panel?.Layout(new RECT(canvasW, _toolbar.Height, w, h));
        _fitZoom = MathF.Min(PreviewScale, MathF.Min((float)availW / _base.Width, (float)availH / _base.Height));
        if (!_manualZoom) _zoom = _fitZoom;
        _dispW = Math.Max(1, (int)MathF.Round(_base.Width * _zoom));
        _dispH = Math.Max(1, (int)MathF.Round(_base.Height * _zoom));
        if (_manualZoom)
        {
            ClampView();
            return;
        }
        _imgX = (canvasW - _dispW) / 2;
        // 속성 줄을 제외한 편집 영역의 가운데에 맞춘다.
        _imgY = Math.Max(_toolbar.Height + pad, _toolbar.Height + (h - _toolbar.Height - _dispH) / 2);
    }

    void Paint()
    {
        PAINTSTRUCT ps;
        nint hdc = User32.BeginPaint(Handle, &ps);
        if (_back == null || _committed == null || _work == null) { User32.EndPaint(Handle, &ps); return; }

        nint dc = _back.Dc;
        // 진행 표시만 회전할 때는 큰 이미지를 매번 다시 그리지 않는다.
        if (_photoJob != null && _photoMessage != null && ps.rcPaint.Equals(_spinnerRect))
        {
            using (var spinner = new Gfx(dc)) DrawPhotoSpinner(spinner);
            var r = _spinnerRect;
            Gdi32.BitBlt(hdc, r.Left, r.Top, r.Width, r.Height, dc, r.Left, r.Top, Win.SRCCOPY);
            User32.EndPaint(Handle, &ps);
            return;
        }
        using (var g = new Gfx(dc))
        {
            g.FillRect(CanvasBg, 0, 0, _clientW, _clientH);
            g.FillRect(ImageBorder, _imgX - 1, _imgY - 1, _dispW + 2, _dispH + 2);
        }

        var opacityShape = _opacityDrag != null ? ShapeTarget : null;
        if (opacityShape != null) DrawOpacityPreview(opacityShape);
        var src = opacityShape != null ? _work : _maskStrengthPreview != null ? MaskStrengthSurface() :
            MaskPlacementView ? MaskPlacementSurface() : _active != null && !PreviewMask ? _work : _committed;
        DrawCanvas(src, _back);

        using (var g = new Gfx(dc))
        {
            if (_toolbar.SizeDraft == null && Editing is { } t)
            {
                using var mg = new Gfx(_work.Dc, forImage: true);
                var (cx, cy, ch) = t.Caret(mg);
                float x = _imgX + cx * _zoom + 1, y = _imgY + cy * _zoom, h = ch * _zoom;
                g.Line(0xFF000000, 4f, x, y, x, y + h);
                g.Line(0xFFFFFFFF, 2f, x, y, x, y + h);
            }

            _toolbar.CurrentTool = _tool;
            _toolbar.Typing = Editing != null;
            _toolbar.EditingNumber = _numberEditing != null;
            _toolbar.ShapeIndex = ShapeIndex;
            _toolbar.LineStyle = LineStyle;
            _toolbar.ZoomPercent = Math.Max(1, (int)MathF.Round(ViewZoom * 100));
            var target = _selected ?? Editing;
            _toolbar.CurrentColor = target is TextAnnotation or ArrowAnnotation or NumberAnnotation or PenAnnotation { Highlighter: false }
                ? target.Color : _color;
            (_toolbar.ShapeStroke, _toolbar.ShapeFill) = PreviewPaint();
            _toolbar.ShowMaskView = PropertyTool == Tool.Mosaic && ShowMaskViewControl;
            _toolbar.MaskResultVisible = _showMaskResult;
            _toolbar.MaskThickness = UsesMaskThickness;
            _toolbar.MaskThicknessEnabled = UsesMaskThickness && CurrentMaskOptions.Outside;
            _toolbar.PaintingStyle = _paintingStyle;
            _toolbar.StylesOpen = _stylesOpen;
            _toolbar.ThicknessIndex = UsesMaskThickness ? MaskStrokeIndex : DisplayThickness(target);
            _toolbar.TextSize = CurrentTextSize;
            DrawSelection(g);
            DrawObjectSelection(g);
            DrawMoveGuides(g);
            DrawMaskPreview(g);
            DrawNumberEdit(g);
            DrawMarquee(g);
            DrawPorts(g);
            DrawShapeOrder(g);
        }
        if (PanelShown) _panel!.Draw(dc);
        using (var g = new Gfx(dc))
        {
            _toolbar.CanUndo = _undo.Count > 0 || Editing != null;
            _toolbar.CanRedo = _redo.Count > 0;
            _toolbar.PanelVisible = PanelShown;
            _toolbar.CopyTarget = CopyTarget;
            _toolbar.SaveRegion = RegionRect() != null;
            _toolbar.ImageSelected = _selected is ImageAnnotation;
            if ((uint)_toolbar.HoverIndex < _toolbar.Items.Count && _toolbar.Items[_toolbar.HoverIndex].Kind == ItemKind.Done)
                _toolbar.DoneTip = CompletionTip();
            _toolbar.Draw(g, _clientW);
            if (HasStrip) DrawStrip(g);
            if (_photoJob is { } job) DrawPhotoProgress(g, job);
            else if (!HasStrip || _toolbar.HoveringPhoto) _toolbar.DrawFileTip(g, _clientW);
        }

        var pr = ps.rcPaint;
        Gdi32.BitBlt(hdc, pr.Left, pr.Top, pr.Width, pr.Height, dc, pr.Left, pr.Top, Win.SRCCOPY);
        User32.EndPaint(Handle, &ps);
    }

    void Invalidate()
    {
        // 드래그 도중에는 좌표계를 바꾸지 않는다.
        if (!_dragging && _clientW > 0 && _clientH > 0 && (_toolbar.ShapeControls != ShapeColorsActive || _toolbar.Context != PropertyTool ||
            _toolbar.SelectionCount != ToolbarSelectionCount || _toolbar.MixedShapes != MixedShapes))
            LayoutCanvas(_clientW, _clientH);
        if (Handle != 0) User32.InvalidateRect(Handle, null, 0);
    }

    void ReleaseResources()
    {
        _committed?.Dispose(); _committed = null;
        _work?.Dispose(); _work = null;
        _back?.Dispose(); _back = null;
        _toolbar.Dispose();
        _panel?.Dispose();
        _barFont?.Dispose(); _barFont = null;
    }
}

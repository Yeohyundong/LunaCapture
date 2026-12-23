using LunaCapture.Graphics;
using LunaCapture.Interop;

namespace LunaCapture.Editor;

internal sealed unsafe partial class EditorWindow
{
    internal const string BlankCanvasStatus = "빈 캔버스에 그림을 넣거나 그려 보세요.";
    internal Func<PixelImage, EditorDocument>? NewCanvasDocument { get; init; }

    internal Action? JoinFiles { get; init; }
    internal bool CanJoin => !_pickingImages && !_closing && !ViewBusy && _options == null;
    internal const string JoinedStatus = "사진을 한 장으로 만들었어요. 원본은 그대로예요.";
    internal bool OpenJoined(EditorDocument doc, Func<bool> verify) =>
        CanJoin && SwitchTo(doc,verify);

    static void AppendCanvasCommands(nint menu)
    {
        User32.AppendMenuW(menu, Win.MF_STRING, 41, "화면에 고정\tCtrl+P");
        User32.AppendMenuW(menu, Win.MF_STRING, 42, "이미지 크기 변경…\tCtrl+R");
        User32.AppendMenuW(menu, Win.MF_STRING, 43, "배경 제거 / 화질 개선…");
        User32.AppendMenuW(menu, Win.MF_STRING, 30, "여백 늘리기…\tCtrl+Shift+E");
        User32.AppendMenuW(menu, Win.MF_STRING, 31, "새 캔버스…\tCtrl+N");
        User32.AppendMenuW(menu, Win.MF_STRING, 40, "이미지 이어 붙이기…");
    }

    internal void OpenCanvas(bool create, bool resize = false)
    {
        if (_pickingImages || _closing || ViewBusy || _options != null || !FinishNumberEdit(true)) return;
        var previous = _doc;
        _stripOpen = false;
        _toolbar.HoverIndex = -1;
        Invalidate();
        CanvasSpec? result;
        bool join, photo;
        _pickingImages = true;
        try
        {
            result = CanvasDialog.Show(Handle, Editing == null ? _committed : _work, create, out join, out photo,
                resize, _items.Any(a => a is MosaicAnnotation or PatchAnnotation));
        }
        finally { _pickingImages = false; }
        if (_closing || _doc != previous) return;
        if (join) { JoinFiles?.Invoke(); return; }
        if (photo) { OpenPhotoTools(); return; }
        if (result is not { } spec) return;
        try
        {
            if (spec.New)
            {
                if (NewCanvasDocument != null) SwitchTo(NewCanvasDocument(spec.Build(null)));
                else ShowStatus("이 창에서는 새 캔버스를 만들 수 없어요.");
            }
            else if (spec.Resize) ResizeImage(spec);
            else ExpandCanvas(spec);
        }
        catch (OutOfMemoryException) { _output.Error(Handle, CanvasDialog.MemoryError); }
        catch (InvalidOperationException ex)
        {
            Log.Error(ex);
            _output.Error(Handle,"이미지 크기를 바꾸지 못했어요. 다른 크기로 다시 시도해 주세요.");
        }
    }

    void ResizeImage(CanvasSpec spec, PixelImage? processed=null)
    {
        if (!CanvasSpec.Fits(spec.Width,spec.Height) || spec.Width == _base.Width && spec.Height == _base.Height) return;
        CommitText();
        var before = Snapshot();
        bool flatten = spec.Flatten || before.Any(a => a is MosaicAnnotation or PatchAnnotation);
        var history = processed==null ? new CanvasHistory(_canvasHistory,spec.Width,spec.Height,flatten ? before : [])
            : new CanvasHistory(processed);
        var image = processed ?? history.Resize(_base);
        var next = new List<Annotation>();
        if (!flatten && before.Count > 0)
        {
            using var g = MeasureGfx();
            float sx = spec.Width / (float)_base.Width, sy = spec.Height / (float)_base.Height;
            foreach (var item in before)
                next.Add(ObjectScale.Apply(item,default,sx,g,sy));
        }
        _undo.EnsureCapacity(_undo.Count+1);
        EnsureCanvasSurfaces(spec.Width,spec.Height);
        PushUndo(before);
        _items.Clear();
        _items.AddRange(next);
        ClearSelection();
        _marquee = null;
        _canvasHistory = history;
        RestoreMaskView();
        SetBase(image);
        ShowOutputStatus($"{spec.Width} × {spec.Height}px로 바꿨어요. Ctrl+Z로 되돌릴 수 있어요.");
    }

    void ExpandCanvas(CanvasSpec spec)
    {
        if (spec.Width == _base.Width && spec.Height == _base.Height) return;
        var image = spec.Build(_base);
        CommitText();
        var before = Snapshot();
        _undo.EnsureCapacity(_undo.Count + 1);
        var history = new CanvasHistory(_canvasHistory, spec.Width, spec.Height, spec.Left, spec.Top, spec.Color);
        EnsureCanvasSurfaces(image.Width, image.Height);
        PushUndo(before);
        foreach (var item in _items) item.Offset(spec.Left, spec.Top);
        _marquee = null;
        ClearSelection();
        _canvasHistory = history;
        SetBase(image);
        ShowStatus($"{image.Width}×{image.Height}로 늘렸어요. Ctrl+Z로 되돌릴 수 있어요.");
    }

    // 두 작업면이 모두 준비될 때까지 이전 화면을 보존한다.
    void EnsureCanvasSurfaces(int width, int height)
    {
        if (_committed!.Width == width && _committed.Height == height) return;
        var next = new GdiSurface(width, height);
        GdiSurface work;
        try { work = new GdiSurface(width, height); }
        catch { next.Dispose(); throw; }
        _committed.Dispose();
        _work!.Dispose();
        _committed = next;
        _work = work;
    }
}

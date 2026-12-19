using LunaCapture.Graphics;
using LunaCapture.Interop;
using LunaCapture.Services;

namespace LunaCapture.Editor;

internal sealed unsafe partial class EditorWindow
{
    internal static string FileOpenedStatus => AppSettings.Current.AutoSaveImage
        ? "새 편집을 시작했어요 · 변경하면 편집본을 따로 저장해요" : "이미지 파일을 열었어요 · PNG 자동 저장 꺼짐";
    internal static string HistoryOpenedStatus => AppSettings.Current.AutoSaveImage
        ? "기록에서 열었어요 · 편집하면 PNG로 저장해요" : "기록에서 열었어요 · PNG 자동 저장 꺼짐";
    readonly Func<nint, EditorDocument?>? _pickDocument;
    bool _pickingImages;
    RECT CanvasRect => new(0, 0, _base.Width, _base.Height);

    internal void OpenImageFile()
    {
        if (_pickingImages || _closing || ViewBusy || _options != null) return;
        if (_pickDocument == null) { ShowStatus("미리보기에서는 파일을 열 수 없어요"); return; }
        var previous = _doc;
        EditorDocument? next;
        _pickingImages = true;
        _toolbar.HoverIndex = -1;
        Invalidate();
        try { next = _pickDocument(Handle); }
        finally { _pickingImages = false; }
        if (next != null && !_closing && _doc == previous) SwitchTo(next);
    }

    void PickImages()
    {
        if (_pickingImages || _closing || ViewBusy) return;
        var document = _doc;
        string[] files;
        _pickingImages = true;
        _toolbar.HoverIndex = -1;
        Invalidate();
        try { files = FileDialog.PickImages(Handle); }
        finally { _pickingImages = false; }
        if (files.Length > 0 && !_closing && document == _doc) InsertFiles(files);
    }

    void DropImages(nint drop)
    {
        POINT point = default;
        string[] files;
        bool inClient;
        try
        {
            if (_closing || _pickingImages || ViewBusy) return;
            inClient = Shell32.DragQueryPoint(drop, &point) != 0;
            files = ClipboardService.FilePaths(drop);
        }
        finally { Shell32.DragFinish(drop); }

        PointF? center = inClient && OnCanvas(point.X, point.Y) ? ToImage(point.X, point.Y) : null;
        InsertFiles(files, center);
    }

    internal static List<PixelImage> ReadImages(IEnumerable<string> files)
    {
        int remaining = ObjectTransfer.MaxImagePixels;
        var images = new List<PixelImage>();
        foreach (string path in files)
        {
            if (remaining == 0) break;
            if (Path.GetExtension(path).ToLowerInvariant() is not (".png" or ".jpg" or ".jpeg" or ".bmp" or ".gif")) continue;
            if (GdiPlus.LoadImage(path, remaining) is not { } image) continue;
            images.Add(image);
            remaining -= image.Width * image.Height;
        }
        return images;
    }

    void InsertFiles(string[] paths, PointF? center = null)
    {
        var images = ReadImages(paths);
        if (images.Count > 0) InsertImages(images, center);
        if (images.Count < paths.Length || paths.Length == 0)
        {
            string text = images.Count == 0 ? "이미지를 불러오지 못했어요." :
                $"이미지 {images.Count}개를 넣었고 {paths.Length - images.Count}개는 건너뛰었어요.";
            LunaPopup.Alert(Handle, text + "\nPNG, JPG, BMP, GIF 파일인지, 손상되거나 너무 큰 파일인지 확인해 주세요.", "그림 삽입", warning: true);
        }
    }

    void InsertImages(IReadOnlyList<PixelImage> images, PointF? center = null)
    {
        var region = RegionRect();
        var additions = ImagePlacement.Arrange(images, region ?? CanvasRect, region != null, region != null ? null : center);
        if (additions.Count == 0) { ShowStatus("이미지를 넣을 영역을 더 크게 선택해 주세요"); return; }
        if (!FinishNumberEdit(true)) return;
        CommitText();
        PushUndo();
        _items.AddRange(additions);
        _tool = Tool.Objects;
        _stripOpen = false;
        _marquee = null;
        SetObjectSelection(additions);
        RebuildCommitted();
        ShowStatus($"이미지 {additions.Count}개 추가 · 끌어서 이동 · 모서리로 크기 조절");
    }

    void FitSelectedImage(bool original)
    {
        if (_selected is not ImageAnnotation image) return;
        var target = original ? new RECT(0, 0, image.Image.Width, image.Image.Height) : CanvasRect;
        var fit = ImagePlacement.Fit(image.Image, target, true);
        if (original)
            fit.Offset(MathF.Floor((_base.Width - target.Width) / 2f), MathF.Floor((_base.Height - target.Height) / 2f));
        if (image.A.X == fit.A.X && image.A.Y == fit.A.Y && image.B.X == fit.B.X && image.B.Y == fit.B.Y) return;
        PushUndo();
        image.A = fit.A;
        image.B = fit.B;
        RebuildCommitted();
    }
}

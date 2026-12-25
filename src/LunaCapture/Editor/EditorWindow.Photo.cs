using LunaCapture.Graphics;
using LunaCapture.Imaging;
using LunaCapture.Interop;

namespace LunaCapture.Editor;

internal sealed unsafe partial class EditorWindow
{
    const nuint PhotoTimer = 2;
    PhotoJob? _photoJob;

    static void AppendPhotoCommands(nint menu, string prefix = "")
    {
        User32.AppendMenuW(menu, Win.MF_STRING, (nuint)PhotoTool.Cutout, T(prefix + "배경 제거…", prefix + "Remove background…"));
        User32.AppendMenuW(menu, Win.MF_STRING, (nuint)PhotoTool.Enhance, T(prefix + "화질 개선…", prefix + "Enhance quality…"));
    }

    void OpenPhotoTool(PhotoTool tool)
    {
        if (_pickingImages || _closing || ViewBusy || _options != null || !FinishNumberEdit(true)) return;
        var doc = _doc;
        CommitText();
        _stripOpen = false;
        _toolbar.HoverIndex = -1;
        Invalidate();
        var layer = _selected as ImageAnnotation;
        var area = layer == null ? RegionRect() : null;
        if (area is { } all && all.Width == _base.Width && all.Height == _base.Height) area = null;
        var source = layer?.Image ?? _base;
        bool mask = layer == null && _items.Any(a => a is MosaicAnnotation or PatchAnnotation);
        string target = layer != null ? T("선택한 그림", "Selected picture") : area != null ? T("선택 영역", "Selected area") : T("전체 이미지", "Whole image");
        _pickingImages = true;
        try
        {
            int scale = PhotoDialog.Choose(Handle, tool, target, area?.Width ?? source.Width,
                area?.Height ?? source.Height, area != null, layer != null, mask, out bool download, out bool precise);
            if (scale == 0 || _closing || _doc != doc) return;
            // 선택 영역과 가림을 합성해야 하는 경우에만 편집 화면의 픽셀을 가져온다.
            bool flatten = area != null || mask && scale > 1;
            var input = area is { } rect ? RegionImage(rect) : flatten ? Composite() : source;
            if (User32.SetTimer(Handle, PhotoTimer, 60, 0) == 0) throw new InvalidOperationException();
            _photoCancel = default;
            _photoMessage = null;
            _photoJob = new PhotoJob(input, scale, layer, area, flatten, download, precise);
            Invalidate();
        }
        catch (Exception ex)
        {
            User32.KillTimer(Handle, PhotoTimer);
            PhotoError(ex);
        }
        finally { _pickingImages = false; }
    }

    void TickPhoto()
    {
        if (_photoJob is not { } job) return;
        if (!job.Result.IsCompleted)
        {
            if (_photoMessage == job.Status)
            {
                var dirty = _spinnerRect;
                User32.InvalidateRect(Handle, &dirty, 0);
            }
            else Invalidate();
            return;
        }
        User32.KillTimer(Handle, PhotoTimer);
        _photoJob = null;
        try
        {
            ApplyPhoto(job.Result.GetAwaiter().GetResult(), job.Layer, job.Area, job.Scale, job.Flatten);
        }
        catch (Exception ex) { PhotoError(ex); }
        finally { job.Dispose(); Invalidate(); }
    }

    void CancelPhoto(bool notify = true)
    {
        if (_photoJob is not { } job) return;
        User32.KillTimer(Handle, PhotoTimer);
        _photoJob = null;
        job.Dispose();
        if (notify) ShowOutputStatus(T("처리를 취소했어요. 원본은 그대로예요.", "Canceled. The original is unchanged."));
    }

    void PhotoError(Exception error)
    {
        Log.Error(error);
        ShowOutputStatus(error switch
        {
            HttpRequestException or OperationCanceledException => T("다운로드가 중단됐어요. 인터넷 연결을 확인해 주세요.", "The download stopped. Check your internet connection."),
            OutOfMemoryException => T("메모리가 부족해요. 작은 영역을 선택해 다시 시도해 주세요.", "Not enough memory. Try again with a smaller area."),
            InvalidDataException => T("모델 파일을 확인하지 못했어요. 도구를 다시 눌러 주세요.", "Couldn't verify the model file. Please click the tool again."),
            EndOfStreamException => T("이미지 처리가 중단됐어요. 작은 영역으로 다시 시도해 주세요.", "Processing stopped. Try again with a smaller area."),
            IOException or UnauthorizedAccessException => T("파일을 열지 못했어요. 저장 공간과 권한을 확인해 주세요.", "Couldn't open the file. Check your disk space and permissions."),
            _ => T("처리하지 못했어요. 원본은 그대로예요.", "Couldn't process the image. The original is unchanged.")
        });
    }

    void ApplyPhoto(PixelImage result, ImageAnnotation? layer, RECT? area, int scale, bool flatten)
    {
        if (layer != null)
        {
            if (!_items.Contains(layer)) return;
            PushUndo();
            layer.Image = result;
            RebuildCommitted();
        }
        else
        {
            // 실제 출력은 고해상도로 유지하되 편집 중이던 위치와 화면 배율은 바꾸지 않는다.
            var history = new CanvasHistory(result, PreviewScale / scale);
            var view = area is { } r && scale > 1
                ? new ViewPosition(ViewZoom, _imgX + (int)MathF.Round(r.Left * _zoom), _imgY + (int)MathF.Round(r.Top * _zoom))
                : ManualView;
            ReplaceCanvas(result, history, Snapshot(), flatten, view);
        }
        ShowOutputStatus(scale == 1 ? T("배경을 지웠어요. Ctrl+Z로 되돌릴 수 있어요.", "Background removed. Press Ctrl+Z to undo.") :
            T("화질을 개선했어요. Ctrl+Z로 되돌릴 수 있어요.", "Quality enhanced. Press Ctrl+Z to undo."));
    }
}

using LunaCapture.Graphics;
using LunaCapture.Interop;

namespace LunaCapture.Editor;

internal sealed unsafe partial class EditorWindow
{
    static void AppendPhotoCommands(nint menu, string prefix = "")
    {
        User32.AppendMenuW(menu, Win.MF_STRING, (nuint)PhotoTool.Cutout, prefix + "배경 제거…");
        User32.AppendMenuW(menu, Win.MF_STRING, (nuint)PhotoTool.Enhance, prefix + "화질 개선…");
    }

    void OpenPhotoTool(PhotoTool tool)
    {
        if (_pickingImages || _closing || ViewBusy || _options != null || !FinishNumberEdit(true)) return;
        var doc=_doc;
        CommitText();
        _stripOpen=false;
        _toolbar.HoverIndex=-1;
        Invalidate();
        var layer=_selected as ImageAnnotation;
        var area=layer==null ? RegionRect() : null;
        if(area is { } all && all.Width==_base.Width && all.Height==_base.Height)area=null;
        var source=layer?.Image??_base;
        bool mask=_items.Any(a=>a is MosaicAnnotation or PatchAnnotation);
        var target=layer!=null?"선택한 그림":area!=null?"선택 영역":"전체 이미지";
        _pickingImages=true;
        try
        {
            // Preserve a selected picture's position. Only a cropped region or a masked enlargement
            // needs the rendered annotations baked into the source.
            var result=PhotoDialog.Show(Handle,tool,target,area?.Width??source.Width,area?.Height??source.Height,
                area!=null,layer!=null,mask && layer==null,scale=>
                {
                    if(area is { } rect) return RegionImage(rect);
                    if(layer==null && mask && scale>1) return Composite();
                    return source;
                });
            if(result==null||_closing||_doc!=doc)return;
            ApplyPhoto(result,layer,area!=null);
        }
        catch(OutOfMemoryException) { _output.Error(Handle,CanvasDialog.MemoryError); }
        catch(Exception ex)
        {
            Log.Error(ex);
            _output.Error(Handle,"이미지를 적용할 수 없어요. 크기를 줄여 다시 시도해 주세요.");
        }
        finally {_pickingImages=false;}
    }

    void ApplyPhoto(PixelImage result,ImageAnnotation? layer,bool region)
    {
        if(layer!=null)
        {
            if(!_items.Contains(layer))return;
            PushUndo();
            layer.Image=result;
            RebuildCommitted();
        }
        else if(!region && (result.Width!=_base.Width||result.Height!=_base.Height))
        {
            ResizeImage(new CanvasSpec(false,result.Width,result.Height,0,0,0) {Resize=true},result);
            return;
        }
        else
        {
            var history=new CanvasHistory(result);
            var before=Snapshot();
            _undo.EnsureCapacity(_undo.Count+1);
            EnsureCanvasSurfaces(result.Width,result.Height);
            PushUndo(before);
            if(region)_items.Clear();
            ClearSelection();
            _marquee=null;
            _canvasHistory=history;
            RestoreMaskView();
            SetBase(result);
        }
        ShowOutputStatus("이미지에 적용했어요. Ctrl+Z로 되돌릴 수 있어요.");
    }
}

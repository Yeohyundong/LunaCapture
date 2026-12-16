using LunaCapture.Interop;

namespace LunaCapture.Editor;

internal sealed unsafe partial class EditorWindow
{
    ToolbarItem? _opacityDrag;
    int _opacityPercent;
    int _orderHover = -1;

    static uint WithOpacity(uint color, int percent) =>
        (color & 0xFFFFFF) | ((uint)((percent * 255 + 50) / 100) << 24);

    void OnShapeControl(ToolbarItem item, int x)
    {
        _stripOpen = false;
        Invalidate();
        if (item.Kind == ItemKind.ShapeColor) OpenShapePalette(item.Inside);
        else if (item.Kind == ItemKind.ShapePreset)
            SetShapeColor(item.Inside, WithOpacity(item.Inside ? ShapeFill : ShapeStroke, item.Value));
        else
        {
            _opacityDrag = item;
            _opacityPercent = -1;
            User32.SetCapture(Handle);
            TrackOpacity(x);
        }
    }

    void TrackOpacity(int x)
    {
        if (_opacityDrag is not { } item) return;
        int percent = _toolbar.OpacityAt(item.Bounds, x);
        if (_opacityPercent == percent) return;
        _opacityPercent = percent;
        Invalidate();
    }

    (uint Stroke, uint Fill) PreviewPaint()
    {
        if (_opacityDrag is not { } item) return (ShapeStroke, ShapeFill);
        uint color = WithOpacity(item.Inside ? ShapeFill : ShapeStroke, _opacityPercent);
        return UpdatePaint(ShapeStroke, ShapeFill, item.Inside, color);
    }

    // 조절 중에는 복제본을 원래 순서에 그린다. 확정 전까지 원본과 Undo/Redo는 유지한다.
    void DrawOpacityPreview(RectAnnotation shape)
    {
        var preview = (RectAnnotation)shape.Clone();
        (preview.Color, preview.FillColor) = PreviewPaint();
        var items = new List<Annotation>(_items);
        int index = items.IndexOf(shape);
        if (index >= 0) items[index] = preview;
        else items.Add(preview);
        Gdi32.GdiFlush();
        CopyBaseInto(_work!);
        Composer.DrawAll(_work!, items);
    }

    void EndOpacity(bool apply, bool releaseCapture = true)
    {
        if (_opacityDrag == null) return;
        var paint = PreviewPaint();
        _opacityDrag = null;
        if (releaseCapture) User32.ReleaseCapture();
        if (apply) ChangeShape(ShapeTarget?.Shape ?? _shapeKind, paint.Stroke, paint.Fill);
        if (Editing is RectAnnotation) RenderActive();
        Invalidate();
    }

    // 화면 좌표로 배치해 확대율과 무관하게 같은 크기를 유지한다.
    RectF? ShapeOrderBar()
    {
        if (_selected is not RectAnnotation shape || _dragging || HasStrip || _items.Count < 2) return null;
        var b = shape.ShapeBounds();
        float left = _imgX + b.X * _zoom, top = _imgY + b.Y * _zoom;
        float right = left + b.Width * _zoom, bottom = top + b.Height * _zoom;
        float k = _scale, w = 256*k, h = 34*k, gap = (shape.Tail != null ? 32 : 15)*k;
        float canvasRight = _clientW - PanelWidth, minY = _toolbar.Height + 3*k, maxY = _clientH - h - 3*k;
        if (canvasRight < w+6*k || maxY < minY || bottom < minY || top >= _clientH || right < 0 || left > canvasRight)
            return null;
        float x = Math.Clamp((left+right-w)/2, 3*k, canvasRight-w-3*k);
        float y = top-gap-h;
        if (y < minY) y = bottom+gap <= maxY ? bottom+gap : top+gap;
        return new(x, Math.Clamp(y, minY, maxY), w, h);
    }

    int HitShapeOrder(int x, int y)
    {
        if (ShapeOrderBar() is not { } bar || !Geo.Inside(bar, new(x,y))) return -1;
        return Math.Clamp((int)((x-bar.X)*4/bar.Width), 0, 3);
    }

    void DrawShapeOrder(Gfx g)
    {
        if (ShapeOrderBar() is not { } bar) return;
        int index = _items.IndexOf(_selected!);
        float k = _scale, w = bar.Width / 4;
        using var font = new GdiFont(UiFonts.Medium, 12*k, false);
        g.FillRoundRect(0x44000000, bar.X, bar.Y+2*k, bar.Width, bar.Height, 8*k);
        g.FillRoundRect(0xFA272730, bar.X, bar.Y, bar.Width, bar.Height, 8*k);
        g.RoundRect(0xFF676779, k, bar.X, bar.Y, bar.Width, bar.Height, 8*k);
        for (int i = 0; i < 4; i++)
        {
            float x = bar.X + i*w;
            bool enabled = i < 2 ? index < _items.Count-1 : index > 0;
            if (enabled && _orderHover == i)
                g.FillRoundRect(0xFF574A8A, x+2*k, bar.Y+3*k, w-4*k, bar.Height-6*k, 5*k);
            if (i > 0) g.Line(0xFF545465, k, x, bar.Y+9*k, x, bar.Y+25*k);
            g.CenterText(OrderNames[i], font, enabled ? 0xFFFAFAFF : 0xFF92929F, x, bar.Y, w, bar.Height);
        }
    }
}

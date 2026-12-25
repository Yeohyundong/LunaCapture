using LunaCapture.Interop;

namespace LunaCapture.Editor;

internal sealed unsafe partial class EditorWindow
{
    (RECT Track, bool Inside)? _opacityDrag;
    bool? _paintInside;
    int _shapeHover = -1;
    bool PaintOpen => _stripOpen && _paintInside.HasValue && ShapeColorsActive;
    const int PaintWidth = 300, PaintHeight = 132;
    const int ClearPaint = 8, MorePaint = 9, OpacitySlider = 10;
    int _opacityPercent;
    int _orderHover = -1;

    static uint WithOpacity(uint color, int percent) =>
        (color & 0xFFFFFF) | ((uint)((percent * 255 + 50) / 100) << 24);

    void TogglePaint(bool inside)
    {
        bool close = PaintOpen && _paintInside == inside;
        _stripOpen = !close;
        if (!close) _paintInside = inside;
        Invalidate();
    }

    static RectF PaintCell(int id) => id switch
    {
        ClearPaint => new(12, 90, 100, 30),
        MorePaint => new(120, 90, 168, 30),
        OpacitySlider => new(79, 47, 156, 34),
        _ => new(10 + id * 35, 9, 34, 34)
    };

    int HitPaint(RECT rect, int x, int y)
    {
        PointF p = new((x - rect.Left) / _scale, (y - rect.Top) / _scale);
        for (int id = 0; id <= OpacitySlider; id++)
            if (Geo.Inside(PaintCell(id), p)) return id;
        return -1;
    }

    RECT OpacityTrack(RECT rect)
    {
        var bar = PaintCell(OpacitySlider);
        int X(float d) => rect.Left + (int)MathF.Round(d * _scale);
        return new(X(bar.X + 7), 0, X(bar.X + bar.Width - 7), 0);
    }

    void ClickPaint(int id, int x)
    {
        bool inside = _paintInside == true;
        if (id == OpacitySlider)
        {
            _opacityDrag = (OpacityTrack(StripRect()), inside);
            _opacityPercent = -1;
            User32.SetCapture(Handle);
            TrackOpacity(x);
            return;
        }
        if (id == MorePaint)
        {
            _stripOpen = false;
            Invalidate();
            OpenShapePalette(inside);
            return;
        }
        uint current = inside ? ShapeFill : ShapeStroke;
        uint alpha = current >> 24 == 0 ? 0xFF000000 : current & 0xFF000000;
        uint color = id == ClearPaint ? current & 0xFFFFFF : (Toolbar.Palette[id] & 0xFFFFFF) | alpha;
        ApplyShapeColor(inside, color);
    }

    void DrawPaint(Gfx g, RECT rect)
    {
        var paint = PreviewPaint();
        uint color = _paintInside == true ? paint.Fill : paint.Stroke;
        float k = _scale, cy = rect.Top + 64*k;
        for (int i = 0; i < Toolbar.Palette.Length; i++)
        {
            var cell = PaintCell(i);
            float x = rect.Left + (cell.X + 17)*k, y = rect.Top + (cell.Y + 17)*k;
            bool selected = (color >> 24) != 0 && (color & 0xFFFFFF) == (Toolbar.Palette[i] & 0xFFFFFF);
            g.FillEllipse(Toolbar.Palette[i], x-11*k, y-11*k, 22*k, 22*k);
            g.Ellipse(0x60888896, k, x-11*k, y-11*k, 22*k, 22*k);
            if (selected || _shapeHover == i)
                g.Ellipse(selected ? 0xFFB6A9FF : 0xFF8C8C99, 2*k, x-14*k, y-14*k, 28*k, 28*k);
        }
        using var label = new GdiFont(UiFonts.Medium, 14*k, false);
        var track = OpacityTrack(rect);
        int percent = (int)Math.Round((color >> 24) * 100.0 / 255);
        float knob = track.Left + track.Width * percent / 100f;
        g.CenterText(T("불투명도", "Opacity"), label, 0xFFE9E9F5, rect.Left + 10*k, cy-14*k, 62*k, 28*k);
        g.Line(0xFF5D5D6E, 4*k, track.Left, cy, track.Right, cy);
        if (percent > 0) g.Line(0xFFAC9BFF, 4*k, track.Left, cy, knob, cy);
        float r = (_shapeHover == OpacitySlider || _opacityDrag != null ? 7 : 6)*k;
        g.FillEllipse(0xFFFAFAFF, knob-r, cy-r, 2*r, 2*r);
        g.Ellipse(Toolbar.Accent, k, knob-r, cy-r, 2*r, 2*r);
        g.CenterText($"{percent}%", label, 0xFFF4F4FF, rect.Left + 239*k, cy-14*k, 50*k, 28*k);
        for (int id = ClearPaint; id <= MorePaint; id++)
        {
            var b = PaintCell(id);
            float x = rect.Left + b.X*k, y = rect.Top + b.Y*k;
            bool selected = id == ClearPaint && percent == 0;
            g.FillRoundRect(selected ? 0xFF584A91 : id == _shapeHover ? 0xFF51515E : 0xFF3C3C49, x, y, b.Width*k, b.Height*k, 6*k);
            g.CenterText(id == ClearPaint ? T("없음", "None") : T("다른 색상…", "More colors…"), label, 0xFFF5F5FF, x, y, b.Width*k, b.Height*k);
        }
    }

    void TrackOpacity(int x)
    {
        if (_opacityDrag is not { } item) return;
        int percent = (int)Math.Round(Math.Clamp((x - item.Track.Left) * 100.0 / item.Track.Width, 0, 100));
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
        if (_selected is not RectAnnotation shape || _paintingStyle || _dragging || HasStrip || _items.Count < 2) return null;
        var b = shape.ShapeBounds();
        float left = _imgX + b.X * _zoom, top = _imgY + b.Y * _zoom;
        float right = left + b.Width * _zoom, bottom = top + b.Height * _zoom;
        float k = _scale, w = (Services.Lang.Korean ? 256 : 400)*k, h = 34*k, gap = (shape.Tail != null ? 32 : 15)*k;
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

using LunaCapture.Interop;
using LunaCapture.Services;

namespace LunaCapture.Editor;

internal sealed unsafe partial class EditorWindow
{
    // 새 이미지에서는 항상 테두리 사각형으로 시작한다. 기존 도형 수정은 그리기 기본값과 분리한다.
    ShapeKind _shapeKind;
    TailDir _drawingTail = TailDir.None;
    BubbleAnnotation? LegacyBubble => _selected as BubbleAnnotation ?? Editing as BubbleAnnotation;
    TailDir CurrentTail => LegacyBubble?.Dir ?? (ShapeTarget is { } r ? r.Tail?.Side ?? TailDir.None : _drawingTail);
    static string TailHint => T("흰 점을 끌어 꼬리를 옮기고 노란 점으로 폭을 바꾸세요.", "Drag the white dot to move the tail and the yellow dot to change its width.");
    uint? _shapeStroke, _shapeFill;
    POINT _shapeDown;
    RectAnnotation? ShapeTarget => _selected as RectAnnotation ?? Editing as RectAnnotation;
    PointF _tailGrab;
    static int TailIndex(Annotation a) => a switch { RectAnnotation => 4, BubbleAnnotation => 0, _ => int.MaxValue };
    bool MovingTail => _mode == DragMode.Handle && _selected != null && _handle >= TailIndex(_selected);

    (PointF Start, PointF End, PointF BaseA, PointF BaseB, TailDir Side)? TailGeometry(Annotation a)
    {
        if (a is RectAnnotation { Tail: { } t } rect)
        {
            var h = rect.TailHandles();
            return (h.Start, h.End, h.BaseA, h.BaseB, t.Side);
        }
        if (a is BubbleAnnotation { Dir: not TailDir.None } bubble)
        {
            using var mg = MeasureGfx();
            var h = bubble.TailHandles(mg);
            return (h.Start, h.End, h.BaseA, h.BaseB, bubble.EffectiveSide);
        }
        return null;
    }

    PointF[] TailGrips(Annotation a)
    {
        if (TailGeometry(a) is not { } tail) return [];
        float unit = _scale / _zoom;
        var normal = tail.Side switch
        {
            TailDir.Left => new PointF(-1, 0), TailDir.Right => new PointF(1, 0),
            TailDir.TopLeft or TailDir.TopRight => new PointF(0, -1), _ => new PointF(0, 1)
        };
        bool vertical = normal.X != 0;
        PointF Shift(PointF point, float outward, float along = 0) =>
            new(point.X + (normal.X*outward + (vertical ? 0 : along))*unit,
                point.Y + (normal.Y*outward + (vertical ? along : 0))*unit);
        bool Close(PointF p, PointF q) => Geo.SegmentDistance(p, q, q) < 16 * unit;
        // 너무 작은 도형에서도 꼬리의 세 손잡이가 모서리나 서로를 덮지 않게 한다.
        PointF[] corners = a is RectAnnotation shape ? Corners(Geo.FromPoints(shape.A, shape.B)) : [];
        bool NearCorner(PointF point) => corners.Any(p => Close(point, p));
        var start = tail.Start;
        for (int i = 0; i < 4 && NearCorner(start); i++) start = Shift(start, -17);
        var end = tail.End;
        for (int i = 0; i < 4 && (Close(start, end) || NearCorner(end)); i++) end = Shift(end, 17);
        var width = Shift(tail.BaseB, 20);
        for (int i = 0; i < 4 && (Close(width, end) || Close(width, start) || NearCorner(width)); i++)
            width = Shift(width, 0, 18);
        return [start, end, width];
    }

    uint DefaultStroke => _color | 0xFF000000;
    uint DrawingStroke => _shapeStroke ?? DefaultStroke;
    uint DrawingFill => _shapeFill ?? (DrawingStroke & 0xFFFFFF);
    uint ShapeStroke => ShapeTarget?.Stroke ?? DrawingStroke;
    uint ShapeFill => ShapeTarget?.Interior ?? DrawingFill;
    bool ShapeColorsActive => PropertyTool == Tool.Rect && LegacyBubble == null;

    PointF ShapePoint(PointF p) => new(Math.Clamp(p.X, 0, _base.Width), Math.Clamp(p.Y, 0, _base.Height));

    RectAnnotation NewShape(PointF a, PointF b) => new()
    {
        A = a, B = b, Shape = _shapeKind, Color = DrawingStroke, FillColor = DrawingFill,
        Width = DrawingWidth, FontSize = DrawingFont
    };

    void ChangeShape(ShapeKind kind, uint stroke, uint fill, bool resetTail = false)
    {
        if (ShapeTarget is not { } shape)
        {
            if (resetTail) _drawingTail = TailDir.None;
            (_shapeKind, _shapeStroke, _shapeFill) = (kind, stroke, fill);
            Invalidate();
            return;
        }
        if ((!resetTail || shape.Tail == null) && shape.Shape == kind && shape.Stroke == stroke && shape.Interior == fill) return;
        if (_selected == shape) PushUndo();
        if (resetTail) shape.Tail = null;
        (shape.Shape, shape.Color, shape.FillColor) = (kind, stroke, fill);
        if (_selected == shape) RebuildCommitted();
        else RenderActive();
    }

    static (uint Stroke, uint Fill) UpdatePaint(uint stroke, uint fill, bool inside, uint color)
    {
        if (inside) fill = color;
        else stroke = color;
        // 둘 다 꺼져 보이지 않는 도형이 되지 않도록 다른 쪽을 켠다.
        if (((stroke | fill) >> 24) == 0)
        {
            if (inside) stroke |= 0xFF000000;
            else fill |= 0x4D000000;
        }
        return (stroke, fill);
    }

    void SetShapeColor(bool inside, uint color)
    {
        var paint = UpdatePaint(ShapeStroke, ShapeFill, inside, color);
        ChangeShape(ShapeTarget?.Shape ?? _shapeKind, paint.Stroke, paint.Fill);
    }

    void OpenShapePalette(bool inside)
    {
        if (_options != null) return;
        uint current = inside ? ShapeFill : ShapeStroke;
        _options = new ColorPaletteWindow(Handle, (current >> 24) == 0 ? current | 0xFF000000 : current, color =>
        {
            if (color == 0) color = current & 0xFFFFFF;
            ApplyShapeColor(inside, color);
        }, () => _options = null, inside ? T("도형 채우기 색상", "Shape fill color") : T("도형 테두리 색상", "Shape outline color"));
    }

    void ApplyShapeColor(bool inside, uint color)
    {
        SetShapeColor(inside, color);
        if (!inside && ShapeTarget == null && (color >> 24) != 0)
        {
            _color = color;
            AppSettings.Current.SelectedColor = color;
            AppSettings.Save();
        }
    }

    void FullImageRectangle()
    {
        PointF end = new(_base.Width, _base.Height);
        if (ShapeTarget is { } shape)
        {
            if (_selected == shape) PushUndo();
            shape.Shape = ShapeKind.Rect;
            shape.Tail = null;
            shape.A = default;
            shape.B = end;
            RebuildCommitted();
            if (Editing != null) RenderActive();
        }
        else
        {
            var frame = NewShape(default, end);
            frame.Shape = ShapeKind.Rect;
            Commit(frame);
            _selected = frame;
        }
        _stripOpen = false;
        Invalidate();
    }

    static readonly ShapeKind[] ShapeKinds = [ShapeKind.Rect, ShapeKind.RoundedRect, ShapeKind.Ellipse, ShapeKind.RoundedRect];
    static string[] OrderNames => [T("맨 앞으로", "Bring to front"), T("앞으로", "Bring forward"), T("뒤로", "Send backward"), T("맨 뒤로", "Send to back")];
    const int ShapeMenuWidth = 190, ShapeMenuHeight = 54;
    int ShapeIndex => CurrentTail != TailDir.None ? 3 : LegacyBubble != null ? 1 :
        (ShapeTarget?.Shape ?? _shapeKind) switch { ShapeKind.RoundedRect => 1, ShapeKind.Ellipse => 2, _ => 0 };

    TailDir PreferredTail => (TailDir)AppSettings.Clamp(AppSettings.Current.BubbleTail, 6);

    void ToggleTail()
    {
        bool enter = ShapeTarget == null && LegacyBubble == null && _tool != Tool.Rect;
        if (enter) SetTool(Tool.Rect);
        ChooseTail(enter || CurrentTail == TailDir.None ? PreferredTail : TailDir.None);
    }

    void ChooseTail(TailDir direction)
    {
        _stripOpen = false;
        if (direction != TailDir.None)
        {
            AppSettings.Current.BubbleTail = (int)direction;
            AppSettings.Save();
        }
        if (_selected is RectAnnotation or BubbleAnnotation) PushUndo();
        if (LegacyBubble is { } bubble)
        {
            using var g = MeasureGfx();
            bubble.SetTailDirection(direction, g);
        }
        else if (ShapeTarget is { } shape) shape.SetTail(direction, _scale);
        else _drawingTail = direction;
        if (Editing != null) RenderActive();
        else if (_selected != null) RebuildCommitted();
        ShowStatus(direction == TailDir.None ? T("꼬리 없음", "No tail") : TailHint);
        Invalidate();
    }

    static RectF ShapeCell(int id) => new(7 + id * 45, 7, 41, 40);

    int HitShapeStrip(RECT rect, int x, int y)
    {
        PointF p = new((x - rect.Left) / _scale, (y - rect.Top) / _scale);
        for (int id = 0; id < ShapeKinds.Length; id++)
            if (Geo.Inside(ShapeCell(id), p)) return id;
        return -1;
    }

    void ChooseShapeOption(int id)
    {
        _stripOpen = false;
        if (id == ShapeIndex) { Invalidate(); return; }
        var kind = ShapeKinds[id];
        var direction = id == 3 ? PreferredTail : TailDir.None;
        // 예전 말풍선도 다른 모양을 선택한 시점에만 같은 자리에 새 도형으로 바꾼다.
        if (LegacyBubble is { } bubble)
        {
            if (id is 1 or 3) { ChooseTail(direction); return; }
            using var g = MeasureGfx();
            var body = bubble.BodyBounds(g);
            var converted = new RectAnnotation
            {
                A = new(body.X, body.Y), B = new(body.X + body.Width, body.Y + body.Height),
                Shape = kind, Color = bubble.Color & 0xFFFFFF, FillColor = bubble.Color,
                Width = LineWidths[_thickness] * _scale, DetailScale = bubble.DetailScale,
                Text = bubble.Text, Composing = bubble.Composing, FontSize = bubble.FontSize
            };
            if (_selected == bubble)
            {
                PushUndo();
                _items[_items.IndexOf(bubble)] = converted;
                _selected = converted;
                RebuildCommitted();
            }
            else { _active = converted; RenderActive(); }
        }
        else if (ShapeTarget is { } shape)
        {
            if (shape == _selected) PushUndo();
            shape.Shape = kind;
            shape.SetTail(direction, _scale);
            if (shape == _selected) RebuildCommitted();
            else RenderActive();
        }
        else (_shapeKind, _drawingTail) = (kind, direction);
        if (id == 3) ShowStatus(TailHint);
        Invalidate();
    }

    void DrawShapeStrip(Gfx g, RECT rect)
    {
        float k = _scale;
        for (int i = 0; i < ShapeKinds.Length; i++)
        {
            var b = ShapeCell(i);
            float x = rect.Left + b.X*k, y = rect.Top + b.Y*k;
            if (i == ShapeIndex || i == _shapeHover)
                g.FillRoundRect(i == ShapeIndex ? 0xFF584A91 : 0xFF444450, x, y, b.Width*k, b.Height*k, 6*k);
            Toolbar.DrawShapeIcon(g, i, x + b.Width*k/2, y + b.Height*k/2, 1.12f*k, 0xFFF4F2FF);
        }
    }
}

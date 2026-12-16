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
    const string TailHint = "더블클릭 글자 · 흰색 시작·끝 · 노란색 폭 · 휠 확대";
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
    bool ShapeColorsActive => ShapeTarget != null || (_tool == Tool.Rect && _selected == null && Editing == null);

    PointF ShapePoint(PointF p) => new(Math.Clamp(p.X, 0, _base.Width), Math.Clamp(p.Y, 0, _base.Height));

    RectAnnotation NewShape(PointF a, PointF b) => new()
    {
        A = a, B = b, Shape = _shapeKind, Color = DrawingStroke, FillColor = DrawingFill,
        Width = LineWidths[_thickness] * _scale, FontSize = _textSize * _scale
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
            SetShapeColor(inside, color);
            if (!inside && ShapeTarget == null && (color >> 24) != 0)
            {
                _color = color;
                AppSettings.Current.SelectedColor = color;
                AppSettings.Save();
            }
        }, () => _options = null, inside ? "도형 채우기 색상" : "도형 테두리 색상");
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

    static readonly ShapeKind[] ShapeKinds = [ShapeKind.Rect, ShapeKind.RoundedRect, ShapeKind.Ellipse];
    static readonly string[] ShapeNames = ["사각형", "둥근 사각형", "타원"];
    static readonly string[] OrderNames = ["맨 앞으로", "앞으로", "뒤로", "맨 뒤로"];
    const int ShapeMenuWidth = 334;
    int ShapeMenuHeight => LegacyBubble == null ? 174 : 88;
    int TailTop => LegacyBubble == null ? 94 : 8;
    static readonly TailDir[] TailChoices = [TailDir.None, TailDir.BottomLeft, TailDir.BottomRight,
        TailDir.TopLeft, TailDir.TopRight, TailDir.Left, TailDir.Right];
    RectF TailCell(int i) => new(10 + 45*i, TailTop + 24, 43, 32);

    void ToggleTail()
    {
        bool enter = ShapeTarget == null && LegacyBubble == null && _tool != Tool.Rect;
        if (enter) SetTool(Tool.Rect);
        var direction = (TailDir)AppSettings.Clamp(AppSettings.Current.BubbleTail, 6);
        ChooseTail(enter || CurrentTail == TailDir.None ? direction : TailDir.None);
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
        ShowStatus(direction == TailDir.None ? "꼬리 없음" : TailHint);
        Invalidate();
    }

    static RectF ShapeCell(int id) => id < 3
        ? new(10 + id * 106, 10, 102, 34)
        : new(10 + (id - 3) * 159, 52, 155, 32);

    int HitShapeStrip(RECT rect, int x, int y)
    {
        PointF p = new((x - rect.Left) / _scale, (y - rect.Top) / _scale);
        for (int i = 0; i < TailChoices.Length; i++)
            if (Geo.Inside(TailCell(i), p)) return 5 + i;
        if (LegacyBubble != null) return -1;
        for (int id = 0; id < 5; id++)
            if (Geo.Inside(ShapeCell(id), p)) return id;
        return -1;
    }

    void ChooseShapeOption(int id)
    {
        if (id >= 5) { ChooseTail(TailChoices[id - 5]); return; }
        if (id < 3) ChangeShape(ShapeKinds[id], ShapeStroke, ShapeFill);
        else if (id == 3) ChangeShape(ShapeKind.Rect, DefaultStroke, DefaultStroke & 0xFFFFFF, resetTail: true);
        else FullImageRectangle();
        _stripOpen = false;
        Invalidate();
    }

    void DrawShapeStrip(Gfx g, RECT rect)
    {
        float k = _scale;
        using var font = new GdiFont(UiFonts.Medium, 13 * k, false);
        const uint fg = 0xFFF3F2FC;
        void Button(int id, string label, bool selected = false, int indent = 0)
        {
            var b = ShapeCell(id);
            float x = rect.Left + b.X*k, y = rect.Top + b.Y*k;
            g.FillRoundRect(selected ? 0xFF584A91 : 0xFF3D3D49, x, y, b.Width*k, b.Height*k, 6*k);
            if (selected) g.RoundRect(0xFFB4A7FF, k, x, y, b.Width*k, b.Height*k, 6*k);
            g.CenterText(label, font, fg, x + indent*k, y, (b.Width-indent)*k, b.Height*k);
        }
        g.Text("말풍선 꼬리  (B)", font, 0xFFDAD6FA, rect.Left + 12*k, rect.Top + (TailTop + 2)*k);
        for (int i = 0; i < TailChoices.Length; i++)
        {
            var cell = TailCell(i);
            var dir = TailChoices[i];
            bool chosen = dir == CurrentTail;
            float x = rect.Left + cell.X*k, y = rect.Top + cell.Y*k;
            g.FillRoundRect(chosen ? 0xFF584A91 : 0xFF3D3D49, x, y, cell.Width*k, cell.Height*k, 5*k);
            if (chosen) g.RoundRect(0xFFB4A7FF, k, x, y, cell.Width*k, cell.Height*k, 5*k);
            if (i == 0) g.CenterText("없음", font, fg, x, y, cell.Width*k, cell.Height*k);
            else
            {
                var b = new RectF(x + 10*k, y + (i <= 2 ? 6 : i <= 4 ? 12 : 9)*k, 23*k, 14*k);
                var path = Stickers.BubblePath(b, Stickers.TipFor(b, dir, 7*k), 4*k, dir);
                g.FillPath(path, chosen ? 0xFFFFFFFF : 0xFFDFDFEB);
                Gfx.DeletePath(path);
            }
        }
        using var hint = new GdiFont(UiFonts.Medium, 12*k, false);
        g.Text("더블클릭으로 글자 입력 · 휠로 확대 · 노란 점으로 폭 조절", hint, 0xFFCECED8,
            rect.Left + 11*k, rect.Top + (TailTop + 60)*k);
        if (LegacyBubble != null) return;
        for (int i = 0; i < 3; i++)
        {
            Button(i, ShapeNames[i], ShapeKinds[i] == (ShapeTarget?.Shape ?? _shapeKind), 22);
            float x = rect.Left + (ShapeCell(i).X + 9)*k, y = rect.Top + 20*k;
            if (i == 2) g.Ellipse(fg, 1.5f*k, x, y, 16*k, 13*k);
            else if (i == 1) g.RoundRect(fg, 1.5f*k, x, y, 16*k, 13*k, 4*k);
            else g.Rect(fg, 1.5f*k, x, y, 16*k, 13*k);
        }
        Button(3, "기본 사각형");
        Button(4, ShapeTarget == null ? "이미지 전체에 그리기" : "이미지 전체에 맞추기");
    }
}

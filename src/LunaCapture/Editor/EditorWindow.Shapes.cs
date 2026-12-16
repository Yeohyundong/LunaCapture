using LunaCapture.Interop;
using LunaCapture.Services;

namespace LunaCapture.Editor;

internal sealed unsafe partial class EditorWindow
{
    // 새 이미지에서는 항상 테두리 사각형으로 시작한다. 기존 도형 수정은 그리기 기본값과 분리한다.
    ShapeKind _shapeKind;
    uint? _shapeStroke, _shapeFill;
    POINT _shapeDown;
    RectAnnotation? ShapeTarget => _selected as RectAnnotation ?? Editing as RectAnnotation;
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

    void ChangeShape(ShapeKind kind, uint stroke, uint fill)
    {
        if (ShapeTarget is not { } shape)
        {
            (_shapeKind, _shapeStroke, _shapeFill) = (kind, stroke, fill);
            Invalidate();
            return;
        }
        if (shape.Shape == kind && shape.Stroke == stroke && shape.Interior == fill) return;
        if (_selected == shape) PushUndo();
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
    const int ShapeMenuHeight = 94;
    static RectF ShapeCell(int id) => id < 3
        ? new(10 + id * 106, 10, 102, 34)
        : new(10 + (id - 3) * 159, 52, 155, 32);

    int HitShapeStrip(RECT rect, int x, int y)
    {
        PointF p = new((x - rect.Left) / _scale, (y - rect.Top) / _scale);
        for (int id = 0; id < 5; id++)
            if (Geo.Inside(ShapeCell(id), p)) return id;
        return -1;
    }

    void ChooseShapeOption(int id)
    {
        if (id < 3) ChangeShape(ShapeKinds[id], ShapeStroke, ShapeFill);
        else if (id == 3) ChangeShape(ShapeKind.Rect, DefaultStroke, DefaultStroke & 0xFFFFFF);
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

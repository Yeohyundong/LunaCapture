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
    bool ShapeFillOnly => (ShapeStroke >> 24) == 0;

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

    void SetShapeColor(bool inside, uint color)
    {
        uint stroke = ShapeStroke, fill = ShapeFill;
        if (inside) fill = color;
        else stroke = color;
        // 둘 다 꺼져 보이지 않는 도형이 되지 않도록 다른 쪽을 켠다.
        if (((stroke | fill) >> 24) == 0)
        {
            if (inside) stroke |= 0xFF000000;
            else fill |= 0x4D000000;
        }
        ChangeShape(ShapeTarget?.Shape ?? _shapeKind, stroke, fill);
    }

    void OpenShapePalette(bool inside, bool toolbar = false)
    {
        if (_options != null) return;
        uint current = inside ? ShapeFill : ShapeStroke;
        _options = new ColorPaletteWindow(Handle, (current >> 24) == 0 ? current | 0xFF000000 : current, color =>
        {
            if (color == 0) color = current & 0xFFFFFF;
            SetShapeColor(inside, color);
            if (toolbar && !inside && (color >> 24) != 0)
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
    static readonly int[] OpacitySteps = [0, 30, 60, 100];
    static readonly string[] OrderNames = ["맨 앞으로", "앞으로", "뒤로", "맨 뒤로"];
    const int ShapeMenuWidth = 334;
    int ShapeMenuHeight => _selected is RectAnnotation ? 222 : 182;
    static RectF ShapeCell(int id) => id switch
    {
        < 3 => new(10 + id * 106, 10, 102, 34),
        3 or 8 => new(65, id == 3 ? 55 : 94, 75, 31),
        < 13 => new(144 + (id - 4) % 5 * 46, id < 8 ? 55 : 94, 42, 31),
        13 or 14 => new(10 + (id - 13) * 159, 139, 155, 32),
        _ => new(10 + (id - 15) * 80, 178, 75, 32)
    };

    int HitShapeStrip(RECT rect, int x, int y)
    {
        PointF p = new((x - rect.Left) / _scale, (y - rect.Top) / _scale);
        for (int id = 0; id < (_selected is RectAnnotation ? 19 : 15); id++)
            if (Geo.Inside(ShapeCell(id), p)) return id;
        return -1;
    }

    void ChooseShapeOption(int id)
    {
        if (id < 3) ChangeShape(ShapeKinds[id], ShapeStroke, ShapeFill);
        else if (id < 13)
        {
            bool inside = id >= 8;
            int option = id - (inside ? 8 : 3);
            if (option == 0) { OpenShapePalette(inside); return; }
            uint rgb = (inside ? ShapeFill : ShapeStroke) & 0xFFFFFF;
            uint alpha = (uint)((OpacitySteps[option - 1] * 255 + 50) / 100);
            SetShapeColor(inside, rgb | (alpha << 24));
        }
        else if (id == 13)
        {
            ChangeShape(ShapeKind.Rect, DefaultStroke, DefaultStroke & 0xFFFFFF);
            _stripOpen = false;
            Invalidate();
        }
        else if (id == 14) FullImageRectangle();
        else Reorder((ZMove)(id - 15));
    }

    void DrawShapeStrip(Gfx g, RECT rect)
    {
        float k = _scale;
        using var font = new GdiFont(UiFonts.Medium, 13 * k, false);
        using var small = new GdiFont(UiFonts.Medium, 12 * k, false);
        const uint fg = 0xFFF3F2FC;
        void Button(int id, string label, bool selected = false, int indent = 0)
        {
            var b = ShapeCell(id);
            float x = rect.Left + b.X*k, y = rect.Top + b.Y*k;
            g.FillRoundRect(selected ? 0xFF584A91 : 0xFF3D3D49, x, y, b.Width*k, b.Height*k, 6*k);
            if (selected) g.RoundRect(0xFFB4A7FF, k, x, y, b.Width*k, b.Height*k, 6*k);
            g.CenterText(label, b.Width < 80 ? small : font, fg, x + indent*k, y, (b.Width-indent)*k, b.Height*k);
        }
        for (int i = 0; i < 3; i++)
        {
            Button(i, ShapeNames[i], ShapeKinds[i] == (ShapeTarget?.Shape ?? _shapeKind), 22);
            float x = rect.Left + (ShapeCell(i).X + 9)*k, y = rect.Top + 20*k;
            if (i == 2) g.Ellipse(fg, 1.5f*k, x, y, 16*k, 13*k);
            else if (i == 1) g.RoundRect(fg, 1.5f*k, x, y, 16*k, 13*k, 4*k);
            else g.Rect(fg, 1.5f*k, x, y, 16*k, 13*k);
        }
        void Row(int id, string label, uint color)
        {
            var b = ShapeCell(id);
            float x = rect.Left + (b.X+7)*k, y = rect.Top + b.Y*k;
            int opacity = (int)Math.Round((color >> 24) * 100.0 / 255);
            g.CenterText(label, font, fg, rect.Left + 6*k, y, 56*k, b.Height*k);
            Button(id, $"{opacity}%", false, 26);
            g.FillRoundRect(color | 0xFF000000, x, y+6*k, 19*k, 19*k, 4*k);
            g.RoundRect(0xFFB3B3BF, k, x, y+6*k, 19*k, 19*k, 4*k);
            if (opacity == 0) g.Line(0xFFFFFFFF, 2*k, x, y+25*k, x+19*k, y+6*k);
            for (int i = 0; i < OpacitySteps.Length; i++)
                Button(id+i+1, i == 0 ? "없음" : $"{OpacitySteps[i]}%", opacity == OpacitySteps[i]);
        }
        Row(3, "테두리", ShapeStroke);
        Row(8, "채우기", ShapeFill);
        g.Line(0xFF50505D, k, rect.Left+10*k, rect.Top+132*k, rect.Right-10*k, rect.Top+132*k);
        Button(13, "기본 사각형");
        Button(14, ShapeTarget == null ? "이미지 전체에 그리기" : "이미지 전체에 맞추기");
        if (_selected is RectAnnotation)
            for (int i = 0; i < 4; i++) Button(15+i, OrderNames[i]);
    }
}

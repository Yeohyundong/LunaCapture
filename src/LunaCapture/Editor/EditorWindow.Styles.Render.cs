using LunaCapture.Interop;

namespace LunaCapture.Editor;

internal sealed unsafe partial class EditorWindow
{
    const int StyleWidth = 348, StyleHeight = 216, Manage = 10;
    float StyleScale => Math.Clamp(MathF.Min((_clientW - 8f) / StyleWidth, (_clientH - _toolbar.Height) / (float)StyleHeight), 0.5f, _scale);

    RECT StyleRect()
    {
        float k = StyleScale;
        int width = (int)MathF.Round(StyleWidth*k), height = (int)MathF.Round(StyleHeight*k);
        var anchor = _toolbar.Items.Find(i => i.Kind == ItemKind.Styles).Bounds;
        int x = Math.Clamp(anchor.Left, 0, Math.Max(0, _clientW - width - 4));
        int y = _toolbar.Height + Math.Clamp(_clientH - _toolbar.Height - height, 0, (int)(6*k));
        return new(x, y, x+width, y+height);
    }

    static RectF StyleCell(int id) => id switch
    {
        Manage => new(262, 95, 74, 28),
        < 4 => new(12 + id*82, 32, 78, 56),
        _ => new(12 + (id-4)*55, 129, 49, 45)
    };

    int HitStyle(RECT rect, int x, int y)
    {
        float k = StyleScale;
        var point = new PointF((x-rect.Left)/k, (y-rect.Top)/k);
        for (int i = 0; i <= Manage; i++)
        {
            if (!Geo.Inside(StyleCell(i), point)) continue;
            if (i == Manage) return Presets.Count > 0 ? i : -1;
            if (i < 4) return _removeStyle ? -1 : i;
            if (i-4 < Presets.Count) return i;
            if (i-4 == Presets.Count && !_removeStyle && CurrentPreset is { Valid: true }) return i;
        }
        return -1;
    }

    void DrawStyles(Gfx g, RECT rect)
    {
        float k = StyleScale, x = rect.Left, y = rect.Top;
        const uint white = 0xFFF6F5FF, muted = 0xFFBFBED1;
        using var label = new GdiFont(UiFonts.Medium, 14*k, false);
        using var small = new GdiFont(UiFonts.Medium, 12*k, false);
        g.FillRoundRect(0xFF292933, x, y, rect.Width, rect.Height, 10*k);
        g.Text(T("기본 스타일", "Basic styles"), label, white, x+14*k, y+8*k);
        g.Text(T("내 스타일", "My styles"), label, white, x+14*k, y+100*k);
        var current = CurrentPreset;
        for (int i = 0; i <= Manage; i++)
        {
            var b = StyleCell(i);
            float l = x+b.X*k, t = y+b.Y*k, w = b.Width*k, h = b.Height*k;
            bool hover = i == _shapeHover;
            if (i == Manage)
            {
                if (Presets.Count == 0) continue;
                if (hover || _removeStyle) g.FillRoundRect(0xFF525268,l,t,w,h,6*k);
                g.CenterText(_removeStyle ? T("취소", "Cancel") : T("삭제", "Delete"), small, muted, l,t,w,h);
                continue;
            }
            var sample = i < 4 ? BuiltIn[i].Style : Presets.ElementAtOrDefault(i-4);
            bool add = sample == null && i == Presets.Count+4 && !_removeStyle && current is { Valid: true };
            if (sample == null && !add) continue;
            uint bg = hover ? (_removeStyle ? 0xFF893A50 : 0xFF57536E) : 0xFF393945;
            g.FillRoundRect(bg,l,t,w,h,6*k);
            if (sample == null)
            {
                g.Line(white,2*k,l+w/2-7*k,t+h/2,l+w/2+7*k,t+h/2);
                g.Line(white,2*k,l+w/2,t+h/2-7*k,l+w/2,t+h/2+7*k);
                continue;
            }
            if (current != null && current.Stroke == sample.Stroke && current.Fill == sample.Fill &&
                current.Width == sample.Width && (sample.FontSize == 0 || sample.FontSize == current.FontSize))
                g.RoundRect(0xFFB8A6FF,1.5f*k,l,t,w,h,6*k);
            Toolbar.StyleSample(g, sample, l+w/2, t+(i < 4 ? 18 : 22)*k, k*1.35f);
            if (i < 4) g.CenterText(BuiltIn[i].Name,small,white,l,t+31*k,w,20*k);
        }
        string tip = _removeStyle ? T("지울 스타일을 선택하세요.", "Choose a style to delete.") :
            MixedShapes ? T("선택한 객체 중 도형에만 적용돼요.", "Applies only to the shapes in your selection.") :
            Presets.Count == ShapePreset.Limit ? T("새로 저장하려면 사용하지 않는 스타일을 지우세요.", "To save a new one, delete a style you don't use.") :
            T("+를 눌러 현재 스타일을 저장하세요.", "Press + to save the current style.");
        if (!_removeStyle && _shapeHover is >= 0 and < Manage &&
            (_shapeHover < 4 ? BuiltIn[_shapeHover].Style : Presets.ElementAtOrDefault(_shapeHover-4)) is { } s)
        {
            string stroke = s.Stroke >> 24 == 0 ? T("테두리 없음", "No outline") : T($"테두리 {s.Width:0.#}px", $"Outline {s.Width:0.#}px");
            tip = T($"{stroke}    채우기 {Math.Round((s.Fill >> 24)*100.0/255)}%", $"{stroke}    Fill {Math.Round((s.Fill >> 24)*100.0/255)}%");
            if (s.FontSize > 0) tip += T($"    글자 {s.FontSize/_scale:0.#}", $"    Text {s.FontSize/_scale:0.#}");
        }
        g.CenterText(tip,small,muted,x,y+180*k,rect.Width,28*k);
    }
}

internal sealed partial class Toolbar
{
    internal static void StyleSample(Gfx g, ShapePreset style, float cx, float cy, float k)
    {
        float x = cx-10*k, y = cy-7*k;
        g.FillRect(0xFFF4F4FA,x,y,20*k,14*k);
        g.FillRect(0xFFD3D3E0,x,y,10*k,7*k);
        g.FillRect(0xFFD3D3E0,cx,cy,10*k,7*k);
        g.FillRect(style.Fill,x,y,20*k,14*k);
        if (style.Stroke >> 24 != 0)
            g.Rect(style.Stroke,Math.Clamp(style.Width*0.6f,1,4)*k,x,y,20*k,14*k);
    }
}

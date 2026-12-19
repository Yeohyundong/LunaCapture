using LunaCapture.Interop;

namespace LunaCapture.Editor;

internal sealed partial class Toolbar
{
    public bool ShapeControls { get; private set; }
    public int MainHeight { get; private set; }
    public uint ShapeStroke, ShapeFill;

    // 색상 버튼, 불투명도 슬라이더와 빠른 선택은 같은 좌표로 그리고 판정한다.
    void LayoutShapeControls(int width)
    {
        Height = MainHeight + S(44);
        int group = Math.Min(S(528), (width - S(32)) / 2);
        bool compact = group < S(460);
        int preset = S(compact ? 36 : 43), gap = S(3);
        void Row(bool inside, int x)
        {
            int end = x + group;
            string name = inside ? "채우기" : "테두리";
            void Add(ItemKind kind, int value, int w, string tip)
            {
                Items.Add(new ToolbarItem
                {
                    Kind = kind, Inside = inside, Value = value, Tip = tip,
                    Bounds = new RECT(x, MainHeight + S(6), x + w, Height - S(6))
                });
                x += w + gap;
            }
            Add(ItemKind.ShapeColor, 0, S(compact ? 82 : 96), name + " 색상 선택");
            Add(ItemKind.ShapeOpacity, 0, end - x - 4 * (preset + gap), name + " 불투명도를 드래그해서 바꿔요.");
            foreach (int n in new[] { 0, 30, 60, 100 })
                Add(ItemKind.ShapePreset, n, preset, n == 0 ? name + " 없음" : $"{name} 불투명도 {n}%");
        }
        Row(true, S(8));
        Row(false, S(8) + group + S(16));
    }

    (int Left, int Right) Track(RECT b) => (b.Left + S(10), Math.Max(b.Left + S(11), b.Right - S(51)));

    public int OpacityAt(RECT b, int x)
    {
        var (left, right) = Track(b);
        return (int)Math.Round(Math.Clamp((x - left) * 100.0 / (right - left), 0, 100));
    }

    void DrawShapeDivider(Gfx g, int width)
    {
        g.FillRect(0xFF2C2C36, 0, MainHeight, width, Height - MainHeight - 1);
        g.FillRect(Separator, 0, MainHeight, width, 1);
        int x = Items.First(t => t.Kind == ItemKind.ShapeColor && !t.Inside).Bounds.Left - S(8);
        g.FillRect(0xFF555565, x, MainHeight + S(8), S(1), S(28));
    }

    void DrawShapeControl(Gfx g, ToolbarItem it, bool hover)
    {
        var b = it.Bounds;
        uint color = it.Inside ? ShapeFill : ShapeStroke;
        int percent = (int)Math.Round((color >> 24) * 100.0 / 255);
        float cy = (b.Top + b.Bottom) / 2f;
        if (it.Kind == ItemKind.ShapeColor)
        {
            g.FillRoundRect(hover ? 0xFF555569 : 0xFF41414F, b.Left, b.Top, b.Width, b.Height, S(6));
            float d = S(16), x = b.Left + S(8), y = cy - d / 2;
            g.FillRoundRect(0xFFF4F4FA, x, y, d, d, S(3));
            if ((color >> 24) == 0)
                g.Line(0xFFDB3449, S(2), x+S(1), y+d-S(1), x+d-S(1), y+S(1));
            else if (it.Inside)
                g.FillRoundRect(color | 0xFF000000, x, y, d, d, S(3));
            else
                g.Rect(color | 0xFF000000, S(3), x+S(2), y+S(2), d-S(4), d-S(4));
            g.RoundRect(0xFFC7C7D2, _s, x, y, d, d, S(3));
            g.CenterText(it.Inside ? "채우기" : "테두리", _label!, IconColor, b.Left+S(26), b.Top, b.Width-S(41), b.Height);
            float cx = b.Right-S(10);
            g.FillPolygon(IconColor, [new(cx-S(4),cy-S(2)),new(cx+S(4),cy-S(2)),new(cx,cy+S(2))]);
            return;
        }
        if (it.Kind == ItemKind.ShapeOpacity)
        {
            var (left, right) = Track(b);
            float x = left + (right-left)*percent/100f;
            g.Line(0xFF626277, S(4), left, cy, right, cy);
            if (percent > 0) g.Line(0xFFAD9AFF, S(4), left, cy, x, cy);
            float r = S(hover ? 7 : 6);
            g.FillEllipse(0xFFFBFAFF, x-r, cy-r, 2*r, 2*r);
            g.Ellipse(Accent, _s, x-r, cy-r, 2*r, 2*r);
            g.CenterText($"{percent}%", _label!, IconColor, right+S(6), b.Top, b.Right-right-S(6), b.Height);
            return;
        }
        bool active = it.Value == percent;
        g.FillRoundRect(active ? 0xFF5A4C95 : hover ? 0xFF4C4C60 : 0xFF393944,
            b.Left, b.Top+S(2), b.Width, b.Height-S(4), S(5));
        if (active) g.RoundRect(0xFFAC9CF5, _s, b.Left, b.Top+S(2), b.Width, b.Height-S(4), S(5));
        g.CenterText(it.Value == 0 ? "없음" : $"{it.Value}%", _preset!, IconColor, b.Left, b.Top, b.Width, b.Height);
    }

    void TestShapeControls()
    {
        foreach (bool inside in new[] { true, false })
        {
            var items = Items.Where(t => t.Inside == inside).ToList();
            var b = items.Single(t => t.Kind == ItemKind.ShapeOpacity).Bounds;
            var (left, right) = Track(b);
            if (right - left < S(65) || OpacityAt(b, left) != 0 || OpacityAt(b, right) != 100 ||
                items.Count(t => t.Kind == ItemKind.ShapeColor) != 1 ||
                !items.Where(t => t.Kind == ItemKind.ShapePreset).Select(t => t.Value).SequenceEqual([0, 30, 60, 100]))
                throw new Exception("도형 툴바 배치 오류");
        }
    }
}

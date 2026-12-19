using LunaCapture.Interop;

namespace LunaCapture.Editor;

internal sealed partial class Toolbar
{
    public bool ShapeControls { get; private set; }
    public int MainHeight { get; private set; }
    public uint ShapeStroke, ShapeFill;

    internal static void DrawShapeIcon(Gfx g, int index, float cx, float cy, float k, uint fg)
    {
        float x = cx - 9*k, y = cy - 7*k;
        switch (index)
        {
            case 0: g.Rect(fg, 1.7f*k, x, y, 18*k, 14*k); break;
            case 1: g.RoundRect(fg, 1.7f*k, x, y, 18*k, 14*k, 4*k); break;
            case 2: g.Ellipse(fg, 1.7f*k, cx-8*k, cy-8*k, 16*k, 16*k); break;
            case 3:
                var box = new RectF(x, y-k, 18*k, 13*k);
                var path = Stickers.BubblePath(box, new PointF(cx-6*k, cy+10*k), 3*k, TailDir.BottomLeft);
                g.DrawPath(path, fg, 1.6f*k);
                Gfx.DeletePath(path);
                break;
        }
    }

    void DrawShapeControl(Gfx g, ToolbarItem it, bool hover)
    {
        var b = it.Bounds;
        float x = (b.Left + b.Right) / 2f, y = (b.Top + b.Bottom) / 2f - S(3), k = _s;
        if (hover) g.FillRoundRect(Hover, b.Left, b.Top, b.Width, b.Height, S(6));
        if (it.Inside)
        {
            x -= 2*k;
            PointF P(float dx, float dy) => new(x + dx*k, y + dy*k);
            var bucket = Gfx.NewPath();
            Gfx.AddPolygon(bucket, [P(-8,1), P(0,-7), P(8,1), P(0,8)]);
            g.DrawPath(bucket, IconColor, 1.6f*k);
            Gfx.DeletePath(bucket);
            g.FillPolygon(IconColor, [P(-7,1), P(7,1), P(0,8)]);
            g.Line(IconColor, 1.7f*k, x-5*k, y-9*k, x+1*k, y-3*k);
            g.FillPolygon(IconColor, [P(10,2), P(8,6), P(12,6)]);
            g.FillEllipse(IconColor, x+8*k, y+5*k, 4*k, 4*k);
            x += 2*k;
        }
        else Pencil(g, IconColor, x, y, 7.5f*k);

        uint color = it.Inside ? ShapeFill : ShapeStroke;
        float top = b.Bottom - S(5);
        if ((color >> 24) < 255)
            for (int i=0; i<7; i++)
                g.FillRect(i % 2 == 0 ? 0xFFC3C3CB : 0xFF797982, x+(i*4-14)*k, top, 4*k, 4*k);
        g.FillRect(color, x-14*k, top, 28*k, 4*k);
        if ((color >> 24) == 0) g.Line(0xFFFF6565, 1.6f*k, x-14*k, top+4*k, x+14*k, top);
    }

    void TestShapeControls()
    {
        var colors = Items.Where(t => t.Kind == ItemKind.ShapeColor).ToArray();
        if (colors.Length != 2 || !colors[0].Inside || colors[1].Inside ||
            colors.Any(t => t.Bounds.Bottom > MainHeight + S(44)))
            throw new Exception("도형 색상 버튼 배치 오류");
    }
}

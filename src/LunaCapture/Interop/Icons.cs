namespace LunaCapture.Interop;

internal enum IconKind { None, Play, Pause, Stop, Close, RecordDot, Undo, Redo, Crop,
    Clock, Copy, Save, Folder, Sliders, Check, Message, Refresh, Camera, Keyboard, Cursor, Chevron, Picture, OpenFile, Pin,
    Cutout, Enhance }

/// <summary>
/// 버튼용 작은 아이콘을 도형으로 직접 그린다.
/// 글꼴 기호(▶ ❚❚ ✕ ↶)는 글꼴마다 모양·굵기가 달라 섞여 보이므로, 어디서나 같은 모양이 되도록 벡터로 그린다.
/// </summary>
internal static class Icons
{
    // 글꼴·배율에 따라 달라지는 실제 글자 폭을 기준으로 아이콘과 문구를 함께 정렬한다.
    public static void Label(Gfx g, RECT box, IconKind icon, float size, float gap, string text, GdiFont font, uint color)
    {
        if (icon == IconKind.None) { size = 0; gap = 0; }
        if (text.Length == 0) gap = 0;
        float left = box.Left + (box.Width - size - gap - g.MeasureWidth(text, font)) / 2;
        float cy = box.Top + box.Height / 2f;
        if (icon != IconKind.None) Draw(g, icon, left + size / 2, cy, size, color);
        if (text.Length > 0) g.Text(text, font, color, left + size + gap, cy - g.LineHeight(font) / 2);
    }

    /// <param name="size">아이콘이 들어갈 정사각형 한 변 (px)</param>
    public static void Draw(Gfx g, IconKind kind, float cx, float cy, float size, uint color)
    {
        float r = size / 2;
        float stroke = MathF.Max(1.5f, size / 8);
        float w = MathF.Max(1.4f, size * 0.095f);
        PointF P(float x, float y) => new(cx + x * r, cy + y * r);
        switch (kind)
        {
            case IconKind.Cutout:
                for (int x = -1; x <= 1; x += 2)
                for (int y = -1; y <= 1; y += 2)
                    g.Lines(color, w, [P(x*.48f,y*.94f),P(x*.94f,y*.94f),P(x*.94f,y*.48f)]);
                g.FillEllipse(color, cx-.32f*r, cy-.67f*r, .64f*r, .64f*r);
                g.FillRoundRect(color, cx-.56f*r, cy+.11f*r, 1.12f*r, .55f*r, .25f*r);
                break;
            case IconKind.Enhance:
                g.Lines(color, w, [P(-.04f,-.72f),P(-.92f,-.72f),P(-.92f,.8f),P(.91f,.8f),P(.91f,.06f)]);
                g.Lines(color, w, [P(-.86f,.51f),P(-.38f,0),P(-.05f,.33f),P(.21f,.1f),P(.86f,.69f)]);
                g.FillPolygon(0xFFC8BDFF, [P(.52f,-1.08f),P(.68f,-.66f),P(1.1f,-.50f),P(.68f,-.34f),
                    P(.52f,.08f),P(.36f,-.34f),P(-.06f,-.50f),P(.36f,-.66f)]);
                break;
            case IconKind.Pin:
                g.Lines(color,w,[P(-.18f,-.96f),P(.96f,.18f)]);
                g.Lines(color,w,[P(-.04f,-.82f),P(-.51f,-.35f),P(-.88f,-.31f),P(.31f,.88f),
                    P(.35f,.51f),P(.82f,.04f)]);
                g.Line(color,w,cx-r*.28f,cy+r*.28f,cx-r*.94f,cy+r*.94f);
                break;
            case IconKind.OpenFile:
                g.Lines(color, w, [P(-.75f,-.06f), P(-.75f,-.94f), P(.24f,-.94f), P(.77f,-.4f), P(.77f,.94f), P(-.75f,.94f), P(-.75f,.76f)]);
                g.Lines(color, w, [P(.21f,-.87f), P(.21f,-.36f), P(.71f,-.36f)]);
                g.Line(color, w, cx-r, cy+.34f*r, cx+.18f*r, cy+.34f*r);
                g.Lines(color, w, [P(-.15f,0), P(.19f,.34f), P(-.15f,.68f)]);
                break;
            case IconKind.Picture:
                g.RoundRect(color, w, cx - .92f*r, cy - .72f*r, 1.84f*r, 1.5f*r, .2f*r);
                g.FillEllipse(color, cx - .60f*r, cy - .43f*r, .34f*r, .34f*r);
                g.Lines(color, w, [P(-.87f,.48f), P(-.39f,.07f), P(-.12f,.32f), P(.36f,-.26f), P(.88f,.29f)]);
                break;
            case IconKind.Clock:
                g.Ellipse(color, w, cx - .86f*r, cy - .86f*r, 1.72f*r, 1.72f*r);
                g.Lines(color, w, [P(0,-.5f),P(0,0),P(.36f,.22f)]);
                break;
            case IconKind.Copy:
                g.RoundRect(color,w,cx-.32f*r,cy-.32f*r,1.16f*r,1.16f*r,.22f*r);
                g.Lines(color,w,[P(-.7f,.22f),P(-.86f,.22f),P(-.86f,-.84f),P(.22f,-.84f),P(.22f,-.7f)]);
                break;
            case IconKind.Save:
                g.Line(color,w,cx,cy-.86f*r,cx,cy+.24f*r);
                g.Lines(color,w,[P(-.42f,-.13f),P(0,.3f),P(.42f,-.13f)]);
                g.Lines(color,w,[P(-.82f,.36f),P(-.82f,.82f),P(.82f,.82f),P(.82f,.36f)]);
                break;
            case IconKind.Folder:
                g.Lines(color,w,[P(-.9f,-.66f),P(-.26f,-.66f),P(.02f,-.37f),P(.9f,-.37f),
                    P(.9f,.7f),P(-.9f,.7f),P(-.9f,-.66f)]);
                break;
            case IconKind.Sliders:
                for (int i = -1; i <= 1; i += 2)
                {
                    float x = cx + i*.34f*r, y = cy + i*.42f*r;
                    g.Line(color,w,cx-.86f*r,y,x-.27f*r,y);
                    g.Ellipse(color,w,x-.25f*r,y-.25f*r,.5f*r,.5f*r);
                    g.Line(color,w,x+.27f*r,y,cx+.86f*r,y);
                }
                break;
            case IconKind.Check:
                g.Lines(color,stroke,[P(-.75f,0),P(-.23f,.52f),P(.78f,-.52f)]);
                break;
            case IconKind.Message:
                g.Lines(color,w,[P(-.85f,-.72f),P(.85f,-.72f),P(.85f,.48f),P(-.12f,.48f),
                    P(-.59f,.88f),P(-.59f,.48f),P(-.85f,.48f),P(-.85f,-.72f)]);
                g.Line(color,w,cx-.36f*r,cy-.12f*r,cx+.36f*r,cy-.12f*r);
                break;
            case IconKind.Refresh:
                g.Arc(color,w,cx-.78f*r,cy-.78f*r,1.56f*r,1.56f*r,5,320);
                g.Lines(color,w,[P(.18f,-.36f),P(.74f,-.36f),P(.74f,-.92f)]);
                break;
            case IconKind.Camera:
                g.RoundRect(color,w,cx-.92f*r,cy-.55f*r,1.84f*r,1.24f*r,.22f*r);
                g.Ellipse(color,w,cx-.33f*r,cy-.26f*r,.66f*r,.66f*r);
                g.Line(color,w,cx-.28f*r,cy-.84f*r,cx+.28f*r,cy-.84f*r);
                break;
            case IconKind.Keyboard:
                g.RoundRect(color,w,cx-.95f*r,cy-.65f*r,1.9f*r,1.3f*r,.2f*r);
                for (int i=-1; i<=1; i++) g.FillEllipse(color,cx+(i*.46f-.1f)*r,cy-.33f*r,.2f*r,.2f*r);
                g.Line(color,w,cx-.4f*r,cy+.24f*r,cx+.4f*r,cy+.24f*r);
                break;
            case IconKind.Cursor:
                g.Lines(color,w,[P(-.7f,-.8f),P(.8f,-.1f),P(.16f,.09f),P(-.1f,.8f),P(-.7f,-.8f)]);
                g.Line(color,w,cx+.16f*r,cy+.09f*r,cx+.7f*r,cy+.69f*r);
                break;
            case IconKind.Chevron:
                g.Lines(color,w,[P(-.26f,-.56f),P(.3f,0),P(-.26f,.56f)]);
                break;
            case IconKind.Crop:
            {
                float d = r * 0.56f;
                g.Lines(color, stroke, [new(cx - d, cy - r), new(cx - d, cy + d), new(cx + r, cy + d)]);
                g.Lines(color, stroke, [new(cx - r, cy - d), new(cx + d, cy - d), new(cx + d, cy + r)]);
                break;
            }

            case IconKind.Play:
                g.FillPolygon(color, [new(cx - r * 0.55f, cy - r * 0.75f), new(cx + r * 0.8f, cy), new(cx - r * 0.55f, cy + r * 0.75f)]);
                break;

            case IconKind.Pause:
            {
                float bw = size * 0.22f, bh = size * 0.8f, gap = size * 0.18f;
                g.FillRoundRect(color, cx - gap / 2 - bw, cy - bh / 2, bw, bh, bw * 0.3f);
                g.FillRoundRect(color, cx + gap / 2, cy - bh / 2, bw, bh, bw * 0.3f);
                break;
            }

            case IconKind.Stop:
            {
                float s = size * 0.7f;
                g.FillRoundRect(color, cx - s / 2, cy - s / 2, s, s, s * 0.18f);
                break;
            }

            case IconKind.Close:
            {
                float d = r * 0.62f;
                g.Line(color, stroke, cx - d, cy - d, cx + d, cy + d);
                g.Line(color, stroke, cx + d, cy - d, cx - d, cy + d);
                break;
            }

            case IconKind.RecordDot:
            {
                float d = size * 0.62f;
                g.FillEllipse(color, cx - d / 2, cy - d / 2, d, d);
                break;
            }

            case IconKind.Undo:
            case IconKind.Redo:
            {
                // 위쪽으로 휘는 반원 화살표. Undo는 왼쪽 끝, Redo는 오른쪽 끝에 화살촉.
                float ar = r * 0.62f, ay = cy + r * 0.2f;
                g.Arc(color, stroke, cx - ar, ay - ar, ar * 2, ar * 2, 180, 180);
                float hx = kind == IconKind.Undo ? cx - ar : cx + ar;
                float hs = r * 0.42f;
                g.FillPolygon(color, [new(hx - hs, ay - stroke * 0.3f), new(hx + hs, ay - stroke * 0.3f), new(hx, ay + hs)]);
                break;
            }
        }
    }
}

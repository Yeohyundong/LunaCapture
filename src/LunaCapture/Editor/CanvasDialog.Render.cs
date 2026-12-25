using LunaCapture.Interop;

namespace LunaCapture.Editor;

internal sealed unsafe partial class CanvasDialog
{
    RECT Box(int x, int y, int w, int h) => new(Px(x), Px(y), Px(x+w), Px(y+h));

    protected override void Render(Gfx g)
    {
        using var title = new GdiFont(UiFonts.BoldFamily, Px(18), false);
        using var label = new GdiFont(UiFonts.Medium, Px(14), false);
        using var hint = new GdiFont(UiFonts.Medium, Px(13), false);
        g.Text(_thumbnail == null ? T("새 캔버스", "New canvas") : T("캔버스", "Canvas"), title, TextMain, Px(24), Px(22));
        if (_thumbnail != null)
        {
            Segmented(g, "mode", Px(99), Px(16), Px(34), [T("여백 늘리기", "Add margins"), T("새 캔버스", "New canvas"), T("크기 변경", "Resize")], _resize ? 2 : _new ? 1 : 0,
                label, i => { FocusField(); _new = i == 1; _resize = i == 2; }, Px(118));
            Button(g, "join", Box(473,16,137,34), T("이미지 이어 붙이기", "Join images"), label, () => { _join = true; Destroy(); });
        }
        AddItem("close", Box(620, 15, 36, 36), Destroy);
        Icons.Draw(g, IconKind.Close, Px(638), Px(33), Px(14), IsHover("close") ? TextMain : TextSub);
        g.FillRect(PanelBorder, 0, Px(64), Width, 1);
        Preview(g);

        void Text(string text, int x, int y) => g.Text(text, hint, TextSub, Px(x), Px(y));
        Text(_new ? T("빈 캔버스", "Blank canvas") : T($"원본  {_width} × {_height} px", $"Original  {_width} × {_height} px"), 24, 297);
        string size = $"{Values[Wide]} × {Values[High]} px";
        g.Text(size, label, TextMain, Px(330) - g.MeasureWidth(size, label), Px(296));
        Text(T("너비 (px)", "Width (px)"), 352, 80);
        Text(T("높이 (px)", "Height (px)"), 508, 80);
        Field(g, Wide, Box(352, 103, 144, 35), label);
        Field(g, High, Box(508, 103, 144, 35), label);
        if (_resize) { RenderResize(g,label,hint); return; }
        if (_new)
        {
            Text(T("자주 쓰는 크기", "Common sizes"), 352, 158);
            void Preset(int x, int y, int w, int h) =>
                Button(g, $"size{w}", Box(x,y,144,38), $"{w} × {h}", label, () => { FocusField(); SetSize(w,h); });
            Preset(352, 182, 1920, 1080);
            Preset(508, 182, 1280, 720);
            Preset(352, 228, 1080, 1080);
            Button(g, "clip", Box(508,228,144,38), T("클립보드 크기", "Clipboard size"), label, FromClipboard);
            Text(T("클립보드에 복사한 그림의 크기만 가져와요.", "Uses the size of the copied picture."), 352, 288);
        }
        else
        {
            Text(T("여백 (px)", "Margins (px)"), 352, 150);
            Text(T("원본 위치", "Image position"), 554, 150);
            string[] names = [T("왼쪽", "Left"),T("오른쪽", "Right"),T("위", "Top"),T("아래", "Bottom")];
            for (int i = 0; i < 4; i++)
            {
                int x = 352 + (i%2)*96;
                Text(names[i], x, 176 + (i/2)*56);
                Field(g, i+Left, Box(x,196+(i/2)*56,86,30), label);
            }
            for (int i = 0; i < 9; i++)
            {
                int at = i;
                var b = Box(554+i%3*34, 178+i/3*34, 30, 30);
                string id = "anchor"+i;
                AddItem(id, b, () => { FocusField(); _anchor = at; SetSize(Values[Wide], Values[High]); });
                bool selected = ActiveAnchor == i;
                g.FillRoundRect(selected ? Accent : IsHover(id) ? ItemHover : ItemBg, b.Left,b.Top,b.Width,b.Height,Px(5));
                g.FillRoundRect(selected ? 0xFFFFFFFF : TextSub, b.Left+Px(11), b.Top+Px(11), Px(8), Px(8), Px(2));
            }
            Text(T("미리보기의 손잡이를 끌어 여백을 늘려 보세요.", "Drag the handles in the preview to add margins."), 352, 294);
        }
        g.FillRect(PanelBorder, Px(24), Px(329), Px(628), 1);
        Text(_new ? T("배경", "Color") : T("여백 색", "Color"), 24, 357);
        uint[] colors = [0xFFFFFFFF, 0xFF000000, 0, 0xFFF0F2F6, 0xFF272833, 0xFFE9E4FF, 0xFFDAF4E9, 0xFFFFEBC9];
        for (int i = 0; i < colors.Length; i++)
        {
            uint color = colors[i];
            string id = $"color{i}";
            var b = Box(96+i*42, 348, 34, 34);
            AddItem(id, b, () => { FocusField(); Color = color; });
            if (color == 0) Checker(g, b);
            else g.FillRoundRect(color, b.Left, b.Top, b.Width, b.Height, Px(5));
            if (Color == color || IsHover(id))
                g.RoundRect(Color == color ? AccentHover : TextSub, 2*S, b.Left-Px(3),b.Top-Px(3),b.Width+Px(6),b.Height+Px(6),Px(7));
        }
        ColorButton(g, label, hint);
        g.FillRect(PanelBorder, 0, Px(401), Width, 1);
        string? problem = Problem();
        string message = _notice ?? problem ?? (_new ? _thumbnail == null ? T("크기와 배경을 골라 주세요.", "Choose a size and background.") :
            T("현재 작업을 마치고 새 캔버스를 열어요.", "Finishes your current work and opens a new canvas.") : T("원본과 도형의 크기는 유지돼요.", "The image and shapes keep their size."));
        if (!_new && HoverId?.StartsWith("anchor") == true) message = T("현재 크기 안에서 원본을 놓을 위치를 골라요.", "Choose where the image goes within the current size.");
        if (IsHover("color2")) message = T("투명한 부분은 편집할 때만 격자로 보여요.", "Transparent parts show a grid only while editing.");
        g.Text(message, hint, problem != null && _focus >= 0 ? 0xFFFFC56A : TextSub, Px(24), Px(430));
        Button(g, "cancel", Box(456,419,86,38), T("취소", "Cancel"), label, Destroy);
        Button(g, "apply", Box(552,419,100,38), _new ? T("만들기", "Create") : T("적용", "Apply"), label, Apply,
            primary: problem == null, enabled: problem == null);
    }

    void Field(Gfx g, int index, RECT b, GdiFont font)
    {
        string id = "field" + index;
        AddItem(id, b, () => FocusField(index));
        bool focus = _focus == index;
        string text = focus && _draft != null ? _draft : Values[index].ToString();
        g.FillRoundRect(focus && _draft == null ? 0xFF494065 : 0xFF19191F, b.Left,b.Top,b.Width,b.Height,Px(6));
        g.RoundRect(focus ? AccentHover : IsHover(id) ? TextSub : PanelBorder, S, b.Left,b.Top,b.Width,b.Height,Px(6));
        int pad = Px(12);
        g.Text(text, font, TextMain, b.Left+pad, b.Top+(b.Height-g.LineHeight(font))/2);
        if (focus && _draft != null)
        {
            float caret = b.Left + pad + g.MeasureWidth(text, font) + Px(1);
            g.Line(TextMain, S, caret, b.Top+Px(7), caret, b.Bottom-Px(7));
        }
    }

    void ColorButton(Gfx g, GdiFont label, GdiFont hint)
    {
        const string id = "customColor";
        var b = Box(436,346,216,38);
        AddItem(id,b,OpenColorPicker);
        bool highlight = IsHover(id) || _focus == CustomColor;
        g.FillRoundRect(IsHover(id) ? ItemHover : ItemBg,b.Left,b.Top,b.Width,b.Height,Px(7));
        g.RoundRect(highlight ? AccentHover : PanelBorder,S,b.Left,b.Top,b.Width,b.Height,Px(7));
        DrawColor(g, Box(447,355,20,20));
        g.Text(T("색상 선택", "Choose"),label,TextMain,Px(476),Px(365)-g.LineHeight(label)/2);
        string hex = Color == 0 ? T("투명", "Transparent") : Color >> 24 == 255 ? $"#{Color & 0xFFFFFF:X6}" :
            $"#{Color & 0xFFFFFF:X6}{Color >> 24:X2}";
        g.Text(hex,hint,TextSub,Px(624)-g.MeasureWidth(hex,hint),Px(365)-g.LineHeight(hint)/2);
        g.FillPolygon(TextSub,[new(Px(632),Px(363)),new(Px(642),Px(363)),new(Px(637),Px(368))]);
    }

    void DrawColor(Gfx g, RECT b)
    {
        if (Color >> 24 < 255) Checker(g,b);
        if (Color != 0) g.FillRect(Color,b.Left,b.Top,b.Width,b.Height);
    }

    void Checker(Gfx g, RECT b)
    {
        int tile = Math.Max(2, Px(7));
        g.FillRect(0xFFE5E5EB, b.Left,b.Top,b.Width,b.Height);
        for (int y = 0; y < b.Height; y += tile)
            for (int x = y/tile%2 * tile; x < b.Width; x += tile*2)
                g.FillRect(0xFFBCC0CB,b.Left+x,b.Top+y,Math.Min(tile,b.Width-x),Math.Min(tile,b.Height-y));
    }

    void Preview(Gfx g)
    {
        g.FillRoundRect(0xFF16161D, Px(24), Px(80), Px(306), Px(204), Px(9));
        Array.Clear(_handles);
        int w = Values[Wide], h = Values[High];
        if (!CanvasSpec.Fits(w,h) || !_new && !_resize && (w < _width || h < _height)) return;
        _ratio = Math.Min(Px(230)/(float)w, Px(142)/(float)h);
        if (_drag is { } active)
            _ratio = Math.Min(active.Ratio, Math.Min(Px(268)/(float)w, Px(166)/(float)h));
        int sw = Math.Max(1,(int)MathF.Round(w*_ratio)), sh = Math.Max(1,(int)MathF.Round(h*_ratio));
        int x = Px(177)-sw/2, y = Px(182)-sh/2;
        if (_drag is { } d)
        {
            int offset = (int)MathF.Round((Values[d.Side]-d.Value)*_ratio/2);
            if (d.Side is Left or Right) x = Math.Clamp(x + (d.Side == Left ? -offset : offset), Px(42), Px(312)-sw);
            else y = Math.Clamp(y + (d.Side == Top ? -offset : offset), Px(98), Px(266)-sh);
        }
        var canvas = new RECT(x,y,x+sw,y+sh);
        if (_resize && _thumbnail != null)
        {
            if (_thumbnail.PreserveAlpha) Checker(g,canvas);
            g.DrawSurface(_thumbnail,x,y,sw,sh);
            return;
        }
        DrawColor(g,canvas);
        g.Rect(PanelBorder,S,x,y,sw,sh);
        if (_new || _thumbnail == null) return;
        int l = x+(int)MathF.Round(Values[Left]*_ratio), t = y+(int)MathF.Round(Values[Top]*_ratio);
        int iw = Math.Max(1,sw-(l-x)-(int)MathF.Round(Values[Right]*_ratio));
        int ih = Math.Max(1,sh-(t-y)-(int)MathF.Round(Values[Bottom]*_ratio));
        if (Color != 0 && _thumbnail.PreserveAlpha) Checker(g,new(l,t,l+iw,t+ih));
        g.DrawSurface(_thumbnail,l,t,iw,ih);
        g.Rect(0x997369BE,S,l,t,iw,ih);
        for (int i = 0; i < 4; i++)
        {
            // 폭이 매우 좁은 이미지도 마주 보는 손잡이가 겹치지 않게 한다.
            int cx = x+sw/2 + (i == 0 ? -1 : i == 1 ? 1 : 0) * Math.Max(sw/2, Px(15));
            int cy = y+sh/2 + (i == 2 ? -1 : i == 3 ? 1 : 0) * Math.Max(sh/2, Px(15));
            int dx = Px(i < 2 ? 4 : 11), dy = Px(i < 2 ? 11 : 4);
            string id = "edge"+i;
            var b = new RECT(cx-dx-Px(5),cy-dy-Px(5),cx+dx+Px(5),cy+dy+Px(5));
            _handles[i] = b;
            AddItem(id, b, () => {});
            g.FillRoundRect(IsHover(id) || _drag?.Side == i+Left ? AccentHover : TextMain,cx-dx,cy-dy,2*dx,2*dy,Px(3));
            g.RoundRect(Accent,1.5f*S,cx-dx,cy-dy,2*dx,2*dy,Px(3));
        }
    }
}

using LunaCapture.Interop;

namespace LunaCapture.Editor;

internal sealed unsafe partial class JoinDialog
{
    RECT Box(int x, int y, int w, int h) => new(Px(x),Px(y),Px(x+w),Px(y+h));
    RECT Thumb(int slot) => Box(57+slot*78,367,72,62);

    protected override void Render(Gfx g)
    {
        using var title = new GdiFont(UiFonts.BoldFamily,Px(19),false);
        using var label = new GdiFont(UiFonts.Medium,Px(14),false);
        using var hint = new GdiFont(UiFonts.Medium,Px(13),false);
        void Text(string value,int x,int y) => g.Text(value,hint,TextSub,Px(x),Px(y));
        void Options(string key,int y,string[] names,int selected,Action<int> change)
            => Segmented(g,key,Px(496),Px(y),Px(34),names,selected,label,
                i => { FocusField(); change(i); },Px(names.Length == 3 ? 90 : 137));

        g.Text("이미지 이어 붙이기",title,TextMain,Px(24),Px(20));
        Button(g,"add",Box(620,14,108,34),"+  사진 추가",label,() => Pick(Handle));
        AddItem("close",Box(744,13,36,36),Destroy);
        Icons.Draw(g,IconKind.Close,Px(762),Px(31),Px(14),IsHover("close") ? TextMain : TextSub);
        g.FillRect(PanelBorder,0,Px(62),Width,1);

        var plan = Plan();
        string? problem = Problem(plan);
        Text($"미리보기  ({_photos.Count}장)",24,81);
        if (plan != null)
        {
            string size = $"{plan.Width} × {plan.Height} px";
            g.Text(size,label,TextMain,Px(468)-g.MeasureWidth(size,label),Px(80));
        }
        Preview(g,plan,hint);
        Text("아래 사진을 끌어 순서를 바꿔 보세요.",24,337);
        string position = $"{_index+1} / {_photos.Count}";
        g.Text(position,hint,TextSub,Px(468)-g.MeasureWidth(position,hint),Px(337));
        Button(g,"prev",Box(24,367,26,62),"‹",title,() => Select(_index-1),enabled:_index > 0);
        Button(g,"next",Box(442,367,26,62),"›",title,() => Select(_index+1),enabled:_index+1 < _photos.Count);
        for (int i = _first; i < Math.Min(_photos.Count,_first+Visible); i++)
        {
            var b = Thumb(i-_first);
            string id = "thumb"+i;
            AddItem(id,b,() => {});
            g.FillRoundRect(0xFF17171F,b.Left,b.Top,b.Width,b.Height,Px(6));
            if (_photos[i].Preview is { } image)
            {
                float k = Math.Min((b.Width-Px(8))/(float)image.Width,(b.Height-Px(8))/(float)image.Height);
                int w = Math.Max(1,(int)(image.Width*k)),h = Math.Max(1,(int)(image.Height*k));
                g.DrawSurface(image,b.Left+(b.Width-w)/2,b.Top+(b.Height-h)/2,w,h);
            }
            else g.CenterText("!",label,0xFFFFC56A,b.Left,b.Top,b.Width,b.Height);
            bool marked = i == _index || i == _drop;
            g.RoundRect(marked ? AccentHover : IsHover(id) ? TextSub : PanelBorder,marked ? 2*S : S,
                b.Left,b.Top,b.Width,b.Height,Px(6));
            int badge = Px(i >= 99 ? 31 : 24);
            g.FillRoundRect(marked ? Accent : 0xDA272733,b.Left+Px(2),b.Top+Px(2),badge,Px(20),Px(4));
            g.CenterText((i+1).ToString(),hint,TextMain,b.Left+Px(2),b.Top+Px(2),badge,Px(20));
        }
        Button(g,"earlier",Box(24,444,98,35),"앞으로",label,() => Move(_index-1),enabled:_index > 0);
        Button(g,"later",Box(130,444,98,35),"뒤로",label,() => Move(_index+1),enabled:_index+1 < _photos.Count);
        Button(g,"reverse",Box(236,444,120,35),"순서 뒤집기",label,() =>
        {
            _photos.Reverse();
            Select(_photos.Count-1-_index);
        },enabled:_photos.Count > 1);
        Button(g,"remove",Box(364,444,104,35),"목록에서 빼기",hint,Remove,enabled:_photos.Count > 1);

        Text("배치",496,81);
        Options("layout",106,["세로","가로","두 열"],(int)_layout,i =>
        {
            bool wasHorizontal = Horizontal;
            _layout = (JoinLayout)i;
            if (wasHorizontal != Horizontal) DefaultSide();
        });
        Text("사진 크기",496,160);
        Options("size",185,["원본 크기",Horizontal ? "높이 맞춤" : "너비 맞춤"],_match ? 1 : 0,i =>
        {
            _match = i == 1;
            if (_match) { DefaultSide(); FocusField(Side); }
        });
        if (_match)
        {
            Text(Horizontal ? "높이 (px)" : "너비 (px)",496,238);
            Field(g,Side,Box(604,230,170,34),label);
        }
        else Text("사진을 원래 크기로 배치해요.",496,238);
        Text("간격 (px)",496,286);
        Field(g,Gap,Box(604,278,170,34),label);
        if (_match)
            Text("사진 비율을 유지하면서 크기를 맞춰요.",496,365);
        else
        {
            Text("정렬",496,337);
            Options("align",362,Horizontal ? ["위","가운데","아래"] : ["왼쪽","가운데","오른쪽"],_align,i => _align = i);
        }
        Text("배경",496,420);
        Options("bg",445,["투명","흰색"],_white ? 1 : 0,i => _white = i == 1);
        g.FillRect(PanelBorder,0,Px(500),Width,1);
        bool active = _currentId != null && _photos.Any(p => p.HistoryId == _currentId);
        string message = problem ?? _message ?? (active ? "편집 중인 사진은 기록에 저장된 모습으로 보여요." :
            _photos.Any(p => p.IsGif) ? "GIF 파일은 첫 장만 사용해요." :
            _photos.Any(p => p.HistoryId != null) ? "기존 표시는 사진에 합쳐져요. 원래 기록은 유지돼요." :
            "원본 파일은 그대로 두고 새 이미지로 만들어요.");
        g.Text(message,hint,problem != null || _message != null ? 0xFFFFC56A : TextSub,Px(24),Px(536)-g.LineHeight(hint)/2);
        Button(g,"cancel",Box(470,517,82,38),"취소",label,Destroy);
        Button(g,"edit",Box(562,517,104,38),"편집하기",label,() => Finish(true),enabled:problem == null);
        Button(g,"copy",Box(676,517,100,38),"복사",label,() => Finish(false),primary:problem == null,enabled:problem == null);
    }

    void Field(Gfx g, int field, RECT b, GdiFont font)
    {
        string id = "field"+field;
        AddItem(id,b,() => FocusField(field));
        bool focus = _focus == field;
        string value = focus && _draft != null ? _draft : _values[field].ToString();
        g.FillRoundRect(focus && _draft == null ? 0xFF494065 : 0xFF19191F,b.Left,b.Top,b.Width,b.Height,Px(6));
        g.RoundRect(focus ? AccentHover : IsHover(id) ? TextSub : PanelBorder,S,b.Left,b.Top,b.Width,b.Height,Px(6));
        g.Text(value,font,TextMain,b.Left+Px(12),b.Top+(b.Height-g.LineHeight(font))/2);
        if (focus && _draft != null)
        {
            float x = b.Left+Px(13)+g.MeasureWidth(value,font);
            g.Line(TextMain,S,x,b.Top+Px(7),x,b.Bottom-Px(7));
        }
    }

    void Preview(Gfx g, ImageJoin? plan, GdiFont font)
    {
        var b = Box(24,106,444,216);
        g.FillRoundRect(0xFF16161D,b.Left,b.Top,b.Width,b.Height,Px(9));
        if (plan == null)
        {
            g.CenterText(_photos.Count < 2 ? "사진을 더 추가해 주세요." : "미리보기를 표시할 수 없어요.",
                font,TextSub,b.Left,b.Top,b.Width,b.Height);
            return;
        }
        double ratio = Math.Min(Px(420)/(double)plan.Width,Px(192)/(double)plan.Height);
        int Scale(int n) => (int)Math.Round(n*ratio);
        int w = Math.Max(1,Scale(plan.Width)), h = Math.Max(1,Scale(plan.Height));
        int x = b.Left+(b.Width-w)/2, y = b.Top+(b.Height-h)/2;
        g.FillRect(_white ? 0xFFFFFFFF : 0xFFE5E5EB,x,y,w,h);
        if (!_white)
        {
            int tile = Math.Max(2,Px(7));
            for (int t = 0; t < h; t += tile)
                for (int l = t/tile%2*tile; l < w; l += tile*2)
                    g.FillRect(0xFFBCC0CB,x+l,y+t,Math.Min(tile,w-l),Math.Min(tile,h-t));
        }
        for (int i = 0; i < _photos.Count; i++)
        {
            var cell = plan.Cells[i];
            int l = Scale(cell.Left), t = Scale(cell.Top);
            int cw = Scale(cell.Right)-l, ch = Scale(cell.Bottom)-t;
            if (cw > 0 && ch > 0 && _photos[i].Preview is { } image)
                g.DrawSurface(image,x+l,y+t,cw,ch);
        }
    }
}

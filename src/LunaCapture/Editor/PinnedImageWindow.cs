using LunaCapture.Graphics;
using LunaCapture.Interop;
using LunaCapture.Recording;
using LunaCapture.Services;

namespace LunaCapture.Editor;

// 고정 창은 편집 문서와 수명이 다르다. 최초 합성 픽셀에서 매번 표시 이미지를 다시 만든다.
internal sealed unsafe partial class PinnedImageWindow : NativeWindow
{
    readonly PixelImage _photo;
    readonly Action<PinnedImageWindow> _closed;
    readonly Action<PixelImage> _edit;
    readonly Action<string> _notice;
    PixelImage? _scaled;
    int _opacity = 100, _wheel, _opacityWheel;
    double _zoom = 1;
    bool _hover, _moved;
    POINT? _grab;
    POINT _lastPoint;
    long _click;
    public bool ClickThrough { get; private set; }
    const int Menu = 1, Close = 2;

    public PinnedImageWindow(PixelImage photo, int index, Action<PinnedImageWindow> closed,
        Action<PixelImage> edit, Action<string> notice, bool show = true)
    {
        _photo = photo;
        _closed = closed;
        _edit = edit;
        _notice = notice;
        POINT cursor;
        User32.GetCursorPos(&cursor);
        var work = WorkArea(cursor);
        try
        {
            CreateHandle(Win.WS_EX_TOPMOST | Win.WS_EX_TOOLWINDOW | Win.WS_EX_LAYERED,
                Win.WS_POPUP,work.Left,work.Top,1,1,T("LunaCapture 화면 고정", "LunaCapture pinned picture"));
            int inset = Px(32 + index%7 * 22);
            double fit = Math.Min(work.Width*.52/photo.Width,work.Height*.60/photo.Height);
            SetView(Math.Min(1,fit),work.Left+inset,work.Top+inset,work);
            if (show)
            {
                User32.ShowWindow(Handle,4 /* SW_SHOWNOACTIVATE */);
                PanelWindow.ExcludeFromCapture(Handle);
            }
        }
        catch { Destroy(); throw; }
    }

    protected override void OnDestroyed()
    {
        _scaled = null;
        _closed(this);
    }

    int Px(int n) => (int)Math.Round(n * User32.GetDpiForWindow(Handle) / 96d);
    RECT Bounds()
    {
        RECT r;
        if (User32.GetWindowRect(Handle,&r) == 0) throw new InvalidOperationException();
        return r;
    }

    static RECT WorkArea(POINT point)
    {
        var mi = new MONITORINFO { cbSize = (uint)sizeof(MONITORINFO) };
        if (User32.GetMonitorInfoW(User32.MonitorFromPoint(point,Win.MONITOR_DEFAULTTONEAREST),&mi) == 0)
            throw new InvalidOperationException();
        return mi.rcWork;
    }

    double ClampZoom(double requested, RECT work)
    {
        double max = Math.Min((double)work.Width/_photo.Width,(double)work.Height/_photo.Height);
        double min = Math.Min(max,Math.Min(Px(128),Math.Max(_photo.Width,_photo.Height)) /
            (double)Math.Max(_photo.Width,_photo.Height));
        return Math.Clamp(requested,min,max);
    }

    void SetView(double scale,int left,int top,RECT work)
    {
        double zoom = ClampZoom(scale,work);
        int w = Math.Max(1,(int)Math.Round(_photo.Width*zoom));
        int h = Math.Max(1,(int)Math.Round(_photo.Height*zoom));
        if (!CanvasSpec.Fits(w,h)) return;
        PixelImage pixels;
        if (w == _photo.Width && h == _photo.Height) pixels = _photo;
        else if (_scaled != null && w == _scaled.Width && h == _scaled.Height) pixels = _scaled;
        else
        {
            pixels = new PixelImage(w,h);
            ImageJoin.Draw(pixels,_photo,new RECT(0,0,w,h),false);
        }
        Present(pixels,Math.Clamp(left,work.Left,work.Right-w),Math.Clamp(top,work.Top,work.Bottom-h),_opacity,zoom);
        _zoom = zoom;
        _scaled = pixels;
    }

    void Zoom(double requested,POINT pivot)
    {
        var b = Bounds();
        var work = WorkArea(pivot);
        double scale = ClampZoom(requested,work);
        SetView(scale,pivot.X-(int)Math.Round((pivot.X-b.Left)*scale/_zoom),
            pivot.Y-(int)Math.Round((pivot.Y-b.Top)*scale/_zoom),work);
    }

    void Redraw(int opacity)
    {
        if (_scaled == null) return;
        var r = Bounds();
        Present(_scaled,r.Left,r.Top,opacity,_zoom);
        _opacity = opacity;
    }

    int OverlayWidth(int w,int h) => h < Px(34) || w < Px(72) ? 0 : w >= Px(216) ? Px(204) : Px(64);
    int Control(int x,int y)
    {
        if (!_hover || _scaled == null || OverlayWidth(_scaled.Width,_scaled.Height) == 0 ||
            y < Px(2) || y >= Px(32) || x >= _scaled.Width) return 0;
        int offset = _scaled.Width-x;
        return offset <= Px(34) ? Close : offset <= Px(66) ? Menu : 0;
    }

    void Present(PixelImage pixels,int left,int top,int opacity,double zoom)
    {
        int w = pixels.Width,h = pixels.Height;
        using var surface = new GdiSurface(w,h) { PreserveAlpha = true };
        fixed (byte* src = pixels.Bgra)
            Buffer.MemoryCopy(src,surface.Bits,pixels.Bgra.Length,pixels.Bgra.Length);
        int bar = OverlayWidth(w,h);
        if (_hover && !ClickThrough && bar > 0)
        {
            using var g = Gfx.ForSurface(surface);
            int x = w-bar-Px(4);
            g.FillRoundRect(0xEB212129,x,Px(3),bar,Px(29),Px(7));
            if (bar > Px(64))
            {
                using var font = new GdiFont(UiFonts.Medium,Px(12),false);
                g.CenterText(T($"{zoom*100:0}%   불투명도 {opacity}%", $"{zoom*100:0}%   Opacity {opacity}%"),font,0xFFFFFFFF,x,Px(3),bar-Px(64),Px(29));
            }
            Icons.Draw(g,IconKind.Sliders,w-Px(50),Px(17),Px(15),0xFFE7E3FF);
            Icons.Draw(g,IconKind.Close,w-Px(19),Px(17),Px(13),0xFFFFFFFF);
        }
        // UpdateLayeredWindow는 premultiplied BGRA를 사용한다. 완전히 투명한 부분도 잡을 수 있게 한다.
        for (int i=0; i<pixels.Bgra.Length; i+=4)
        {
            byte* p = surface.Bits+i;
            int alpha = p[3];
            if (alpha == 255) continue;
            for (int c=0; c<3; c++) p[c]=(byte)((p[c]*alpha+127)/255);
            if (alpha == 0) p[3]=(byte)((100+opacity-1)/opacity);
        }
        var target = new POINT { X=left,Y=top };
        var size = new POINT { X=w,Y=h };
        POINT origin = default;
        uint blend = 0x01000000u | (uint)((opacity*255+50)/100 << 16);
        if (User32.UpdateLayeredWindow(Handle,0,&target,&size,surface.Dc,&origin,0,&blend,2) == 0)
            throw new System.ComponentModel.Win32Exception(System.Runtime.InteropServices.Marshal.GetLastPInvokeError());
    }

    internal void PassClicks(bool pass)
    {
        if (pass == ClickThrough || Handle == 0) return;
        long style = User32.GetWindowLongPtrW(Handle,Win.GWL_EXSTYLE);
        User32.SetWindowLongPtrW(Handle,Win.GWL_EXSTYLE,(nint)(pass ? style | Win.WS_EX_TRANSPARENT : style & ~(long)Win.WS_EX_TRANSPARENT));
        ClickThrough = (User32.GetWindowLongPtrW(Handle,Win.GWL_EXSTYLE) & Win.WS_EX_TRANSPARENT) != 0;
        _hover = false;
        _click = 0;
        Redraw(_opacity);
        if (ClickThrough) _notice(T("클릭이 뒤 창으로 전달돼요. 트레이에서 [클릭 통과 해제]를 누르면 돌아와요.", "Clicks now go to the window behind. Choose [Turn off click-through] in the tray menu to undo."));
    }

    void Copy()
    {
        _notice(ClipboardService.SetImage(Handle,_photo) ? T("고정한 사진을 원래 크기로 복사했어요.", "Copied the pinned picture at its original size.") : T("다시 복사해 주세요.", "Please copy again."));
    }

    void ShowMenu()
    {
        nint menu = User32.CreatePopupMenu();
        int command;
        try
        {
            void Add(int id,string label,bool check=false) =>
                User32.AppendMenuW(menu,check ? Win.MF_CHECKED : Win.MF_STRING,(nuint)id,label);
            void Line() => User32.AppendMenuW(menu,Win.MF_SEPARATOR,0,null);
            Add(1,T("편집 창에서 열기\t더블클릭", "Open in editor\tDouble-click"));
            Add(2,T("원본 크기로 복사\tCtrl+C", "Copy at original size\tCtrl+C"));
            Add(3,T("원본 크기로 보기 (화면 안에서)\tCtrl+0", "Show at original size (fits screen)\tCtrl+0"));
            Line();
            foreach (int p in new[] {100,75,50,25}) Add(p,T($"불투명도 {p}%", $"Opacity {p}%"),_opacity == p);
            Add(4,T("클릭 통과 켜기", "Turn on click-through"));
            Line();
            Add(5,T("고정 창 닫기\tEsc", "Close pinned picture\tEsc"));
            POINT pt;
            User32.GetCursorPos(&pt);
            command = LunaMenu.Track(menu, pt.X, pt.Y, Handle);
        }
        finally { User32.DestroyMenu(menu); }
        _click = 0;
        switch (command)
        {
            case 1: _edit(_photo); break;
            case 2: Copy(); break;
            case 3: ResetView(); break;
            case 4: PassClicks(true); break;
            case 5: Destroy(); break;
            case 25 or 50 or 75 or 100: Redraw(command); break;
        }
    }

    // 다른 최상위 창 뒤에 가려졌거나 모니터를 분리한 경우에도 트레이에서 꺼낼 수 있다.
    internal void Gather(POINT cursor,int index)
    {
        var work = WorkArea(cursor);
        int offset = Px(32 + index%7*25);
        PassClicks(false);
        SetView(Math.Min(_zoom,Math.Min(work.Width*.52/_photo.Width,work.Height*.60/_photo.Height)),
            work.Left+offset,work.Top+offset,work);
        User32.SetWindowPos(Handle,-1,0,0,0,0,Win.SWP_NOACTIVATE|3 /* SWP_NOSIZE | SWP_NOMOVE */);
    }

    void RecoverPosition()
    {
        if (_scaled == null) return;
        var r = Bounds();
        var work = WorkArea(new POINT { X = r.Left+r.Width/2, Y = r.Top+r.Height/2 });
        SetView(_zoom,r.Left,r.Top,work);
    }

    void ResetView()
    {
        var r = Bounds();
        Zoom(1,new POINT { X=r.Left+r.Width/2, Y=r.Top+r.Height/2 });
    }

    void Wheel(int delta,bool ctrl,POINT pivot)
    {
        ref int total = ref (ctrl ? ref _opacityWheel : ref _wheel);
        total += delta;
        int steps = total / 120;
        total %= 120;
        if (steps == 0) return;
        if (ctrl) Redraw(Math.Clamp(_opacity+steps*5,10,100));
        else Zoom(_zoom*Math.Pow(1.1,steps),pivot);
    }

    void Down(int x,int y)
    {
        if (ClickThrough) return;
        if (Control(x,y) == Close) { Destroy(); return; }
        if (Control(x,y) == Menu) { ShowMenu(); return; }
        long now = Environment.TickCount64;
        if (_click != 0 && now-_click <= User32.GetDoubleClickTime() &&
            Math.Abs(x-_lastPoint.X) <= Px(5) && Math.Abs(y-_lastPoint.Y) <= Px(5))
        {
            _click = 0;
            _edit(_photo);
            return;
        }
        _lastPoint = new POINT { X=x, Y=y };
        _moved = false;
        _grab = _lastPoint;
        User32.SetCapture(Handle);
    }

    protected override nint WndProc(uint msg,nint wParam,nint lParam)
    {
        int x=Win.LoWord(lParam),y=Win.HiWord(lParam);
        switch (msg)
        {
            case Win.WM_CLOSE: Destroy(); return 0;
            case Win.WM_KEYDOWN:
                if (wParam == Win.VK_ESCAPE) Destroy();
                else if (Win.IsKeyDown(Win.VK_CONTROL))
                {
                    if (wParam == 'C') Copy();
                    if (wParam == '0') ResetView();
                }
                return 0;
            case Win.WM_DPICHANGED:
                if (_grab == null) Redraw(_opacity);
                return 0;
            case Win.WM_MOUSEMOVE:
                if (_grab is { } pt)
                {
                    if (!_moved && Math.Abs(x-pt.X)+Math.Abs(y-pt.Y) < Px(3)) return 0;
                    _moved = true;
                    POINT cursor;
                    User32.GetCursorPos(&cursor);
                    int left = cursor.X-pt.X, top = cursor.Y-pt.Y;
                    User32.SetWindowPos(Handle,0,left,top,0,0,Win.SWP_NOZORDER|Win.SWP_NOACTIVATE|1 /* SWP_NOSIZE */);
                }
                else if (!_hover && !ClickThrough)
                {
                    TRACKMOUSEEVENT ev = new() { cbSize=(uint)sizeof(TRACKMOUSEEVENT),dwFlags=2,hwndTrack=Handle };
                    User32.TrackMouseEvent(&ev);
                    _hover = true;
                    Redraw(_opacity);
                }
                return 0;
            case Win.WM_MOUSELEAVE: _hover = false; Redraw(_opacity); return 0;
            case Win.WM_LBUTTONDOWN: Down(x,y); return 0;
            case Win.WM_LBUTTONUP when _grab != null:
                _grab = null;
                User32.ReleaseCapture();
                if (_moved) RecoverPosition();
                _click = _moved ? 0 : Environment.TickCount64;
                return 0;
            case 0x0215: _grab = null; _click = 0; return 0;
            case 0x020A when _grab == null && !ClickThrough:
                Wheel(Win.HiWord(wParam),((long)wParam & 8) != 0,new POINT { X=x,Y=y });
                return 0;
            case Win.WM_RBUTTONUP: if (_grab == null && !ClickThrough) ShowMenu(); return 0;
            case Win.WM_DISPLAYCHANGE:
                RecoverPosition();
                return 0;
        }
        return base.WndProc(msg,wParam,lParam);
    }
}

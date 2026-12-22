using LunaCapture.Graphics;
using LunaCapture.Interop;
using LunaCapture.Services;

namespace LunaCapture.Editor;

internal sealed unsafe partial class PinnedImageWindow
{
    internal static void TestPins(PixelImage photo)
    {
        static void Check(bool ok,string why)
        {
            if (!ok) throw new InvalidOperationException("화면 고정 검사 실패 " + why);
        }
        int closed = 0;
        PixelImage? opened = null;
        var before = photo.Bgra.ToArray();
        var a = new PinnedImageWindow(photo,0,_ => closed++,p => opened = p,_ => {},show:false);
        PinnedImageWindow? b = null;
        try
        {
            b = new PinnedImageWindow(photo,1,_ => closed++,p => opened = p,_ => {},show:false);
            long Styles() => User32.GetWindowLongPtrW(a.Handle,Win.GWL_EXSTYLE);
            var flags = Win.WS_EX_LAYERED | Win.WS_EX_TOPMOST | Win.WS_EX_TOOLWINDOW;
            Check(a.Handle != b.Handle && (Styles() & flags) == flags,"창 두 개와 최상위 속성");
            var r = a.Bounds();
            var pivot = new POINT { X=r.Left+r.Width/2,Y=r.Top+r.Height/2 };
            a.Wheel(-60,false,pivot);
            Check(a.Bounds().Width == r.Width,"정밀 휠 누적");
            a.Wheel(-60,false,pivot);
            Check(a.Bounds().Width < r.Width && b.Bounds().Width == r.Width,"고정 창별 배율");
            a.Wheel(-240,true,pivot);
            Check(a._opacity == 90 && b._opacity == 100,"불투명도");
            a._hover = true;
            a.ResetView();
            Check(a.Bounds().Width == r.Width && a.Control(r.Width-12,a.Px(12)) == Close,"배율 복원과 닫기");
            a.PassClicks(true);
            Check(a.ClickThrough && !b.ClickThrough && (Styles() & Win.WS_EX_TRANSPARENT) != 0,"클릭 통과");
            a.PassClicks(false);
            Check(!a.ClickThrough && (Styles() & Win.WS_EX_TRANSPARENT) == 0 && (Styles() & flags) == flags,"통과 해제");
            a.PassClicks(true);
            a.Gather(pivot,1);
            Check(!a.ClickThrough && a.Bounds().Width == r.Width,"모으기와 클릭 복구");
            a.Down(15,40);
            a.WndProc(Win.WM_LBUTTONUP,0,0);
            a.Down(15,40);
            Check(opened == photo && before.AsSpan().SequenceEqual(photo.Bgra),"더블클릭과 원본 보존");
            a.WndProc(Win.WM_KEYDOWN,Win.VK_ESCAPE,0);
            Check(closed == 1 && a.Handle == 0 && b.Handle != 0,"고정 창 독립 종료");
        }
        finally { a.Destroy(); b?.Destroy(); }
        Check(closed == 2,"고정 창 정리");
    }
}

internal sealed unsafe partial class CanvasDialog
{
    internal static void TestResizeDialog(string dir)
    {
        static void Check(bool ok,string why)
        {
            if (!ok) throw new InvalidOperationException("크기 입력 검사 실패 " + why);
        }
        using var source = new GdiSurface(640,360);
        using (var paint = new Gfx(source.Dc))
        {
            paint.FillRect(0xFF28294B,0,0,640,360);
            paint.FillRoundRect(0xFF8775F7,62,66,200,228,18);
            paint.FillRoundRect(0xFFF8F8FF,302,96,258,26,8);
            paint.FillRoundRect(0xFF8D91AB,302,158,207,16,8);
            paint.FillRoundRect(0xFF8D91AB,302,193,120,16,8);
        }
        using var surface = new GdiSurface(W*2,H*2);
        var dialog = new CanvasDialog(source,false);
        try
        {
            dialog.Layout(0);
            void Draw()
            {
                dialog.Items.Clear();
                using var g = new Gfx(surface.Dc);
                g.FillRect(PanelBg,0,0,dialog.Width,dialog.Height);
                dialog.Render(g);
                foreach (var item in dialog.Items)
                {
                    var b = item.Rect;
                    Check(b.Left >= 0 && b.Top >= 0 && b.Right <= dialog.Width && b.Bottom <= dialog.Height,item.Id);
                    if (dialog._resize)
                        Check(dialog.Items.All(other => item == other || other.Rect.Left >= b.Right || other.Rect.Right <= b.Left ||
                            other.Rect.Top >= b.Bottom || other.Rect.Bottom <= b.Top),"버튼 겹침 "+item.Id);
                }
            }
            void Click(string id)
            {
                Draw();
                var b = dialog.Items.Single(item => item.Id == id).Rect;
                int l = ((b.Top+b.Bottom)/2 << 16) | ((b.Left+b.Right)/2);
                dialog.WndProc(Win.WM_LBUTTONDOWN,0,l);
                dialog.WndProc(Win.WM_LBUTTONUP,0,l);
            }
            void Type(int field,string value)
            {
                Click("field"+field);
                foreach (char c in value) dialog.WndProc(Win.WM_CHAR,c,0);
            }
            foreach (float scale in new[] {1f,1.25f,1.5f,1.75f,2f})
            {
                dialog.S = scale;
                dialog.Width = dialog.Px(W);
                dialog.Height = dialog.Px(H);
                Click("mode2");
                Type(Wide,"320");
                Check(dialog.Values[High] == 180 && dialog.Values[Percent] == 50,"너비와 배율");
                Type(High,"90");
                Check(dialog.Values[Wide] == 160,"높이");
                Type(Percent,"125");
                Check(dialog.Values[Wide] == 800 && dialog.Values[High] == 450,"직접 배율");
                Click("ratio"); Type(High,"600");
                Check(dialog.Values[Wide] == 800 && dialog.FlattenResize,"자유 비율");
                Click("ratio");
                Check(dialog.Values[Wide] == 1067 && !dialog.FlattenResize,"다시 잠금");
                Type(Wide,"99999"); Click("apply");
                Check(dialog.Handle != 0 && dialog.Problem()!=null,"한도 초과");
                Click("percent100");
                Check(dialog.Problem()!=null,"같은 크기");
                Click("percent75"); Draw();
                if (scale == 1)
                {
                    Gdi32.GdiFlush();
                    PngEncoder.Save(surface.Crop(new(0,0,W,H)),Path.Combine(dir,"resize-preview.png"));
                }
                Click("mode0");
                Check(dialog.Values[Wide] == 640 && dialog.Values[High] == 360,"여백과 독립");
            }
            Click("mode2"); Click("apply");
            Check(dialog._result is { Width:480,Height:270,Resize:true,Flatten:false },"크기 적용");
        }
        finally { dialog.Destroy(); dialog._thumbnail?.Dispose(); }
    }
}

internal sealed unsafe partial class EditorWindow
{
    static void TestPinAndResize(string dir)
    {
        static void Check(bool ok,string why)
        {
            if (!ok) throw new InvalidOperationException("이미지 크기 검사 실패 " + why);
        }
        CanvasDialog.TestResizeDialog(dir);
        var original = new CanvasSpec(true,360,240,0,0,0x80406080).Build(null);
        PinnedImageWindow.TestPins(original);
        var shape = new RectAnnotation { A=new(32,48), B=new(144,96), Color=0xFFFF0000, Width=4,
            ShapeId=Guid.NewGuid(), FontSize=20,Text="표시" };
        var arrow = new ArrowAnnotation { StartLink=new(shape.ShapeId,Port.Right), From=Attachment.Position(shape,Port.Right),
            To=new(300,124),Route=LineRoute.Elbow,Bends=new(18),Color=0xFF112266,Width=4 };
        var doc = new EditorDocument
        {
            Original=original,Items=[shape,arrow],Save=(_,_,_,_)=>throw new InvalidOperationException()
        };
        PixelImage? pinned = null, copied = null;
        var window = new EditorWindow(doc,"",()=>{},output:new EditorOutput
        {
            SetClipboard=(_,image,_)=>{ copied=image;return true; },
            Sequence=()=>10,
            Confirm=(_,_,_,_)=>false
        }) { Pin=image => pinned=image };
        static CanvasSpec Size(int w,int h,bool flatten=false) => new(false,w,h,0,0,0){ Resize=true,Flatten=flatten };
        try
        {
            window.OnResize(1180,720);
            window._marquee = new RectF(12,24,100,56);
            window.OnKeyDown('P',true,false);
            Check(pinned is { Width:100,Height:56 } && copied == null && !window.HasEdits,"고정 영역과 클립보드");
            window._marquee = null;
            window.OnToolbarClick(new ToolbarItem { Kind=ItemKind.Pin });
            var full = window.Composite();
            Check(pinned!.Bgra.SequenceEqual(full.Bgra),"전체 주석 고정");
            window.ResizeImage(Size(180,120));
            var small = window.Composite();
            Check(window._undo.Count == 1 && window._base.Width == 180 && window._base.Bgra[3] == 128 &&
                window._items[0] is RectAnnotation { A.X:16, B.Y:48, Width:2, FontSize:10 } &&
                window._items[1] is ArrowAnnotation { Bends.First:9 } link &&
                link.StartLink?.Shape == shape.ShapeId && link.From.Equals(Attachment.Position((RectAnnotation)window._items[0],Port.Right)),
                "연결, 글자, 투명도와 도형");
            window.RunOutput('C',true);
            Check(copied!.Bgra.SequenceEqual(small.Bgra) && pinned.Bgra.SequenceEqual(full.Bgra),"고정 원본과 복사");
            window.ExpandCanvas(new(false,200,160,10,20,0));
            window._marquee = new RectF(10,20,180,120);
            window.CropToRegion();
            window.ResizeImage(Size(220,80,true));
            Check(window._items.Count == 0,"비율 변경 시 합성");
            var stretched = window.Composite();
            for(int i=0;i<4;i++) window.Undo();
            Check(window._base == original && window.Composite().Bgra.SequenceEqual(full.Bgra),"혼합 실행 취소");
            window.Redo();
            Check(window.Composite().Bgra.SequenceEqual(small.Bgra),"크기 변경 다시 실행");
            for(int i=0;i<3;i++) window.Redo();
            Check(window.Composite().Bgra.SequenceEqual(stretched.Bgra),"혼합 다시 실행");
            window.Undo();
            window.Commit(new MosaicAnnotation { A=new(28,15),B=new(100,70),Outside=true,Method=MaskMethod.Dim,DimStrength=85 });
            var masked = window.Composite();
            var expected = new PixelImage(90,60);
            ImageJoin.Draw(expected,masked,new(0,0,90,60),false);
            window.ResizeImage(Size(90,60));
            Check(window._items.Count == 0 && window.Composite().Bgra.SequenceEqual(expected.Bgra),"가린 결과로 변경");
            window.Undo();
            Check(window._items.Count == 3 && window.Composite().Bgra.SequenceEqual(masked.Bgra),"마스크 복원");
            window.Redo();
            Check(window.Composite().Bgra.SequenceEqual(expected.Bgra),"가림 적용 재실행");
            string file = Path.Combine(dir,"resized.png");
            PngEncoder.Save(window.Composite(),file);
            Check(GdiPlus.LoadImage(file)!.Bgra.SequenceEqual(expected.Bgra),"투명 PNG 다시 열기");
        }
        finally { window.Destroy(); }
    }
}

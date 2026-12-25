using LunaCapture.Graphics;
using LunaCapture.Interop;

namespace LunaCapture.Editor;

internal sealed partial class PhotoDialog
{
    // Exercise the real buttons without downloading anything in the offline history suite.
    internal static void TestLayout(string dir)
    {
        using var surface=new GdiSurface(W*2,H*2);
        foreach(var tool in new[]{PhotoTool.Cutout,PhotoTool.Enhance}) TestTool(dir,tool,surface);
    }

    static void TestTool(string dir,PhotoTool tool,GdiSurface surface)
    {
        var dialog=new PhotoDialog(tool,"선택 영역",1920,1080,true,false,false);
        try
        {
            dialog.PlacePanel(0,dialog.Title,W,dialog.PanelHeight);
            if(dialog._scale!=(tool==PhotoTool.Cutout?1:2))throw new InvalidOperationException("사진 도구 초기 배율");
            foreach (float scale in new[]{1f,1.25f,1.5f,1.75f,2f})
            {
                dialog.S=scale;
                dialog.Width=dialog.Px(W);
                dialog.Height=dialog.Px(dialog.PanelHeight);
                void Draw()
                {
                    dialog.Items.Clear();
                    using var g=new Gfx(surface.Dc);
                    g.FillRect(PanelBg,0,0,dialog.Width,dialog.Height);
                    dialog.Render(g);
                    foreach(var item in dialog.Items)
                    {
                        var r=item.Rect;
                        if(r.Left<0 || r.Top<0 || r.Right>dialog.Width || r.Bottom>dialog.Height ||
                            dialog.Items.Any(i=>i!=item && i.Rect.Left<r.Right && i.Rect.Right>r.Left &&
                                i.Rect.Top<r.Bottom && i.Rect.Bottom>r.Top))
                            throw new InvalidOperationException("이미지 처리 버튼 배치 "+item.Id);
                    }
                }
                Draw();
                if(dialog.Items.Count!=(tool==PhotoTool.Cutout?2:6))throw new InvalidOperationException("사진 도구별 버튼 수");
                if(tool==PhotoTool.Enhance)
                {
                    foreach(int i in new[]{1,0})
                    {
                        var b=dialog.Items.Single(item=>item.Id=="scale"+i).Rect;
                        int pos=((b.Top+b.Bottom)/2<<16)|((b.Left+b.Right)/2);
                        dialog.WndProc(Win.WM_LBUTTONDOWN,0,pos);
                        dialog.WndProc(Win.WM_LBUTTONUP,0,pos);
                        Draw();
                        if(dialog._scale!=(2<<i)) throw new InvalidOperationException("화질 개선 배율 선택");
                    }
                }
                if(tool==PhotoTool.Enhance)
                {
                    foreach(int i in new[]{1,0})
                    {
                        var b=dialog.Items.Single(item=>item.Id=="quality"+i).Rect;
                        int pos=((b.Top+b.Bottom)/2<<16)|((b.Left+b.Right)/2);
                        dialog.WndProc(Win.WM_LBUTTONDOWN,0,pos);
                        dialog.WndProc(Win.WM_LBUTTONUP,0,pos);
                        Draw();
                        if(dialog._precise!=(i==1) || dialog._scale!=2) throw new InvalidOperationException("정밀 선택");
                        if(scale==1 && i==1)
                        {
                            Gdi32.GdiFlush();
                            PngEncoder.Save(surface.Crop(new(0,0,W,dialog.PanelHeight)),Path.Combine(dir,"photo-Precise.png"));
                        }
                    }
                }
                if(!dialog.Items.Single(item=>item.Id=="start").Enabled)throw new InvalidOperationException("사진 도구 실행 버튼");
                if(scale==1)
                {
                    Gdi32.GdiFlush();
                    PngEncoder.Save(surface.Crop(new(0,0,W,dialog.PanelHeight)),Path.Combine(dir,$"photo-{tool}.png"));
                }
            }
            dialog.WndProc(Win.WM_KEYDOWN,Win.VK_ESCAPE,0);
            if(dialog.Handle!=0 || dialog._result!=0)throw new InvalidOperationException("이미지 처리 취소");
            var large=new PhotoDialog(tool,"전체 이미지",3840,2160,false,false,false);
            if(!large.Fits)throw new InvalidOperationException("4K 이미지 기본값");
            if(tool==PhotoTool.Enhance)
            {
                large._scale=4;
                if(large.Fits)throw new InvalidOperationException("화질 개선 크기 제한");
            }
        }
        finally {dialog.Destroy();}
    }
}

internal sealed partial class Toolbar
{
    internal static void RenderPhotoTools(string dir)
    {
        using var toolbar=new Toolbar {CurrentTool=Tool.Rect};
        toolbar.SetScale(1);
        using var surface=new GdiSurface(1600,128);
        foreach(int width in new[]{820,990,1024,1180,1320,1600})
        foreach(bool keys in new[]{false,true})
        {
            toolbar.Layout(width,Tool.Rect,true,keys,0);
            using(var g=new Gfx(surface.Dc))toolbar.Draw(g,width);
            Gdi32.GdiFlush();
            string file=keys ? $"toolbar-{width}-keys.png" : $"toolbar-{width}.png";
            PngEncoder.Save(surface.Crop(new(0,0,width,toolbar.Height)),Path.Combine(dir,file));
        }
    }
}

internal sealed unsafe partial class EditorWindow
{
    static void TestPhotoTools(string dir)
    {
        static void Check(bool ok,string why)
        {
            if(!ok)throw new InvalidOperationException("이미지 처리 검사 실패 "+why);
        }
        PhotoDialog.TestLayout(dir);
        Toolbar.RenderPhotoTools(dir);
        var original=new CanvasSpec(true,120,80,0,0,0xFF004488).Build(null);
        var cut=new CanvasSpec(true,120,80,0,0,0x804080C0).Build(null);
        var up=new CanvasSpec(true,240,160,0,0,0xFFAC7916).Build(null);
        var shape=new RectAnnotation { A=new(12,8),B=new(40,24),Width=2,Color=0xFFFF0000 };
        var doc=new EditorDocument {Original=original,Items=[shape],Save=(_,_,_,_)=>throw new InvalidOperationException()};
        PixelImage? copied=null;
        var w=new EditorWindow(doc,"",()=>{},output:new EditorOutput {
            Confirm=(_,_,_,_)=>false, SetClipboard=(_,image,_)=>{copied=image;return true;}, Sequence=()=>12
        });
        try
        {
            w.OnResize(960,640);
            var initial=w.PhotoView();
            w.ApplyPhoto(cut,null,null,1,false);
            Check(w._base==cut && w.Composite().Bgra[3]==128 && w._items.Count==1 && w.HasEdits,"투명도와 주석 유지");
            w.ApplyPhoto(up,null,null,2,false);
            Check(w.PhotoView()==initial && w.Composite().Width==240,"2배 개선 후 표시 크기와 출력 해상도");
            Check(w._base==up && w._items[0] is RectAnnotation { A.X:24, B.Y:48, Width:4 },"개선 결과와 표시 위치");
            w.ExpandCanvas(new(false,260,180,10,10,0));
            var expanded=w.Composite();
            for(int i=0;i<3;i++)w.Undo();
            Check(w._base==original && w._items[0] is RectAnnotation { A.X:12 },"연속 실행 취소");
            w.Redo();
            Check(w._base==cut,"배경 제거 결과 복원");
            w.Redo();
            Check(w._base==up,"확대 결과 복원");
            w.Redo();
            Check(w.Composite().Bgra.SequenceEqual(expanded.Bgra),"확대 후 여백 복원");
            w.Undo();
            w._marquee=new RectF(10,10,30,20);
            var region=new PixelImage(60,40);
            var originalView=w.PhotoView();
            w.ApplyPhoto(region,null,w.RegionRect(),2,true);
            Check(w._base==region && w._items.Count==0 && w._marquee==null,"영역만 남기기");
            Check(w.PhotoView()==(originalView.X+5,originalView.Y+5,15,10,originalView.Zoom),"선택 영역 표시 위치와 크기");
            w.Undo();
            Check(w._base==up && w._items.Count==1 && w.PhotoView()==originalView,"영역 처리 취소");
            var layer=new ImageAnnotation {Image=original,A=new(5,10),B=new(65,50)};
            w.Commit(layer);
            w.ApplyPhoto(cut,layer,null,1,false);
            Check(w._base==up && w._items[^1] is ImageAnnotation {A.X:5,B.X:65} item && item.Image==cut,"삽입 그림만 처리");
            w.Undo();
            Check(((ImageAnnotation)w._items[^1]).Image==original,"그림 처리 취소");
            w.Redo();
            Check(((ImageAnnotation)w._items[^1]).Image==cut,"그림 처리 다시 실행");
            w.Commit(new MosaicAnnotation { A=new(4,4),B=new(60,52) });
            var masked=w.Composite();
            var safe=new PixelImage(480,320);
            w.ApplyPhoto(safe,null,null,2,true);
            Check(w._items.Count==0 && w._base==safe,"가림 합성 결과 보존");
            w.Undo();
            Check(w.Composite().Bgra.SequenceEqual(masked.Bgra),"가림 복원");

            // 작은 이미지를 확대하고 화면을 옮긴 뒤에도 같은 위치에서 비교할 수 있어야 한다.
            var plain=new EditorDocument {Original=original,Save=(_,_,_,_)=>throw new InvalidOperationException()};
            var v=new EditorWindow(plain,"",()=>{},output:w._output);
            try
            {
                v.OnResize(1180,720);
                var fit=v.PhotoView();
                v.ZoomAt(v._imgX+30,v._imgY+15,3);
                v._imgX+=34; v._imgY-=19;
                var manual=v.PhotoView();
                var improved=new CanvasSpec(true,480,320,0,0,0xFF552288).Build(null);
                v.ApplyPhoto(improved,null,null,4,false);
                Check(v.PhotoView()==manual && manual!=fit,"4배 개선 후 수동 배율과 이동 위치");
                v.OnKeyDown('C',true,false);
                Check(copied is {Width:480,Height:320},"화질 개선 후 복사 해상도");
                v.Undo();
                Check(v.PhotoView()==manual && v._base==original,"4배 개선 취소 후 화면");
                v.Redo();
                Check(v.PhotoView()==manual && v._base==improved,"4배 개선 다시 실행 후 화면");
                v.ZoomStep(0);
                Check(v.PhotoView()==fit,"화면 맞춤 시 원래 표시 크기");
                v.ResizeImage(new CanvasSpec(false,200,160,0,0,0){Resize=true});
                Check(v._dispW==200 && v._dispH==160 && v.PreviewScale==1,"일반 크기 변경과 분리");
                v.Undo();
                Check(v.PhotoView()==fit && v._base==improved,"크기 변경 취소 후 표시 배율");
            }
            finally {v.Destroy();}
        }
        finally {w.Destroy();}
    }

    (int X, int Y, int Width, int Height, float Zoom) PhotoView() =>
        (_imgX, _imgY, _dispW, _dispH, ViewZoom);
}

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
        var dialog=new PhotoDialog(tool,"선택 영역",1920,1080,true,false,false,_=>throw new InvalidOperationException());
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
                if(dialog.Items.Count!=(tool==PhotoTool.Cutout?2:4))throw new InvalidOperationException("사진 도구별 버튼 수");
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
                if(!dialog.Items.Single(item=>item.Id=="start").Enabled)throw new InvalidOperationException("사진 도구 실행 버튼");
                if(scale==1)
                {
                    Gdi32.GdiFlush();
                    PngEncoder.Save(surface.Crop(new(0,0,W,dialog.PanelHeight)),Path.Combine(dir,$"photo-{tool}.png"));
                }
            }
            dialog.WndProc(Win.WM_KEYDOWN,Win.VK_ESCAPE,0);
            if(dialog.Handle!=0 || dialog._result!=null)throw new InvalidOperationException("이미지 처리 취소");
            var large=new PhotoDialog(tool,"전체 이미지",3840,2160,false,false,false,_=>throw new InvalidOperationException());
            if(!large.Fits)throw new InvalidOperationException("4K 이미지 기본값");
            if(tool==PhotoTool.Enhance)
            {
                large._scale=4;
                if(large.Fits)throw new InvalidOperationException("이미지 확대 크기 제한");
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
        var w=new EditorWindow(doc,"",()=>{},output:new EditorOutput {Confirm=(_,_,_,_)=>false});
        try
        {
            w.OnResize(960,640);
            w.ApplyPhoto(cut,null,false);
            Check(w._base==cut && w.Composite().Bgra[3]==128 && w._items.Count==1 && w.HasEdits,"투명도와 주석 유지");
            w.ApplyPhoto(up,null,false);
            Check(w._base==up && w._items[0] is RectAnnotation { A.X:24, B.Y:48, Width:4 },"확대 결과와 표시 위치");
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
            w.ApplyPhoto(region,null,true);
            Check(w._base==region && w._items.Count==0 && w._marquee==null,"영역만 남기기");
            w.Undo();
            Check(w._base==up && w._items.Count==1,"영역 처리 취소");
            var layer=new ImageAnnotation {Image=original,A=new(5,10),B=new(65,50)};
            w.Commit(layer);
            w.ApplyPhoto(cut,layer,false);
            Check(w._base==up && w._items[^1] is ImageAnnotation {A.X:5,B.X:65} item && item.Image==cut,"삽입 그림만 처리");
            w.Undo();
            Check(((ImageAnnotation)w._items[^1]).Image==original,"그림 처리 취소");
            w.Redo();
            Check(((ImageAnnotation)w._items[^1]).Image==cut,"그림 처리 다시 실행");
            w.Commit(new MosaicAnnotation { A=new(4,4),B=new(60,52) });
            var masked=w.Composite();
            var safe=new PixelImage(480,320);
            w.ApplyPhoto(safe,null,false);
            Check(w._items.Count==0 && w._base==safe,"가림 합성 결과 보존");
            w.Undo();
            Check(w.Composite().Bgra.SequenceEqual(masked.Bgra),"가림 복원");
        }
        finally {w.Destroy();}
    }
}

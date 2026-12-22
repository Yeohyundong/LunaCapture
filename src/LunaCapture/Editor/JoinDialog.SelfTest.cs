using LunaCapture.Graphics;
using LunaCapture.Interop;
using LunaCapture.Services;

namespace LunaCapture.Editor;

internal sealed unsafe partial class JoinDialog
{
    internal static void TestJoin(string root)
    {
        if (string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("LUNA_HISTORY_DIR")) ||
            string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("LUNA_SETTINGS_DIR")))
            throw new InvalidOperationException("격리 환경이 필요합니다.");
        static void Check(bool ok,string why)
        {
            if (!ok) throw new InvalidOperationException("이어 붙이기 검사 실패 " + why);
        }
        const JoinLayout V = JoinLayout.Vertical, Hori = JoinLayout.Horizontal, Pairs = JoinLayout.Pairs;
        var v = ImageJoin.Arrange([new(960,540),new(800,600),new(960,540)],V,8,1)!;
        Check(v.Width == 960 && v.Height == 1696 && v.Cells[1].Left == 80 && v.Cells[2].Top == 1156,"세로");
        Check(ImageJoin.Arrange([new(1280,720),new(1280,720)],Hori,16,1) is { Width:2576, Height:720 },"가로");
        var pair = ImageJoin.Arrange([new(80,40),new(40,30),new(70,10)],Pairs,6,2)!;
        Check(pair.Width == 166 && pair.Height == 56 && pair.Cells[1].Left == 126 &&
            pair.Cells[1].Top == 5 && pair.Cells[2].Top == 46,"홀수 두 열");
        Check(ImageJoin.Arrange([new(120,90),new(80,40)],Hori,2,1,40) is { Width:135,Height:40 } &&
            ImageJoin.Arrange([new(120,90),new(80,40)],V,2,1,80) is { Width:80,Height:102 },"비율 맞춤");
        var large = Enumerable.Repeat(new JoinSize(3840,2160),4).ToArray();
        Check(ImageJoin.Arrange(large,V,0,1) is { Height:8640 } &&
            ImageJoin.Arrange([..large,large[0]],V,0,1) == null &&
            ImageJoin.Arrange([new(1,32767),new(2,8)],V,1,1,32767) == null &&
            ImageJoin.Arrange(large,Pairs,99999,1) == null,"한도와 오버플로");
        static PixelImage Solid(int w,int h,uint color) => new CanvasSpec(true,w,h,0,0,color).Build(null);
        static uint Pixel(PixelImage p,int x,int y) => BitConverter.ToUInt32(p.Bgra,y*p.Stride+x*4);
        var first = Solid(240,128,0xFF2F699C);
        var second = Solid(160,96,0x80F24C60);
        var third = Solid(200,112,0xFF318C78);
        var merged = ImageJoin.Arrange([new(240,128),new(160,96)],V,8,1)!;
        var pixels = merged.Build(i => i == 0 ? first : second,false);
        Check(Pixel(pixels,0,0) == 0xFF2F699C && Pixel(pixels,40,136) == 0x80F24C60 &&
            Pixel(pixels,20,136) == 0 && Pixel(pixels,222,130) == 0,"투명 간격과 원본");
        var white = merged.Build(i => i == 0 ? first : second,true);
        Check(Pixel(white,0,135) == 0xFFFFFFFF && white.Bgra[136*white.Stride+40*4+3] == 255 &&
            Pixel(white,40,136) != 0xFFFFFFFF,"흰 배경 합성");
        var fit = ImageJoin.Arrange([new(240,128),new(160,96)],Hori,0,1,48)!.Build(i => i == 0 ? first : second,false);
        Check(Pixel(fit,0,0) == 0xFF2F699C && fit.Bgra[^1] == 128,"축소 외곽 픽셀과 알파");
        var dir = Directory.CreateDirectory(Path.Combine(root,"join-"+Guid.NewGuid().ToString("N"))).FullName;
        string path = Path.Combine(dir,"투명.png"), other = Path.Combine(dir,"세 번째.png");
        PngEncoder.Save(second,path);
        PngEncoder.Save(third,other);
        int previous = AppSettings.Current.HistoryMax;
        bool copyOk = false;
        PixelImage? copied = null;
        var dialog = new JoinDialog(null,(_,_) => false,image => { copied = image; return copyOk; });
        try
        {
            AppSettings.Current.HistoryMax = 100;
            var mask = new MosaicAnnotation { A = new(30,20), B = new(160,72), Outside = true,
                Method = MaskMethod.Dim, DimStrength = 75 };
            var masked = Composer.Compose(first,[mask]);
            string id = HistoryStore.AddImage(first,null,masked,[mask])!;
            string another = HistoryStore.AddImage(third,null)!;
            HistoryWindow.TestJoinHeader(id,another);
            Check(Ordered([new() { Id="b" },new() { Id="a" }]).First().Id == "a","촬영 순서");
            dialog.Layout(0);
            dialog.Add([new(id,true),new(path,false),new(other,false)]);
            var list = dialog._photos;
            Check(dialog.Problem(dialog.Plan()) == null && list[0].Read().Bgra.SequenceEqual(masked.Bgra),"가림 복원");
            var three = dialog.Plan()!.Build(i => list[i].Read(),false);
            Check(Pixel(three,0,0) != Pixel(first,0,0) && Pixel(three,30,224) == Pixel(third,10,0),"사진별 가림");
            using var screen = new GdiSurface(W*2,H*2);
            void Draw()
            {
                dialog.Items.Clear();
                using var g = new Gfx(screen.Dc);
                g.FillRect(PanelBg,0,0,dialog.Width,dialog.Height);
                dialog.Render(g);
                foreach (var item in dialog.Items)
                {
                    var b = item.Rect;
                    Check(b.Left >= 0 && b.Top >= 0 && b.Right <= dialog.Width && b.Bottom <= dialog.Height &&
                        dialog.Items.All(i => i == item || i.Rect.Right <= b.Left || i.Rect.Left >= b.Right ||
                            i.Rect.Bottom <= b.Top || i.Rect.Top >= b.Bottom),item.Id);
                }
            }
            void Mouse(uint msg,string key)
            {
                Draw();
                var r = dialog.Items.Single(i => i.Id == key).Rect;
                dialog.WndProc(msg,0,((r.Top+r.Bottom)/2 << 16) | ((r.Left+r.Right)/2));
            }
            void Click(string key) { Mouse(Win.WM_LBUTTONDOWN,key); Mouse(Win.WM_LBUTTONUP,key); }
            void Fill(int field,string value)
            {
                Click("field"+field);
                foreach (char c in value) dialog.WndProc(Win.WM_CHAR,c,0);
            }
            foreach (float scale in new[] { 1f,1.25f,1.5f,1.75f,2f })
            {
                dialog.S = scale; dialog.Width = dialog.Px(W); dialog.Height = dialog.Px(H);
                Click("layout1"); Click("size1"); Fill(Side,"48"); Fill(Gap,"8");
                Check(dialog.Plan() is { Width:272,Height:48 },"높이 입력");
                Click("bg1"); Click("layout2"); Click("size0"); Click("align2");
                Check(dialog._white && dialog._align == 2 && dialog.Plan() is { Width:488,Height:248 },"두 열 버튼");
                Click("bg0"); Click("align1"); Click("reverse"); Click("reverse");
                if (scale == 1)
                {
                    Draw(); Gdi32.GdiFlush();
                    PngEncoder.Save(screen.Crop(new(0,0,W,H)),Path.Combine(dir,"preview.png"));
                }
                Mouse(Win.WM_LBUTTONDOWN,"thumb0"); Mouse(Win.WM_MOUSEMOVE,"thumb2"); Mouse(Win.WM_LBUTTONUP,"thumb2");
                Check(list[2].HistoryId == id,"썸네일 끌기");
                Click("earlier"); Click("earlier"); Click("later"); Click("earlier");
                Check(list[0].HistoryId == id,"순서 이동");
            }
            Click("layout0"); Fill(Gap,"99999"); Draw();
            Check(!dialog.Items.Single(i => i.Id == "copy").Enabled && !dialog.Items.Single(i => i.Id == "edit").Enabled,"한도 초과");
            Fill(Gap,"0"); Click("copy");
            Check(copied != null && dialog.Handle != 0 && !dialog._copied,"복사 실패 후 유지");
            Click("edit");
            Check(dialog.Handle != 0 && !dialog._editing,"전환 취소");
            copied = null;
            File.SetLastWriteTimeUtc(path,File.GetLastWriteTimeUtc(path).AddMinutes(-1));
            Click("copy");
            Check(copied == null && dialog._message != null && dialog.Verify(),"바뀐 파일 재확인");
            // 편집 전환 직전에 같은 기록이 저장된 경우, 갱신된 주석을 다시 확인해야 한다.
            Check(HistoryStore.UpdateImage(id,first,[],null),"기록 갱신 준비");
            File.SetLastWriteTimeUtc(Path.Combine(HistoryStore.Dir,id+".json"),DateTime.UtcNow.AddMinutes(-1));
            Check(!dialog.Verify() && dialog.Verify() && list[0].Read().Bgra.SequenceEqual(first.Bgra),"기록 재확인");
            Check(HistoryStore.UpdateImage(id,masked,[mask],null),"기록 재검사 준비");
            list[0].Refresh();
            string jsonPath = Path.Combine(HistoryStore.Dir,id+".json");
            string json = File.ReadAllText(jsonPath);
            try
            {
                File.WriteAllText(jsonPath,json.Replace("mosaic","unknown"));
                Check(HistoryStore.LoadForJoin(id) == null,"해석할 수 없는 가림 정보가 있으면 원본 차단");
            }
            finally { File.WriteAllText(jsonPath,json); list[0].Refresh(); }
            dialog.Add(Enumerable.Range(0,4).Select(_ => new JoinPhoto(other,false)));
            dialog.Select(6); Click("prev"); Click("next");
            Check(dialog._first == 2 && dialog._index == 6,"목록 스크롤");
            for (int i=0;i<4;i++) Click("remove");
            dialog.Add([new(Path.Combine(dir,"missing.png"),false)]);
            Draw();
            Check(!dialog.Items.Single(i => i.Id == "copy").Enabled && dialog.Problem(dialog.Plan())!.Contains("4번"),"누락 차단");
            Click("remove"); copyOk = true; Click("copy");
            Check(dialog._copied && dialog.Handle == 0 && copied!.Bgra.SequenceEqual(three.Bgra),"재시도와 원본 유지");
            string output = Path.Combine(dir,"joined.png");
            PngEncoder.Save(copied!,output);
            Check(GdiPlus.LoadImage(output)!.Bgra.SequenceEqual(three.Bgra),"PNG 저장과 복사 일치");
        }
        finally
        {
            dialog.Destroy();
            dialog.ReleasePhotos();
            AppSettings.Current.HistoryMax = previous;
        }
    }
}

internal sealed unsafe partial class HistoryWindow
{
    internal static void TestJoinHeader(string id,string another)
    {
        HistoryEntry[]? chosen = null;
        var window = new HistoryWindow(_ => {},_ => {},() => {},() => {},() => null,show:false)
            { JoinImages = entries => chosen = entries };
        try
        {
            using var back = new GdiSurface(2000,400);
            using var g = new Gfx(back.Dc);
            int a = window._entries.FindIndex(e => e.Id == id), b = window._entries.FindIndex(e => e.Id == another);
            window.Select(a);
            window.DrawHeader(g);
            if (window._controls.ContainsKey(Join)) throw new InvalidOperationException("한 장 선택 시 이어 붙이기");
            window.Select(b,toggle:true);
            foreach (float scale in new[] { 1f,1.25f,1.5f,1.75f,2f })
            foreach (int width in new[] { 590,829,830,1000 })
            {
                window.ApplyScale(scale);
                window._cw = window.Px(width);
                window.DrawHeader(g);
                RECT r = window._controls[Join];
                if (r.Right > window._cw || r.Bottom > window.HeaderH ||
                    window._controls.Any(i => i.Key != Join && i.Value.Bottom > r.Top && i.Value.Right > r.Left))
                    throw new InvalidOperationException("기록 창 이어 붙이기 버튼 위치");
                chosen = null;
                window.OnClick((r.Left+r.Right)/2,(r.Top+r.Bottom)/2);
                if (chosen?.Length != 2 || !chosen.Any(e => e.Id == id) || !chosen.Any(e => e.Id == another))
                    throw new InvalidOperationException("기록 선택 전달");
            }
            chosen = null;
            window._entries[a].Kind = "gif";
            window.JoinSelected();
            if (chosen != null || !window._status.Contains("사진만")) throw new InvalidOperationException("영상 혼합 거절");
        }
        finally { window.Destroy(); }
    }
}

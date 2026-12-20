using LunaCapture.Graphics;
using LunaCapture.Interop;
using LunaCapture.Services;

namespace LunaCapture.Editor;

internal sealed unsafe partial class CanvasDialog
{
    internal static void TestCanvas()
    {
        static void Check(bool ok, string why)
        {
            if (!ok) throw new InvalidOperationException("캔버스 검사 실패 " + why);
        }
        Check(!CanvasSpec.Fits(0,1) && !CanvasSpec.Fits(32768,1) && !CanvasSpec.Fits(8192,4097)
            && CanvasSpec.Fits(8192,4096), "너비와 전체 크기 제한");
        var original = new PixelImage(2,1);
        new byte[] { 21, 42, 63, 128, 0, 0, 0, 0 }.CopyTo(original.Bgra,0);
        var expanded = new CanvasSpec(false,5,3,2,1,0xFF123456).Build(original);
        Check(BitConverter.ToUInt32(expanded.Bgra) == 0xFF123456 &&
            expanded.Bgra.AsSpan(28,8).SequenceEqual(original.Bgra), "배경색과 원본 투명도");
        var blank = new CanvasSpec(true,8,8,0,0,0).Build(null);
        Check(blank.Bgra.All(b => b == 0), "투명 캔버스");
        byte* dib = stackalloc byte[64];
        new Span<byte>(dib,64).Clear();
        *(int*)dib = 40;
        *(int*)(dib+4) = 3;
        *(int*)(dib+8) = -2;
        *(ushort*)(dib+14) = 32;
        Check(ClipboardService.ParseDib(dib,64,true,out var dims) == null && dims == (3,2)
            && ClipboardService.ParseDib(dib,64,false,out _) is { Width:3, Height:2 }, "클립보드 크기와 붙여넣기");
        ClipboardService.ParseDib(dib,63,true,out var truncated);
        Check(truncated == null, "불완전한 그림 거절");

        using var source = new GdiSurface(240,180);
        using var surface = new GdiSurface(W*2,H*2);
        using var g = new Gfx(surface.Dc);
        var dialog = new CanvasDialog(source,false);
        try
        {
            dialog.Layout(0);
            void Draw()
            {
                dialog.Items.Clear();
                dialog.Render(g);
                foreach (var item in dialog.Items)
                {
                    var b = item.Rect;
                    Check(b.Left >= 0 && b.Top >= 0 && b.Right <= dialog.Width && b.Bottom <= dialog.Height, item.Id);
                }
            }
            void Mouse(uint message, int x, int y) => dialog.WndProc(message,0,(y << 16) | (x & 65535));
            void Click(string id)
            {
                Draw();
                var b = dialog.Items.Single(i => i.Id == id).Rect;
                int x = (b.Left+b.Right)/2, y = (b.Top+b.Bottom)/2;
                Mouse(Win.WM_LBUTTONDOWN,x,y);
                Mouse(Win.WM_LBUTTONUP,x,y);
            }
            void Fill(int field,string value)
            {
                Click("field"+field);
                foreach(char c in value) dialog.WndProc(Win.WM_CHAR,c,0);
            }
            foreach (float dpi in new[] { 1f, 1.25f, 1.5f, 1.75f, 2f })
            {
                dialog.S = dpi;
                dialog.Width = dialog.Px(W);
                dialog.Height = dialog.Px(H);
                Click("mode0");
                Fill(Wide,"341");
                Fill(High,"233");
                for (int i=0; i<9; i++)
                {
                    Click("anchor"+i);
                    var v = dialog.Values;
                    Check(v[Left] == 101*(i%3)/2 && v[Top] == 53*(i/3)/2 &&
                        v[Left]+v[Right] == 101 && v[Top]+v[Bottom] == 53, $"기준 위치 {i}");
                }
                Fill(Left,"42"); Fill(Right,"17"); Fill(Top,"20"); Fill(Bottom,"0");
                Check(dialog.Values[Wide] == 299 && dialog.Values[High] == 200, "방향별 여백");
                for (int i=0; i<4; i++)
                {
                    Draw();
                    var edge = dialog._handles[i];
                    int x=(edge.Left+edge.Right)/2, y=(edge.Top+edge.Bottom)/2;
                    int before=dialog.Values[i+Left];
                    Mouse(Win.WM_LBUTTONDOWN,x,y);
                    Mouse(Win.WM_LBUTTONUP,x+(i==0?-15:i==1?15:0),y+(i==2?-15:i==3?15:0));
                    Check(dialog.Values[i+Left] > before && dialog._drag == null, "미리보기 손잡이");
                }
                Fill(High,"120");
                Check(dialog.Problem()!=null, "원본 잘림 차단");
                Click("mode1");
                Click("size1920"); Check(dialog.Values is [1920,1080], "가로 화면");
                Click("size1080"); Check(dialog.Values is [1080,1080], "정사각형");
                Click("size1280"); Check(dialog.Values is [1280,720], "기본 화면");
                Click("color2"); Check(dialog.Color==0, "투명 선택");
                Click("customColor");
                Check(dialog._colorPicker != null && User32.IsWindowEnabled(dialog.Handle) == 0, "색상 선택 팝업");
                dialog._colorPicker!.TestColorInput("123", Win.VK_RETURN);
                Check(dialog._colorPicker != null && dialog.Color == 0, "잘못된 색상 코드 차단");
                dialog._colorPicker!.TestColorInput("a0B1c2", Win.VK_RETURN);
                Check(dialog._colorPicker == null && dialog.Color == 0xFFA0B1C2 && dialog.Problem()==null &&
                    User32.IsWindowEnabled(dialog.Handle) != 0, "새 캔버스 배경 확인");
                Click("mode0");
                Check(dialog.Color == 0xFFFFFFFF, "기존 여백 색 독립 유지");
                Fill(High,"240");
                foreach (int x in new[] { 454, 501, 572, 637 })
                {
                    Draw();
                    Mouse(Win.WM_LBUTTONDOWN,dialog.Px(x),dialog.Px(365));
                    Mouse(Win.WM_LBUTTONUP,dialog.Px(x),dialog.Px(365));
                    Check(dialog._colorPicker != null, "색상 견본, 이름, 코드, 화살표 클릭");
                    dialog._colorPicker!.TestColorInput("#12345680",Win.VK_ESCAPE);
                    Check(dialog._colorPicker == null && dialog.Color == 0xFFFFFFFF, "여백 색 변경 취소");
                }
                Click("customColor");
                dialog._colorPicker!.TestColorInput("#12345680",Win.VK_RETURN);
                Check(dialog.Color == 0x80123456 && dialog.Problem() == null, "반투명 여백 선택");
                Click("color0");
                Click("mode1");
                Check(dialog.Color == 0xFFA0B1C2, "여백 변경 후 배경 유지");
                Fill(Wide,"0");
                Click("apply");
                Check(dialog.Handle != 0 && dialog._result == null, "빈 크기 차단");
            }
            Fill(Wide,"600");
            Click("apply");
            Check(dialog._result == new CanvasSpec(true,600,720,0,0,0xFFA0B1C2), "새 캔버스 적용");
        }
        finally { dialog.Destroy(); dialog._thumbnail?.Dispose(); }
    }
}

internal sealed unsafe partial class EditorWindow
{
    void TestExpansion()
    {
        static void Check(bool ok, string why)
        {
            if (!ok) throw new InvalidOperationException("여백 검사 실패 " + why);
        }
        var box = (RectAnnotation)_items[0];
        var arrow = new ArrowAnnotation
        {
            From = Attachment.Position(box,Port.Right), To = new(132,75),
            StartLink = new(box.ShapeId,Port.Right), Color = box.Color, Width = 3,
            Route = LineRoute.Elbow, Bends = new(8)
        };
        Commit(arrow);
        var original = _base;
        int before = _undo.Count;
        ExpandCanvas(new(false,240,180,0,0,0));
        Check(_undo.Count == before && _base == original, "크기가 같으면 그대로 유지");
        ExpandCanvas(new(false,300,240,40,15,0));
        Check(_undo.Count == before+1 && _marquee == null && _base.Bgra[3] == 0 &&
            _base.Bgra[15*_base.Stride+40*4+3] == 255 && box.A.Equals(new PointF(52,27))
            && arrow.StartLink?.Shape == box.ShapeId && arrow.From.Equals(Attachment.Position(box,Port.Right))
            && arrow.To.X == 172 && arrow.Bends?.First == 8, "새 위치와 연결 보존");
        var after = Composite();
        Undo();
        Check(_base == original && _items[0] is RectAnnotation { A.X:12,A.Y:12 }, "한 번에 취소");
        Redo();
        Check(_base.Width == 300 && after.Bgra.SequenceEqual(Composite().Bgra), "다시 실행");
        _marquee = new RectF(40,15,240,180);
        CropToRegion();
        Check(_base.Bgra.SequenceEqual(original.Bgra) && _items[0] is RectAnnotation { A.X:12,A.Y:12 }, "확장 후 자르기");
        Undo();
        Check(_base.Width == 300 && after.Bgra.SequenceEqual(Composite().Bgra), "자르기 취소");
    }
}

internal sealed partial class DetailedColorWindow
{
    internal void TestColorInput(string hex, int key)
    {
        Write(_inputs[0], hex);
        if (!HandleKey(new MSG { hwnd = _inputs[0], message = Win.WM_KEYDOWN, wParam = key }))
            throw new InvalidOperationException("색상 코드 입력칸 단축키 오류");
    }
}

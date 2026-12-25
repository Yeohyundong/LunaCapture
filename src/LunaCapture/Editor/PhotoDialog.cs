using LunaCapture.Imaging;
using LunaCapture.Interop;
using LunaCapture.Recording;

namespace LunaCapture.Editor;

internal enum PhotoTool { Cutout = 43, Enhance = 44 }

// 파일을 받을 때와 화질 단계를 고를 때만 연다. 실제 처리 상황은 편집 창에서 보여 준다.
internal sealed partial class PhotoDialog(PhotoTool tool, string target, int width, int height,
    bool region, bool layer, bool mask) : PanelWindow
{
    const int W = 462, H = 350;
    int _scale = tool == PhotoTool.Enhance ? 2 : 1;
    bool _precise;
    int _result;
    bool Enhance => tool == PhotoTool.Enhance;
    string Title => Enhance ? T("화질 개선", "Enhance quality") : T("배경 제거", "Remove background");
    int PanelHeight => Enhance ? H : 236;
    bool Fits => CanvasSpec.Fits(width * _scale, height * _scale);

    internal static int Choose(nint owner, PhotoTool tool, string target, int width, int height,
        bool region, bool layer, bool mask, out bool download, out bool precise)
    {
        precise = false;
        // 2배와 4배는 같은 파일을 쓰고 정밀은 따로 받는다. 확인 없이 실행한 경우에는 다운로드하지 않는다.
        download = PhotoModels.DownloadBytes(tool == PhotoTool.Cutout ? 1 : 2) > 0;
        if (tool == PhotoTool.Cutout && !download) return 1;
        var panel = new PhotoDialog(tool, target, width, height, region, layer, mask);
        bool ok = LunaPopup.RunModal(panel, owner, h => panel.PlacePanel(h, panel.Title, W, panel.PanelHeight));
        if (!ok || panel._result == 0) return 0;
        precise = panel._precise;
        if (tool == PhotoTool.Enhance) download = PhotoModels.DownloadBytes(panel._result, precise) > 0;
        return panel._result;
    }

    void Accept()
    {
        if (!Fits) return;
        _result = _scale;
        Destroy();
    }

    protected override nint WndProc(uint msg, nint wParam, nint lParam)
    {
        if (msg == Win.WM_CLOSE || msg == Win.WM_KEYDOWN && wParam == Win.VK_ESCAPE) { Destroy(); return 0; }
        if (msg == Win.WM_KEYDOWN && wParam == Win.VK_RETURN) { Accept(); return 0; }
        return base.WndProc(msg, wParam, lParam);
    }

    protected override void Render(Gfx g)
    {
        using var title = new GdiFont(UiFonts.BoldFamily, Px(18), false);
        using var label = new GdiFont(UiFonts.Medium, Px(14), false);
        using var hint = new GdiFont(UiFonts.Medium, Px(13), false);
        RECT Box(int x, int y, int w, int h) => new(Px(x), Px(y), Px(x+w), Px(y+h));
        void Line(string s, int y, uint color = TextSub) => g.Text(s, hint, color, Px(22), Px(y));
        g.Text(Title, title, TextMain, Px(22), Px(20));
        g.Text(target, hint, TextSub, Width-Px(22)-g.MeasureWidth(target,hint), Px(24));
        if (Enhance)
        {
            Segmented(g, "scale", Px(22), Px(58), Px(38), [T("화질 2배 개선", "Enhance 2×"), T("화질 4배 개선", "Enhance 4×")],
                _scale == 2 ? 0 : 1, label, i => { _scale = i == 0 ? 2 : 4; Invalidate(); }, Px(207));
            Segmented(g, "quality", Px(22), Px(104), Px(38), [T("기본", "Standard"), T("정밀", "Detailed")],
                _precise ? 1 : 0, label, i => { _precise = i == 1; Invalidate(); }, Px(207));
            Line(layer ? T("선택한 그림만 더 선명하게 만들어요.", "Makes only the selected picture sharper.") :
                T("편집 화면에서 보이는 크기와 위치는 그대로예요.", "Its size and position in the editor stay the same."), 158, TextMain);
            Line(region ? T("선택한 부분만 남기고 그 위에 그린 표시도 사진에 합쳐요.", "Keeps only the selected part and merges its markup.") :
                layer ? T("그림의 위치와 크기는 그대로예요.", "The picture keeps its position and size.") :
                mask ? T("가린 부분을 보호하기 위해 표시를 사진에 합쳐요.", "Markup is merged into the picture to keep hidden parts safe.") :
                T("복사하거나 저장하면 개선된 해상도가 유지돼요.", "Copies and saved files keep the higher resolution."), 180);
            Line(_precise ? T("사진의 털이나 머리카락 결을 살려요. 기본보다 10배쯤 오래 걸려요.", "Keeps fur and hair detail. Takes about 10 times longer.") :
                T("빠르고 글자가 있는 화면에 잘 맞아요. 작은 글자는 확인해 주세요.", "Fast and good for screens with text. Check small text."), 202);
        }
        else
        {
            Line(T("배경을 지우려면 처음 한 번만 필요한 파일을 받아요.", "Needs a one-time download before removing backgrounds."), 60, TextMain);
            Line(region ? T("선택한 부분만 남기고 그 위에 그린 표시도 사진에 합쳐요.", "Keeps only the selected part and merges its markup.") :
                layer ? T("선택한 그림의 배경만 지워요.", "Removes the background of the selected picture only.") :
                T("배경을 지운 사진은 PNG로 저장하면 투명도가 유지돼요.", "Save as PNG to keep the background transparent."), 83);
        }

        long bytes = Fits ? PhotoModels.DownloadBytes(_scale, _precise) : 0;
        if (!Fits)
            Line(_scale == 4 && CanvasSpec.Fits(width*2, height*2)
                ? T("이 사진에는 4배 개선을 적용할 수 없어요. 2배를 선택해 주세요.", "This picture is too large for 4×. Choose 2× instead.")
                : T("이미지가 너무 커요. 작은 영역을 선택해 다시 시도해 주세요.", "The image is too large. Try again with a smaller area."), PanelHeight-110, 0xFFFFBB92);
        else
        {
            Line(Enhance ? _precise ? "RealPLKSR" : "Real-ESR General" : "BiRefNet Lite", PanelHeight-116, 0xFFBEAEFF);
            Line(bytes > 0 ? T($"약 {Math.Ceiling(bytes/1000000d)}MB를 내려받아요. 사진은 이 PC에서만 처리해요.", $"Downloads about {Math.Ceiling(bytes/1000000d)} MB. Pictures are processed only on this PC.") :
                T("다운로드 없이 이 PC에서 처리해요.", "Runs on this PC with nothing to download."), PanelHeight-95);
        }
        g.FillRect(PanelBorder, 0, Px(PanelHeight-68), Width, 1);
        int bottom = PanelHeight-54;
        Button(g, "cancel", Box(194,bottom,82,36), T("취소", "Cancel"), label, Destroy);
        Button(g, "start", Box(284,bottom,156,36), bytes > 0 ? T("다운로드 후 적용", "Download and apply") : T("적용", "Apply"),
            label, Accept, primary: Fits, enabled: Fits);
    }
}

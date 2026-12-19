using LunaCapture.Graphics;
using LunaCapture.Interop;
using LunaCapture.Services;

namespace LunaCapture.Capture;

internal sealed unsafe partial class RegionOverlay
{
    // 실제 화면, 마우스 캡처, 사용자 단축키를 사용하지 않고 같은 메시지 처리 경로를 실행한다.
    RegionOverlay(GdiSurface surface, CaptureArea? previous, Action<OverlayResult?> done, string? repeatKey = null)
    {
        _originX = -surface.Width;
        _homeMonitor = new(0, 0, surface.Width, surface.Height);
        _windows = [];
        _onDone = done;
        _previous = previous;
        _repeatKey = repeatKey;
        _frozen = surface;
        LayoutModeButtons();
    }

    internal static void TestCapture()
    {
        static void Check(bool ok, string test)
        {
            if (!ok) throw new InvalidOperationException("영역 캡처 검사 실패 " + test);
        }
        var area = new RECT(30, 40, 130, 100);
        for (int x = -1; x <= 1; x++)
        for (int y = -1; y <= 1; y++)
        {
            var p = new POINT { X = 80 + 50 * x, Y = 70 + 30 * y };
            var edge = CaptureArea.HandleAt(area, p, 7);
            Check(edge == (x, y), "손잡이 위치");
            var r = CaptureArea.Adjust(area, edge, 7, 3, 300, 200);
            Check(r.Width == 100 + 7 * x && r.Height == 60 + 3 * y, "변과 모서리 크기 조절");
            Check(r.Left == (x < 0 || edge == default ? 37 : 30) &&
                r.Top == (y < 0 || edge == default ? 43 : 40), "반대쪽 고정");
        }
        Check(CaptureArea.Adjust(area, (-1, 1), 300, -300, 300, 200) is { Width: 2, Height: 2 }, "최소 크기");
        Check(CaptureArea.Move(area, -500, 800, 300, 200) is { Left: 0, Bottom: 200, Width: 100, Height: 60 }, "화면 경계");
        var start = new POINT { X = 130, Y = 40 };
        var end = new POINT { X = 30, Y = 100 };
        var moved = CaptureArea.Drag(ref start, ref end, new POINT { X = 40, Y = 125 }, true, 300, 200);
        Check(moved.Equals(new RECT(40, 65, 140, 125)), "역방향 드래그 중 Space 이동");
        Check(CaptureArea.Drag(ref start, ref end, new POINT { X = 20, Y = 190 }, false, 300, 200)
            .Equals(new RECT(20, 65, 140, 190)), "Space 해제 후 이어서 그리기");
        Check(CaptureArea.Move(area, 10, -10, 300, 200).Equals(new RECT(40, 30, 140, 90)), "10픽셀 이동");
        var desktop = new RECT(-820, 0, 0, 520);
        var previous = new CaptureArea(new RECT(-720, 200, -620, 280), desktop);
        Check(previous.Fits(desktop) && !previous.Fits(new RECT(0, 0, 820, 520)) &&
            !(previous with { Bounds = new RECT(-900, 0, -600, 50) }).Fits(desktop), "모니터 변경");
        var conflict = CaptureHotkey.NormalizeRepeat(CaptureHotkey.DefaultRepeat, CaptureHotkey.DefaultRepeat, CaptureHotkey.DefaultHistory);
        Check(conflict.IsValid && conflict != CaptureHotkey.DefaultRepeat && conflict != CaptureHotkey.DefaultHistory, "기존 단축키 우선");
        foreach (int seconds in new[] { 3, 5, 10 })
            Check(CaptureCountdown.ValidDelay(seconds) && CaptureCountdown.Remaining(seconds * 1000, 0) == seconds &&
                CaptureCountdown.Remaining(seconds * 1000, 999) == seconds &&
                CaptureCountdown.Remaining(seconds * 1000, 1000) == seconds - 1 &&
                CaptureCountdown.Remaining(seconds * 1000, seconds * 1000 + 90) == 0, "카운트다운");
        using var surface = new GdiSurface(820, 520);
        ((uint*)surface.Bits)[200 * 820 + 100] = 0xFF123456;
        var settings = AppSettings.Current;
        bool old = settings.AdjustCaptureArea, oldKeys = settings.ShowToolbarShortcuts;
        OverlayResult? result = null;
        int callbacks = 0;
        RegionOverlay Open()
        {
            callbacks = 0;
            result = null;
            return new RegionOverlay(surface, previous, value => { callbacks++; result = value; });
        }
        static void Drag(RegionOverlay w, int x, int y, int ex, int ey, bool shift = false)
        {
            w.WndProc(Win.WM_LBUTTONDOWN, 0, x | (y << 16));
            w.WndProc(Win.WM_MOUSEMOVE, 1, ex | (ey << 16));
            w.WndProc(Win.WM_LBUTTONUP, shift ? 4 : 0, ex | (ey << 16));
        }
        try
        {
            settings.AdjustCaptureArea = false;
            var w = Open();
            Drag(w, 200, 280, 100, 200);
            Check(callbacks == 1 && result?.Area == previous && result.Image is { Width: 100, Height: 80 } img &&
                img.Bgra[0] == 0x56, "기본 즉시 캡처와 잘라낸 픽셀");
            w = Open();
            Drag(w, 100, 200, 200, 280, true);
            Check(callbacks == 0 && w.Adjusting, "Shift로 조정 시작");
            Drag(w, 200, 280, 240, 320);
            Drag(w, 150, 240, 165, 260);
            w.WndProc(Win.WM_KEYDOWN, 0x27, 0);
            w.WndProc(Win.WM_KEYDOWN, Win.VK_RETURN, 0);
            Check(callbacks == 1 && result?.ScreenRect.Equals(new RECT(-704, 220, -564, 340)) == true, "조정 후 확정");
            settings.AdjustCaptureArea = true;
            w = Open();
            Drag(w, 100, 200, 200, 280);
            Check(w.Adjusting && callbacks == 0, "항상 조정");
            w.WndProc(Win.WM_KEYDOWN, Win.VK_ESCAPE, 0);
            Check(callbacks == 1 && result == null, "Esc 취소");
            w = Open();
            w.WndProc(Win.WM_KEYDOWN, 'R', 0);
            Check(w.Adjusting && w._selection is { Left: 100, Top: 200 }, "직전 영역 불러오기");
            w.SelectDelay(0);
            Check(callbacks == 0, "타이머 메뉴 취소");
            w.SelectDelay(5);
            Check(callbacks == 1 && result is { DelaySeconds: 5, Image: null } && result.Area == previous, "선택한 영역 지연 캡처");
            w = Open();
            w.SelectDelay(3);
            Check(result is { DelaySeconds: 3, Area: null, Image: null }, "지연 후 다시 선택");
            w = Open();
            w.PreviewRegion(SavedRegion.Create("반복", previous.Bounds, null, default));
            Drag(w, 200, 280, 220, 310);
            Check(w._selection is { Width: 120, Height: 110 } && w._preset is { Width: 100, Height: 80 }, "원래 저장 영역 보존");
            w.WndProc(Win.WM_KEYDOWN, Win.VK_ESCAPE, 0);
            Check(!w.Adjusting && callbacks == 0, "저장 영역 해제");
            w.WndProc(Win.WM_DISPLAYCHANGE, 0, 0);
            Check(callbacks == 1 && result == null, "모니터 구성 변경 시 캡처 취소");
            w = Open();
            w.WndProc(Win.WM_KEYDOWN, 9, 0);
            Drag(w, 90, 180, 330, 400);
            w.WndProc(Win.WM_KEYDOWN, Win.VK_RETURN, 0);
            Check(result is { Mode: CaptureMode.Record, Area: null, Image: null }, "녹화에서 사진 영역 유지");
            w = Open();
            w.WndProc(Win.WM_KEYDOWN, Win.VK_RETURN, 0);
            Check(result is { Area: null } && result.ScreenRect.Equals(desktop), "사진 전체 화면");
            foreach (float scale in new[] { 1f, 1.25f, 1.5f, 1.75f, 2f })
            {
                using var monitor = new GdiSurface((int)(820 * scale), (int)(520 * scale));
                settings.ShowToolbarShortcuts = false;
                var plain = new RegionOverlay(monitor, previous, _ => { }, "Ctrl+F8") { _scale = scale };
                plain.LayoutModeButtons();
                Check(plain.RepeatHint == null, "단축키 표시 끄기");
                plain._cursor = new POINT { X = plain._previousButton.Left, Y = plain._previousButton.Top };
                Check(plain.RepeatHint == "Ctrl+F8" && plain.CaptureHint().Contains("(R)"), "직전 영역에 마우스를 올려 단축키 확인");
                settings.ShowToolbarShortcuts = true;
                var overlay = new RegionOverlay(monitor, previous, _ => { }, "Ctrl+F8") { _scale = scale };
                Check(overlay.RepeatHint == "Ctrl+F8" && new RegionOverlay(monitor, previous, _ => { }).RepeatHint == null,
                    "사용자 지정과 등록 실패 시 단축키 안내");
                overlay.PreviewArea(area);
                Check(overlay.RepeatHint == null, "영역 조정 중 바로 캡처 안내 숨기기");
                Check(overlay._modeRects[0].Left > 0 && overlay._lastButton.Right <= monitor.Width &&
                    overlay._lastButton.Bottom <= monitor.Height && overlay._regionButton.Right < overlay._previousButton.Left &&
                    overlay._previousButton.Right < overlay._delayButton.Left && overlay._delayButton.Right < overlay._confirmButton.Left,
                    "툴바 배치");
                using var g = new Gfx(monitor.Dc);
                CaptureCountdown.Draw(g, scale, 10, true);
            }
        }
        finally { settings.AdjustCaptureArea = old; settings.ShowToolbarShortcuts = oldKeys; }
    }
}

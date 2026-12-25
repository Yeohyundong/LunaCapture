using LunaCapture.Capture;
using LunaCapture.Graphics;
using LunaCapture.Interop;

namespace LunaCapture;

internal sealed unsafe partial class TrayApp
{
    CaptureArea? _lastArea;
    CaptureCountdown? _countdown;
    bool CaptureBlocked => _busy || _finishingCapture || _recSetup != null || IsRecording || _applyingUpdate;

    void StartDelay(int seconds, CaptureArea? area = null)
    {
        if (CaptureBlocked || !CaptureCountdown.ValidDelay(seconds)) return;
        _busy = true;
        try
        {
            _toast?.Destroy();
            _countdown = new CaptureCountdown(seconds, area.HasValue, capture =>
            {
                _countdown = null;
                _busy = false;
                if (!capture || Handle == 0) return;
                if (area.HasValue) RepeatCapture(area);
                else StartCapture(CaptureMode.Image);
            });
        }
        catch (Exception ex)
        {
            _busy = false;
            Log.Error(ex);
            Notify(T("지연 캡처를 시작하지 못했어요", "Couldn't start the delayed capture"), T("다시 시도해 주세요.", "Please try again."), Win.NIIF_WARNING);
        }
    }

    void RepeatCapture(CaptureArea? requested = null)
    {
        if (CaptureBlocked) return;
        if ((requested ?? _lastArea) is not { Available: true } area)
        {
            _lastArea = null;
            Notify(T("다시 캡처할 영역이 없어요", "There is no area to capture again"), T($"먼저 {_captureShortcut} 키를 누르고 캡처할 영역을 드래그하세요.", $"Press {_captureShortcut} and drag an area to capture first."), Win.NIIF_INFO);
            return;
        }
        _busy = true;
        try
        {
            _toast?.Destroy();
            Dwmapi.DwmFlush();
            var r = area.Bounds;
            PixelImage image;
            using (var shot = GdiSurface.CaptureScreen(r.Left, r.Top, r.Width, r.Height))
                image = shot.Crop(new RECT(0, 0, r.Width, r.Height));
            var center = new POINT { X = r.Left + r.Width / 2, Y = r.Top + r.Height / 2 };
            _lastArea = area;
            OnRegionCaptured(image, CaptureFileName.AppName(User32.WindowFromPoint(center)));
        }
        catch (Exception ex)
        {
            _busy = false;
            Log.Error(ex);
            Notify(T("영역을 캡처하지 못했어요", "Couldn't capture the area"), T("화면에서 영역을 다시 선택해 주세요.", "Please select the area on the screen again."), Win.NIIF_WARNING);
        }
    }
}

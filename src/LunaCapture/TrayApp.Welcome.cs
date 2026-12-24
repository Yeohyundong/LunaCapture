using LunaCapture.Capture;
using LunaCapture.Interop;
using LunaCapture.Services;

namespace LunaCapture;

internal sealed partial class TrayApp
{
    WelcomeWindow? _welcome;

    /// <summary>처음 쓰는 사람에게 한 번만 안내를 보인다. 보였으면 true.</summary>
    bool WelcomeFirstRun()
    {
        if (Settings.WelcomeShown != false) return false;
        Settings.WelcomeShown = true;
        AppSettings.Save();
        OpenWelcome();
        return true;
    }

    void OpenWelcome()
    {
        if (_welcome != null) { User32.ForceForeground(_welcome.Handle); return; }
        _toast?.Destroy();
        _welcome = new WelcomeWindow(_hasCaptureKey ? _captureShortcut.ToString() : null,
            _hasHistoryKey ? _historyShortcut.ToString() : null, Settings.AutoCopyImage, Settings.AutoSaveImage,
            () => StartCapture(CaptureMode.Image), OpenHotkeySettings, () => _welcome = null);
    }
}

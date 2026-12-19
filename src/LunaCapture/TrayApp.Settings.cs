using LunaCapture.Editor;
using LunaCapture.Interop;
using LunaCapture.Services;

namespace LunaCapture;

internal sealed unsafe partial class TrayApp
{
    SettingsWindow? _settingsWindow;

    void OpenSettings(bool fromEditor)
    {
        if (_settingsWindow != null) { User32.ForceForeground(_settingsWindow.Handle); return; }
        if (_hotkeySettings != null) { User32.ForceForeground(_hotkeySettings.Handle); return; }
        POINT center;
        nint owner = Handle;
        if (fromEditor && _editor != null)
        {
            owner = _editor.Handle;
            RECT bounds;
            User32.GetWindowRect(owner, &bounds);
            center = new POINT { X = bounds.Left + bounds.Width / 2, Y = bounds.Top + bounds.Height / 2 };
        }
        else
        {
            User32.GetCursorPos(&center);
            var info = new MONITORINFO { cbSize = (uint)sizeof(MONITORINFO) };
            User32.GetMonitorInfoW(User32.MonitorFromPoint(center, Win.MONITOR_DEFAULTTONEAREST), &info);
            center = new POINT { X = info.rcWork.Left + info.rcWork.Width / 2, Y = info.rcWork.Top + info.rcWork.Height / 2 };
        }
        _settingsWindow = new SettingsWindow(owner, center, () => UpdateMenuText, OnSetting, () => _settingsWindow = null);
    }

    void OnSetting(SettingAction action)
    {
        switch (action)
        {
            case SettingAction.Hotkeys: OpenHotkeySettings(); break;
            case SettingAction.Takeover: SetTakeover(Settings.PrintScreenTakeover != true); break;
            case SettingAction.AutoUpdate: ToggleAutoUpdate(); break;
            case SettingAction.CheckUpdates: BeginUpdateCheck(true); break;
            case SettingAction.Notes: ShowUpdateNotes(); break;
            case SettingAction.Feedback: OpenFeedback(); break;
            case SettingAction.HistoryChanged:
                if (Settings.KeepHistory) _history?.Reload();
                else _history?.Destroy();
                _editor?.ReloadHistory();
                break;
            case SettingAction.Uninstall:
                if (Installer.IsRunningInstalled && LunaPopup.Confirm(_editor?.Handle ?? Handle,
                    "LunaCapture를 제거할까요?\n\n찍어 둔 캡처 파일과 설정은 지워지지 않아요.", "LunaCapture 제거", "제거", danger: true))
                {
                    if (_editor != null && !_editor.Close(allowDiscard: true)) return;
                    Installer.Uninstall();
                    Destroy();
                }
                break;
        }
    }
}

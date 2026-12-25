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
            case SettingAction.ToolbarChanged: _editor?.RefreshToolbar(); break;
            case SettingAction.LanguageChanged:
                _editor?.RefreshToolbar();
                if (_history != null) User32.InvalidateRect(_history.Handle, null, 0);
                break;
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
                if (!Installer.IsRunningInstalled) break;
                _toast?.Destroy();
                nint editor = _editor?.Handle ?? 0;
                if (IsUpdateBusy || IsRecording || _recSetup != null || _recBar != null ||
                    _updateCheck != null || _updateHelper != null || _applyingUpdate || NativeWindow.HasOtherWindows(Handle, editor))
                {
                    LunaPopup.Alert(editor, T("편집 이외에 열린 작업이나 업데이트를 마친 뒤 다시 시도해 주세요.", "Finish any other open work or update first, then try again."), T("LunaCapture 제거", "Uninstall LunaCapture"));
                    break;
                }
                if (UninstallFlow.Run(editor, () => _editor == null || _editor.Close())) Destroy();
                break;
        }
    }
}

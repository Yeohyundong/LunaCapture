using System.Diagnostics;
using LunaCapture.Interop;
using LunaCapture.Services;

namespace LunaCapture;

internal sealed unsafe partial class TrayApp
{
    const nuint UpdateTimer = 71;
    const uint NormalUpdateInterval = 10000, ActiveUpdateInterval = 500;
    const uint CmdCheckUpdate = 170, CmdAutoUpdate = 171, CmdFeedback = 172, CmdUpdateHistory = 173;
    Task<UpdateResult>? _updateCheck;
    PendingUpdate? _pendingUpdate;
    Process? _updateHelper;
    string? _helperReady;
    DateTimeOffset _helperStarted, _nextUpdateCheck = DateTimeOffset.MaxValue;
    UpdateChoice _updateChoice;
    uint _updateInterval = NormalUpdateInterval;
    bool _manualCheck, _menuOpen, _applyingUpdate;
    bool _finishingCapture, _finishingRecording;
    Editor.UpdateNotesWindow? _updateNotes;
    bool IsUpdateBusy => _busy || _finishingCapture || _finishingRecording;

    void StartUpdates(bool skip)
    {
        User32.SetTimer(Handle, UpdateTimer, _updateInterval, 0);
        _nextUpdateCheck = skip ? DateTimeOffset.UtcNow.AddDays(1) : DateTimeOffset.UtcNow;
        if (!skip && Settings.AutoUpdate && Installer.IsRunningInstalled) BeginUpdateCheck(false);
    }

    void BeginUpdateCheck(bool manual)
    {
        bool runningInstalled = Installer.IsRunningInstalled;
        if (!runningInstalled && !manual) return;
        var installedVersion = runningInstalled ? null : Installer.InstalledVersion;
        if (!runningInstalled && installedVersion == null)
        {
            Notify("업데이트할 설치본이 없어요", "LunaCapture를 한 번 설치하면 앱에서 바로 업데이트할 수 있어요.", Win.NIIF_INFO);
            return;
        }
        if (_updateHelper != null || _applyingUpdate)
        {
            if (manual) Notify("업데이트 적용 중", "잠시 후 다시 시작해요.", Win.NIIF_INFO);
            return;
        }
        if (_pendingUpdate != null)
        {
            if (manual) ShowUpdateNotes(_pendingUpdate);
            return;
        }
        bool checking = _updateCheck != null;
        if (manual)
        {
            _manualCheck = true;
            if (checking) Notify("업데이트 확인 중", "잠시만 기다려 주세요.", Win.NIIF_INFO);
        }
        if (!checking)
        {
            var current = Version.Parse(Installer.Version);
            var baseline = UpdateService.CheckBaseline(current, installedVersion);
            _updateCheck = Task.Run(() => UpdateService.CheckAsync(baseline));
        }
        RefreshUpdateTimer();
    }

    void UpdateTick()
    {
        if (_applyingUpdate) return;
        try { UpdateTickCore(); }
        finally { RefreshUpdateTimer(); }
    }

    void RefreshUpdateTimer()
    {
        if (Handle == 0 || _applyingUpdate) return;
        uint interval = _manualCheck || _updateChoice == UpdateChoice.Apply || _updateHelper != null
            ? ActiveUpdateInterval : NormalUpdateInterval;
        if (interval == _updateInterval) return;
        _updateInterval = interval;
        User32.SetTimer(Handle, UpdateTimer, interval, 0);
    }

    void UpdateTickCore()
    {
        if (_updateCheck is { IsCompleted: true } completed)
        {
            _updateCheck = null;
            var result = completed.GetAwaiter().GetResult();
            _nextUpdateCheck = DateTimeOffset.UtcNow.AddHours(result.Failed ? 1 : 24);
            _pendingUpdate = result.Update;
            if (_manualCheck && result.Update is { } manual)
                ShowUpdateNotes(manual);
            else if (_manualCheck || result.Update != null)
                Notify(result.Update == null ? "업데이트 확인" : "업데이트 준비 완료", result.Message, Win.NIIF_INFO,
                    result.Update is { } available ? () => ShowUpdateNotes(available) : null);
            _manualCheck = false;
        }
        if (_updateHelper != null && _updateHelper.HasExited)
        {
            UpdateApplyFailed();
        }
        if (_pendingUpdate == null)
        {
            if (Installer.IsRunningInstalled && Settings.AutoUpdate && DateTimeOffset.UtcNow >= _nextUpdateCheck)
                BeginUpdateCheck(false);
            return;
        }
        if (!UpdateService.HasApplyConsent(_updateChoice, Installer.IsRunningInstalled && Settings.AutoUpdate)) return;
        // Every application-owned window (including GIF trim/palettes/dialogs) blocks replacement.
        if (!CanRestartForUpdate()) return;
        if (_updateHelper == null)
        {
            try
            {
                (_updateHelper, _helperReady) = UpdateService.StartHelper(_pendingUpdate);
                _helperStarted = DateTimeOffset.UtcNow;
            }
            catch (Exception ex)
            {
                Log.Error(ex);
                UpdateApplyFailed();
            }
            return;
        }
        if (_helperReady != null && File.Exists(_helperReady))
        {
            _applyingUpdate = true;
            Destroy(); // helper waits for actual process exit; never force-closes an editor/recorder.
        }
        else if (DateTimeOffset.UtcNow - _helperStarted > TimeSpan.FromSeconds(40))
        {
            UpdateApplyFailed();
        }
    }

    bool CanRestartForUpdate() => UpdateService.CanApply(IsUpdateBusy, IsRecording,
        _recSetup != null || _recBar != null, NativeWindow.HasOtherWindows(Handle), _menuOpen);

    void UpdateApplyFailed()
    {
        CancelUpdateHelper();
        _pendingUpdate = null;
        _nextUpdateCheck = DateTimeOffset.UtcNow.AddHours(1);
        Notify("업데이트를 적용하지 못했어요", "현재 버전으로 계속 사용할 수 있어요.", Win.NIIF_INFO);
    }

    void CancelUpdateHelper()
    {
        _updateChoice = UpdateChoice.Automatic;
        if (_pendingUpdate != null && _updateHelper != null)
            try { File.WriteAllText(Path.Combine(_pendingUpdate.Directory, "cancel"), "cancel"); } catch (Exception ex) { Log.Error(ex); }
        _updateHelper?.Dispose(); _updateHelper = null; _helperReady = null;
    }

    Editor.FeedbackWindow? _feedback;
    void OpenFeedback()
    {
        if (_feedback != null) { User32.ForceForeground(_feedback.Handle); return; }
        _feedback = new Editor.FeedbackWindow(Handle, () => _feedback = null);
    }

    void ShowUpdateNotes(PendingUpdate? update = null)
    {
        if (update != null)
        {
            if (!ReferenceEquals(update, _pendingUpdate) || _updateHelper != null || _applyingUpdate) return;
            _updateChoice = UpdateChoice.Reviewing;
        }
        if (_updateNotes != null)
        {
            if (update == null || ReferenceEquals(_updateNotes.Update, update))
            {
                User32.ForceForeground(_updateNotes.Handle);
                return;
            }
            _updateNotes.Destroy();
        }
        _updateNotes = new Editor.UpdateNotesWindow(_editor?.Handle ?? Handle, update, () => _updateNotes = null, ApplyReviewedUpdate);
    }

    void ApplyReviewedUpdate(PendingUpdate update)
    {
        if (!ReferenceEquals(update, _pendingUpdate)) return;
        _updateChoice = UpdateChoice.Apply;
        if (!CanRestartForUpdate())
            Notify("업데이트 예약", "편집·녹화 등 열린 작업을 마치면 자동으로 다시 시작해요.", Win.NIIF_INFO);
        RefreshUpdateTimer();
        User32.PostMessageW(Handle, Win.WM_TIMER, (nint)UpdateTimer, 0);
    }

    void ToggleAutoUpdate()
    {
        Settings.AutoUpdate = !Settings.AutoUpdate;
        AppSettings.Save();
        if (!Settings.AutoUpdate) CancelUpdateHelper();
        else
        {
            if (_pendingUpdate == null) BeginUpdateCheck(false);
            else if (_updateChoice != UpdateChoice.Reviewing)
                User32.PostMessageW(Handle, Win.WM_TIMER, (nint)UpdateTimer, 0);
        }
    }

    void HandleEditorSetting(Editor.EditorSettingAction action)
    {
        switch (action)
        {
            case Editor.EditorSettingAction.CheckUpdates: BeginUpdateCheck(true); break;
            case Editor.EditorSettingAction.ToggleAutoUpdate: ToggleAutoUpdate(); break;
            case Editor.EditorSettingAction.Feedback: OpenFeedback(); break;
            case Editor.EditorSettingAction.ShortcutSettings: OpenHotkeySettings(); break;
        }
    }
}

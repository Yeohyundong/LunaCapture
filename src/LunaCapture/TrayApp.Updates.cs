using System.Diagnostics;
using LunaCapture.Interop;
using LunaCapture.Services;

namespace LunaCapture;

internal sealed unsafe partial class TrayApp
{
    const nuint UpdateTimer = 71;
    const uint NormalUpdateInterval = 10000, ActiveUpdateInterval = 500;
    const uint CmdCheckUpdate = 170, CmdFeedback = 172, CmdUpdateHistory = 173;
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
    bool IsUpdateBusy => _joining || _busy || _finishingCapture || _finishingRecording;

    int _updateFailures;
    string? _updateError;
    PendingUpdate? _repairSource;
    Editor.UpdateFailureWindow? _failureWindow;
    bool AutomaticChecks => Installer.IsRunningInstalled && Settings.AutoUpdate;
    string UpdateMenuText => StorePackage.IsPackaged ? T("스토어에서 업데이트 확인", "Check for updates in the Store") : _updateHelper != null ? T("업데이트 적용 중…", "Applying update…") :
        _updateCheck != null ? T("업데이트 확인 중…", "Checking for updates…") :
        _updateError != null ? T("업데이트 실패 · 다시 시도 / 복구", "Update failed · Try again or repair") :
        _pendingUpdate != null ? T($"업데이트 {_pendingUpdate.Version} · " +
            (UpdateService.HasApplyConsent(_updateChoice, AutomaticChecks) ? "작업 종료 대기" : "적용하기"), $"Update {_pendingUpdate.Version} · " + (UpdateService.HasApplyConsent(_updateChoice, AutomaticChecks) ? "waiting for open work" : "Apply")) :
        T("업데이트 확인", "Check for updates");

    void StartUpdates(bool skip)
    {
        if (StorePackage.IsPackaged) return; // Store가 업데이트한다.
        User32.SetTimer(Handle, UpdateTimer, _updateInterval, 0);
        _ = Task.Run(() => UpdateService.CleanCache(UpdateInstaller.CacheRoot));
        _nextUpdateCheck = skip ? DateTimeOffset.UtcNow.AddDays(1) : DateTimeOffset.UtcNow;
        if (!skip && Settings.AutoUpdate && Installer.IsRunningInstalled) BeginUpdateCheck(false);
    }

    void BeginUpdateCheck(bool manual)
    {
        if (StorePackage.IsPackaged)
        {
            if (manual && !StorePackage.OpenUpdates())
                Notify(T("스토어를 열지 못했어요", "Couldn't open the Store"), T("Microsoft Store의 라이브러리에서 업데이트를 확인해 주세요.", "Check for updates in your Microsoft Store library."), Win.NIIF_WARNING);
            return;
        }
        if (manual && _updateError != null) { ShowUpdateFailure(); return; }
        bool runningInstalled = Installer.IsRunningInstalled;
        if (!runningInstalled && !manual) return;
        var installedVersion = runningInstalled ? null : Installer.InstalledVersion;
        if (!runningInstalled && installedVersion == null)
        {
            Notify(T("업데이트할 설치본이 없어요", "There is no installed copy to update"), T("LunaCapture를 한 번 설치하면 앱에서 바로 업데이트할 수 있어요.", "Install LunaCapture once to update right from the app."), Win.NIIF_INFO);
            return;
        }
        if (_updateHelper != null || _applyingUpdate)
        {
            if (manual) Notify(T("업데이트 적용 중", "Applying the update"), T("잠시 후 다시 시작해요.", "The app restarts in a moment."), Win.NIIF_INFO);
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
            if (checking) Notify(T("업데이트 확인 중", "Checking for updates"), T("잠시만 기다려 주세요.", "One moment please."), Win.NIIF_INFO);
        }
        if (!checking)
        {
            var current = Version.Parse(Installer.Version);
            var baseline = UpdateService.CheckBaseline(current, installedVersion);
            _updateError = null;
            _repairSource = null;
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
            if (result.Failed)
            {
                ReportUpdateFailure(result.Message, _manualCheck);
                return;
            }
            if (result.Update == null) _updateFailures = 0;
            _nextUpdateCheck = DateTimeOffset.UtcNow + UpdateService.CheckInterval;
            _pendingUpdate = result.Update;
            if (_manualCheck && result.Update is { } manual)
                ShowUpdateNotes(manual);
            else if (_manualCheck || result.Update != null)
                Notify(result.Update == null ? T("업데이트 확인", "Check for updates") : T("업데이트 준비 완료", "Update ready"), result.Message, Win.NIIF_INFO,
                    result.Update is { } available ? () => ShowUpdateNotes(available) : null, T("변경 내역 보기", "See what's new"));
            _manualCheck = false;
        }
        if (_updateHelper != null && _updateHelper.HasExited)
        {
            ReportUpdateFailure(_updateHelper.ExitCode switch
            {
                3 => T("다른 설치 또는 업데이트가 진행 중이에요.", "Another install or update is in progress."),
                4 => T("설치본 버전이 변경됐어요. 다시 확인하세요.", "The installed version changed. Please check again."),
                5 => T("업데이트 파일에 접근할 권한이 없어요.", "No permission to access the update files."),
                _ => T("업데이트 도우미가 실행 파일이나 설치 경로를 확인하지 못했어요.", "Couldn't verify the app file or install path.")
            }, _updateChoice == UpdateChoice.Apply);
            return;
        }
        if (_pendingUpdate == null)
        {
            if (_updateCheck == null && _failureWindow == null && AutomaticChecks && DateTimeOffset.UtcNow >= _nextUpdateCheck)
                BeginUpdateCheck(false);
            return;
        }
        if (!UpdateService.HasApplyConsent(_updateChoice, AutomaticChecks)) return;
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
                ReportUpdateFailure(UpdateService.Explain(ex), _updateChoice == UpdateChoice.Apply);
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
            ReportUpdateFailure(T("업데이트 도우미가 응답하지 않아요.", "The update helper isn't responding."), _updateChoice == UpdateChoice.Apply);
        }
    }

    bool CanRestartForUpdate() => UpdateService.CanApply(IsUpdateBusy, IsRecording,
        _recSetup != null || _recBar != null, NativeWindow.HasOtherWindows(Handle), _menuOpen);

    internal void ReportRollback()
    {
        _updateError = T("새 버전 교체 또는 시작에 실패해 이전 버전으로 돌아왔어요.", "The new version didn't start, so the previous one is back.");
        Notify(T("업데이트 복구 완료", "Update rolled back"), _updateError, Win.NIIF_WARNING, ShowUpdateFailure, T("자세히 보기", "See details"));
    }

    void ReportUpdateFailure(string reason, bool manual)
    {
        _manualCheck = false;
        _updateError = reason;
        _repairSource = _pendingUpdate;
        CancelUpdateHelper();
        _pendingUpdate = null;
        var delay = UpdateService.RetryDelay(++_updateFailures);
        _nextUpdateCheck = DateTimeOffset.UtcNow + delay;
        Log.Info($"업데이트 실패 ({_updateFailures}) {reason}");
        if (manual && !IsUpdateBusy && !IsRecording && !_menuOpen) ShowUpdateFailure();
        else if (manual || _updateFailures <= 3)
            Notify(T("업데이트 실패", "Update failed"), reason + (AutomaticChecks ? T($" {delay.TotalMinutes:0}분 뒤 재시도해요.", $" Trying again in {delay.TotalMinutes:0} minutes.") : ""),
                Win.NIIF_WARNING, ShowUpdateFailure, T("복구 방법 보기", "See how to repair"));
    }

    void ShowUpdateFailure()
    {
        if (_updateError == null) return;
        if (_failureWindow != null) { User32.ForceForeground(_failureWindow.Handle); return; }
        _failureWindow = new Editor.UpdateFailureWindow(_editor?.Handle ?? Handle, _updateError, _repairSource?.Version,
            () => _failureWindow = null,
            () => { _updateError = null; BeginUpdateCheck(true); }, RepairUpdate);
    }

    void RepairUpdate()
    {
        // A fresh installer can use the normal safe-close handshake even if the helper cannot start.
        if (_repairSource is { } update)
        {
            try
            {
                using var file = File.OpenRead(update.Exe);
                if (Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(file)) == update.Sha256 &&
                    UpdateInstaller.CanReplaceInstalled(Installer.InstalledVersion, Version.Parse(update.Version)))
                {
                    using var setup = Process.Start(new ProcessStartInfo(update.Exe) { UseShellExecute = false, WorkingDirectory = update.Directory });
                    if (setup != null) return;
                }
            }
            catch (Exception ex) { Log.Error(ex); }
        }
        try
        {
            Process.Start(new ProcessStartInfo(ReleaseChannel.WebUrl + "/releases/latest/download/LunaCapture.exe")
                { UseShellExecute = true })?.Dispose();
        }
        catch (Exception ex)
        {
            Log.Error(ex);
            Notify(T("복구 파일을 열지 못했어요", "Couldn't open the repair file"), T("GitHub의 LunaCapture 최신 릴리스에서 설치 파일을 받아 주세요.", "Download the installer from the latest LunaCapture release on GitHub."), Win.NIIF_WARNING);
        }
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
            Notify(T("업데이트 예약", "Update scheduled"), T("편집·녹화 등 열린 작업을 마치면 자동으로 다시 시작해요.", "The app restarts by itself when open work such as editing or recording is finished."), Win.NIIF_INFO);
        RefreshUpdateTimer();
        User32.PostMessageW(Handle, Win.WM_TIMER, (nint)UpdateTimer, 0);
    }

    void ToggleAutoUpdate()
    {
        Settings.AutoUpdate = !Settings.AutoUpdate;
        AppSettings.Save();
        if (!Settings.AutoUpdate)
        {
            bool started = _updateHelper != null;
            CancelUpdateHelper();
            // Don't reuse ready/cancel files from a previously started helper.
            if (started) _pendingUpdate = null;
        }
        else
        {
            if (_pendingUpdate == null) BeginUpdateCheck(false);
            else if (_updateChoice != UpdateChoice.Reviewing)
                User32.PostMessageW(Handle, Win.WM_TIMER, (nint)UpdateTimer, 0);
        }
    }

}

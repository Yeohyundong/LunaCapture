using LunaCapture.Capture;
using LunaCapture.Editor;
using LunaCapture.Graphics;
using LunaCapture.Interop;
using LunaCapture.Services;

namespace LunaCapture;

/// <summary>
/// 보이지 않는 메인 창. 트레이 아이콘, 전역 단축키, 캡처 흐름을 관리한다.
/// </summary>
internal sealed unsafe partial class TrayApp : NativeWindow
{
    const uint TrayCallback = Win.WM_APP + 1;
    const int HotkeyCapture = 1;

    const uint CmdRegion = 100, CmdRepeat = 101, CmdRecord = 103,
        CmdOpenImageFolder = 110, CmdOpenVideoFolder = 111,
        CmdSettings = 120, CmdHistory = 150, CmdOpenEditor = 151, CmdOpenFile = 152, CmdNewCanvas = 153, CmdJoinFiles = 154, CmdWelcome = 158, CmdExit = 199;

    static AppSettings Settings => AppSettings.Current;
    static string SaveFolder => Settings.ImageFolderOrDefault;
    static string VideoFolder => Settings.VideoFolderOrDefault;

    readonly uint _taskbarCreatedMsg;
    nint _icon;
    bool _busy;
    EditorWindow? _editor;
    LunaPopup? _toast;

    public TrayApp(bool skipUpdate = false)
    {
        _taskbarCreatedMsg = User32.RegisterWindowMessageW("TaskbarCreated");
        CreateHandle(Win.WS_EX_TOOLWINDOW, Win.WS_POPUP, 0, 0, 0, 0, "LunaCapture");
        _icon = AppIcon.Load(User32.GetSystemMetrics(49 /* SM_CXSMICON */));
        (_captureShortcut, _historyShortcut) = CaptureHotkey.Normalize(Settings.CaptureShortcut, Settings.HistoryShortcut);
        _repeatShortcut = CaptureHotkey.NormalizeRepeat(Settings.RepeatShortcut, _captureShortcut, _historyShortcut);
        AddTrayIcon();

        RegisterCaptureKey();
        StartUpdates(skipUpdate);
        RunHistoryCleanup();
        User32.SetTimer(Handle, HistoryTimer, 3600000, 0);
    }

    protected override nint WndProc(uint msg, nint wParam, nint lParam)
    {
        if (msg == _taskbarCreatedMsg)
        {
            AddTrayIcon(); // 탐색기가 재시작되면 아이콘을 다시 등록
            return 0;
        }

        switch (msg)
        {
            case Installer.SafeUpdateClose:
                if (!UpdateService.CanApply(IsUpdateBusy, IsRecording, _recSetup != null || _recBar != null, NativeWindow.HasOtherWindows(Handle), _menuOpen)) return 0;
                User32.PostMessageW(Handle, Win.WM_CLOSE, 0, 0);
                return 1;
            case Win.WM_HOTKEY:
            case MsgHookHotkey:
                if (!_joining && !LunaPopup.ModalOpen) DispatchHotkey(wParam, lParam);
                return 0;

            case Win.WM_DISPLAYCHANGE:
                _lastArea = null;
                _countdown?.Cancel();
                return 0;
            case Win.WM_TIMER:
                if (UninstallFlow.Active) return 0;
                if (wParam == (nint)HistoryTimer) { RunHistoryCleanup(); return 0; }
                if (wParam == (nint)UpdateTimer) { UpdateTick(); return 0; }
                if (wParam == (nint)RetryKeyTimer) RetryCaptureKey();
                return 0;

            case TrayCallback:
                if (_joining || LunaPopup.ModalOpen) return 0;
                switch ((uint)Win.LoWord(lParam))
                {
                    case Win.NIN_SELECT:
                    case Win.NIN_KEYSELECT:
                        OnCaptureKey();
                        break;
                    case Win.WM_CONTEXTMENU:
                        ShowMenu();
                        break;
                }
                return 0;

            case Win.WM_DESTROY:
                ClosePins();
                _toast?.Destroy();
                _countdown?.Destroy();
                _settingsWindow?.Destroy();
                _hotkeySettings?.Destroy();
                _prompt?.Destroy();
                _welcome?.Destroy();
                try { _editor?.Close(); } catch (Exception ex) { Log.Error(ex); }
                // Explicit Exit/uninstall must stay closed, even when a helper is waiting.
                if (!_applyingUpdate) CancelUpdateHelper();
                User32.UnregisterHotKey(Handle, HotkeyCapture);
                User32.UnregisterHotKey(Handle, HotkeyHistory);
                User32.UnregisterHotKey(Handle, HotkeyRepeat);
                User32.KillTimer(Handle, RetryKeyTimer);
                PrintScreenHook.Uninstall();
                ShutdownRecording();
                User32.KillTimer(Handle, UpdateTimer);
                User32.KillTimer(Handle, HistoryTimer);
                RemoveTrayIcon();
                User32.PostQuitMessage(0);
                return 0;
        }
        return base.WndProc(msg, wParam, lParam);
    }

    void OnCaptureKey()
    {
        if (_recBar != null) { _recBar.Stop(); return; } // 녹화 중 → 정지
        StartCapture(CaptureMode.Image);
    }

    void StartCapture(CaptureMode mode)
    {
        if (CaptureBlocked) return;
        _welcome?.Destroy();
        _busy = true;
        try
        {
            RegionOverlay.Start(mode, OnOverlayDone, _lastArea, _hasRepeatKey ? _repeatShortcut.ToString() : null);
        }
        catch (Exception ex)
        {
            _busy = false;
            Log.Error(ex);
            Notify(T("캡처 실패", "Capture failed"), ex.Message, Win.NIIF_WARNING);
        }
    }

    void OnOverlayDone(OverlayResult? result)
    {
        if (result is { DelaySeconds: > 0 })
        {
            _busy = false;
            StartDelay(result.DelaySeconds, result.Area);
            return;
        }
        switch (result?.Mode)
        {
            case CaptureMode.Image:
                if (result.Area.HasValue) _lastArea = result.Area;
                OnRegionCaptured(result.Image, result.AppName);
                break;
            case CaptureMode.Record:
                OpenRecordSetup(result.ScreenRect, result.AppName, result.AudioApps);
                break;
            default:
                _busy = false;
                MemoryTrimmer.Trim();
                break;
        }
    }

    void OnRegionCaptured(PixelImage? image, string? appName)
    {
        _finishingCapture = true;
        try { OnRegionCapturedCore(image, appName); } finally { _finishingCapture = false; }
    }

    void OnRegionCapturedCore(PixelImage? image, string? appName)
    {
        _busy = false;
        if (image == null)
        {
            MemoryTrimmer.Trim();
            return;
        }

        // 이전 편집본이 새 캡처의 클립보드를 덮지 않도록 먼저 마친다.
        bool open = Settings.ShouldOpenEditor;
        bool ready = !open || _editor == null || _editor.Close();
        var output = new PhotoOutput(CaptureFileName.Create(appName, DateTime.Now, "png"));
        var result = output.Write(image, image, [], AutoCopy, skipCopy: !ready);
        if (result.Recorded)
        {
            _history?.Reload();
            _editor?.ReloadHistory();
        }

        // 사용할 수 있는 결과가 없다면 편집 창에서 직접 저장할 기회를 준다.
        if (ready && (open || result.RequiresAttention))
        {
            try
            {
                var doc = MakeDocument(image, [], output, pendingCapture: result.RequiresAttention && result.Path == null && !result.Recorded);
                if (OpenEditor(doc, result.Status)) return;
            }
            catch (Exception ex) { Log.Error(ex); }
        }

        string info = !ready && !result.HasOutput ? T("이전 편집을 유지했어요.", "Your previous edit was kept.") : $"{result.Status} ({image.Width}×{image.Height})";
        if (!ready && !result.HasOutput && result.Error != null) info += "\n" + result.Error;
        if (!ready && Settings.AutoCopyImage) info += T("\n기존 클립보드를 유지했어요.", "\nThe clipboard was left as it was.");
        if (result.Path != null) info += $"\n{Path.GetFileName(result.Path)}";
        else if (!result.HasOutput) info += T("\n캡처를 보관하지 못했어요. 기존 편집을 마친 뒤 다시 캡처해 주세요.", "\nThis capture couldn't be stored. Finish your current edit and capture again.");
        Notify(result.HasOutput ? T("캡처 완료", "Captured") : T("캡처를 보관하지 못했어요", "Couldn't store the capture"), info,
            result.Error == null && result.HasOutput ? Win.NIIF_INFO : Win.NIIF_WARNING,
            result.Path is { } path ? () => OpenInExplorer(path) : null, T("폴더 열기", "Open folder"));
        MemoryTrimmer.Trim();
    }

    bool AutoCopy(PixelImage image) => ClipboardService.SetImage(Handle, image, preserveObjects: true);

    EditorDocument MakeBlankCanvas(PixelImage image) =>
        MakeDocument(image, [], new PhotoOutput(), blankCanvas: true);

    EditorDocument MakeDocument(PixelImage original, List<Annotation> items, PhotoOutput output,
        string? openedFileName = null, bool pendingCapture = false, bool blankCanvas = false)
    {
        var recorded = original;
        // 빈 캔버스는 따로 남길 원본이 없다.
        var first = blankCanvas ? null : original;
        EditorDocument doc = null!;
        return doc = new EditorDocument
        {
            Original = original,
            Items = items,
            HistoryId = output.HistoryId,
            OpenedFileName = openedFileName,
            SuggestedFileName = output.SuggestedName,
            PendingCapture = pendingCapture,
            BlankCanvas = blankCanvas,
            AutomaticPath = output.SavedPath,
            Save = (edited, newOriginal, finalItems, skipCopy) =>
            {
                var result = output.Write(edited, newOriginal, finalItems, AutoCopy,
                    originalChanged: !ReferenceEquals(newOriginal, recorded), skipCopy: skipCopy, first: first);
                if (result.Recorded) recorded = newOriginal;
                doc.HistoryId = output.HistoryId;
                if (result.Recorded) _history?.Reload();
                if (result.Error == null) return;
                if (result.RequiresAttention)
                    throw new IOException(result.Status);
                Notify(T("편집 결과 확인", "Check your edited image"), result.Status, Win.NIIF_WARNING);
            },
        };
    }

    /// <summary>편집 창을 연다. 캡처 기록이 켜져 있으면 오른쪽에 기록 패널이 붙는다.</summary>
    bool OpenEditor(EditorDocument doc, string status)
    {
        if (_editor != null && !_editor.Close()) return false;
        _editor = new EditorWindow(doc, status, () => { _editor = null; MemoryTrimmer.Trim(); },
            OpenEntryAsDocument, () => OpenSettings(fromEditor: true), PickImageDocument)
        {
            NewCanvasDocument = MakeBlankCanvas,
            Pin = PinPhoto,
            JoinFiles = () => JoinImages(null),
            HistoryDeleted = () => _history?.Reload(),
            RepeatKey = () => _hasRepeatKey && _lastArea is { Available: true } ? _repeatShortcut.ToString() : null
        };
        return true;
    }

    /// <summary>기록 항목 → 편집기 문서 (원본 + 그려 둔 주석).</summary>
    EditorDocument? OpenEntryAsDocument(HistoryEntry e)
    {
        var original = HistoryStore.LoadOriginal(e.Id);
        return original == null ? null : MakeDocument(original, HistoryStore.LoadItems(e), new PhotoOutput(savedPath: e.FilePath, historyId: e.Id, editedVersion: e.EditedFrom != null));
    }

    void ShowMenu()
    {
        _menuOpen = true;
        try { ShowMenuCore(); } finally { _menuOpen = false; }
    }

    void ShowMenuCore()
    {
        nint menu = User32.CreatePopupMenu();
        User32.AppendMenuW(menu, Win.MF_STRING | 0x1 /* MF_GRAYED */, 0, $"LunaCapture {Installer.Version}");
        User32.AppendMenuW(menu, Win.MF_SEPARATOR, 0, null);
        if (IsRecording)
        {
            User32.AppendMenuW(menu, Win.MF_STRING, CmdRecord, T($"녹화 정지\t{_captureShortcut}", $"Stop recording\t{_captureShortcut}"));
        }
        else
        {
            User32.AppendMenuW(menu, Win.MF_STRING, CmdRegion, T($"사진 캡처\t{_captureShortcut}", $"Capture\t{_captureShortcut}"));
            string repeat = _hasRepeatKey ? T($"직전 영역 다시 캡처\t{_repeatShortcut}", $"Capture last area again\t{_repeatShortcut}") : T("직전 영역 다시 캡처", "Capture last area again");
            User32.AppendMenuW(menu, _lastArea is { Available: true } ? Win.MF_STRING : 1u, CmdRepeat, repeat);
            nint delay = CaptureCountdown.CreateMenu();
            if (delay != 0 && User32.AppendMenuW(menu, 0x10 /* MF_POPUP */, (nuint)delay, T("지연 캡처", "Delayed capture")) == 0)
                User32.DestroyMenu(delay);
            User32.AppendMenuW(menu, Win.MF_STRING, CmdRecord, T($"녹화 (GIF, 동영상)\t{_captureShortcut} → Tab", $"Record (GIF, video)\t{_captureShortcut} → Tab"));
        }
        AppendPins(menu);
        User32.AppendMenuW(menu, Win.MF_STRING, CmdHistory, T($"캡처 기록\t{_historyShortcut}", $"History\t{_historyShortcut}"));
        User32.AppendMenuW(menu, Win.MF_STRING, CmdOpenEditor, T("편집 창 열기", "Open editor"));
        User32.AppendMenuW(menu, Win.MF_STRING, CmdNewCanvas, T("새 캔버스…", "New canvas…"));
        User32.AppendMenuW(menu, Win.MF_STRING, CmdOpenFile, T("이미지 파일 열기…", "Open image file…"));
        User32.AppendMenuW(menu, Win.MF_STRING, CmdJoinFiles, T("이미지 이어 붙이기…", "Join images…"));
        User32.AppendMenuW(menu, Win.MF_SEPARATOR, 0, null);
        User32.AppendMenuW(menu, Win.MF_STRING, CmdOpenImageFolder, T("이미지와 GIF 폴더 열기", "Open image and GIF folder"));
        User32.AppendMenuW(menu, Win.MF_STRING, CmdOpenVideoFolder, T("동영상 폴더 열기", "Open video folder"));

        User32.AppendMenuW(menu, Win.MF_STRING, CmdCheckUpdate, UpdateMenuText);
        User32.AppendMenuW(menu, Win.MF_STRING, CmdUpdateHistory, T("업데이트 내역", "Release notes"));
        User32.AppendMenuW(menu, Win.MF_STRING, CmdWelcome, T("사용 안내", "How to use"));
        User32.AppendMenuW(menu, Win.MF_STRING, CmdFeedback, T("이거 고쳐주세요! ✉", "Please fix this! ✉"));
        User32.AppendMenuW(menu, Win.MF_STRING, CmdSettings, T("설정", "Settings"));

        User32.AppendMenuW(menu, Win.MF_SEPARATOR, 0, null);
        User32.AppendMenuW(menu, Win.MF_STRING, CmdExit, T("종료", "Quit"));

        POINT pt;
        User32.GetCursorPos(&pt);
        User32.SetForegroundWindow(Handle); // 없으면 메뉴 밖 클릭 시 메뉴가 안 닫힘
        uint cmd = (uint)LunaMenu.Track(menu, pt.X, pt.Y, Handle);
        User32.PostMessageW(Handle, Win.WM_NULL, 0, 0);
        User32.DestroyMenu(menu);

        switch (cmd)
        {
            case CmdCheckUpdate: BeginUpdateCheck(true); break;
            case CmdUpdateHistory: ShowUpdateNotes(); break;
            case CmdFeedback: OpenFeedback(); break;
            case CmdWelcome: OpenWelcome(); break;
            case CmdSettings: OpenSettings(fromEditor: false); break;
            case CmdRegion: StartCapture(CaptureMode.Image); break;
            case CmdRepeat: RepeatCapture(); break;
            case 3 or 5 or 10: StartDelay((int)cmd); break;
            case CmdRecord: if (IsRecording) _recBar?.Stop(); else StartCapture(CaptureMode.Record); break;
            case CmdOpenImageFolder: OpenFolder(SaveFolder); break;
            case CmdOpenVideoFolder: OpenFolder(VideoFolder); break;
            case CmdRestorePins: RestorePins(); break;
            case CmdClosePins: ClosePins(); break;
            case CmdGatherPins: GatherPins(); break;
            case CmdHistory: OpenHistory(); break;
            case CmdOpenEditor: OpenEditorFromTray(); break;
            case CmdNewCanvas:
                if (_editor != null) { _editor.BringToFront(); _editor.OpenCanvas(create: true); }
                else if (CanvasDialog.Show(Handle, null, true) is { } spec && _editor == null)
                {
                    try { OpenEditor(MakeBlankCanvas(spec.Build(null)), EditorWindow.BlankCanvasStatus); }
                    catch (OutOfMemoryException) { LunaPopup.Alert(Handle, CanvasDialog.MemoryError, T("새 캔버스", "New canvas")); }
                }
                break;
            case CmdOpenFile: OpenImageFromTray(); break;
            case CmdJoinFiles: JoinImages(null); break;
            case CmdExit: if (_editor == null || _editor.Close(allowDiscard: true)) Destroy(); break;
        }
    }

    static void OpenFolder(string folder)
    {
        Directory.CreateDirectory(folder);
        Shell32.ShellExecuteW(0, "open", folder, null, null, Win.SW_SHOW);
    }


    static void OpenInExplorer(string file) =>
        Shell32.ShellExecuteW(0, "open", "explorer.exe", $"/select,\"{file}\"", null, Win.SW_SHOW);

    void AddTrayIcon()
    {
        var nid = NewIconData();
        nid.uFlags = Win.NIF_MESSAGE | Win.NIF_ICON | Win.NIF_TIP | Win.NIF_SHOWTIP;
        nid.uCallbackMessage = TrayCallback;
        nid.hIcon = _icon;
        Copy($"LunaCapture {Installer.Version}  ({_captureShortcut})", nid.szTip, 128);
        Shell32.Shell_NotifyIconW(Win.NIM_ADD, &nid);

        nid.uVersion = Win.NOTIFYICON_VERSION_4;
        Shell32.Shell_NotifyIconW(Win.NIM_SETVERSION, &nid);
    }

    void RemoveTrayIcon()
    {
        var nid = NewIconData();
        Shell32.Shell_NotifyIconW(Win.NIM_DELETE, &nid);
    }

    void Notify(string title, string text, uint kind, Action? onClick = null, string? link = null)
    {
        _toast?.Destroy();
        _toast = LunaPopup.Toast(title, text, kind == Win.NIIF_WARNING, onClick, link);
    }

    NOTIFYICONDATAW NewIconData() => new()
    {
        cbSize = (uint)sizeof(NOTIFYICONDATAW),
        hWnd = Handle,
        uID = 1,
    };

    static void Copy(string s, char* dst, int capacity)
    {
        int n = Math.Min(s.Length, capacity - 1);
        for (int i = 0; i < n; i++) dst[i] = s[i];
        dst[n] = '\0';
    }
}

using LunaCapture.Capture;
using LunaCapture.Editor;
using LunaCapture.Interop;
using LunaCapture.Services;

namespace LunaCapture;

internal sealed partial class TrayApp
{
    const uint MsgHookHotkey = Win.WM_APP + 2;
    const nuint RetryKeyTimer = 1;
    const int HotkeyHistory = 2, HotkeyRepeat = 3;

    CaptureHotkey _captureShortcut = CaptureHotkey.DefaultCapture;
    CaptureHotkey _historyShortcut = CaptureHotkey.DefaultHistory;
    CaptureHotkey _repeatShortcut = CaptureHotkey.DefaultRepeat;
    bool _hasCaptureKey, _hasHistoryKey, _hasRepeatKey;
    bool _captureHooked, _historyHooked, _repeatHooked;
    TakeoverPrompt? _prompt;
    HotkeySettingsWindow? _hotkeySettings;

    void RegisterCaptureKey()
    {
        BindHotkeys(_captureShortcut, _historyShortcut, _repeatShortcut);
        if (_captureShortcut == CaptureHotkey.DefaultCapture && !_hasCaptureKey && Settings.PrintScreenTakeover == null)
        {
            string? owner = SnippingToolOwnsPrintScreen() ? T("윈도우 캡처 도구", "Windows Snipping Tool") : PrintScreenHook.GuessOwner();
            _prompt = new TakeoverPrompt(owner, takeOver =>
            {
                _prompt = null;
                SetTakeover(takeOver);
                WelcomeFirstRun();
            });
        }
        else if (!WelcomeFirstRun())
        {
            string status = _hasCaptureKey ? T($"{_captureShortcut}로 캡처하고 Tab으로 녹화로 전환해요.", $"Press {_captureShortcut} to capture and Tab to switch to recording.") :
                T($"‘{_captureShortcut}’을 사용할 수 없어요. 트레이 → 설정에서 단축키를 바꿔 보세요.", $"“{_captureShortcut}” isn't available. Change the shortcut in tray → Settings.");
            if (!_hasHistoryKey && _hasCaptureKey)
                status = T($"‘{_historyShortcut}’은 사용 중이에요. 기록은 트레이에서 열 수 있어요.", $"“{_historyShortcut}” is already in use. You can open History from the tray.");
            if (!_hasRepeatKey && _hasHistoryKey && _hasCaptureKey)
                status = T($"‘{_repeatShortcut}’을 사용할 수 없어요. 직전 영역은 트레이에서 다시 캡처할 수 있어요.", $"“{_repeatShortcut}” isn't available. You can capture the last area again from the tray.");
            Notify(T("LunaCapture 실행 중", "LunaCapture is running"), status, _hasCaptureKey && _hasHistoryKey && _hasRepeatKey ? Win.NIIF_INFO : Win.NIIF_WARNING);
        }
    }

    void BindHotkeys(CaptureHotkey capture, CaptureHotkey history, CaptureHotkey repeat, bool retry = false)
    {
        if (!retry)
        {
            User32.UnregisterHotKey(Handle, HotkeyCapture);
            User32.UnregisterHotKey(Handle, HotkeyHistory);
            User32.UnregisterHotKey(Handle, HotkeyRepeat);
        }
        bool prefer = Settings.PrintScreenTakeover == true;
        bool snipping = (capture == CaptureHotkey.DefaultCapture || history == CaptureHotkey.DefaultCapture || repeat == CaptureHotkey.DefaultCapture) &&
            SnippingToolOwnsPrintScreen();
        (bool Registered, bool Hook) captureMode = retry && _hasCaptureKey ? (!_captureHooked, _captureHooked) : Bind(HotkeyCapture, capture);
        (bool Registered, bool Hook) historyMode = retry && _hasHistoryKey ? (!_historyHooked, _historyHooked) : Bind(HotkeyHistory, history);
        (bool Registered, bool Hook) repeatMode = retry && _hasRepeatKey ? (!_repeatHooked, _repeatHooked) : Bind(HotkeyRepeat, repeat);
        bool hook = PrintScreenHook.Configure(Handle, MsgHookHotkey,
            captureMode.Hook ? capture : null, historyMode.Hook ? history : null, repeatMode.Hook ? repeat : null);
        _captureHooked = hook && captureMode.Hook;
        _historyHooked = hook && historyMode.Hook;
        _hasCaptureKey = captureMode.Registered || _captureHooked;
        _hasHistoryKey = historyMode.Registered || _historyHooked;
        _repeatHooked = hook && repeatMode.Hook;
        _hasRepeatKey = repeatMode.Registered || _repeatHooked;
        if (_hasCaptureKey && _hasHistoryKey && _hasRepeatKey) User32.KillTimer(Handle, RetryKeyTimer);
        else User32.SetTimer(Handle, RetryKeyTimer, 10000, 0);

        (bool Registered, bool Hook) Bind(int id, CaptureHotkey key)
        {
            if (key.IsWindowsSnip) return (false, true);
            if (key == CaptureHotkey.DefaultCapture && snipping) return (false, prefer);
            if (User32.RegisterHotKey(Handle, id, key.Modifiers | Win.MOD_NOREPEAT, key.Key) != 0)
                return (true, false);
            return (false, prefer && key.CanPreferPrintScreen);
        }
    }

    string? ApplyHotkeys(CaptureHotkey capture, CaptureHotkey history, CaptureHotkey repeat, bool preferPrintScreen)
    {
        if (!capture.IsValid || !history.IsValid || !repeat.IsValid) return T("유효한 단축키를 선택해 주세요.", "Choose a valid shortcut.");
        if (capture == history || capture == repeat || history == repeat) return T("각 기능에 서로 다른 단축키를 지정해 주세요.", "Choose a different shortcut for each action.");
        var previousPreference = Settings.PrintScreenTakeover;
        Settings.PrintScreenTakeover = preferPrintScreen;
        BindHotkeys(capture, history, repeat);
        bool enablingPreference = preferPrintScreen && previousPreference != true;
        CaptureHotkey? failed = !_hasCaptureKey && (capture != _captureShortcut || (enablingPreference && capture.CanPreferPrintScreen)) ? capture
            : !_hasHistoryKey && (history != _historyShortcut || (enablingPreference && history.CanPreferPrintScreen)) ? history
            : !_hasRepeatKey && (repeat != _repeatShortcut || (enablingPreference && repeat.CanPreferPrintScreen)) ? repeat : null;
        if (failed is { } conflict)
        {
            Settings.PrintScreenTakeover = previousPreference;
            BindHotkeys(_captureShortcut, _historyShortcut, _repeatShortcut);
            return conflict == CaptureHotkey.DefaultCapture && SnippingToolOwnsPrintScreen()
                ? T("PrtSc가 Windows 캡처에 연결돼 있어요. 아래 우선 사용을 켜거나 다른 키를 골라 주세요.", "PrtSc is linked to Windows capture. Turn on the option below or choose another key.")
                : T($"‘{conflict}’을 사용할 수 없어요. 다른 앱이 쓰고 있거나 Windows가 예약한 조합일 수 있어요.", $"“{conflict}” isn't available. Another app may be using it or Windows may reserve it.");
        }
        _captureShortcut = Settings.CaptureShortcut = capture;
        _historyShortcut = Settings.HistoryShortcut = history;
        _repeatShortcut = Settings.RepeatShortcut = repeat;
        AppSettings.Save();
        AddTrayIcon();
        return null;
    }

    void DispatchHotkey(nint id, nint packed)
    {
        if (_hotkeySettings != null || _prompt != null) return;
        var input = new CaptureHotkey((uint)Win.HiWord(packed), (uint)Win.LoWord(packed) & 15);
        if (id == HotkeyCapture && _hasCaptureKey && input == _captureShortcut) OnCaptureKey();
        else if (id == HotkeyHistory && _hasHistoryKey && input == _historyShortcut) OpenHistory();
        else if (id == HotkeyRepeat && _hasRepeatKey && input == _repeatShortcut) RepeatCapture();
    }

    void OpenHotkeySettings()
    {
        if (_hotkeySettings != null) { User32.ForceForeground(_hotkeySettings.Handle); return; }
        if (_prompt != null) { User32.ForceForeground(_prompt.Handle); return; }
        _hotkeySettings = new HotkeySettingsWindow(_editor?.Handle ?? Handle, _captureShortcut, _historyShortcut, _repeatShortcut,
            Settings.PrintScreenTakeover == true, ApplyHotkeys, () => _hotkeySettings = null);
    }

    void SetTakeover(bool on)
    {
        Settings.PrintScreenTakeover = on;
        AppSettings.Save();
        BindHotkeys(_captureShortcut, _historyShortcut, _repeatShortcut);
        if (!_hasCaptureKey)
            Notify(T("캡처 단축키를 사용할 수 없어요", "The capture shortcut isn't available"), T("트레이 → 설정 → 단축키에서 다른 조합을 지정할 수 있어요.", "Choose another one in tray → Settings → shortcuts."), Win.NIIF_WARNING);
    }

    void RetryCaptureKey()
    {
        if (_hotkeySettings != null || _prompt != null) return;
        BindHotkeys(_captureShortcut, _historyShortcut, _repeatShortcut, retry: true);
    }

    static bool SnippingToolOwnsPrintScreen()
    {
        using var key = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(@"Control Panel\Keyboard");
        return key?.GetValue("PrintScreenKeyForSnippingEnabled") is int enabled ? enabled != 0 :
            OperatingSystem.IsWindowsVersionAtLeast(10, 0, 22000);
    }
}

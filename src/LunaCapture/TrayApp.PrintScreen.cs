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
            string? owner = SnippingToolOwnsPrintScreen() ? "윈도우 캡처 도구" : PrintScreenHook.GuessOwner();
            _prompt = new TakeoverPrompt(owner, takeOver =>
            {
                _prompt = null;
                SetTakeover(takeOver);
                WelcomeFirstRun();
            });
        }
        else if (!WelcomeFirstRun())
        {
            string status = _hasCaptureKey ? $"{_captureShortcut}로 캡처하고 Tab으로 녹화로 전환해요." :
                $"‘{_captureShortcut}’을 사용할 수 없어요. 트레이 → 설정에서 단축키를 바꿔 보세요.";
            if (!_hasHistoryKey && _hasCaptureKey)
                status = $"‘{_historyShortcut}’은 사용 중이에요. 기록은 트레이에서 열 수 있어요.";
            if (!_hasRepeatKey && _hasHistoryKey && _hasCaptureKey)
                status = $"‘{_repeatShortcut}’을 사용할 수 없어요. 직전 영역은 트레이에서 다시 캡처할 수 있어요.";
            Notify("LunaCapture 실행 중", status, _hasCaptureKey && _hasHistoryKey && _hasRepeatKey ? Win.NIIF_INFO : Win.NIIF_WARNING);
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
        if (!capture.IsValid || !history.IsValid || !repeat.IsValid) return "유효한 단축키를 선택해 주세요.";
        if (capture == history || capture == repeat || history == repeat) return "각 기능에 서로 다른 단축키를 지정해 주세요.";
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
                ? "PrtSc가 Windows 캡처에 연결돼 있어요. 아래 우선 사용을 켜거나 다른 키를 골라 주세요."
                : $"‘{conflict}’을 사용할 수 없어요. 다른 앱이 쓰고 있거나 Windows가 예약한 조합일 수 있어요.";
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
            Notify("캡처 단축키를 사용할 수 없어요", "트레이 → 설정 → 단축키에서 다른 조합을 지정할 수 있어요.", Win.NIIF_WARNING);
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

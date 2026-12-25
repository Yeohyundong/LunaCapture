using LunaCapture.Interop;
using LunaCapture.Services;

namespace LunaCapture.Editor;

internal sealed class HotkeySettingsWindow : ValuePanel
{
    readonly Func<CaptureHotkey, CaptureHotkey, CaptureHotkey, bool, string?> _save;
    CaptureHotkey _capture, _history, _repeat;
    bool _preferPrintScreen;
    int _listening;
    string? _error;

    public HotkeySettingsWindow(nint owner, CaptureHotkey capture, CaptureHotkey history, CaptureHotkey repeat, bool preferPrintScreen,
        Func<CaptureHotkey, CaptureHotkey, CaptureHotkey, bool, string?> save, Action closed)
        : base(owner, 570, 366, closed, fit: true)
    {
        _capture = capture;
        _history = history;
        _repeat = repeat;
        _preferPrintScreen = preferPrintScreen;
        _save = save;
        Show();
    }

    protected override void Render(Gfx g)
    {
        Label(g, T("캡처 단축키", "Capture shortcuts"), 20, 18, 20);
        CloseButton(g, 570);
        DrawRow(g, 1, T("화면 캡처 / 녹화 정지", "Capture screen / stop recording"), _capture, 75);
        DrawRow(g, 2, T("캡처 기록 열기", "Open history"), _history, 120);
        DrawRow(g, 3, T("직전 영역 다시 캡처", "Capture last area again"), _repeat, 165);
        Label(g, _listening != 0 ? T("키 조합을 누르세요. Esc로 입력을 취소할 수 있어요.", "Press a key combination. Esc to cancel.") :
            T("버튼을 클릭한 뒤 사용할 키 조합을 눌러 주세요.", "Click a button, then press the keys you want to use."), 20, 210, 12, TextSub);
        CheckBox(g, "prefer", T("충돌 시 PrtSc 우선 사용", "Use PrtSc first on conflict"), _preferPrintScreen, 20, 235, 245, TogglePrintScreen);
        if (_capture.IsWindowsSnip || _history.IsWindowsSnip || _repeat.IsWindowsSnip)
            Label(g, T("LunaCapture 실행 중에는 Win+Shift+S를 LunaCapture가 사용해요.", "While running, LunaCapture takes over Win+Shift+S."), 20, 273, 12, TextSub);
        else
            Label(g, T("예: Win+Shift+S, Ctrl+Alt+S, F8", "Examples: Win+Shift+S, Ctrl+Alt+S, F8"), 20, 273, 12, TextSub);
        if (_error != null) Label(g, _error, 20, 295, 12, 0xFFFF9696);
        Button(g, "reset", T("기본값 복원", "Reset"), 20, 323, 112, Reset);
        Button(g, "cancel", T("취소", "Cancel"), 376, 323, 76, Destroy);
        Button(g, "save", T("저장", "Save"), 462, 323, 88, Apply, primary: true);
    }

    void DrawRow(Gfx g, int slot, string label, CaptureHotkey key, int y)
    {
        Label(g, label, 20, y + 6, 14);
        Button(g, $"key-{slot}", _listening == slot ? T("키 조합 입력 중…", "Press keys…") : key.ToString(),
            235, y, 315, () => Listen(slot), primary: _listening == slot);
    }

    void Listen(int slot)
    {
        _error = null;
        if (PrintScreenHook.BeginInput(Handle))
        {
            _listening = slot;
            User32.ForceForeground(Handle);
        }
        else _error = T("키 입력을 시작하지 못했어요. 잠시 후 다시 시도해 주세요.", "Couldn't start listening for keys. Please try again in a moment.");
        Invalidate();
    }

    void StopListening()
    {
        _listening = 0;
        PrintScreenHook.EndInput(Handle);
    }

    void TogglePrintScreen()
    {
        StopListening();
        _error = null;
        _preferPrintScreen = !_preferPrintScreen;
        Invalidate();
    }

    void Reset()
    {
        StopListening();
        _error = null;
        _capture = CaptureHotkey.DefaultCapture;
        _history = CaptureHotkey.DefaultHistory;
        _repeat = CaptureHotkey.DefaultRepeat;
        Invalidate();
    }

    void Apply()
    {
        StopListening();
        _error = _save(_capture, _history, _repeat, _preferPrintScreen);
        if (_error == null) Destroy();
        else Invalidate();
    }

    protected override nint WndProc(uint msg, nint wParam, nint lParam)
    {
        if (msg == PrintScreenHook.InputMessage && _listening != 0)
        {
            if (User32.GetForegroundWindow() != Handle) return 0;
            var key = new CaptureHotkey((uint)wParam, (uint)lParam);
            if (key.Key == Win.VK_ESCAPE) StopListening();
            else if (!key.IsValid)
            {
                _error = T("Ctrl, Alt, Win 조합이나 PrtSc, 기능 키(F12 제외)를 사용해 주세요.", "Use a combination with Ctrl, Alt or Win, PrtSc, or a function key (not F12).");
            }
            else
            {
                if (_listening == 1) _capture = key;
                else if (_listening == 2) _history = key;
                else _repeat = key;
                _error = _capture == _history || _capture == _repeat || _history == _repeat ? T("각 기능에 서로 다른 단축키를 지정해 주세요.", "Choose a different shortcut for each action.") : null;
                StopListening();
            }
            Invalidate();
            return 0;
        }
        if (msg == Win.WM_DESTROY) StopListening();
        return base.WndProc(msg, wParam, lParam);
    }
}

using System.Diagnostics;
using System.Runtime.InteropServices;
using LunaCapture.Interop;

namespace LunaCapture.Services;

/// <summary>명시적으로 지정한 Windows 캡처 조합·우선 사용 PrtSc와 전경 설정창의 입력만 처리한다.</summary>
internal static unsafe partial class PrintScreenHook
{
    const int WH_KEYBOARD_LL = 13;
    public const uint InputMessage = Win.WM_APP + 18;
    const uint WM_KEYDOWN = 0x100, WM_KEYUP = 0x101, WM_SYSKEYDOWN = 0x104, WM_SYSKEYUP = 0x105;

    [StructLayout(LayoutKind.Sequential)]
    struct KBDLLHOOKSTRUCT
    {
        public uint vkCode, scanCode, flags, time;
        public nuint dwExtraInfo;
    }

    [LibraryImport("user32.dll", SetLastError = true)]
    private static partial nint SetWindowsHookExW(int id, delegate* unmanaged<int, nint, nint, nint> proc, nint module, uint thread);
    [LibraryImport("user32.dll")] private static partial int UnhookWindowsHookEx(nint hook);
    [LibraryImport("user32.dll")] private static partial nint CallNextHookEx(nint hook, int code, nint w, nint l);
    [LibraryImport("user32.dll")] private static partial short GetAsyncKeyState(int vk);

    static nint s_hook, s_target;
    static nint s_inputWindow;
    static uint s_message;
    static CaptureHotkey? s_capture, s_history, s_repeat;
    static readonly bool[] Consumed = new bool[256];

    static bool EnsureInstalled()
    {
        if (s_hook != 0) return true;
        s_hook = SetWindowsHookExW(WH_KEYBOARD_LL, &Proc, Kernel32.GetModuleHandleW(0), 0);
        if (s_hook == 0) Log.Info($"키보드 훅 설치 실패: {Marshal.GetLastPInvokeError()}");
        return s_hook != 0;
    }

    public static bool Configure(nint target, uint message, CaptureHotkey? capture, CaptureHotkey? history, CaptureHotkey? repeat)
    {
        if ((capture.HasValue || history.HasValue || repeat.HasValue) && !EnsureInstalled()) return false;
        s_target = target;
        s_message = message;
        s_capture = capture;
        s_history = history;
        s_repeat = repeat;
        ReleaseIfIdle();
        return true;
    }

    public static bool BeginInput(nint window)
    {
        if (!EnsureInstalled()) return false;
        s_inputWindow = window;
        return true;
    }

    public static void EndInput(nint window)
    {
        if (s_inputWindow == window) s_inputWindow = 0;
        ReleaseIfIdle();
    }

    static void ReleaseIfIdle()
    {
        if (s_inputWindow == 0 && !s_capture.HasValue && !s_history.HasValue && !s_repeat.HasValue && !Consumed.Contains(true)) Uninstall();
    }

    public static void Uninstall()
    {
        if (s_hook == 0) return;
        UnhookWindowsHookEx(s_hook);
        s_hook = 0;
        s_inputWindow = 0;
        s_capture = s_history = s_repeat = null;
        Array.Clear(Consumed);
    }

    static uint Modifiers() =>
        (GetAsyncKeyState(0x11) < 0 ? CaptureHotkey.Control : 0) |
        (GetAsyncKeyState(0x12) < 0 ? CaptureHotkey.Alt : 0) |
        (GetAsyncKeyState(0x10) < 0 ? CaptureHotkey.Shift : 0) |
        (GetAsyncKeyState(0x5B) < 0 || GetAsyncKeyState(0x5C) < 0 ? CaptureHotkey.Windows : 0);

    [UnmanagedCallersOnly]
    static nint Proc(int code, nint wParam, nint lParam)
    {
        if (code >= 0)
        {
            uint key = ((KBDLLHOOKSTRUCT*)lParam)->vkCode;
            bool down = (uint)wParam is WM_KEYDOWN or WM_SYSKEYDOWN;
            bool up = (uint)wParam is WM_KEYUP or WM_SYSKEYUP;
            if (key >= Consumed.Length || (!up && !down)) return CallNextHookEx(0, code, wParam, lParam);
            if (Consumed[key])
            {
                if (up) { Consumed[key] = false; ReleaseIfIdle(); }
                return 1;
            }
            bool recording = s_inputWindow != 0 && User32.GetForegroundWindow() == s_inputWindow;
            if (recording && key is not (0x10 or 0x11 or 0x12 or 0x5B or 0x5C or >= 0xA0 and <= 0xA5)
                && (down || key == CaptureHotkey.PrintScreen))
            {
                Consumed[key] = down;
                User32.PostMessageW(s_inputWindow, InputMessage, (nint)key, (nint)Modifiers());
                return 1;
            }
            if ((s_capture?.Key == key || s_history?.Key == key || s_repeat?.Key == key) && (down || key == CaptureHotkey.PrintScreen))
            {
                var hotkey = new CaptureHotkey(key, Modifiers());
                int command = s_capture == hotkey ? 1 : s_history == hotkey ? 2 : s_repeat == hotkey ? 3 : 0;
                if (command != 0)
                {
                    Consumed[key] = down;
                    User32.PostMessageW(s_target, s_message, command, (nint)(hotkey.Modifiers | (hotkey.Key << 16)));
                    return 1;
                }
            }
        }
        return CallNextHookEx(0, code, wParam, lParam);
    }

    /// <summary>PrtSc를 차지하고 있을 법한 프로그램 이름 (알려진 캡처 프로그램 중 실행 중인 것).</summary>
    public static string? GuessOwner()
    {
        (string process, string name)[] known =
        [
            ("picpick", "PicPick"), ("ShareX", "ShareX"), ("Greenshot", "Greenshot"), ("Lightshot", "Lightshot"),
            ("Snipaste", "Snipaste"), ("Snagit32", "Snagit"), ("SnagitCapture", "Snagit"), ("FSCapture", "FastStone Capture"),
            ("Gyazo", "Gyazo"), ("ALCapture", T("알캡처", "ALCapture")), ("HoneyCam", T("꿀캠", "HoneyCam")), ("Bandicam", T("반디캠", "Bandicam")), ("oCam", T("오캠", "oCam")),
        ];
        foreach (var (process, name) in known)
        {
            var found = Process.GetProcessesByName(process);
            bool running = found.Length > 0;
            foreach (var p in found) p.Dispose();
            if (running) return name;
        }
        return null;
    }
}

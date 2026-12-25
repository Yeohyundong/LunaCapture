using LunaCapture.Interop;

namespace LunaCapture.Editor;

internal static class LunaMenuSelfTest
{
    public static void Run()
    {
        static void Check(bool ok, string name) { if (!ok) throw new InvalidOperationException("메뉴: " + name); }

        nint menu = User32.CreatePopupMenu(), child = User32.CreatePopupMenu();
        try
        {
            User32.AppendMenuW(child, Win.MF_STRING, 3, "3초 후 캡처");
            User32.AppendMenuW(menu, Win.MF_STRING, 1, "저장…\tCtrl+S");
            User32.AppendMenuW(menu, Win.MF_SEPARATOR, 0, null);
            User32.AppendMenuW(menu, Win.MF_STRING | 1u /* MF_GRAYED */, 2, "붙여넣기");
            User32.AppendMenuW(menu, Win.MF_CHECKED, 12, "R&&D\t2 × 3");
            User32.AppendMenuW(menu, 0x10 /* MF_POPUP */, (nuint)child, "지연 캡처");
            var items = LunaMenu.Read(menu);
            Check(items.Length == 5 && items[1].Line, "항목 수와 구분선");
            Check(items[0] is { Text: "저장…", Keys: "Ctrl+S", Id: 1, Enabled: true, Checked: false, Children: null }, "이름과 단축키");
            Check(!items[2].Enabled && items[2].Id == 2, "사용할 수 없는 항목");
            Check(items[3] is { Text: "R&D", Keys: "2 × 3", Checked: true, Id: 12 }, "선택 표시와 & 글자");
            Check(items[4].Children is [{ Id: 3 }], "하위 메뉴");
        }
        finally { User32.DestroyMenu(menu); }

        static DateTime Day(int day) => new(2026, 12, day);
        Check(HistoryPeriodWindow.Adjust(Day(5), Day(9), Day(12), false) == (Day(12), Day(12)), "시작일이 종료일보다 늦을 때");
        Check(HistoryPeriodWindow.Adjust(Day(5), Day(9), Day(1), true) == (Day(1), Day(1)), "종료일이 시작일보다 이를 때");
        Check(HistoryPeriodWindow.Adjust(Day(5), Day(9), Day(7), true) == (Day(5), Day(7)), "기간 안에서 종료일 변경");
    }
}

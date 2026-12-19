using System.Runtime.InteropServices;
using LunaCapture.Interop;
using LunaCapture.Services;

namespace LunaCapture.Editor;

/// <summary>Windows 날짜 선택기로 시작일·종료일을 선택하고, 확인 전에는 필터만 바꾼다.</summary>
internal sealed unsafe class HistoryPeriodWindow : ValuePanel
{
    [StructLayout(LayoutKind.Sequential)]
    struct SystemTime
    {
        public ushort Year, Month, DayOfWeek, Day, Hour, Minute, Second, Milliseconds;
    }

    [DllImport("comctl32.dll")] static extern int InitCommonControlsEx(uint* settings);
    [DllImport("user32.dll", EntryPoint = "SendMessageW")]
    static extern nint Send(nint field, uint message, nint w, nint l);

    readonly Action<HistoryPeriod> _apply;
    readonly nint _font;
    bool _invalid;

    public HistoryPeriodWindow(nint owner, POINT center, HistoryPeriod current, Action<HistoryPeriod> apply)
        : base(owner, 416, 204, () => { }, center, fit: true)
    {
        _apply = apply;
        uint* init = stackalloc uint[] { 8, 0x100 /* ICC_DATE_CLASSES */ };
        InitCommonControlsEx(init);
        _font = Gdi32.CreateFontW(-Px(15), 0, 0, 0, 400, 0, 0, 0, 1, 0, 0, 5, 0, "맑은 고딕");
        var end = current.End ?? DateTime.Today;
        AddDate(20, current.Start ?? end.AddDays(-6));
        AddDate(216, end);
        if (Fields.Contains(0))
        {
            Destroy();
            LunaPopup.Alert(owner, "날짜 선택기를 열 수 없어요.", "기간 지정", warning: true);
            return;
        }
        Show();
    }

    void AddDate(int x, DateTime date)
    {
        nint field = User32.CreateWindowExW(0, "SysDateTimePick32", "", 0x50010000, Px(x), Px(78),
            Px(180), Px(32), Handle, Fields.Count + 1, Kernel32.GetModuleHandleW(0), 0);
        Fields.Add(field);
        if (field == 0) return;
        Send(field, 0x30, _font, 1);
        fixed (char* pattern = "yyyy-MM-dd") Send(field, 0x1032 /* DTM_SETFORMATW */, 0, (nint)pattern);
        var t = new SystemTime { Year = (ushort)date.Year, Month = (ushort)date.Month, Day = (ushort)date.Day };
        Send(field, 0x1002 /* DTM_SETSYSTEMTIME */, 0, (nint)(&t));
    }

    static DateTime? GetDate(nint field)
    {
        SystemTime t = default;
        return Send(field, 0x1001 /* DTM_GETSYSTEMTIME */, 0, (nint)(&t)) == 0 && t.Year > 0
            ? new DateTime(t.Year, t.Month, t.Day) : null;
    }

    void Apply()
    {
        var period = new HistoryPeriod(GetDate(Fields[0]), GetDate(Fields[1]));
        if (!period.Valid || period.Start == null || period.End == null) { _invalid = true; Invalidate(); return; }
        Destroy();
        _apply(period);
    }

    protected override void Render(Gfx g)
    {
        Label(g, "기록 기간 지정", 20, 16, 18);
        Label(g, "시작일", 20, 54);
        Label(g, "종료일", 216, 54);
        Label(g, _invalid ? "시작일과 종료일을 확인해 주세요." : "두 날짜를 포함해 해당 기간의 기록만 표시해요.",
            20, 120, 13, _invalid ? 0xFFFFA09D : TextSub);
        Button(g, "cancel", "취소", 218, 154, 76, Destroy);
        Button(g, "apply", "기간 적용", 304, 154, 92, Apply, primary: true);
    }

    protected override void OnDestroyed()
    {
        if (_font != 0) Gdi32.DeleteObject(_font);
        base.OnDestroyed();
    }
}

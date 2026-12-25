using System.Globalization;
using LunaCapture.Interop;
using LunaCapture.Services;

namespace LunaCapture.Editor;

/// <summary>달력에서 시작일과 종료일을 고르고, 확인 전에는 필터를 바꾸지 않는다.</summary>
internal sealed class HistoryPeriodWindow : ValuePanel
{
    const int PanelWidth = 416, PanelHeight = 456, Margin = 20;
    const int GridTop = 190, RowHeight = 33, GridWidth = PanelWidth - 2 * Margin;
    const uint FieldBg = 0xFF1B1B20, RangeBg = 0xFF39334F, Lilac = 0xFFC3B8FF, Dim = 0xFF72747F;

    readonly Action<HistoryPeriod> _apply;
    DateTime _start, _end, _month;
    bool _pickingEnd;

    public HistoryPeriodWindow(nint owner, POINT center, HistoryPeriod current, Action<HistoryPeriod> apply)
        : base(owner, PanelWidth, PanelHeight, () => { }, center, fit: true)
    {
        _apply = apply;
        _end = (current.End ?? DateTime.Today).Date;
        _start = (current.Start ?? _end.AddDays(-6)).Date;
        if (_start > _end) _start = _end;
        ShowMonth(_end);
        Show();
    }

    DateTime Active => _pickingEnd ? _end : _start;

    void ShowMonth(DateTime date) => _month = new DateTime(date.Year, date.Month, 1);

    // 달력에 앞뒤 달 날짜까지 그릴 수 있는 범위로 제한한다.
    static DateTime Limit(DateTime date) =>
        date.Year < 1900 ? new DateTime(1900, 1, 1) : date.Year > 2199 ? new DateTime(2199, 12, 31) : date;

    void Select(DateTime date)
    {
        date = Limit(date);
        (_start, _end) = Adjust(_start, _end, date, _pickingEnd);
        ShowMonth(date);
        Invalidate();
    }

    /// <summary>한쪽 날짜를 바꿔 순서가 뒤집히면 다른 쪽도 같은 날로 맞춘다.</summary>
    internal static (DateTime Start, DateTime End) Adjust(DateTime start, DateTime end, DateTime date, bool pickingEnd) =>
        pickingEnd ? (start > date ? date : start, date) : (date, end < date ? date : end);

    void Pick(DateTime date)
    {
        Select(date);
        _pickingEnd = !_pickingEnd;
    }

    void Edit(bool end)
    {
        _pickingEnd = end;
        ShowMonth(Active);
        Invalidate();
    }

    void MoveMonth(int step)
    {
        ShowMonth(Limit(_month.AddMonths(step)));
        Invalidate();
    }

    void Apply()
    {
        var period = new HistoryPeriod(_start, _end);
        Destroy();
        _apply(period);
    }

    protected override void Render(Gfx g)
    {
        using var body = new GdiFont(UiFonts.Medium, 15 * S, false);
        using var small = new GdiFont(UiFonts.Medium, 13 * S, false);
        using var strong = new GdiFont(UiFonts.Family, 16 * S, true);

        Label(g, T("기록 기간 지정", "Choose dates"), Margin, 21, 18);
        CloseButton(g, PanelWidth);
        DateField(g, body, false, T("시작일", "From"), Margin);
        DateField(g, body, true, T("종료일", "To"), 216);

        string month = T($"{_month.Year}년 {_month.Month}월", _month.ToString("MMMM yyyy", CultureInfo.InvariantCulture));
        g.CenterText(month, strong, TextMain, Px(Margin), Px(126), Px(GridWidth), Px(32));
        MonthButton(g, "previous", Margin, -1);
        MonthButton(g, "next", PanelWidth - Margin - 32, 1);

        string[] days = Korean ? ["일", "월", "화", "수", "목", "금", "토"] : ["Sun", "Mon", "Tue", "Wed", "Thu", "Fri", "Sat"];
        float cell = GridWidth / 7f;
        for (int i = 0; i < 7; i++)
            g.CenterText(days[i], small, TextSub, Px(Margin + i * cell), Px(164), Px(cell), Px(22));

        var first = _month.AddDays(-(int)_month.DayOfWeek);
        for (int i = 0; i < 42; i++)
        {
            var date = first.AddDays(i);
            int x = Px(Margin + i % 7 * cell), right = Px(Margin + (i % 7 + 1) * cell), y = Px(GridTop + i / 7 * RowHeight);
            int height = Px(RowHeight - 3), size = Px(30);
            string id = "day" + i;
            float circle = x + (right - x - size) / 2f;
            if (date >= _start && date <= _end && _start != _end)
            {
                int from = date == _start ? (x + right) / 2 : x, to = date == _end ? (x + right) / 2 : right;
                g.FillRect(RangeBg, from, y, to - from, height);
            }
            bool edge = date == _start || date == _end;
            if (edge) g.FillEllipse(date == Active ? Accent : 0xFF6A5CB8, circle, y, size, height);
            else if (IsHover(id)) g.FillEllipse(ItemHover, circle, y, size, height);
            if (date == DateTime.Today && !edge) g.Ellipse(Lilac, MathF.Max(1, S), circle + 0.5f, y + 0.5f, size - 1, height - 1);
            g.CenterText(date.Day.ToString(), body, edge ? 0xFFFFFFFF : date.Month == _month.Month ? TextMain : Dim, x, y, right - x, height);
            AddItem(id, new RECT(x, y, right, y + height), () => Pick(date));
        }

        Button(g, "cancel", T("취소", "Cancel"), 218, 410, 76, Destroy);
        Button(g, "apply", T("기간 적용", "Apply"), 304, 410, 92, Apply, primary: true);
    }

    void DateField(Gfx g, GdiFont font, bool end, string label, int x)
    {
        Label(g, label, x, 52, 13, TextSub);
        var r = new RECT(Px(x), Px(74), Px(x + 180), Px(108));
        g.FillRoundRect(FieldBg, r.Left, r.Top, r.Width, r.Height, Px(7));
        g.RoundRect(_pickingEnd == end ? Accent : 0xFF484856, MathF.Max(1, S), r.Left + 0.5f, r.Top + 0.5f, r.Width - 1, r.Height - 1, Px(7));
        g.Text((end ? _end : _start).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture), font, TextMain,
            r.Left + Px(12), r.Top + (r.Height - g.LineHeight(font)) / 2);
        AddItem(end ? "end" : "start", r, () => Edit(end));
    }

    void MonthButton(Gfx g, string id, int x, int step)
    {
        AddItem(id, new RECT(Px(x), Px(126), Px(x + 32), Px(158)), () => MoveMonth(step));
        if (IsHover(id)) g.FillRoundRect(ItemHover, Px(x), Px(126), Px(32), Px(32), Px(8));
        float cx = Px(x + 16), cy = Px(142), d = 5 * S;
        g.Lines(TextMain, 1.8f * S, [new(cx - step * d / 2, cy - d), new(cx + step * d / 2, cy), new(cx - step * d / 2, cy + d)]);
    }

    protected override nint WndProc(uint msg, nint wParam, nint lParam)
    {
        if (msg == Win.WM_KEYDOWN)
        {
            switch ((int)wParam)
            {
                case Win.VK_RETURN: Apply(); return 0;
                case 9: Edit(!_pickingEnd); return 0;
                case 0x25: Select(Active.AddDays(-1)); return 0;
                case 0x27: Select(Active.AddDays(1)); return 0;
                case 0x26: Select(Active.AddDays(-7)); return 0;
                case 0x28: Select(Active.AddDays(7)); return 0;
                case 0x21: Select(Active.AddMonths(-1)); return 0;
                case 0x22: Select(Active.AddMonths(1)); return 0;
            }
        }
        if (msg == 0x020A) { MoveMonth(Win.HiWord(wParam) > 0 ? -1 : 1); return 0; } // WM_MOUSEWHEEL
        return base.WndProc(msg, wParam, lParam);
    }
}

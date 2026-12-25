using LunaCapture.Interop;
using LunaCapture.Services;

namespace LunaCapture.Editor;

internal sealed unsafe partial class HistoryWindow
{
    static readonly string[] Kinds = ["", "image", "gif", "mp4"];
    static string[] Labels => [T("전체", "All"), T("이미지", "Images"), "GIF", T("동영상", "Videos")];
    static string[] Periods => [T("전체 기간", "Any time"), T("오늘", "Today"), T("최근 7일", "Last 7 days"), T("최근 30일", "Last 30 days"), T("7일 이전", "Over 7 days old"), T("30일 이전", "Over 30 days old"), T("90일 이전", "Over 90 days old"), T("직접 지정…", "Choose dates…")];
    const int Period = 4, Retention = 5, All = 6, Delete = 7, DeleteAll = 8, Join = 9;
    readonly Dictionary<int, RECT> _controls = [];
    int _controlHover = -1, _preset;
    bool Filtered => _kind != 0 || _period != default;
    static bool Inside(RECT r, int x, int y) => x >= r.Left && x < r.Right && y >= r.Top && y < r.Bottom;
    RECT CheckRect(RECT cell) => new(cell.Left + Px(10), cell.Top + Px(10), cell.Left + Px(32), cell.Top + Px(32));

    int HitControl(int x, int y)
    {
        foreach (var pair in _controls)
            if (Inside(pair.Value, x, y)) return pair.Key;
        return -1;
    }

    void DrawHeader(Gfx g)
    {
        _controls.Clear();
        g.FillRect(0xFF212129, 0, 0, _cw, HeaderH);
        g.FillRect(0xFF363642, 0, HeaderH - 1, _cw, 1);
        int margin = Px(20), right = _cw - margin;
        void Button(int id, int x, int y, int w, string label, bool active = false, bool enabled = true, bool danger = false)
        {
            var r = new RECT(x, Px(y), x + Px(w), Px(y + 34));
            if (enabled) _controls.Add(id, r);
            bool hover = enabled && _controlHover == id;
            uint bg = !enabled ? 0xFF282832 : danger ? (hover ? 0xFF673541 : 0xFF432B36)
                : active ? 0xFF52457D : hover ? 0xFF414150 : 0xFF30303B;
            uint color = !enabled ? 0xFF838391 : danger ? 0xFFFFA4AE : active ? 0xFFEDE8FF : TextMain;
            g.FillRoundRect(bg, x, r.Top, r.Width, r.Height, Px(8));
            bool menu = id == Period || id == Retention;
            g.CenterText(label, _small!, color, x, r.Top, r.Width - (menu ? Px(16) : 0), r.Height);
            if (menu)
            {
                float cx = r.Right - Px(16), cy = r.Top + Px(17);
                g.Line(color, 1.6f*_s, cx - Px(4), cy - Px(2), cx, cy + Px(2));
                g.Line(color, 1.6f*_s, cx, cy + Px(2), cx + Px(4), cy - Px(2));
            }
        }

        g.Text(T("캡처 기록", "History"), _title!, TextMain, margin, Px(31) - g.LineHeight(_title!) / 2);
        string summary = T($"{_all.Count} / {AppSettings.Current.HistoryMax}개  ({HistoryStore.SizeText(_totalBytes)})", $"{_all.Count} / {AppSettings.Current.HistoryMax} items  ({HistoryStore.SizeText(_totalBytes)})");
        g.Text(summary, _body!, TextSub, margin + g.MeasureWidth(T("캡처 기록", "History"), _title!) + Px(14), Px(31) - g.LineHeight(_body!) / 2);
        int days = HistoryStore.RetentionDays;
        int cleanup = Lang.Korean ? 142 : 176;
        Button(Retention, right - Px(108 + cleanup), 14, cleanup, days == 0 ? T("자동 정리 꺼짐", "Auto cleanup off") : T($"자동 정리 {days}일", $"Auto cleanup {days} days"), days > 0);
        Button(DeleteAll, right - Px(100), 14, 100, Filtered ? T("결과 삭제", "Delete results") : T("전체 삭제", "Delete all"), danger: true, enabled: _entries.Count > 0);

        int x = margin;
        for (int i = 0; i < Labels.Length; i++)
        {
            int w = i is 1 or 3 ? 76 : 60;
            Button(i, x, 64, w, Labels[i], _kind == i);
            x += Px(w + 6);
        }
        Button(Period, x + Px(6), 64, _periodLabel.Length > 15 ? 210 : 126, _periodLabel, _period != default);
        int y = Narrow ? 108 : 64;
        bool all = _entries.Count > 0 && _selection.Count == _entries.Count;
        Button(All, right - Px(228), y, 104, all ? T("선택 해제", "Clear selection") : T("전체 선택", "Select all"), enabled: _entries.Count > 0);
        Button(Delete, right - Px(116), y, 116, _selection.Count == 0 ? T("선택 삭제", "Delete selected") : T($"선택 {_selection.Count}개 삭제", $"Delete {_selection.Count}"),
            danger: true, enabled: _selection.Count > 0);

        int baseline = HeaderH - Px(22);
        string hint = _status.Length > 0 ? _status : _selection.Count > 0
            ? T($"{_selection.Count}개 선택  ({HistoryStore.SizeText(_selection.Sum(id => _sizes[id]))})   Esc 선택 해제", $"{_selection.Count} selected  ({HistoryStore.SizeText(_selection.Sum(id => _sizes[id]))})   Esc to clear")
            : Filtered ? T($"검색 결과 {_entries.Count}개  ({HistoryStore.SizeText(_visibleBytes)})   결과 삭제는 현재 조건에만 적용돼요.", $"{Qty(_entries.Count, "result")}  ({HistoryStore.SizeText(_visibleBytes)})   Delete results removes only these.")
            : T("사진을 여러 장 선택하면 이어 붙일 수 있어요.   Ctrl+A 전체 선택", "Select several pictures to join them.   Ctrl+A to select all");
        g.Text(hint, _small!, _status.Length > 0 ? 0xFF77DAC0 : _selection.Count > 0 ? 0xFFC6BCFF : 0xFFB1B1C0,
            margin, baseline - g.LineHeight(_small!) / 2);
        if (_selection.Count >= 2)
            Button(Join, right-Px(126), Narrow ? 147 : 103, 126, T("이어 붙이기…", "Join images…"), active:true);
        else if (!Narrow && _status.Length == 0)
        {
            string note = T("표시 용량은 별도 저장 파일 제외", "Sizes exclude files saved separately");
            g.Text(note, _small!, TextSub, right - g.MeasureWidth(note, _small!), baseline - g.LineHeight(_small!) / 2);
        }
    }

    void OnControl(int id)
    {
        if (id < 0 || Confirming) return;
        if (id < Kinds.Length) { _kind = id; ApplyFilter(); return; }
        switch (id)
        {
            case Period: PickPeriod(); break;
            case Retention: PickRetention(); break;
            case All: if (_entries.Count == _selection.Count) ClearSelection(); else SelectAll(); break;
            case Join: JoinSelected(); break;
            case Delete: DeleteSelected(); break;
            case DeleteAll:
                string scope = Filtered ? T($"{Labels[_kind]} · {_periodLabel} 조건에 맞는", $"{Labels[_kind]} · {_periodLabel}: delete") : T("전체", "Delete all");
                DeleteEntries([.. _entries], T($"{scope} 기록 {_entries.Count}개를 삭제할까요?", $"{scope} {Qty(_entries.Count, "capture")}?"));
                break;
        }
    }

    int Choose(int id, string[] labels, int selected)
    {
        var rect = _controls[id];
        POINT pt = new() { X = rect.Left, Y = rect.Bottom };
        User32.ClientToScreen(Handle, &pt);
        nint menu = User32.CreatePopupMenu();
        try
        {
            for (int i = 0; i < labels.Length; i++)
                User32.AppendMenuW(menu, Win.MF_STRING | (i == selected ? Win.MF_CHECKED : 0), (nuint)(i + 1), labels[i]);
            return LunaMenu.Track(menu, pt.X, pt.Y, Handle) - 1;
        }
        finally { User32.DestroyMenu(menu); }
    }

    void PickPeriod()
    {
        int i = Choose(Period, Periods, _preset);
        if (i < 0) return;
        if (i == Periods.Length - 1)
        {
            POINT center = new() { X = _cw / 2, Y = _ch / 2 };
            User32.ClientToScreen(Handle, &center);
            _ = new HistoryPeriodWindow(Handle, center, _period, range =>
            {
                _preset = -1;
                _period = range;
                _periodLabel = $"{range.Start:yyyy.MM.dd} – {range.End:yyyy.MM.dd}";
                ApplyFilter();
            });
            return;
        }
        _preset = i;
        _periodLabel = Periods[i];
        ApplyFilter();
    }

    static HistoryPeriod PresetPeriod(int index, DateTime today) => index switch
    {
        1 => HistoryPeriod.Recent(today, 1),
        2 => HistoryPeriod.Recent(today, 7),
        3 => HistoryPeriod.Recent(today, 30),
        4 => HistoryPeriod.Older(today, 7),
        5 => HistoryPeriod.Older(today, 30),
        6 => HistoryPeriod.Older(today, 90),
        _ => default
    };

    void PickRetention()
    {
        var choices = HistoryStore.RetentionOptions;
        int index = Choose(Retention, choices.Select(n => n == 0 ? T("자동 정리 끄기", "Turn off auto cleanup") : T($"최근 {n}일 보관", $"Keep the last {n} days")).ToArray(),
            Array.IndexOf(choices, HistoryStore.RetentionDays));
        if (index < 0 || choices[index] == HistoryStore.RetentionDays) return;
        int days = choices[index];
        var settings = AppSettings.Current;
        int old = settings.HistoryRetentionDays;
        var expired = HistoryStore.Expired(_all, days, DateTime.Today, _editing());
        Confirming = true;
        try
        {
            if (days > 0 && !HistoryDeleteButton.Confirm(Handle,
                T($"오늘을 포함한 최근 {days}일만 보관할까요?\n필터와 관계없이 모든 종류에 적용돼요. 아래 기록은 지금 지워요.\n이후에는 기록에만 남은 이미지도 추가 확인 없이 정리돼요.\n편집 중인 기록은 편집이 끝난 뒤 다음 정리 때 지워요.", $"Keep only the last {days} days, including today?\nThis applies to every type, whatever filter is set. The captures below are deleted now.\nLater, images that exist only in your history are also cleaned up without asking.\nCaptures you are editing are removed at the next cleanup after you finish."),
                HistoryStore.Summarize(expired), T("자동 정리 켜기", "Turn on auto cleanup"))) return;
            if (Handle == 0 || !settings.KeepHistory) return;
            settings.HistoryRetentionDays = days;
            if (!AppSettings.TrySave())
            {
                settings.HistoryRetentionDays = old;
                ShowStatus(T("자동 정리 설정을 저장하지 못했어요.", "Couldn't save the auto cleanup setting."));
                return;
            }
            var result = HistoryStore.Remove(expired);
            Reload();
            if (expired.Count > 0) _onChanged();
            ShowStatus(days == 0 ? T("기간 자동 정리를 껐어요.", "Auto cleanup is off.") : T($"최근 {days}일 보관 · {result.Status}", $"Keeping the last {days} days · {result.Status}"));
        }
        finally { Confirming = false; }
    }
}

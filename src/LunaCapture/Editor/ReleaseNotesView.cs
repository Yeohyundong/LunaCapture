using System.Globalization;
using LunaCapture.Graphics;
using LunaCapture.Interop;
using LunaCapture.Services;

namespace LunaCapture.Editor;

/// <summary>버전별 변경 내역을 카드로 보여 주는 스크롤 영역. 업데이트 내역 창과 설치 창이 함께 쓴다.</summary>
internal sealed class ReleaseNotesView
{
    const uint CardBg = 0xFF2A2B35, BadgeBg = 0xFF41385F, Lilac = 0xFFC3B8FF;
    const uint TextMain = 0xFFF5F5FA, TextBody = 0xFFDEDFE9, TextSub = 0xFFBBBDCD;
    const int ScrollGutter = 18;

    readonly record struct Line(string Text, int Top, bool First);
    sealed record Card(string Version, string Date, bool Current, int Top, int Height, Line[] Lines);

    readonly RECT _area;
    readonly float _s;
    readonly Action _invalidate;
    readonly List<Card> _cards = [];
    readonly int _content, _lineHeight;
    int _scroll;
    int? _thumbGrab;

    /// <param name="current">"현재 버전" 표시를 붙일 버전. 없으면 표시하지 않는다.</param>
    public ReleaseNotesView(IReadOnlyList<ReleaseNote> notes, RECT area, float scale, Action invalidate, Version? current = null)
    {
        _area = area;
        _s = scale;
        _invalidate = invalidate;
        using var surface = new GdiSurface(1, 1);
        using var g = new Gfx(surface.Dc);
        using var body = BodyFont();
        _lineHeight = Math.Max(Px(23), (int)MathF.Ceiling(g.LineHeight(body)));
        int width = area.Width - Px(ScrollGutter) - Px(36) - Px(16);
        int top = 0;
        foreach (var note in notes)
        {
            var lines = new List<Line>();
            int y = Px(48);
            foreach (string change in note.Changes)
            {
                var wrapped = new List<string>();
                LunaPopup.Wrap(g, body, change, width, wrapped);
                for (int i = 0; i < wrapped.Count; i++, y += _lineHeight)
                    lines.Add(new(wrapped[i], y, i == 0));
                y += Px(6);
            }
            int height = y + Px(10);
            _cards.Add(new(note.Version.ToString(3), DateText(note.Date), note.Version == current, top, height, lines.ToArray()));
            top += height + Px(12);
        }
        _content = Math.Max(0, top - Px(12));
    }

    int Px(float v) => (int)MathF.Round(v * _s);
    GdiFont BodyFont() => new(UiFonts.Medium, 15 * _s, false);
    HistoryPanel.Scrollbar? Bar => HistoryPanel.GetScrollbar(_area, 0, _content, _scroll, _s);

    /// <summary>스크롤 막대 자리. 창 이동 대신 클릭을 받도록 호스트 창이 버튼 영역으로 등록한다.</summary>
    public RECT? ScrollTrack => Bar?.Track;

    internal static string DateText(string date) =>
        DateTime.TryParseExact(date, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var day)
            ? T($"{day.Year}년 {day.Month}월 {day.Day}일", $"{day:MMMM d, yyyy}") : date;

    public void Draw(Gfx g, bool scrollHover)
    {
        using var body = BodyFont();
        using var caption = new GdiFont(UiFonts.Medium, 13 * _s, false);
        using var heading = new GdiFont(UiFonts.Family, 17 * _s, true);
        if (_cards.Count == 0)
        {
            g.CenterText(T("표시할 변경 내역이 없어요.", "There are no release notes to show."), body, TextSub, _area.Left, _area.Top, _area.Width, _area.Height);
            return;
        }

        g.SetClip(_area);
        int left = _area.Left, width = _area.Width - Px(ScrollGutter);
        foreach (var card in _cards)
        {
            int top = _area.Top + card.Top - _scroll;
            if (top + card.Height <= _area.Top) continue;
            if (top >= _area.Bottom) break;
            g.FillRoundRect(CardBg, left, top, width, card.Height, Px(14));

            float center = top + Px(27), x = left + Px(18);
            g.Text(card.Version, heading, TextMain, x, center - g.LineHeight(heading) / 2);
            if (card.Current)
            {
                x += g.MeasureWidth(card.Version, heading) + Px(10);
                float badge = g.MeasureWidth(T("현재 버전", "Current version"), caption) + Px(16);
                g.FillRoundRect(BadgeBg, x, center - Px(11), badge, Px(22), Px(7));
                g.CenterText(T("현재 버전", "Current version"), caption, Lilac, x, center - Px(11), badge, Px(22));
            }
            g.Text(card.Date, caption, TextSub, left + width - Px(18) - g.MeasureWidth(card.Date, caption),
                center - g.LineHeight(caption) / 2);

            foreach (var line in card.Lines)
            {
                int y = top + line.Top;
                if (y + _lineHeight <= _area.Top) continue;
                if (y >= _area.Bottom) break;
                if (line.First) g.FillEllipse(Lilac, left + Px(20), y + (_lineHeight - Px(5)) / 2f, Px(5), Px(5));
                g.Text(line.Text, body, TextBody, left + Px(34), y + (_lineHeight - g.LineHeight(body)) / 2);
            }
        }
        g.ResetClip();

        if (Bar is { } bar)
        {
            uint color = _thumbGrab.HasValue ? 0xFF8B7CF6 : scrollHover ? 0xFFAAA8C1 : 0xFF66677A;
            g.FillRoundRect(color, bar.Track.Right - Px(8), bar.Thumb.Top, Px(6), bar.Thumb.Height, Px(3));
        }
    }

    /// <returns>메시지를 처리했으면 true. 호스트 창은 더 처리하지 않는다.</returns>
    public bool HandleMessage(nint hwnd, uint msg, nint wParam, nint lParam)
    {
        int y = Win.HiWord(lParam);
        switch (msg)
        {
            case 0x020A: // WM_MOUSEWHEEL
                ScrollTo(_scroll - Win.HiWord(wParam) * Px(90) / 120);
                return true;
            case Win.WM_LBUTTONDOWN when Bar is { } bar && Win.LoWord(lParam) is var x &&
                x >= bar.Track.Left && x < bar.Track.Right && y >= bar.Track.Top && y < bar.Track.Bottom:
                if (y >= bar.Thumb.Top && y < bar.Thumb.Bottom)
                {
                    _thumbGrab = y - bar.Thumb.Top;
                    User32.SetCapture(hwnd);
                    _invalidate();
                }
                else ScrollTo(_scroll + (y < bar.Thumb.Top ? -Page : Page));
                return true;
            case Win.WM_MOUSEMOVE when _thumbGrab is { } grab && Bar is { } bar:
                ScrollTo(bar.ScrollAt(y - grab));
                return true;
            case Win.WM_LBUTTONUP when _thumbGrab.HasValue:
                User32.ReleaseCapture();
                return true;
            case 0x0215 when _thumbGrab.HasValue: // WM_CAPTURECHANGED
                _thumbGrab = null;
                _invalidate();
                return true;
            case Win.WM_KEYDOWN:
                int? target = (int)wParam switch
                {
                    0x21 => _scroll - Page,          // Page Up
                    0x22 or 0x20 => _scroll + Page,  // Page Down, Space
                    0x23 => _content,                // End
                    0x24 => 0,                       // Home
                    0x26 => _scroll - Px(45),        // Up
                    0x28 => _scroll + Px(45),        // Down
                    _ => null,
                };
                if (target is not { } position) return false;
                ScrollTo(position);
                return true;
        }
        return false;
    }

    int Page => Math.Max(1, _area.Height - Px(40));

    void ScrollTo(int position)
    {
        int next = Math.Clamp(position, 0, Math.Max(0, _content - _area.Height));
        if (next == _scroll) return;
        _scroll = next;
        _invalidate();
    }
}

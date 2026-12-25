using LunaCapture.Interop;
using LunaCapture.Services;

namespace LunaCapture.Editor;

internal sealed unsafe partial class EditorWindow
{
    const int EmojiColumns = 9, EmojiCell = 35, EmojiTop = 68;
    // HitStrip에서 셀 인덱스와 탭, 스크롤바, 라이선스 링크를 구분한다.
    const int EmojiTab = 1000, EmojiScroll = 2000, EmojiLicense = 2001;
    int _emojiTab = 1, _emojiRow, _emojiHover = -1, _emojiWheel;
    int? _emojiDrag;
    StickerKind[] _recentEmoji = [];
    StickerKind[] EmojiItems => _emojiTab == 0 ? _recentEmoji : EmojiCatalog.Categories[_emojiTab].Items;
    int EmojiPx(int value) => (int)MathF.Round(value * _scale);
    int EmojiTotalRows => Math.Max(1, (EmojiItems.Length + EmojiColumns - 1) / EmojiColumns);
    int EmojiRows => Math.Clamp((int)((_clientH - _toolbar.Height) / _scale - 135) / EmojiCell, 1, Math.Min(6, EmojiTotalRows));
    int EmojiLastRow => EmojiTotalRows - EmojiRows;
    int EmojiRow => Math.Min(_emojiRow, EmojiLastRow);

    void OpenEmoji()
    {
        _recentEmoji = AppSettings.Current.RecentStickers.Select(EmojiCatalog.Restore).ToArray();
        _emojiHover = -1;
        _emojiWheel = 0;
        if (_emojiTab == 0) _emojiRow = 0;
    }

    HistoryPanel.Scrollbar? EmojiBar(RECT r)
    {
        if (EmojiLastRow == 0) return null;
        var area = new RECT(r.Left, r.Top + EmojiPx(EmojiTop) - EmojiPx(8), r.Right, r.Bottom - EmojiPx(55) + EmojiPx(8));
        var bar = HistoryPanel.GetScrollbar(area, 0, area.Height + EmojiPx(EmojiLastRow * EmojiCell), EmojiPx(EmojiRow * EmojiCell), _scale);
        if (EmojiRows != 1 || bar is not { } shortBar) return bar;
        // 한 줄만 보이는 창에서도 손잡이를 처음부터 끝까지 움직일 공간을 남긴다.
        var track = shortBar.Track;
        int height = EmojiPx(16);
        int top = track.Top + (track.Height - height) * EmojiRow / EmojiLastRow;
        return shortBar with { Thumb = new RECT(track.Left, top, track.Right, top + height) };
    }

    int HitEmoji(RECT r, int x, int y)
    {
        float px = (x - r.Left) / _scale, py = (y - r.Top) / _scale;
        if (py >= 4 && py < 42 && px >= 11 && px < 335)
            return EmojiTab + (int)((px - 11) / 36);
        if (py >= EmojiTop && py < EmojiTop + EmojiRows * EmojiCell)
        {
            if (EmojiBar(r) is { } bar && x >= bar.Track.Left) return EmojiScroll;
            if (px < 10 || px >= 10 + EmojiColumns * EmojiCell) return -1;
            int index = (EmojiRow + (int)((py - EmojiTop) / EmojiCell)) * EmojiColumns + (int)((px - 10) / EmojiCell);
            if (index < EmojiItems.Length) return index;
        }
        if (py >= EmojiTop + EmojiRows * EmojiCell + 10 && px >= 236 && px < 338) return EmojiLicense;
        return -1;
    }

    void HoverEmoji(int hit)
    {
        if (_emojiHover == hit) return;
        _emojiHover = hit;
        Invalidate();
    }

    void ClickEmoji(int hit, int y)
    {
        if (hit == EmojiLicense)
        {
            _options ??= TextViewerWindow.EmojiLicense(Handle, () => _options = null);
            return;
        }
        if (hit == EmojiScroll)
        {
            if (EmojiBar(StripRect()) is not { } bar) return;
            _emojiDrag = y >= bar.Thumb.Top && y < bar.Thumb.Bottom ? y - bar.Thumb.Top : bar.Thumb.Height / 2;
            User32.SetCapture(Handle);
            DragEmojiScroll(y);
            return;
        }
        if (hit >= EmojiTab)
        {
            _emojiTab = hit - EmojiTab;
            _emojiRow = _emojiWheel = 0;
            _emojiHover = -1;
        }
        else
        {
            s_sticker = EmojiItems[hit];
            _stripOpen = false;
            if (AppSettings.Current.RememberSticker((int)s_sticker)) AppSettings.Save();
            if (_selected is StickerAnnotation st && st.Kind != s_sticker)
            {
                PushUndo();
                st.Kind = s_sticker;
                RebuildCommitted();
            }
        }
        Invalidate();
    }

    bool ScrollEmoji(int x, int y, int delta)
    {
        if (_emojiDrag.HasValue) return true;
        if (!HasStrip || StripMode != 1) return false;
        var r = StripRect();
        if (x < r.Left || x >= r.Right || y < r.Top || y >= r.Bottom) return false;
        _emojiWheel += delta;
        _emojiRow = Math.Clamp(EmojiRow - _emojiWheel / 120 * 2, 0, EmojiLastRow);
        _emojiWheel %= 120;
        _emojiHover = HitEmoji(r, x, y);
        Invalidate();
        return true;
    }

    void DragEmojiScroll(int y)
    {
        if (_emojiDrag is not int offset || EmojiBar(StripRect()) is not { } bar) return;
        _emojiRow = Math.Clamp((int)MathF.Round(bar.ScrollAt(y - offset) / (_scale * EmojiCell)), 0, EmojiLastRow);
        Invalidate();
    }

    void EndEmojiScroll()
    {
        _emojiDrag = null;
        User32.ReleaseCapture();
        HoverEmoji(-1);
    }

    void DrawEmoji(Gfx g, RECT r)
    {
        float s = _scale;
        float X(float x) => r.Left + x * s;
        float Y(float y) => r.Top + y * s;
        const uint muted = 0xFFBEBCCB, line = 0xFF46454F, accent = 0xFFB6ABFF;
        using var label = new GdiFont(UiFonts.Family, 13 * s, bold: true);
        using var small = new GdiFont(UiFonts.Medium, 12 * s, bold: false);
        var tabs = EmojiCatalog.Categories;
        g.FillRoundRect(0xFF29292F, r.Left, r.Top, r.Width, r.Height, 10 * s);
        g.FillRect(line, X(10), Y(43), 326 * s, s);
        for (int i = 0; i < tabs.Length; i++)
        {
            int cx = 29 + i * 36;
            if (_emojiTab == i || _emojiHover == EmojiTab + i)
                g.FillRoundRect(_emojiTab == i ? 0xFF504970 : 0xFF41414B, X(cx - 16), Y(7), 32 * s, 32 * s, 7 * s);
            if (_emojiTab == i) g.FillRoundRect(accent, X(cx - 12), Y(42), 24 * s, 2 * s, s);
            if (i == 0)
            {
                g.Ellipse(muted, 1.6f * s, X(cx - 8), Y(15), 16 * s, 16 * s);
                g.Lines(muted, 1.6f * s, [new(X(cx), Y(18)), new(X(cx), Y(23)), new(X(cx + 4), Y(25))]);
            }
            else Stickers.Draw(g, i == tabs.Length - 1 ? StickerKind.Star : tabs[i].Items[0], X(cx), Y(23), 21 * s);
        }

        var items = EmojiItems;
        g.Text(tabs[_emojiTab].Name, label, 0xFFF6F5FC, X(14), Y(49));
        string count = T($"{items.Length}개", $"{items.Length}");
        g.Text(count, small, muted, X(331) - g.MeasureWidth(count, small), Y(50));
        var current = _selected is StickerAnnotation st ? st.Kind : s_sticker;
        int first = EmojiRow * EmojiColumns;
        int end = Math.Min(items.Length, first + EmojiRows * EmojiColumns);
        for (int i = first; i < end; i++)
        {
            float cx = 10 + ((i % EmojiColumns) + 0.5f) * EmojiCell;
            float cy = EmojiTop + ((i - first) / EmojiColumns + 0.5f) * EmojiCell;
            if (_emojiHover == i || current == items[i])
                g.FillRoundRect(current == items[i] ? 0xFF574C86 : 0xFF464651, X(cx - 16.5f), Y(cy - 16.5f), 33 * s, 33 * s, 7 * s);
            Stickers.Draw(g, items[i], X(cx), Y(cy), (_emojiHover == i ? 31 : 26) * s);
        }
        if (items.Length == 0)
            g.CenterText(T("사용한 이모지가 여기에 표시돼요", "Emoji you use will show up here"), label, muted, X(0), Y(EmojiTop), r.Width, EmojiRows * EmojiCell * s);
        if (EmojiBar(r) is { } bar)
        {
            var t = bar.Thumb;
            g.FillRoundRect(_emojiDrag.HasValue || _emojiHover == EmojiScroll ? accent : 0xFF767580,
                t.Left + 5 * s, t.Top, 6 * s, t.Height, 3 * s);
        }

        int footer = EmojiTop + EmojiRows * EmojiCell + 4;
        g.FillRect(line, X(10), Y(footer), 326 * s, s);
        if (_emojiHover >= EmojiTab && _emojiHover < EmojiTab + tabs.Length)
            g.Text(tabs[_emojiHover - EmojiTab].Name, label, accent, X(15), Y(footer + 17));
        else
        {
            var preview = _emojiHover >= first && _emojiHover < end ? items[_emojiHover] : current;
            Stickers.Draw(g, preview, X(32), Y(footer + 25), 40 * s);
            g.Text(Stickers.Name(preview), label, 0xFFFFFFFF, X(62), Y(footer + 17));
        }
        g.CenterText(T("Noto Emoji 정보", "Noto Emoji"), small, _emojiHover == EmojiLicense ? accent : muted, X(236), Y(footer), 102 * s, 50 * s);
    }
}

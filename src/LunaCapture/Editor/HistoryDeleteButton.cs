using LunaCapture.Interop;
using LunaCapture.Services;

namespace LunaCapture.Editor;

internal static class HistoryDeleteButton
{
    public static RECT Bounds(RECT cell, float scale)
    {
        int size = (int)MathF.Round(24 * scale), gap = (int)MathF.Round(2 * scale);
        return new(cell.Right - size, cell.Bottom - size - gap, cell.Right, cell.Bottom - gap);
    }

    public static bool Contains(RECT cell, float scale, int x, int y)
    {
        var r = Bounds(cell, scale);
        return x >= r.Left && x < r.Right && y >= r.Top && y < r.Bottom;
    }

    public static void Draw(Gfx g, RECT cell, float scale, bool hover)
    {
        var r = Bounds(cell, scale);
        if (hover) g.FillRoundRect(0xFF583039, r.Left, r.Top, r.Width, r.Height, 4 * scale);
        uint color = hover ? 0xFFFF8C96 : 0xFFAAAAB6;
        float x = r.Left + 6 * scale, y = r.Top + 5 * scale;
        g.Rect(color, scale, x + 2 * scale, y + 4 * scale, 8 * scale, 10 * scale);
        g.FillRect(color, x, y + 2 * scale, 12 * scale, scale);
        g.Rect(color, scale, x + 4 * scale, y, 4 * scale, 2 * scale);
        g.FillRect(color, x + 5 * scale, y + 6 * scale, scale, 6 * scale);
        g.FillRect(color, x + 8 * scale, y + 6 * scale, scale, 6 * scale);
    }

    public static bool Confirm(nint owner, string question, HistorySummary summary, string? action = null)
    {
        string text = T($"{question}\n\n{summary.Description}\n\n원본과 편집 정보, 미리보기를 지워요. 되돌릴 수 없어요.\n별도로 저장한 이미지·GIF·동영상 파일은 유지돼요.", $"{question}\n\n{summary.Description}\n\nThis deletes the originals, edits and previews. You can't undo this.\nImages, GIFs and videos you saved separately are kept.");
        return LunaPopup.Confirm(owner, text, T("캡처 기록 정리", "Clean up history"), action ?? T("삭제", "Delete"), danger: true);
    }

    public static bool Delete(nint owner, HistoryEntry entry)
    {
        if (!Confirm(owner, T("이 캡처 기록을 삭제할까요?", "Delete this capture from your history?"), HistoryStore.Summarize([entry]))) return false;
        bool deleted = HistoryStore.Delete(entry.Id);
        if (!deleted) LunaPopup.Alert(owner, T("기록을 완전히 삭제하지 못했어요. 잠시 후 다시 시도해 주세요.", "Couldn't delete everything. Please try again in a moment."), T("삭제 실패", "Couldn't delete"), warning: true);
        return deleted;
    }
}

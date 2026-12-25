using LunaCapture.Editor;

namespace LunaCapture.Services;

/// <summary>언어 선택과 영어 화면 배치 검사.</summary>
internal static class LangSelfTest
{
    internal static void Run()
    {
        static void Check(bool condition, string name) { if (!condition) throw new Exception("언어 검사 실패: " + name); }
        string? before = Fixed;
        try
        {
            Fixed = null;
            Use("ko");
            Check(T("가", "A") == "가", "한국어");
            var korean = ReleaseNotes.History(new(1, 4, 14));
            Use("en");
            Check(T("가", "A") == "A", "영어");
            Check(Qty(1, "image") == "1 image" && Qty(2, "image") == "2 images", "단수와 복수");
            var english = ReleaseNotes.History(new(1, 4, 14));
            Check(english.Length > 0 && english.Length < korean.Length && english[0].Version == new Version(1, 4, 14), "영어 변경 내역");
            Check(!english.SelectMany(x => x.Changes).Any(HasKorean), "영어 변경 내역에 남은 한국어");
            Check(!EmojiCatalog.Categories.Any(c => HasKorean(c.Name) || c.Items.Any(i => HasKorean(Stickers.Name(i)))), "이모지 이름");
            Toolbar.TestLayout();
            ColorPaletteWindow.TestMoods();
        }
        finally
        {
            Fixed = before;
            Use(AppSettings.Current.Language);
        }
    }

    static bool HasKorean(string text) => text.Any(c => c is >= '가' and <= '힣');
}

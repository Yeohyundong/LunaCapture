using LunaCapture.Graphics;
using LunaCapture.Interop;
using LunaCapture.Services;

namespace LunaCapture.Editor;

internal static class EmojiSelfTest
{
    internal static void Run()
    {
        var all = EmojiCatalog.Categories.SelectMany(c => c.Items).ToArray();
        if (all.Length != 307 || all.Distinct().Count() != all.Length ||
            !EmojiCatalog.License().Contains("END OF TERMS AND CONDITIONS"))
            throw new Exception("이모지 목록 또는 라이선스 누락");

        using var surface = new GdiSurface(64, 64);
        using var g = new Gfx(surface.Dc, forImage: true);
        var settings = new AppSettings();
        foreach (var kind in all)
        {
            if (EmojiCatalog.Restore((int)kind) != kind) throw new Exception("스티커 번호 복원 실패");
            if (Stickers.All.Contains(kind)) Stickers.Draw(g, kind, 32, 32, 52);
            else if (!EmbeddedPng.Draw(g, (int)kind, 32, 32, 52))
                throw new Exception($"이모지 렌더링 실패 U+{(int)kind:X4}");
            settings.RememberSticker((int)kind);
        }
        settings.RememberSticker((int)StickerKind.Star);
        if (settings.RememberSticker((int)StickerKind.Star) || settings.RememberSticker(-1) ||
            settings.RecentStickers.Count != 16 || settings.RecentStickers.Distinct().Count() != 16 ||
            settings.RecentStickers[0] != (int)StickerKind.Star || settings.RecentStickers[1] != (int)StickerKind.Smile)
            throw new Exception("최근 스티커 중복 또는 정렬 오류");
    }
}

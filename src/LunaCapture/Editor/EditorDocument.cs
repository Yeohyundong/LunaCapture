using LunaCapture.Graphics;

namespace LunaCapture.Editor;

/// <summary>
/// 편집기가 지금 다루는 이미지 한 장: 원본 + 그려 둔 주석 + "바꾼 게 있으면 어떻게 저장할지".
/// 편집 창은 그대로 두고 이 문서만 바꿔 끼워서 기록 패널의 다른 캡처로 넘어간다.
/// </summary>
internal sealed class EditorDocument
{
    public required PixelImage Original { get; init; }
    public List<Annotation> Items { get; init; } = [];
    public string? HistoryId { get; init; }
    public string? OpenedFileName { get; init; }
    public bool BlankCanvas { get; init; }
    public bool PendingCapture { get; init; }
    public string? SuggestedFileName { get; init; }
    public string? AutomaticPath { get; init; }
    /// <summary>완성 이미지, 현재 원본, 주석 목록, 직접 복사한 클립보드 보존 여부.</summary>
    public required Action<PixelImage, PixelImage, List<Annotation>, bool> Save { get; init; }
}

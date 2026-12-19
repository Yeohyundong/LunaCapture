using LunaCapture.Capture;
using LunaCapture.Editor;
using LunaCapture.Graphics;

namespace LunaCapture.Services;

/// <summary>사진 한 장의 자동 출력. 캡처 직후와 편집 완료 시 각각 현재 설정을 적용한다.</summary>
internal sealed class PhotoOutput(string? fileName = null, string? openedFileName = null,
    string? savedPath = null, string? historyId = null)
{
    public string? HistoryId { get; private set; } = historyId;
    public string? SavedPath { get; private set; } = savedPath;
    public string? SuggestedName => openedFileName != null ? EditableImageFile.CopyName(openedFileName) :
        fileName ?? Path.GetFileName(SavedPath);

    internal readonly record struct Result(string? Path, bool Copied, bool Recorded, string? Error)
    {
        public bool HasOutput => Path != null || Copied || Recorded;
        public bool RequiresAttention => !HasOutput || (Path == null &&
            (AppSettings.Current.AutoSaveImage || AppSettings.Current.KeepHistory && !Recorded));
        public string Status
        {
            get
            {
                var parts = new List<string>();
                if (Path != null) parts.Add("PNG 저장");
                if (Copied) parts.Add("클립보드 복사");
                if (Recorded) parts.Add("기록 보관");
                if (Error != null) parts.Add(Error);
                return parts.Count == 0 ? "자동 저장·복사·기록 꺼짐 · Ctrl+S로 저장하거나 Ctrl+C로 복사하세요"
                    : string.Join(" · ", parts);
            }
        }
    }

    public Result Write(PixelImage image, PixelImage original, List<Annotation> items,
        Func<PixelImage, bool> copy, bool originalChanged = false, bool skipCopy = false)
    {
        var settings = AppSettings.Current;
        bool copied = false, recorded = false;
        string? path = null, error = null;
        void Failed(string reason) => error = error == null ? reason : error + " · " + reason;

        if (settings.AutoCopyImage && !skipCopy)
        {
            try { copied = copy(image); }
            catch (Exception ex) { Log.Error(ex); }
            if (!copied) Failed("클립보드 복사 실패");
        }
        if (settings.AutoSaveImage)
        {
            try
            {
                if (openedFileName != null && SavedPath == null)
                    path = EditableImageFile.SaveCopy(image, settings.ImageFolderOrDefault, openedFileName);
                else if (SavedPath == null)
                    path = EditableImageFile.SaveNew(image, settings.ImageFolderOrDefault,
                        fileName ?? CaptureFileName.Create(null, DateTime.Now, "png"));
                else
                {
                    Directory.CreateDirectory(Path.GetDirectoryName(SavedPath)!);
                    PngEncoder.Save(image, SavedPath);
                    path = SavedPath;
                }
                SavedPath = path;
            }
            catch (Exception ex) { Log.Error(ex); Failed("PNG 저장 실패"); }
        }
        if (settings.KeepHistory)
        {
            // 삭제되거나 밀려난 기록은 다시 추가하지 않는다.
            if (HistoryId != null)
                recorded = HistoryStore.UpdateImage(HistoryId, image, items, path, originalChanged ? original : null);
            else
            {
                HistoryId = HistoryStore.AddImage(original, path, image, items);
                recorded = HistoryId != null;
            }
            if (!recorded) Failed("기록 보관 실패");
        }
        return new(path, copied, recorded, error);
    }
}

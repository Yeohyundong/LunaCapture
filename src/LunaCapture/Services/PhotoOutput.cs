using LunaCapture.Capture;
using LunaCapture.Editor;
using LunaCapture.Graphics;

namespace LunaCapture.Services;

/// <summary>사진 한 장의 자동 출력. 캡처 직후와 편집 완료 시 각각 현재 설정을 적용한다.</summary>
internal sealed class PhotoOutput(string? fileName = null, string? openedFileName = null,
    string? savedPath = null, string? historyId = null, bool editedVersion = false)
{
    bool _editedVersion = editedVersion, _separateFile;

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
                string saved = (Path != null, Recorded) switch
                {
                    (true, true) => T("파일과 캡처 기록에 저장했어요.", "Saved to a file and to your history."),
                    (true, false) => T("파일로 저장했어요.", "Saved to a file."),
                    (false, true) => T("캡처 기록에 저장했어요.", "Saved to your history."),
                    _ => ""
                };
                if (Copied) saved += T((saved.Length > 0 ? " " : "") + "이미지를 복사했어요.", (saved.Length > 0 ? " " : "") + "Image copied.");
                if (Error != null) return saved.Length > 0 ? saved + " " + Error : Error;
                return saved.Length > 0 ? saved : T("자동 저장이 꺼져 있어요. Ctrl+S로 저장하거나 Ctrl+C로 복사하세요.", "Auto save is off. Press Ctrl+S to save or Ctrl+C to copy.");
            }
        }
    }

    public Result Write(PixelImage image, PixelImage original, List<Annotation> items,
        Func<PixelImage, bool> copy, bool originalChanged = false, bool skipCopy = false,
        PixelImage? first = null)
    {
        var settings = AppSettings.Current;
        // 이미지 자체를 처음 바꿨다면 원본 기록과 파일은 그대로 두고 수정본을 따로 만든다.
        bool separate = originalChanged && settings.KeepHistory && !_editedVersion;
        bool copied = false, recorded = false;
        string? path = null, error = null;
        void Failed(string reason) => error = error == null ? reason : error + " " + reason;

        if (settings.AutoCopyImage && !skipCopy)
        {
            try { copied = copy(image); }
            catch (Exception ex) { Log.Error(ex); }
            if (!copied) Failed(T("이미지를 복사하지 못했어요.", "Couldn't copy the image."));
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
                else if (separate && !_separateFile)
                {
                    path = EditableImageFile.SaveCopy(image, Path.GetDirectoryName(SavedPath)!, Path.GetFileName(SavedPath));
                    _separateFile = true;
                }
                else
                {
                    Directory.CreateDirectory(Path.GetDirectoryName(SavedPath)!);
                    PngEncoder.Save(image, SavedPath);
                    path = SavedPath;
                }
                SavedPath = path;
            }
            catch (Exception ex) { Log.Error(ex); Failed(T("파일을 저장하지 못했어요.", "Couldn't save the file.")); }
        }
        if (settings.KeepHistory)
        {
            // 삭제되거나 밀려난 기록은 다시 추가하지 않는다.
            if (separate)
            {
                if (HistoryId == null && first != null)
                    HistoryId = HistoryStore.AddImage(first, null);
                string? edited = HistoryId != null && !HistoryStore.Exists(HistoryId) ? null
                    : HistoryStore.AddImage(original, path, image, items, editedFrom: HistoryId);
                recorded = edited != null;
                if (recorded) (HistoryId, _editedVersion) = (edited, true);
            }
            else if (HistoryId != null)
                recorded = HistoryStore.UpdateImage(HistoryId, image, items, path, originalChanged ? original : null);
            else
            {
                HistoryId = HistoryStore.AddImage(original, path, image, items);
                recorded = HistoryId != null;
            }
            if (!recorded) Failed(T("캡처 기록에 저장하지 못했어요.", "Couldn't save to your history."));
        }
        return new(path, copied, recorded, error);
    }
}

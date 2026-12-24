using LunaCapture.Graphics;
using LunaCapture.Interop;
using LunaCapture.Services;

namespace LunaCapture.Editor;

internal enum OutputTarget { Whole, Region, Objects }

/// <summary>현재 편집 상태에서의 직접 출력만 추적한다. 선택 변경은 편집으로 세지 않는다.</summary>
internal sealed class EditorOutput
{
    public Func<nint, PixelImage, byte[]?, bool> SetClipboard { get; init; } = ClipboardService.SetObjectImage;
    public Func<uint> Sequence { get; init; } = User32.GetClipboardSequenceNumber;
    public Func<nint, string, string?> PickFile { get; init; } = FileDialog.SaveImage;
    public Func<nint, string, string, string, bool> Confirm { get; init; } =
        (owner, message, title, action) => LunaPopup.Confirm(owner, message, title, action, "계속 편집", danger: true);
    public Action<nint, string> Error { get; init; } =
        (owner, message) => LunaPopup.Alert(owner, message, "편집본 저장 실패", warning: true);

    string? _saved;
    uint _copySequence;
    bool _wholeCopy;
    bool CopyStillAvailable => _copySequence != 0 && Sequence() == _copySequence;
    public bool Copied { get; private set; }
    public bool Partial { get; private set; }
    public bool HasWholeResult => File.Exists(_saved) || _wholeCopy && CopyStillAvailable;

    public void Reset()
    {
        Copied = Partial = false;
        _copySequence = 0;
        _wholeCopy = false;
        _saved = null;
    }

    public bool Copy(nint owner, PixelImage image, byte[]? objects, bool complete)
    {
        if (!SetClipboard(owner, image, objects)) return false;
        Copied = true;
        Partial |= !complete;
        _copySequence = Sequence();
        _wholeCopy = complete;
        return true;
    }

    public void Save(PixelImage image, string path, bool complete)
    {
        path = Path.GetFullPath(path);
        ImageSaveFormat.Save(image, path);
        if (complete) _saved = path;
        else
        {
            if (string.Equals(_saved, path, StringComparison.OrdinalIgnoreCase)) _saved = null;
            Partial = true;
        }
    }

    public string CompletionTip(bool needsOutput, bool newInput, bool editing)
    {
        var settings = AppSettings.Current;
        string title = editing ? "편집 창 닫기" : "편집 창 닫기 (Enter)";
        bool keepCopy = Copied && !newInput;
        bool autoCopy = settings.AutoCopyImage && !keepCopy;
        string clipboard = keepCopy && CopyStillAvailable ? "\n창을 닫아도 복사한 내용을 붙여넣을 수 있어요." : "";
        if (!needsOutput) return title + clipboard;

        string save = (settings.AutoSaveImage, settings.KeepHistory) switch
        {
            (true, true) => "\n전체 이미지를 파일로 저장하고 캡처 기록에도 남겨요.",
            (true, false) => "\n전체 이미지를 파일로 저장해요.",
            (false, true) => "\n전체 이미지를 캡처 기록에 저장해요.",
            _ => ""
        };
        if (save.Length == 0 && !autoCopy)
        {
            if (!newInput && HasWholeResult) return title + clipboard;
            return title + "\n저장하지 않고 닫을지 먼저 물어봐요." + clipboard;
        }
        if (autoCopy) clipboard = save.Length == 0
            ? "\n전체 이미지를 복사해요. 파일은 저장하지 않아요."
            : "\n전체 이미지를 클립보드에 복사해요.";
        return title + save + clipboard;
    }
}

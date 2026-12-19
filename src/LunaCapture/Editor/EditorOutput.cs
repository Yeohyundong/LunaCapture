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
    public Func<nint, string, string?> PickFile { get; init; } = FileDialog.SavePng;
    public Func<nint, string, string, string, bool> Confirm { get; init; } =
        (owner, message, title, action) => LunaPopup.Confirm(owner, message, title, action, "계속 편집", danger: true);
    public Action<nint, string> Error { get; init; } =
        (owner, message) => LunaPopup.Alert(owner, message, "편집본 저장 실패", warning: true);

    string? _saved;
    uint _wholeCopy;
    public bool Copied { get; private set; }
    public bool Partial { get; private set; }
    public bool HasWholeResult => File.Exists(_saved) || _wholeCopy != 0 && Sequence() == _wholeCopy;

    public void Reset()
    {
        Copied = Partial = false;
        _wholeCopy = 0;
        _saved = null;
    }

    public bool Copy(nint owner, PixelImage image, byte[]? objects, bool complete)
    {
        if (!SetClipboard(owner, image, objects)) return false;
        Copied = true;
        Partial |= !complete;
        _wholeCopy = complete ? Sequence() : 0;
        return true;
    }

    public void Save(PixelImage image, string path, bool complete)
    {
        path = Path.GetFullPath(path);
        PngEncoder.Save(image, path);
        if (complete) _saved = path;
        else
        {
            if (string.Equals(_saved, path, StringComparison.OrdinalIgnoreCase)) _saved = null;
            Partial = true;
        }
    }

    public string CompletionTip()
    {
        var settings = AppSettings.Current;
        var actions = new List<string>();
        if (settings.AutoSaveImage) actions.Add("PNG 저장");
        if (settings.KeepHistory) actions.Add("기록 보관");
        if (Copied) actions.Add("직접 복사 유지");
        else if (settings.AutoCopyImage) actions.Add("전체 복사");
        return "완료 (Enter) · " + (actions.Count == 0 ? "자동 출력 꺼짐" : "편집 시 " + string.Join(" · ", actions));
    }
}

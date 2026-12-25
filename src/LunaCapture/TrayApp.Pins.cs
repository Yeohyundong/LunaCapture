using LunaCapture.Editor;
using LunaCapture.Graphics;
using LunaCapture.Interop;
using LunaCapture.Services;

namespace LunaCapture;

internal sealed unsafe partial class TrayApp
{
    const uint CmdRestorePins = 155, CmdClosePins = 156, CmdGatherPins = 157;
    readonly List<PinnedImageWindow> _pins = [];

    void PinFromHistory(HistoryEntry entry)
    {
        try
        {
            if (HistoryStore.LoadForJoin(entry.Id) is { } image) { PinPhoto(image); return; }
        }
        catch (Exception ex) { Log.Error(ex); }
        Notify(T("화면 고정", "Pin to screen"),T("사진이나 편집 기록을 읽을 수 없어요.", "Couldn't read the picture or its edits."),Win.NIIF_WARNING);
    }

    void PinPhoto(PixelImage image)
    {
        var pin = new PinnedImageWindow(image,_pins.Count,p => _pins.Remove(p),EditPin,
            message => Notify(T("화면 고정", "Pin to screen"),message,Win.NIIF_INFO));
        _pins.Add(pin);
    }

    void EditPin(PixelImage image)
    {
        if (_joining || LunaPopup.ModalOpen) return;
        EditorDocument Make(PixelImage photo) => MakeDocument(photo,[],new PhotoOutput(),pendingCapture:true);
        try
        {
            if (_editor != null) _editor.EditPinned(image,Make);
            else OpenEditor(Make(image),EditorWindow.PinnedStatus);
        }
        catch (Exception ex)
        {
            Log.Error(ex);
            Notify(T("화면 고정", "Pin to screen"),T("편집 창을 열지 못했어요. 고정한 사진은 그대로 남아 있어요.", "Couldn't open the editor. The pinned picture is still there."),Win.NIIF_WARNING);
        }
    }

    void AppendPins(nint menu)
    {
        if (_pins.Count == 0) return;
        if (_pins.Any(p => p.ClickThrough))
            User32.AppendMenuW(menu,Win.MF_STRING,CmdRestorePins,T("클릭 통과 해제", "Turn off click-through"));
        User32.AppendMenuW(menu,Win.MF_STRING,CmdGatherPins,T("고정 창 모으기", "Gather pinned pictures"));
        User32.AppendMenuW(menu,Win.MF_STRING,CmdClosePins,T($"고정 창 모두 닫기 ({_pins.Count}개)", $"Close all pinned pictures ({_pins.Count})"));
        User32.AppendMenuW(menu,Win.MF_SEPARATOR,0,null);
    }

    void GatherPins()
    {
        POINT cursor;
        User32.GetCursorPos(&cursor);
        for (int i=0;i<_pins.Count;i++) _pins[i].Gather(cursor,i);
    }

    void RestorePins()
    {
        foreach (var pin in _pins) pin.PassClicks(false);
    }

    void ClosePins()
    {
        foreach (var pin in _pins.ToArray()) pin.Destroy();
    }
}

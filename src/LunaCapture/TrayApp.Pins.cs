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
        Notify("화면 고정","사진이나 편집 기록을 읽을 수 없어요.",Win.NIIF_WARNING);
    }

    void PinPhoto(PixelImage image)
    {
        var pin = new PinnedImageWindow(image,_pins.Count,p => _pins.Remove(p),EditPin,
            message => Notify("화면 고정",message,Win.NIIF_INFO));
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
            Notify("화면 고정","편집 창을 열지 못했어요. 고정한 사진은 그대로 남아 있어요.",Win.NIIF_WARNING);
        }
    }

    void AppendPins(nint menu)
    {
        if (_pins.Count == 0) return;
        if (_pins.Any(p => p.ClickThrough))
            User32.AppendMenuW(menu,Win.MF_STRING,CmdRestorePins,"클릭 통과 해제");
        User32.AppendMenuW(menu,Win.MF_STRING,CmdGatherPins,"고정 창 모으기");
        User32.AppendMenuW(menu,Win.MF_STRING,CmdClosePins,$"고정 창 모두 닫기 ({_pins.Count}개)");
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

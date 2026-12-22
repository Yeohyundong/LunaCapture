using LunaCapture.Editor;
using LunaCapture.Graphics;
using LunaCapture.Interop;
using LunaCapture.Services;

namespace LunaCapture;

/// <summary>캡처 기록: 기록 창 열기, 기록에서 다시 편집·복사.</summary>
internal sealed partial class TrayApp
{
    HistoryWindow? _history;
    const nuint HistoryTimer = 72;

    void RunHistoryCleanup()
    {
        int days = HistoryStore.RetentionDays;
        if (_joining || !Settings.KeepHistory || days == 0 || _history?.Confirming == true || _settingsWindow != null ||
            _busy || _finishingCapture || _finishingRecording || IsRecording) return;
        try
        {
            var expired = HistoryStore.Expired(HistoryStore.LoadDates(), days, DateTime.Today, _editor?.CurrentHistoryId);
            if (expired.Count == 0) return;
            var result = HistoryStore.Remove(expired);
            _history?.Reload();
            _editor?.ReloadHistory();
            if (result.Failed > 0) Notify("기록 자동 정리", result.Status, Win.NIIF_WARNING, () => OpenHistory(), "기록 열기");
        }
        catch (Exception ex) { Log.Error(ex); }
    }

    void OpenEditorFromTray()
    {
        if (_editor != null) { _editor.BringToFront(); return; }

        if (!Settings.KeepHistory) { OpenImageFromTray(); return; }
        foreach (var entry in HistoryStore.LoadAll().Where(e => e.Kind == "image"))
        {
            var doc = OpenEntryAsDocument(entry);
            if (doc == null) continue;
            OpenEditor(doc, "최근 캡처를 열었어요");
            return;
        }

        OpenImageFromTray();
    }

    void OpenImageFromTray()
    {
        if (_editor != null)
        {
            _editor.BringToFront();
            _editor.OpenImageFile();
            return;
        }
        var doc = PickImageDocument(Handle);
        if (doc != null && _editor == null) OpenEditor(doc, EditorWindow.FileOpenedStatus);
    }

    EditorDocument? PickImageDocument(nint owner)
    {
        if (FileDialog.OpenImage(owner) is not { } path) return null;
        try
        {
            if (EditableImageFile.Load(path) is { } image)
            {
                string name = Path.GetFileName(path);
                return MakeDocument(image, [], new PhotoOutput(openedFileName: name), openedFileName: name);
            }
        }
        catch (Exception ex) { Log.Error(ex); }
        LunaPopup.Alert(owner, "이미지를 열지 못했어요. 파일이 손상되었거나 너무 큰지 확인해 주세요.\nPNG, JPG, BMP, GIF(첫 장)를 지원해요.", "파일 열기", warning: true);
        return null;
    }

    bool _joining;

    void JoinImages(HistoryEntry[]? entries)
    {
        if (_joining || _editor?.CanJoin == false) return;
        _joining = true;
        nint owner = entries != null ? _history?.Handle ?? Handle : _editor?.Handle ?? Handle;
        nint other = entries != null ? _editor?.Handle ?? 0 : _history?.Handle ?? 0;
        bool disable = other != 0 && User32.IsWindowEnabled(other) != 0;
        bool editing = false;
        try
        {
            if (disable) User32.EnableWindow(other,0);
            bool Edit(PixelImage image, Func<bool> verify)
            {
                var doc = MakeDocument(image, [], new PhotoOutput(), pendingCapture:true);
                return _editor != null ? _editor.OpenJoined(doc,verify) :
                    verify() && OpenEditor(doc,EditorWindow.JoinedStatus);
            }
            var result = JoinDialog.Show(owner,entries,_editor?.CurrentHistoryId,Edit,
                image => ClipboardService.SetImage(Handle,image));
            editing = result.Editing;
            if (result.Copied) Notify("이어 붙이기","사진을 한 장으로 복사했어요.",Win.NIIF_INFO);
        }
        catch (Exception ex)
        {
            Log.Error(ex);
            LunaPopup.Alert(owner,"사진을 불러오지 못했어요. 파일을 확인해 주세요.","이어 붙이기",warning:true);
        }
        finally
        {
            if (disable) User32.EnableWindow(other,1);
            _joining = false;
            if (editing) _editor?.BringToFront();
            MemoryTrimmer.Trim();
        }
    }

    void OpenHistory()
    {
        if (_history != null) { _history.BringToFront(); return; }
        if (Settings.HistoryMax <= 0)
        {
            Notify("캡처 기록이 꺼져 있어요", "트레이 메뉴 › 설정 › 저장과 기록 › 캡처 기록 보관에서 켤 수 있어요.", Win.NIIF_INFO);
            return;
        }
        try
        {
            _history = new HistoryWindow(EditFromHistory, CopyFromHistory,
                () => { _history = null; MemoryTrimmer.Trim(); },
                () => _editor?.ReloadHistory(), () => _editor?.CurrentHistoryId) { JoinImages = JoinImages, PinImage = PinFromHistory };
        }
        catch (Exception ex)
        {
            Log.Error(ex);
            Notify("캡처 기록을 열지 못했어요", ex.Message, Win.NIIF_WARNING);
        }
    }

    /// <summary>기록의 사진을 편집기로 다시 연다: 원본 + 그려 둔 주석(다시 고칠 수 있음).</summary>
    void EditFromHistory(HistoryEntry e)
    {
        // 같은 기록을 다시 열어도 방금 편집한 내용이 반영되도록 저장 후 읽는다.
        if (_editor != null && !_editor.Close()) return;
        e = HistoryStore.LoadAll().FirstOrDefault(x => x.Id == e.Id) ?? e;
        var doc = OpenEntryAsDocument(e);
        if (doc == null)
        {
            Notify("원본을 찾을 수 없어요", "기록 파일이 지워졌어요.", Win.NIIF_WARNING);
            return;
        }
        OpenEditor(doc, EditorWindow.HistoryOpenedStatus);
    }

    /// <summary>복사: 사진은 이미지로(편집 포함), GIF·동영상은 파일로.</summary>
    void CopyFromHistory(HistoryEntry e)
    {
        if (e.Kind != "image")
        {
            if (e.FilePath != null && File.Exists(e.FilePath)) ClipboardService.SetFile(Handle, e.FilePath);
            return;
        }
        // 저장된 편집본이 있으면 그걸, 없으면 원본 + 주석으로 다시 합성
        PixelImage? img = e.FilePath != null ? GdiPlus.LoadImage(e.FilePath) : null;
        if (img == null)
        {
            var original = HistoryStore.LoadOriginal(e.Id);
            if (original != null) img = Composer.Compose(original, HistoryStore.LoadItems(e));
        }
        if (img != null) ClipboardService.SetImage(Handle, img);
        MemoryTrimmer.Trim();
    }
}

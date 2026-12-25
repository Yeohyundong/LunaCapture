using LunaCapture.Graphics;
using LunaCapture.Interop;
using LunaCapture.Recording;
using LunaCapture.Services;

namespace LunaCapture.Editor;

internal sealed unsafe partial class JoinDialog : PanelWindow
{
    const int W = 800, H = 572, Visible = 5;
    const int Side = 0, Gap = 1;
    readonly List<JoinPhoto> _photos = [];
    readonly Func<PixelImage,Func<bool>,bool> _edit;
    readonly Func<PixelImage,bool> _copy;
    readonly string? _currentId;
    JoinLayout _layout;
    int _index, _first, _align = 1, _focus = -1, _drop = -1;
    readonly int[] _values = [0,0];
    bool _match, _white, _drag, _editing, _copied;
    string? _draft, _message;

    JoinDialog(string? currentId, Func<PixelImage,Func<bool>,bool> edit, Func<PixelImage,bool> copy)
        => (_currentId,_edit,_copy) = (currentId,edit,copy);

    internal static (bool Copied, bool Editing) Show(nint owner, HistoryEntry[]? entries, string? currentId,
        Func<PixelImage,Func<bool>,bool> edit, Func<PixelImage,bool> copy)
    {
        var dialog = new JoinDialog(currentId,edit,copy);
        try
        {
            if (entries != null)
                dialog.Add(Ordered(entries).Select(e => new JoinPhoto(e.Id,true)));
            else if (!dialog.Pick(owner)) return default;
            LunaPopup.RunModal(dialog,owner,dialog.Layout);
            return (dialog._copied,dialog._editing);
        }
        finally { dialog.ReleasePhotos(); }
    }

    internal static IEnumerable<HistoryEntry> Ordered(IEnumerable<HistoryEntry> entries)
        => entries.OrderBy(e => e.Created).ThenBy(e => e.Id,StringComparer.Ordinal);

    void Layout(nint owner)
    {
        PlacePanel(owner, T("이미지 이어 붙이기", "Join images"), W,H);
        Imm32.ImmAssociateContext(Handle,0);
    }

    void ReleasePhotos()
    {
        foreach (var photo in _photos) photo.Dispose();
        _photos.Clear();
    }

    void Add(IEnumerable<JoinPhoto> photos)
    {
        int start = _photos.Count;
        foreach (var photo in photos)
        {
            _photos.Add(photo);
            photo.Refresh();
        }
        Select(start);
        if (!_match) DefaultSide();
    }

    bool Pick(nint owner)
    {
        string[] files = FileDialog.PickImages(owner,join:true);
        if (files.Length == 0) return false;
        Add(files.Select(path => new JoinPhoto(path,false)));
        return true;
    }

    bool Horizontal => _layout == JoinLayout.Horizontal;
    void DefaultSide() => _values[Side] = _photos.Where(p => p.Preview != null)
        .Select(p => Horizontal ? p.Size.Height : p.Size.Width).DefaultIfEmpty(1).Min();

    ImageJoin? Plan() => ImageJoin.Arrange(_photos.Select(p => p.Size).ToArray(),_layout,
        _values[Gap],_align,_match ? _values[Side] : null);

    string? Problem(ImageJoin? plan)
    {
        int bad = _photos.FindIndex(p => p.Preview == null);
        if (bad >= 0) return T($"{bad+1}번 사진을 읽을 수 없어요. 다시 고르거나 빼 주세요.", $"Couldn't read picture {bad+1}. Choose it again or remove it.");
        if (_photos.Count < 2) return T("사진을 두 장 이상 골라 주세요.", "Choose two or more pictures.");
        if (_draft == "" || _match && _values[Side] == 0) return T("크기와 간격을 확인해 주세요.", "Check the size and spacing.");
        return plan == null ? T("이미지가 너무 커요. 크기나 간격을 줄여 주세요.", "The image is too large. Reduce the size or spacing.") : null;
    }

    void FocusField(int field = -1)
    {
        _focus = field;
        _draft = _message = null;
    }

    void Select(int index)
    {
        FocusField();
        _index = Math.Clamp(index,0,_photos.Count-1);
        _first = Math.Clamp(_first,Math.Max(0,_index-Visible+1),Math.Min(_index,Math.Max(0,_photos.Count-Visible)));
    }

    void Move(int to)
    {
        if (to < 0 || to >= _photos.Count || to == _index) return;
        var photo = _photos[_index];
        _photos.RemoveAt(_index);
        _photos.Insert(to,photo);
        Select(to);
    }

    void Remove()
    {
        if (_photos.Count < 2) return;
        _photos[_index].Dispose();
        _photos.RemoveAt(_index);
        Select(_index);
        if (!_match) DefaultSide();
    }

    // 저장을 마친 편집 창이 선택한 기록을 갱신했을 때에도 이전 미리보기를 내보내지 않는다.
    bool Verify()
    {
        bool changed = false;
        foreach (var photo in _photos)
        {
            if (photo.Unchanged()) continue;
            photo.Refresh();
            changed = true;
        }
        if (changed) _message = T("원본이 바뀌었어요. 새 미리보기를 확인해 주세요.", "An original changed. Please check the new preview.");
        return !changed;
    }

    void Finish(bool edit)
    {
        _message = null;
        int reading = -1;
        try
        {
            if (!Verify()) return;
            var plan = Plan();
            if (plan == null || Problem(plan) != null) return;
            var result = plan.Build(i =>
            {
                reading = i;
                return _photos[i].Read();
            },_white);
            reading = -1;
            if (!Verify()) return;
            if (edit)
            {
                bool visible = User32.IsWindowVisible(Handle) != 0;
                if (visible) User32.ShowWindow(Handle,0 /* SW_HIDE */);
                try { _editing = _edit(result,Verify); }
                finally
                {
                    if (visible && !_editing && Handle != 0)
                    {
                        User32.ShowWindow(Handle,Win.SW_SHOW);
                        User32.ForceForeground(Handle);
                    }
                }
                if (!_editing) { _message ??= T("편집 창에서 하던 작업을 확인한 뒤 다시 시도해 주세요.", "Check your work in the editor, then try again."); return; }
            }
            else if (!(_copied = _copy(result)))
            {
                _message = T("복사하지 못했어요. 잠시 후 다시 시도해 주세요.", "Couldn't copy. Please try again in a moment.");
                return;
            }
            Destroy();
        }
        catch (OutOfMemoryException) { _message = T("메모리가 부족해요. 크기나 장수를 줄여 주세요.", "Not enough memory. Use a smaller size or fewer pictures."); }
        catch (Exception ex)
        {
            Log.Error(ex);
            _message = reading >= 0 ? T($"{reading+1}번 사진을 다시 확인해 주세요.", $"Please check picture {reading+1}.") : T("완료하지 못했어요. 다시 시도해 주세요.", "Couldn't finish. Please try again.");
        }
    }

    void Input(char c)
    {
        if (_focus < 0) return;
        string text = _draft ?? "";
        if (c == '\b') text = text.Length > 0 ? text[..^1] : "";
        else if (char.IsAsciiDigit(c) && text.Length < 5) text += c;
        else return;
        _draft = text;
        _values[_focus] = text.Length == 0 ? 0 : int.Parse(text);
        _message = null;
    }

    void Key(int key)
    {
        if (key == Win.VK_ESCAPE) { Destroy(); return; }
        if (key == Win.VK_RETURN)
        {
            if (_focus >= 0) FocusField();
            else Finish(false);
            return;
        }
        if (key == 9) { FocusField(_match && _focus != Side ? Side : Gap); return; }
        if (_focus >= 0)
        {
            if (key == 'A' && Win.IsKeyDown(Win.VK_CONTROL)) _draft = null;
            if (key == Win.VK_DELETE) { _draft = null; Input('\b'); }
            if (key is 0x26 or 0x28)
            {
                int step = Win.IsKeyDown(Win.VK_SHIFT) ? 10 : 1;
                int v = Math.Clamp(_values[_focus]+(key == 0x26 ? step : -step),_focus == Gap ? 0 : 1,32767);
                _draft = (_values[_focus] = v).ToString();
            }
            return;
        }
        if (key is 0x25 or 0x27)
        {
            int to = _index + (key == 0x25 ? -1 : 1);
            if (Win.IsKeyDown(Win.VK_CONTROL)) Move(to); else Select(to);
        }
        if (key == Win.VK_DELETE) Remove();
    }

    int ThumbAt(int x, int y)
    {
        for (int i = _first; i < Math.Min(_first+Visible,_photos.Count); i++)
        {
            RECT r = Thumb(i-_first);
            if (x >= r.Left && x < r.Right && y >= r.Top && y < r.Bottom) return i;
        }
        return -1;
    }

    protected override nint WndProc(uint msg, nint wParam, nint lParam)
    {
        int x = Win.LoWord(lParam), y = Win.HiWord(lParam);
        switch (msg)
        {
            case Win.WM_CLOSE: Destroy(); return 0;
            case Win.WM_KEYDOWN:
                if (_drag) { if (wParam == Win.VK_ESCAPE) User32.ReleaseCapture(); }
                else if (wParam != Win.VK_RETURN || ((long)lParam & (1L << 30)) == 0) Key((int)wParam);
                Invalidate(); return 0;
            case Win.WM_CHAR: if (!_drag) Input((char)wParam); Invalidate(); return 0;
            case Win.WM_LBUTTONDOWN when ThumbAt(x,y) is var i && i >= 0:
                Select(i);
                _drag = true;
                User32.SetCapture(Handle);
                Invalidate(); return 0;
            case Win.WM_MOUSEMOVE when _drag:
                _drop = ThumbAt(x,y);
                Invalidate(); return 0;
            case Win.WM_LBUTTONUP when _drag:
                Move(ThumbAt(x,y));
                User32.ReleaseCapture(); return 0;
            case 0x0215: _drag = false; _drop = -1; Invalidate(); return 0;
            case 0x020A when !_drag:
                Select(_index + (Win.HiWord(wParam) < 0 ? 1 : -1)); Invalidate(); return 0;
        }
        return base.WndProc(msg,wParam,lParam);
    }
}

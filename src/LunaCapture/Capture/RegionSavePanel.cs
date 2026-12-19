using System.Runtime.InteropServices;
using LunaCapture.Editor;
using LunaCapture.Interop;
using LunaCapture.Services;

namespace LunaCapture.Capture;

internal sealed unsafe class RegionSavePanel : ValuePanel
{
    readonly SavedRegion? _previous;
    readonly RECT _area, _desktop, _window;
    readonly string? _app;
    readonly nint _name, _width, _height, _font;
    readonly Action<bool, SavedRegion?> _completed;
    bool _follow, _changed;
    SavedRegion? _saved;
    string _error = "";

    public RegionSavePanel(nint owner, RECT monitor, RECT desktop, RECT area, SavedRegion? previous,
        string? app, RECT window, Action<bool, SavedRegion?> completed)
        : base(owner, 380, 292, () => { }, new POINT { X = monitor.Left + monitor.Width / 2, Y = monitor.Top + monitor.Height / 2 })
    {
        _previous = previous;
        _completed = completed;
        _area = area;
        _desktop = desktop;
        _window = window;
        _app = app;
        _follow = app != null && (previous == null || previous.App == app);
        string suggested = app is { Length: > 0 and <= 35 } ? app : "영역";
        string name = suggested;
        for (int i = 2; NameExists(name); i++) name = $"{suggested} {i}";
        _name = Edit(previous?.Name ?? name, 20, 74, 340, 201);
        _width = Edit(area.Width.ToString(), 20, 136, 160, 202);
        _height = Edit(area.Height.ToString(), 200, 136, 160, 203);
        _font = Gdi32.CreateFontW(-Px(15), 0, 0, 0, 400, 0, 0, 0, 1, 0, 0, 5, 0, "맑은 고딕");
        foreach (var field in Fields)
        {
            SendMessageW(field, 0x30 /* WM_SETFONT */, _font, 1);
            SendMessageW(field, 0xC5 /* EM_SETLIMITTEXT */, field == _name ? 40 : 6, 0);
            SetWindowSubclass(field, &EditProc, 1, Handle);
        }
        Show();
        SendMessageW(_name, 0xB1 /* EM_SETSEL */, 0, -1);
    }

    bool NameExists(string name) => AppSettings.Current.SavedRegions.Any(region =>
        region != _previous && string.Equals(region.Name, name, StringComparison.OrdinalIgnoreCase));

    protected override void Render(Gfx g)
    {
        Label(g, _previous == null ? "새 영역 저장" : "저장 영역 수정", 20, 15, 18);
        Label(g, "이름", 20, 51);
        Label(g, "가로 (px)", 20, 113);
        Label(g, "세로 (px)", 200, 113);
        if (_app != null)
        {
            var check = new RECT(Px(20), Px(175), Px(360), Px(205));
            g.FillRoundRect(_follow ? Accent : ItemBg, Px(20), Px(181), Px(18), Px(18), Px(4));
            if (_follow) Label(g, "✓", 23, 181);
            string app = _app.Length <= 20 ? _app : _app[..19] + "…";
            Label(g, $"{app} 창을 따라 이동", 46, 181);
            AddItem("follow", check, () => _follow = !_follow);
        }
        else Label(g, "화면의 현재 위치에 고정", 20, 181);
        Label(g, _error, 20, 211, 12, 0xFFFFA09D);
        if (_previous != null) Button(g, "delete", "삭제", 20, 242, 56, Delete);
        Button(g, "cancel", "취소", 202, 242, 60, Destroy);
        Button(g, "save", "영역 저장", 270, 242, 90, Save, primary: true);
    }

    void Save()
    {
        string name = Read(_name).Trim();
        if (string.IsNullOrEmpty(name) || name.Any(char.IsControl)) _error = "영역 이름을 입력하세요.";
        else if (NameExists(name)) _error = "같은 이름이 있어요. 다른 이름을 입력하세요.";
        else if (!int.TryParse(Read(_width), out int width) || !int.TryParse(Read(_height), out int height)
            || width < 2 || height < 2 || width > _desktop.Width || height > _desktop.Height)
            _error = $"가로 2~{_desktop.Width}, 세로 2~{_desktop.Height} 픽셀로 입력하세요.";
        else
        {
            int x = Math.Min(_area.Left, _desktop.Right - width);
            int y = Math.Min(_area.Top, _desktop.Bottom - height);
            var area = new RECT(x, y, x + width, y + height);
            Commit(SavedRegion.Create(name, area, _follow ? _app : null, _window));
            return;
        }
        Invalidate();
    }

    void Delete()
    {
        if (LunaPopup.Confirm(Handle, $"‘{_previous!.Name}’ 영역을 삭제할까요?", "저장 영역 삭제", "삭제", danger: true))
            Commit(null);
    }

    void Commit(SavedRegion? next)
    {
        if (!SavedRegion.Replace(_previous, next))
        {
            _error = "설정을 저장하지 못했어요. 다시 시도해 주세요.";
            Invalidate();
            return;
        }
        _changed = true;
        _saved = next;
        Destroy();
    }

    // 한글 입력은 기본 편집 컨트롤에 맡기고 확인·취소·필드 이동만 패널로 전달한다.
    [UnmanagedCallersOnly]
    static nint EditProc(nint field, uint message, nint key, nint data, nuint id, nint panel)
    {
        if (message == Win.WM_KEYDOWN && key is Win.VK_RETURN or Win.VK_ESCAPE or 9)
        {
            User32.PostMessageW(panel, Win.WM_KEYDOWN, key, field);
            return 0;
        }
        if (message == Win.WM_CHAR && key is Win.VK_RETURN or Win.VK_ESCAPE or 9) return 0;
        return DefSubclassProc(field, message, key, data);
    }

    protected override nint WndProc(uint msg, nint wParam, nint lParam)
    {
        if (msg == Win.WM_KEYDOWN && wParam == Win.VK_RETURN) { Save(); return 0; }
        if (msg == Win.WM_KEYDOWN && wParam == 9)
        {
            int delta = Win.IsKeyDown(Win.VK_SHIFT) ? -1 : 1;
            int index = (Fields.IndexOf(lParam) + delta + Fields.Count) % Fields.Count;
            User32.SetFocus(Fields[index]);
            SendMessageW(Fields[index], 0xB1, 0, -1);
            return 0;
        }
        return base.WndProc(msg, wParam, lParam);
    }

    protected override void OnDestroyed()
    {
        if (_font != 0) Gdi32.DeleteObject(_font);
        base.OnDestroyed();
        _completed(_changed, _saved);
    }

    [DllImport("user32.dll")] static extern nint SendMessageW(nint hwnd, uint message, nint wParam, nint lParam);
    [DllImport("comctl32.dll")] static extern int SetWindowSubclass(nint hwnd,
        delegate* unmanaged<nint, uint, nint, nint, nuint, nint, nint> callback, nuint id, nint data);
    [DllImport("comctl32.dll")] static extern nint DefSubclassProc(nint hwnd, uint msg, nint wParam, nint lParam);
}

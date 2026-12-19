using LunaCapture.Graphics;
using LunaCapture.Editor;
using LunaCapture.Interop;
using LunaCapture.Services;

namespace LunaCapture.Capture;

internal sealed unsafe partial class RegionOverlay
{
    RECT _regionButton, _confirmButton, _moveOrigin;
    SavedRegion? _preset;
    bool _creatingRegion, _editingRegion;
    string? _placementNotice;

    RECT Desktop => new(_originX, _originY, _originX + _frozen!.Width, _originY + _frozen.Height);
    RECT ScreenRect(RECT r) => new(r.Left + _originX, r.Top + _originY, r.Right + _originX, r.Bottom + _originY);
    RECT LocalRect(RECT r) => new(r.Left - _originX, r.Top - _originY, r.Right - _originX, r.Bottom - _originY);
    static bool Contains(RECT r, POINT p) => p.X >= r.Left && p.X < r.Right && p.Y >= r.Top && p.Y < r.Bottom;

    nint OverlayCursor()
    {
        POINT p;
        User32.GetCursorPos(&p);
        p = ToLocal(p);
        if (HitModeButton(p) >= 0 || Contains(_regionButton, p) || (_preset != null && Contains(_confirmButton, p)))
            return User32.LoadCursorW(0, Win.IDC_HAND);
        if (_preset == null) return _crossCursor;
        return User32.LoadCursorW(0, _selection is { } r && Contains(r, p) ? 32646 /* IDC_SIZEALL */ : Win.IDC_ARROW);
    }

    void DrawRegionButtons(Gfx g)
    {
        var menu = _regionButton;
        g.FillRoundRect(_creatingRegion || _preset != null ? 0xFF504779 : 0xFF36363F,
            menu.Left, menu.Top, menu.Width, menu.Height, 7 * _scale);
        g.CenterText("저장 영역  ▾", _modeFont!, 0xFFF4F3FF, menu.Left, menu.Top, menu.Width, menu.Height);
        if (_preset == null) return;
        var ok = _confirmButton;
        g.FillRoundRect(IsRecordingMode ? 0xFFE5484D : 0xFF8B7CF6, ok.Left, ok.Top, ok.Width, ok.Height, 7 * _scale);
        g.CenterText(IsRecordingMode ? "녹화 설정" : "캡처", _modeFont!, 0xFFFFFFFF, ok.Left, ok.Top, ok.Width, ok.Height);
    }

    string? RegionHint()
    {
        if (_creatingRegion) return "저장할 영역을 드래그하세요  ·  Esc로 돌아가기";
        if (_preset == null) return null;
        string name = _preset.Name.Length > 16 ? _preset.Name[..15] + "…" : _preset.Name;
        return $"{name}  ·  {_placementNotice}드래그 / 방향키로 이동  ·  S 수정  ·  Enter 확인  ·  Esc 해제";
    }

    void OpenRegionMenu()
    {
        var regions = AppSettings.Current.SavedRegions;
        nint menu = User32.CreatePopupMenu();
        if (menu == 0) return;
        int command;
        try
        {
            User32.AppendMenuW(menu, Win.MF_STRING, 1, _preset == null ? "＋ 새 영역 저장…\tS" : "＋ 새 영역 저장…");
            if (_preset != null)
            {
                User32.AppendMenuW(menu, Win.MF_STRING, 2, "현재 영역 수정…\tS");
                User32.AppendMenuW(menu, Win.MF_STRING, 3, "선택 해제\tEsc");
            }
            if (regions.Count > 0) User32.AppendMenuW(menu, Win.MF_SEPARATOR, 0, null);
            for (int i = 0; i < regions.Count; i++)
            {
                var region = regions[i];
                string title = region.Name.Replace("&", "&&");
                User32.AppendMenuW(menu, region == _preset ? Win.MF_CHECKED : Win.MF_STRING,
                    (nuint)(10 + i), $"{title}\t{region.Width} × {region.Height}");
            }
            command = User32.TrackPopupMenu(menu, Win.TPM_NONOTIFY | Win.TPM_RETURNCMD,
                _originX + _regionButton.Left, _originY + _regionButton.Bottom + 6, 0, Handle, 0);
        }
        finally { User32.DestroyMenu(menu); }

        if (command == 1) ResetRegion(creating: true);
        else if (command == 2 && _selection is { } current) EditRegion(current);
        else if (command == 3) ResetRegion();
        else if (command >= 10 && command - 10 < regions.Count) PreviewRegion(regions[command - 10]);
    }

    bool HandleRegionKey(int key)
    {
        if (key == 'S')
        {
            if (_preset != null)
            {
                if (!_mouseDown && _selection is { } box) EditRegion(box);
            }
            else if (_mouseDown) _creatingRegion = true;
            else ResetRegion(creating: true);
            return true;
        }
        if (_preset == null && !_creatingRegion) return false;
        if (key == Win.VK_ESCAPE) { ResetRegion(); return true; }
        if (_mouseDown || _creatingRegion) return key == Win.VK_RETURN;
        if (key == Win.VK_RETURN) { Finish(_selection, area: true); return true; }
        if (key < 0x25 || key > 0x28) return false;
        int step = Win.IsKeyDown(Win.VK_SHIFT) ? 10 : 1;
        MoveRegion(_selection!.Value, key == 0x25 ? -step : key == 0x27 ? step : 0,
            key == 0x26 ? -step : key == 0x28 ? step : 0);
        Invalidate();
        return true;
    }

    void ResetRegion(bool creating = false)
    {
        if (_mouseDown) User32.ReleaseCapture();
        _creatingRegion = creating;
        _preset = null;
        _selection = creating ? null : HitWindow(_cursor)?.Bounds;
        LayoutModeButtons();
        Invalidate();
    }

    void MovePreset(POINT pointer) => MoveRegion(_moveOrigin, pointer.X - _start.X, pointer.Y - _start.Y);

    void MoveRegion(RECT source, int dx, int dy)
    {
        int x = Math.Clamp(source.Left + dx, 0, _frozen!.Width - source.Width);
        int y = Math.Clamp(source.Top + dy, 0, _frozen.Height - source.Height);
        _selection = new RECT(x, y, x + source.Width, y + source.Height);
        _placementNotice = null;
    }

    void PreviewRegion(SavedRegion region)
    {
        RECT? anchor = null;
        if (region.App != null)
        {
            // 같은 앱의 창이 여러 개면 화면에서 가장 앞에 있는 창부터 확인한다.
            foreach (var window in _windows)
            {
                if (window.ScreenBounds.Width < region.Width || window.ScreenBounds.Height < region.Height) continue;
                if (!string.Equals(CaptureFileName.AppName(window.Handle), region.App, StringComparison.OrdinalIgnoreCase)) continue;
                anchor = window.ScreenBounds;
                break;
            }
        }
        if (region.Place(Desktop, anchor) is not { } placed)
        {
            if (LunaPopup.Confirm(Handle, "저장한 영역이 현재 화면보다 커요. 크기를 수정할까요?", "저장 영역", "크기 수정"))
            {
                var smaller = region with { Width = Math.Min(region.Width, Desktop.Width), Height = Math.Min(region.Height, Desktop.Height) };
                EditRegion(LocalRect(smaller.Place(Desktop)!.Value), region);
            }
            return;
        }
        _placementNotice = region.App != null && anchor == null ? "앱 창 없음 · " : null;
        RECT local = LocalRect(placed);
        var center = new POINT { X = local.Left + local.Width / 2, Y = local.Top + local.Height / 2 };
        if (!Contains(MonitorAt(center), center))
        {
            local = new RECT(_homeMonitor.Left, _homeMonitor.Top, _homeMonitor.Left + placed.Width, _homeMonitor.Top + placed.Height);
            MoveRegion(local, 0, 0);
            _placementNotice = "화면 위치 변경 · ";
        }
        else _selection = local;
        _preset = region;
        _creatingRegion = false;
        LayoutModeButtons();
        Invalidate();
    }

    void EditRegion(RECT local, SavedRegion? oversized = null)
    {
        var center = new POINT { X = local.Left + local.Width / 2, Y = local.Top + local.Height / 2 };
        var window = HitWindow(center);
        var area = ScreenRect(local);
        var before = _selection;
        _selection = local;
        _editingRegion = true;
        Invalidate();
        _ = new RegionSavePanel(Handle, ScreenRect(MonitorAt(center)), Desktop, area, oversized ?? _preset,
            window == null ? null : CaptureFileName.AppName(window.Value.Handle),
            window?.ScreenBounds ?? default, (changed, saved) =>
            {
                _editingRegion = false;
                if (!changed && _preset != null) { _selection = before; Invalidate(); }
                else if (saved == null) ResetRegion();
                else
                {
                    _preset = saved;
                    _selection = LocalRect(new RECT(saved.X, saved.Y, saved.X + saved.Width, saved.Y + saved.Height));
                    _creatingRegion = false;
                    _placementNotice = "저장됨 · ";
                    LayoutModeButtons();
                    Invalidate();
                }
            });
    }
}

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
        if (OverButtons(p)) return User32.LoadCursorW(0, Win.IDC_HAND);
        if (!Adjusting || _selection is not { } r) return _crossCursor;
        int cursor = CaptureArea.HandleAt(r, p, GripRadius) switch
        {
            (0, 0) => Contains(r, p) ? 32646 : Win.IDC_ARROW,
            (0, _) => 32645,
            (_, 0) => 32644,
            (int x, int y) => x == y ? 32642 : 32643
        };
        return User32.LoadCursorW(0, cursor);
    }

    void DrawRegionButtons(Gfx g)
    {
        var menu = _regionButton;
        g.FillRoundRect(_creatingRegion || _preset != null ? 0xFF504779 : 0xFF36363F,
            menu.Left, menu.Top, menu.Width, menu.Height, 7 * _scale);
        g.CenterText(T("저장 영역  ▾", "Areas  ▾"), _modeFont!, 0xFFF4F3FF, menu.Left, menu.Top, menu.Width, menu.Height);
        void Extra(RECT r, string label, string key)
        {
            if (r.Width <= 0) return;
            g.FillRoundRect(Contains(r, _cursor) ? 0xFF504779 : 0xFF36363F, r.Left, r.Top, r.Width, r.Height, 7 * _scale);
            DrawKeyButton(g, r, label, key, 0xFFF4F3FF);
        }
        Extra(_previousButton, T("직전 영역", "Last area"), "R");
        Extra(_delayButton, T("지연 캡처 ▾", "Delay ▾"), "D");
        if (!Adjusting) return;
        var ok = _confirmButton;
        g.FillRoundRect(IsRecordingMode ? 0xFFE5484D : 0xFF8B7CF6, ok.Left, ok.Top, ok.Width, ok.Height, 7 * _scale);
        DrawKeyButton(g, ok, IsRecordingMode ? T("녹화 설정", "Record") : T("캡처", "Capture"), "Enter", 0xFFFFFFFF);
    }

    void OpenRegionMenu()
    {
        var regions = AppSettings.Current.SavedRegions;
        nint menu = User32.CreatePopupMenu();
        if (menu == 0) return;
        int command;
        try
        {
            User32.AppendMenuW(menu, Win.MF_STRING, 1, !Adjusting ? T("＋ 새 영역 저장…\tS", "＋ Save new area…\tS") : T("＋ 새 영역 저장…", "＋ Save new area…"));
            if (Adjusting)
            {
                User32.AppendMenuW(menu, Win.MF_STRING, 2, _preset != null ? T("현재 영역 수정…\tS", "Edit this area…\tS") : T("선택한 영역 저장…\tS", "Save selected area…\tS"));
                User32.AppendMenuW(menu, Win.MF_STRING, 3, T("선택 해제\tEsc", "Clear selection\tEsc"));
            }
            if (regions.Count > 0) User32.AppendMenuW(menu, Win.MF_SEPARATOR, 0, null);
            for (int i = 0; i < regions.Count; i++)
            {
                var region = regions[i];
                string title = region.Name.Replace("&", "&&");
                User32.AppendMenuW(menu, region == _preset ? Win.MF_CHECKED : Win.MF_STRING,
                    (nuint)(10 + i), $"{title}\t{region.Width} × {region.Height}");
            }
            command = LunaMenu.Track(menu, _originX + _regionButton.Left, _originY + _regionButton.Bottom + 6, Handle);
        }
        finally { User32.DestroyMenu(menu); }

        if (_finished) return;
        if (command == 1) ResetRegion(creating: true);
        else if (command == 2 && _selection is { } current) EditRegion(current);
        else if (command == 3) ResetRegion();
        else if (command >= 10 && command - 10 < regions.Count) PreviewRegion(regions[command - 10]);
    }

    bool HandleRegionKey(int key)
    {
        if (!_mouseDown && !_creatingRegion)
        {
            if (key == 'R' && _previous != null) { RecallArea(); return true; }
            if (key == 'D' && !IsRecordingMode) { OpenDelayMenu(); return true; }
        }
        if (key == 'S')
        {
            if (Adjusting)
            {
                if (!_mouseDown && _selection is { } box) EditRegion(box);
            }
            else if (_mouseDown) _creatingRegion = true;
            else ResetRegion(creating: true);
            return true;
        }
        if (_adjusting && key == Win.VK_ESCAPE) { Finish(null); return true; }
        if (!Adjusting && !_creatingRegion) return false;
        if (key == Win.VK_ESCAPE) { ResetRegion(); return true; }
        if (_mouseDown || _creatingRegion) return key == Win.VK_RETURN;
        if (key == Win.VK_RETURN) { Finish(_selection, area: true); return true; }
        if (key < 0x25 || key > 0x28) return false;
        int step = Handle != 0 && Win.IsKeyDown(Win.VK_SHIFT) ? 10 : 1;
        MoveRegion(_selection!.Value, key == 0x25 ? -step : key == 0x27 ? step : 0,
            key == 0x26 ? -step : key == 0x28 ? step : 0);
        LayoutModeButtons();
        Invalidate();
        return true;
    }

    void ResetRegion(bool creating = false)
    {
        if (_mouseDown && Handle != 0) User32.ReleaseCapture();
        _creatingRegion = creating;
        _adjusting = false;
        _placementNotice = null;
        _preset = null;
        _selection = creating ? null : HitWindow(_cursor)?.Bounds;
        LayoutModeButtons();
        Invalidate();
    }

    void MoveRegion(RECT source, int dx, int dy)
    {
        _selection = CaptureArea.Move(source, dx, dy, _frozen!.Width, _frozen.Height);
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
            if (LunaPopup.Confirm(Handle, T("저장한 영역이 현재 화면보다 커요. 크기를 수정할까요?", "The saved area is larger than the screen. Do you want to change its size?"), T("저장 영역", "Saved area"), T("크기 수정", "Change size")))
            {
                var smaller = region with { Width = Math.Min(region.Width, Desktop.Width), Height = Math.Min(region.Height, Desktop.Height) };
                EditRegion(LocalRect(smaller.Place(Desktop)!.Value), region);
            }
            return;
        }
        _placementNotice = region.App != null && anchor == null ? T("앱 창을 찾지 못했어요. ", "Couldn't find the app window. ") : null;
        RECT local = LocalRect(placed);
        var center = new POINT { X = local.Left + local.Width / 2, Y = local.Top + local.Height / 2 };
        if (!Contains(MonitorAt(center), center))
        {
            local = new RECT(_homeMonitor.Left, _homeMonitor.Top, _homeMonitor.Left + placed.Width, _homeMonitor.Top + placed.Height);
            MoveRegion(local, 0, 0);
            _placementNotice = T("화면 위치가 바뀌었어요. ", "The screen layout has changed. ");
        }
        else _selection = local;
        _adjusting = false;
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
                if (!changed && Adjusting) { _selection = before; Invalidate(); }
                else if (saved == null) ResetRegion();
                else
                {
                    _adjusting = false;
                    _preset = saved;
                    _selection = LocalRect(new RECT(saved.X, saved.Y, saved.X + saved.Width, saved.Y + saved.Height));
                    _creatingRegion = false;
                    _placementNotice = T("저장했어요. ", "Saved. ");
                    LayoutModeButtons();
                    Invalidate();
                }
            });
    }
}

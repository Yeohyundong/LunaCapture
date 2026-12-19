using LunaCapture.Interop;
using LunaCapture.Services;

namespace LunaCapture.Capture;

internal sealed unsafe partial class RegionOverlay
{
    readonly CaptureArea? _previous;
    RECT _previousButton, _delayButton, _lastButton;
    bool _adjusting;
    POINT _end;
    (int X, int Y) _edge;
    bool Adjusting => _adjusting || _preset != null;
    int GripRadius => (int)Math.Ceiling(7 * _scale);

    bool OverButtons(POINT p) => HitModeButton(p) >= 0 || Contains(_regionButton, p) ||
        Contains(_previousButton, p) || Contains(_delayButton, p) || Contains(_confirmButton, p);

    void DragSelection(POINT pointer)
    {
        bool move = Handle != 0 && Win.IsKeyDown(0x20) && _start.X != _end.X && _start.Y != _end.Y;
        _selection = CaptureArea.Drag(ref _start, ref _end, pointer, move, _frozen!.Width, _frozen.Height);
    }

    void AdjustSelection(POINT p)
    {
        _selection = CaptureArea.Adjust(_moveOrigin, _edge, p.X - _start.X, p.Y - _start.Y, _frozen!.Width, _frozen.Height);
        _placementNotice = null;
    }

    void PreviewArea(RECT local)
    {
        _preset = null;
        _creatingRegion = false;
        _placementNotice = null;
        _adjusting = true;
        _selection = local;
        LayoutModeButtons();
        Invalidate();
    }

    void RecallArea()
    {
        if (_previous is { } previous && previous.Fits(Desktop))
            PreviewArea(LocalRect(previous.Bounds));
    }

    void DrawGrips(nint dc, RECT r)
    {
        using var g = new Gfx(dc);
        float size = Math.Max(5, 9 * _scale);
        for (int i = 0; i <= 2; i++)
        for (int j = 0; j <= 2; j++)
        {
            if (i == 1 && j == 1 || i == 1 && r.Width < size * 4 || j == 1 && r.Height < size * 4) continue;
            float x = r.Left + r.Width * i / 2f - size / 2;
            float y = r.Top + r.Height * j / 2f - size / 2;
            g.FillRoundRect(0xFFFFFFFF, x, y, size, size, 2 * _scale);
            g.RoundRect(IsRecordingMode ? 0xFFE5484D : 0xFF7966DF, 1.5f * _scale, x, y, size, size, 2 * _scale);
        }
    }

    string CaptureHint()
    {
        if (_creatingRegion) return "저장할 영역을 드래그하세요. Esc로 돌아갈 수 있어요.";
        if (_mouseDown && !Adjusting)
            return "Space를 누른 채 움직이면 영역이 이동해요. Shift를 누르고 놓으면 크기를 조정해요.";
        if (!_showKeys && !_mouseDown)
        {
            if (HitModeButton(_cursor) == 0) return "사진으로 캡처해요. (1)";
            if (HitModeButton(_cursor) == 1) return "화면을 녹화해요. (2)";
            if (Contains(_confirmButton, _cursor)) return IsRecordingMode ? "녹화 설정을 열어요. (Enter)" : "선택한 영역을 캡처해요. (Enter)";
            if (Contains(_previousButton, _cursor)) return "직전 영역을 불러와 위치와 크기를 조정해요. (R)";
            if (Contains(_delayButton, _cursor)) return "캡처할 때까지 기다릴 시간을 선택해요. (D)";
        }
        if (Contains(_delayButton, _cursor)) return Adjusting
            ? "선택한 시간이 지나면 이 영역을 바로 캡처해요."
            : "시간이 지나면 화면이 멈춰요. 그때 캡처할 곳을 고르세요.";
        if (Contains(_previousButton, _cursor)) return "직전 영역을 불러와 위치와 크기를 조정해요.";
        if (Adjusting)
        {
            if (_preset != null)
            {
                string name = _preset.Name.Length > 16 ? _preset.Name[..15] + "…" : _preset.Name;
                return $"{_placementNotice}{name}  (S로 수정, Enter로 확정, Esc로 해제)";
            }
            return "테두리를 끌어 크기를 맞추고 방향키로 옮기세요. Enter로 확정하고 Esc로 취소해요.";
        }
        return IsRecordingMode ? "드래그로 녹화할 영역을 고르거나 창을 클릭하세요. Enter로 이 모니터를 선택해요."
            : AppSettings.Current.AdjustCaptureArea ? "드래그한 뒤 영역을 조정하세요. 창은 클릭하고 전체 화면은 Enter를 누르세요."
            : "영역을 드래그하거나 창을 클릭하세요. Shift를 누른 채 놓으면 영역을 조정할 수 있어요.";
    }

    void OpenDelayMenu()
    {
        nint menu = CaptureCountdown.CreateMenu();
        if (menu == 0) return;
        int seconds;
        try
        {
            seconds = User32.TrackPopupMenu(menu, Win.TPM_NONOTIFY | Win.TPM_RETURNCMD,
                _originX + _delayButton.Left, _originY + _delayButton.Bottom + 6, 0, Handle, 0);
        }
        finally { User32.DestroyMenu(menu); }
        SelectDelay(seconds);
    }

    void SelectDelay(int seconds)
    {
        if (_finished || !CaptureCountdown.ValidDelay(seconds)) return;
        CaptureArea? area = Adjusting && _selection is { } box ? new CaptureArea(ScreenRect(box), Desktop) : null;
        _finished = true;
        Destroy();
        _onDone(new OverlayResult(CaptureMode.Image, default, null, null, [], area, seconds));
    }
}

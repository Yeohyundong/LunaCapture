using LunaCapture.Interop;

namespace LunaCapture.Editor;

internal sealed unsafe partial class EditorWindow
{
    bool _manualZoom;
    float _fitZoom = 1;
    // 실제 이미지 좌표와 화면에 표시하는 배율을 분리한다.
    float PreviewScale => _canvasHistory?.PreviewScale ?? 1f;
    float ViewZoom => _zoom / PreviewScale;
    readonly record struct ViewPosition(float Zoom, int X, int Y);
    ViewPosition? ManualView => _manualZoom ? new(ViewZoom, _imgX, _imgY) : null;
    POINT? _panOrigin;
    int _panX, _panY;

    bool OnCanvas(int x, int y) => x >= 0 && x < _clientW - PanelWidth && y >= _toolbar.Height && y < _clientH;
    bool ViewBusy => _dragging || _opacityDrag != null || _maskStrengthDraft != null ||
        _emojiDrag.HasValue || _panel?.IsScrolling == true || _panOrigin != null || _photoJob != null;

    void ZoomStep(int step)
    {
        if (ViewBusy) return;
        if (step == 0)
        {
            _manualZoom = false;
            LayoutCanvas(_clientW, _clientH);
            Invalidate();
            return;
        }
        ZoomAt((_clientW - PanelWidth) / 2, (_toolbar.Height + _clientH) / 2, step);
    }

    void ZoomAt(int x, int y, float steps)
    {
        if (ViewBusy || steps == 0) return;
        float next = Math.Clamp(_zoom * MathF.Pow(1.25f, steps), Math.Min(_fitZoom, 0.1f * PreviewScale), 16f * PreviewScale);
        if (MathF.Abs(next - _fitZoom) < 0.0001f * PreviewScale) { ZoomStep(0); return; }
        if (next == _zoom) return;
        var anchor = ToImage(x, y);
        _manualZoom = true;
        _zoom = next;
        _dispW = Math.Max(1, (int)MathF.Round(_base.Width * _zoom));
        _dispH = Math.Max(1, (int)MathF.Round(_base.Height * _zoom));
        _imgX = (int)MathF.Round(x - anchor.X * _zoom);
        _imgY = (int)MathF.Round(y - anchor.Y * _zoom);
        ClampView();
        Invalidate();
    }

    void ClampView()
    {
        // 바깥 여백까지 볼 수 있게 하되 이미지가 화면에서 완전히 사라지지는 않게 한다.
        int w = Math.Max(1, _clientW - PanelWidth), h = Math.Max(1, _clientH - _toolbar.Height);
        int keep = (int)(72 * _scale);
        static int ClampAxis(int offset, int length, int available, int keep)
        {
            int visible = Math.Min(keep, Math.Min(length, available) / 2);
            return Math.Clamp(offset, visible - length, available - visible);
        }
        _imgX = ClampAxis(_imgX, _dispW, w, keep);
        _imgY = _toolbar.Height + ClampAxis(_imgY - _toolbar.Height, _dispH, h, keep);
    }

    void StartPan(int x, int y)
    {
        if (ViewBusy || !OnCanvas(x, y) || HitStrip(x, y) >= 0) return;
        _panOrigin = new POINT { X = x, Y = y };
        (_panX, _panY) = (_imgX, _imgY);
        User32.SetCapture(Handle);
        UpdateCursor();
    }

    void PanTo(int x, int y)
    {
        if (_panOrigin is not { } origin) return;
        _manualZoom = true;
        _imgX = _panX + x - origin.X;
        _imgY = _panY + y - origin.Y;
        ClampView();
        Invalidate();
    }

    void StopPan()
    {
        if (_panOrigin == null) return;
        _panOrigin = null;
        User32.ReleaseCapture();
        UpdateCursor();
    }
}

using LunaCapture.Interop;
using LunaCapture.Services;

namespace LunaCapture.Editor;

internal sealed unsafe partial class EditorWindow
{
    const int LineStrip = 6;
    static string[] Routes => [T("직선", "Line"), T("L자형", "Elbow"), T("곡선", "Curve")];
    static string[] LineLabels => [T("선 종류", "Type"), T("시작점", "Start"), T("끝점", "End")];
    static string[] Ends => [T("일반선", "Plain"), T("점", "Dot"), T("화살표", "Arrow"), T("네모", "Square")];

    (LineRoute Route, LineEnd Start, LineEnd End) LineStyle
    {
        get
        {
            if (_selected is ArrowAnnotation line) return (line.Route, line.Start, line.End);
            var s = AppSettings.Current;
            return ((LineRoute)AppSettings.Clamp(s.LineRoute, 3), (LineEnd)AppSettings.Clamp(s.LineStart, 4),
                (LineEnd)AppSettings.Clamp(s.LineEnd, 4));
        }
    }

    internal static string LineOptionTip(int id) => id < 3 ? Routes[id] : T($"{LineLabels[id / 4]} 모양을 {Ends[id % 4]}로 설정", $"Set {LineLabels[id / 4]} to {Ends[id % 4]}");

    static RectF LineCell(int row, int col)
    {
        int width = row == 0 ? 84 : 63;
        return new(66 + col * width, 10 + row * 40, width - 5, 34);
    }

    int HitLineStrip(RECT r, int x, int y)
    {
        PointF p = new((x - r.Left) / _scale, (y - r.Top) / _scale);
        for (int row = 0; row < 3; row++)
            for (int i = 0; i < (row == 0 ? 3 : 4); i++)
                if (Geo.Inside(LineCell(row, i), p)) return row * 4 + i;
        return -1;
    }

    void ChooseLineOption(int id)
    {
        var style = LineStyle;
        switch (id / 4)
        {
            case 0: style.Route = (LineRoute)id; break;
            case 1: style.Start = (LineEnd)(id % 4); break;
            case 2: style.End = (LineEnd)(id % 4); break;
        }
        if (style == LineStyle) return;
        if (_selected is ArrowAnnotation line)
        {
            PushUndo();
            (line.Route, line.Start, line.End) = style;
            RebuildCommitted();
        }
        var s = AppSettings.Current;
        (s.LineRoute, s.LineStart, s.LineEnd) = ((int)style.Route, (int)style.Start, (int)style.End);
        AppSettings.Save();
        Invalidate();
    }

    void DrawLineStrip(Gfx g, RECT rect)
    {
        float k = _scale;
        var style = LineStyle;
        using var label = new GdiFont(UiFonts.Medium, 14 * k, bold: false);
        using var small = new GdiFont(UiFonts.Medium, 13 * k, bold: false);
        for (int row = 0; row < 3; row++)
        {
            float cy = rect.Top + (27 + 40 * row) * k;
            g.Text(LineLabels[row], label, 0xFFDEDEE8, rect.Left + 13 * k, cy - g.LineHeight(label) / 2);
            int selected = row == 0 ? (int)style.Route : row == 1 ? (int)style.Start : (int)style.End;
            for (int i = 0; i < (row == 0 ? 3 : 4); i++)
            {
                var b = LineCell(row, i);
                float x = rect.Left + b.X * k, y = rect.Top + b.Y * k, w = b.Width * k;
                g.FillRoundRect(i == selected ? 0xFF584A91 : 0xFF3A3A44, x, y, w, b.Height * k, 6 * k);
                if (i == selected) g.RoundRect(0xFFB4A7FF, k, x, y, w, b.Height * k, 6 * k);
                var icon = new ArrowAnnotation { Width = 2 * k, DetailScale = k, Color = 0xFFF8F8FF, End = LineEnd.Plain };
                if (row == 0)
                {
                    icon.Route = (LineRoute)i;
                    icon.From = new(x + 9*k, cy + 6*k);
                    icon.To = new(x + 32*k, cy - 6*k);
                    g.Text(Routes[i], small, icon.Color, x + 40*k, cy - g.LineHeight(small) / 2);
                }
                else
                {
                    icon.From = new(x + 13*k, cy);
                    icon.To = new(x + w - 13*k, cy);
                    if (row == 1) icon.Start = (LineEnd)i;
                    else icon.End = (LineEnd)i;
                }
                icon.Draw(null!, g);
            }
        }
        string hint = T($"{Routes[(int)style.Route]} (시작 {Ends[(int)style.Start]}, 끝 {Ends[(int)style.End]})", $"{Routes[(int)style.Route]} (start {Ends[(int)style.Start]}, end {Ends[(int)style.End]})");
        g.Text(hint, small, 0xFFD0C9FF, rect.Left + (rect.Width - g.MeasureWidth(hint, small)) / 2, rect.Top + 130*k);
    }

    RectAnnotation? _portShape;
    Port? _hotPort;
    ArrowAnnotation? _lineBeforeDrag;
    bool MovingLineHandle => _mode == DragMode.Handle && _selected is ArrowAnnotation;

    void DrawBendHandle(Gfx g, float x, float y)
    {
        void Diamond(float r, uint color) =>
            g.FillPolygon(color, [new(x, y-r), new(x+r, y), new(x, y+r), new(x-r, y)]);
        Diamond(7 * _scale, 0xFF634410);
        Diamond(5.5f * _scale, 0xFFFFC53D);
    }

    (RectAnnotation? Shape, Port? Side) FindPort(PointF p)
    {
        float radius = 12 * _scale / _zoom;
        RectAnnotation? nearest = null, hover = null;
        Port? port = null;
        for (int i = _items.Count - 1; i >= 0; i--)
        {
            if (_items[i] is not RectAnnotation shape ||
                !Geo.Inside(Geo.Inflate(Geo.FromPoints(shape.A, shape.B), 16 * _scale / _zoom), p)) continue;
            hover ??= shape;
            for (Port side = Port.Left; side <= Port.Bottom; side++)
            {
                var point = Attachment.Position(shape, side);
                float d = float.Hypot(point.X - p.X, point.Y - p.Y);
                if (d >= radius) continue;
                (nearest, port, radius) = (shape, side, d);
            }
        }
        return (nearest ?? hover, port);
    }

    void ShowPorts(RectAnnotation? shape, Port? side)
    {
        if (_portShape == shape && _hotPort == side) return;
        (_portShape, _hotPort) = (shape, side);
        Invalidate();
    }

    // 드래그 중에만 유지한다. 저장할 때는 보정된 양 끝 좌표만 필요하다.
    PointF? _linePointer;
    int? _angleStep;
    const int StepDegrees = 15;

    PointF SnapLine(PointF anchor, PointF pointer, ref int? step)
    {
        double dx = pointer.X - anchor.X, dy = pointer.Y - anchor.Y;
        double length = double.Hypot(dx, dy);
        if (length == 0) { step = null; return anchor; }

        double angle = Math.Atan2(dy, dx) * 180 / Math.PI;
        // 긴 선에서 각도 전환이 늦어지지 않도록 경계의 여유 폭을 화면 기준 1.5픽셀로 제한한다.
        double screenLength = length * _zoom / _scale;
        double margin = Math.Min(1.5, 1.5 / screenLength * 180 / Math.PI);
        if (step is not int last || Math.Abs(Math.IEEERemainder(angle - last * StepDegrees, 360)) > StepDegrees / 2.0 + margin)
            step = (int)Math.Round(angle / StepDegrees, MidpointRounding.AwayFromZero);

        // 수평과 수직에서는 포인터의 해당 좌표를, 대각선에서는 시작점과 포인터 사이의 거리를 유지한다.
        int degrees = step.Value * StepDegrees;
        if (degrees % 180 == 0) return new(pointer.X, anchor.Y);
        if (degrees % 90 == 0) return new(anchor.X, pointer.Y);
        var (sin, cos) = Math.SinCos(degrees * Math.PI / 180);
        return new((float)(anchor.X + length * cos), (float)(anchor.Y + length * sin));
    }

    void UpdateLineShift(bool shift)
    {
        if (!_dragging || _linePointer is not { } p) return;
        if (_active is ArrowAnnotation line)
        {
            SetEndpoint(line, false, p, shift);
            RenderActive();
        }
        else if (MovingLineHandle && _handle < 2 && _dragChanged && _selected is ArrowAnnotation selected)
        {
            SetEndpoint(selected, _handle == 0, p, shift);
            RebuildCommitted();
        }
    }

    void SetEndpoint(ArrowAnnotation line, bool first, PointF p, bool shift = false)
    {
        var (shape, side) = FindPort(p);
        if (line.Route == LineRoute.Straight && (!first || MovingLineHandle))
        {
            _linePointer = p;
            if (shift)
            {
                var anchor = first ? line.To : line.From;
                p = SnapLine(anchor, p, ref _angleStep);
                // Shift를 누른 동안에는 각도에 맞는 접점만 연결한다.
                if (shape != null && side is Port port && _angleStep.HasValue)
                {
                    var target = Attachment.Position(shape, port);
                    int? direction = _angleStep;
                    var projected = SnapLine(anchor, target, ref direction);
                    if (direction != _angleStep || MathF.Abs(target.X - projected.X) > 0.0001f ||
                        MathF.Abs(target.Y - projected.Y) > 0.0001f) side = null;
                }
            }
            else _angleStep = null;
        }
        ShowPorts(shape, side);
        Attachment? link = null;
        if (shape != null && side.HasValue)
        {
            link = new(shape.ShapeId, side.Value);
            p = Attachment.Position(shape, side.Value);
        }
        if (first) (line.From, line.StartLink) = (p, link);
        else (line.To, line.EndLink) = (p, link);
        if (MovingLineHandle && _lineBeforeDrag is { } original)
            line.Bends = original.StartLink?.Side == line.StartLink?.Side &&
                original.EndLink?.Side == line.EndLink?.Side ? original.Bends : null;
    }

    void CancelDrawingDrag(bool release = true)
    {
        bool revert = (MovingLineHandle || MovingTail) && _dragChanged;
        _lineBeforeDrag = null;
        _angleStep = null;
        _linePointer = null;
        _dragging = false;
        _mode = DragMode.None;
        _active = null;
        if (release) User32.ReleaseCapture();
        ShowPorts(null, null);
        if (revert) RestoreFrom(_undo.Pop());
        Invalidate();
    }

    void DrawPorts(Gfx g)
    {
        if (_portShape == null || !_items.Contains(_portShape) || !(_tool == Tool.Arrow || MovingLineHandle)) return;
        for (Port side = Port.Left; side <= Port.Bottom; side++)
        {
            var p = Attachment.Position(_portShape, side);
            float x = _imgX + p.X * _zoom, y = _imgY + p.Y * _zoom;
            if (x < _imgX || x > _imgX + _dispW || y < _imgY || y > _imgY + _dispH) continue;
            bool hot = side == _hotPort;
            float r = (hot ? 6 : 4) * _scale;
            g.FillEllipse(hot ? 0xFF14BF96 : 0xFF795AE8, x-r, y-r, 2*r, 2*r);
            g.Ellipse(0xFFFFFFFF, 1.5f * _scale, x-r, y-r, 2*r, 2*r);
        }
    }
}

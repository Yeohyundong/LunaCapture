using LunaCapture.Interop;

namespace LunaCapture.Editor;

internal sealed unsafe partial class EditorWindow
{
    sealed class ObjectDrag
    {
        public required List<Annotation> Before;
        public required int[] Indices;
        public required List<Annotation> Source;
        public required RectF Bounds;
        public required RectF[] Targets;
        public float? GuideX, GuideY;
        public float Dx, Dy;
    }

    ObjectDrag? _move;
    bool _copyDrag;
    bool MovingObjects => _dragging && _mode is DragMode.Move or DragMode.ObjectMove;

    ObjectDrag StartMove()
    {
        if (_copyDrag && _objectClicked is { } hit && hit != _selected && !_objectSelection.Contains(hit))
            SetObjectSelection([hit]);
        var selected = SelectedObjects();
        var indices = Enumerable.Range(0, _items.Count)
            .Where(i => _items[i] == _selected || _objectSelection.Contains(_items[i])).ToArray();
        var source = _copyDrag ? DuplicateSelection(selected) : selected.ConvertAll(a => a.Clone());
        Attachment.DetachOutside(source);
        var movingIds = selected.OfType<RectAnnotation>().Select(a => a.ShapeId).ToHashSet();
        using var g = MeasureGfx();
        var targets = new List<RectF> { new(0, 0, _base.Width, _base.Height) };
        foreach (var item in _items)
        {
            if (!_copyDrag && (item == _selected || _objectSelection.Contains(item) ||
                item is ArrowAnnotation line && (movingIds.Contains(line.StartLink?.Shape ?? default) ||
                                                 movingIds.Contains(line.EndLink?.Shape ?? default)))) continue;
            targets.Add(item.Bounds(g));
        }
        var move = new ObjectDrag
        {
            Before = Snapshot(), Indices = indices, Source = source,
            Bounds = ObjectTransfer.Bounds(source, g), Targets = targets.ToArray()
        };
        if (_copyDrag) _items.AddRange(source);
        ShowStatus(T("Alt를 누르고 있으면 안내선에 맞추지 않고 옮겨요.", "Hold Alt to move without snapping to guides."));
        return move;
    }

    // 실제 포인터 위치에서 매번 새로 계산한다. 안내선에서 벗어날 때 이전 보정량이 남지 않는다.
    static float SnapAxis(float start, float size, RectF[] targets, bool vertical, float tolerance, out float? guide)
    {
        float best = tolerance, correction = 0;
        float? line = null;
        void Try(float from, float to)
        {
            float distance = MathF.Abs(to - from);
            if (distance >= best) return;
            best = distance;
            correction = to - from;
            line = to;
        }
        for (int i = 0; i < targets.Length; i++)
        {
            var r = targets[i];
            float a = vertical ? r.Y : r.X, length = vertical ? r.Height : r.Width;
            Try(start, a);
            Try(start + size, a + length);
            Try(start + size / 2, a + length / 2);
            // 상대 객체에는 나란히 붙일 수 있지만 캔버스 바깥으로 끌어당기지는 않는다.
            if (i != 0)
            {
                Try(start, a + length);
                Try(start + size, a);
            }
        }
        float limit = vertical ? targets[0].Height : targets[0].Width;
        if (start + correction >= limit || start + correction + size <= 0)
        {
            guide = null;
            return 0;
        }
        guide = line;
        return correction;
    }

    void DragObjects(PointF pointer, bool free)
    {
        float dx = pointer.X - _dragLast.X, dy = pointer.Y - _dragLast.Y;
        if (_move == null && MathF.Max(MathF.Abs(dx), MathF.Abs(dy)) * _zoom < (_copyDrag ? 4 : 2) * _scale) return;
        var move = _move ??= StartMove();
        var box = move.Bounds;
        move.GuideX = move.GuideY = null;
        if (!free)
        {
            float tolerance = 5 * _scale / _zoom;
            dx += SnapAxis(box.X + dx, box.Width, move.Targets, false, tolerance, out move.GuideX);
            dy += SnapAxis(box.Y + dy, box.Height, move.Targets, true, tolerance, out move.GuideY);
        }
        move.Dx = dx;
        move.Dy = dy;
        _dragChanged = true;
        var result = move.Source.ConvertAll(a => a.Clone());
        for (int i = 0; i < result.Count; i++)
        {
            result[i].Offset(dx, dy);
            _items[_copyDrag ? move.Before.Count + i : move.Indices[i]] = result[i];
        }
        SetObjectSelection(result);
        RenderMove(move);
    }

    void FinishMove(bool cancel)
    {
        if (_move is not { } move)
        {
            if (!cancel && _objectClicked is { } clicked)
            {
                if (_copyDrag) ToggleObjectSelection(clicked);
                else SetObjectSelection([clicked]);
            }
            _objectClicked = null;
            _copyDrag = false;
            return;
        }
        _move = null;
        _movePrefix = 0;
        _toolbar.Status = "";
        if (cancel || (MathF.Abs(move.Dx) < 0.0001f && MathF.Abs(move.Dy) < 0.0001f))
        {
            _items.Clear();
            _items.AddRange(move.Before);
            SetObjectSelection(move.Indices.Select(i => _items[i]));
            RebuildCommitted();
        }
        else
        {
            PushUndo(move.Before);
            if (_copyDrag) ShowStatus(T("원본을 그대로 두고 복제했어요.", "Made a copy. The original stays in place."));
        }
        _lastClickItem = null;
        _lastClickTick = 0;
        _copyDrag = false;
        Invalidate();
    }

    void CancelMove(bool release = true)
    {
        _dragging = false;
        _mode = DragMode.None;
        if (release) User32.ReleaseCapture();
        FinishMove(cancel: true);
        Invalidate();
    }

    void DrawMoveGuides(Gfx g)
    {
        if (_move is not { } move) return;
        const uint accent = 0xFFFF4B9C;
        float left = Math.Max(0, _imgX), top = Math.Max(_toolbar.Height, _imgY);
        float right = Math.Min(_clientW - PanelWidth, _imgX + _dispW);
        float bottom = Math.Min(_clientH, _imgY + _dispH);
        if (left >= right || top >= bottom) return;
        if (move.GuideX is float x)
        {
            x = _imgX + x * _zoom;
            if (x >= left && x <= right) g.Line(accent, _scale, x, top, x, bottom);
        }
        if (move.GuideY is float y)
        {
            y = _imgY + y * _zoom;
            if (y >= top && y <= bottom) g.Line(accent, _scale, left, y, right, y);
        }
    }
}

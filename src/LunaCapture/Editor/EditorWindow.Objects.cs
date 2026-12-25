using LunaCapture.Graphics;
using LunaCapture.Interop;
using LunaCapture.Services;

namespace LunaCapture.Editor;

internal sealed unsafe partial class EditorWindow
{
    readonly HashSet<Annotation> _objectSelection = [];
    RectF? _objectMarquee;
    PointF _objectAnchor;
    List<Annotation> _objectSelectionBeforeDrag = [];
    Annotation? _objectClicked, _overlapPick;
    List<(int Index, Annotation Original)>? _objectResizeSource;
    RectF _objectResizeBounds;
    PointF _objectResizeAnchor, _objectResizePointer;
    int _objectResizeCorner;
    float _objectResizeFactor = 1;
    (float Min, float Max) _objectResizeLimits;

    bool HasObjectSelection => _objectSelection.Count > 0 || _selected != null;

    List<Annotation> SelectedObjects() => _items.Where(x => _objectSelection.Contains(x) || ReferenceEquals(x, _selected)).ToList();

    void ClearSelection()
    {
        _nudgeSnapshot = null;
        _selected = _overlapPick = null;
        _objectSelection.Clear();
        _objectMarquee = null;
        _objectClicked = null;
        _objectResizeSource = null;
    }

    void SetObjectSelection(IEnumerable<Annotation> items)
    {
        var selection = items.Distinct().ToArray();
        ClearSelection();
        if (selection.Length == 1) _selected = selection[0];
        else _objectSelection.UnionWith(selection);
        Invalidate();
    }

    void SelectAllObjects()
    {
        if (!FinishNumberEdit(true)) return;
        CommitText();
        _tool = Tool.Objects;
        _stripOpen = false;
        _marquee = null;
        SetObjectSelection(_items);
        ShowStatus(_items.Count == 0 ? T("선택할 객체 없음", "Nothing to select") : T($"객체 {_items.Count}개를 선택했어요. Ctrl+C로 복사할 수 있어요.", $"Selected {Qty(_items.Count, "object")}. Press Ctrl+C to copy."));
    }

    void ToggleObjectSelection(Annotation hit)
    {
        _lastClickItem = null;
        _lastClickTick = 0;
        var selection = SelectedObjects();
        if (!selection.Remove(hit)) selection.Add(hit);
        SetObjectSelection(selection);
        ShowStatus(selection.Count == 0 ? T("선택을 해제했어요.", "Selection cleared.") : T($"객체 {selection.Count}개를 선택했어요.", $"Selected {Qty(selection.Count, "object")}."));
    }

    void OnObjectToolDown(int x, int y, PointF p, bool shift, bool ctrl)
    {
        var hit = HitItem(p);
        if ((shift || ctrl) && hit == null)
            hit = _items.FindLast(a => a is RectAnnotation shape && shape.ContainsInside(p));
        if (ctrl && !shift && hit != null)
        {
            // Ctrl+클릭은 놓을 때 선택을 바꾸고, 끌기 시작하면 기존 선택을 복제한다.
            _objectClicked = hit;
            BeginDrag(DragMode.ObjectMove, p, copy: true);
            return;
        }
        int resizeHandle = HitObjectResizeHandle(x, y);
        if (resizeHandle >= 0)
        {
            StartObjectResize(resizeHandle, p);
            return;
        }
        if (shift && _selected is ArrowAnnotation { Route: LineRoute.Straight } && HitHandle(x, y) is 0 or 1)
        {
            TrySelectAt(x, y, p);
            return;
        }
        if (shift && hit != null)
        {
            ToggleObjectSelection(hit);
            return;
        }
        if (_objectSelection.Count > 1 && hit != null && _objectSelection.Contains(hit))
        {
            _lastClickTick = Environment.TickCount64;
            _lastClickPos = new POINT { X = x, Y = y };
            _lastClickItem = hit;
            BeginDrag(DragMode.ObjectMove, p);
            _objectClicked = hit;
            return;
        }
        if (hit != null || (_selected != null && HitHandle(x, y) >= 0))
        {
            _objectSelection.Clear();
            TrySelectAt(x, y, p);
            return;
        }
        _objectSelectionBeforeDrag = shift || ctrl ? SelectedObjects() : [];
        ClearSelection();
        _objectAnchor = p;
        _objectMarquee = new(p.X, p.Y, 0, 0);
        BeginDrag(DragMode.ObjectMarquee, p);
        Invalidate();
    }

    void FinishObjectMarquee()
    {
        if (_objectMarquee is not { } rectangle) return;
        if (_objectSelectionBeforeDrag.Count == 0 && MathF.Max(rectangle.Width, rectangle.Height) * _zoom < 3 * _scale &&
            _items.Exists(a => a is RectAnnotation shape && shape.ContainsInside(_objectAnchor)))
        {
            _objectMarquee = null;
            TrySelectAt((int)(_imgX + _objectAnchor.X * _zoom), (int)(_imgY + _objectAnchor.Y * _zoom),
                _objectAnchor, clickOnly: true);
            Invalidate();
            return;
        }
        using var g = MeasureGfx();
        var selected = _items.Where(x => ObjectTransfer.Contains(rectangle, x.Bounds(g))).ToArray();
        SetObjectSelection(_objectSelectionBeforeDrag.Concat(selected));
        _objectSelectionBeforeDrag.Clear();
        ShowStatus(T($"객체 {SelectedObjects().Count}개를 선택했어요. Ctrl을 누르고 끌면 복제할 수 있어요.", $"Selected {Qty(SelectedObjects().Count, "object")}. Hold Ctrl and drag to make a copy."));
    }

    void DeleteObjects()
    {
        var selected = SelectedObjects();
        if (selected.Count == 0) return;
        PushUndo();
        foreach (var item in selected) _items.Remove(item);
        ClearSelection();
        RebuildCommitted();
    }

    int HitObjectResizeHandle(int x, int y)
    {
        if (_objectSelection.Count < 2) return -1;
        using var g = MeasureGfx();
        var corners = Corners(ObjectTransfer.Bounds(SelectedObjects(), g));
        float distance = float.MaxValue, reach = 8 * _scale;
        int nearest = -1;
        for (int i = 0; i < corners.Length; i++)
        {
            float dx = x - (_imgX + corners[i].X * _zoom), dy = y - (_imgY + corners[i].Y * _zoom);
            float candidate = dx * dx + dy * dy;
            if (MathF.Abs(dx) <= reach && MathF.Abs(dy) <= reach && candidate < distance)
            {
                nearest = i;
                distance = candidate;
            }
        }
        return nearest;
    }

    void StartObjectResize(int corner, PointF pointer)
    {
        var items = SelectedObjects();
        using var g = MeasureGfx();
        _objectResizeBounds = ObjectTransfer.Bounds(items, g);
        if (_objectResizeBounds.Width <= 0 || _objectResizeBounds.Height <= 0) return;
        _objectResizeSource = items.Select(x => (_items.IndexOf(x), x.Clone())).ToList();
        Attachment.DetachOutside(_objectResizeSource.Select(x => x.Original).ToArray());
        _objectResizeAnchor = Corners(_objectResizeBounds)[3 - corner];
        _objectResizeCorner = corner;
        _objectResizePointer = pointer;
        _objectResizeFactor = 1;
        _objectResizeLimits = ObjectScale.Limits(items, _objectResizeBounds, _scale);
        BeginDrag(DragMode.ObjectResize, pointer);
    }

    void ResizeObjects(PointF pointer)
    {
        if (_objectResizeSource == null) return;
        float requested = ObjectScale.FromPointer(_objectResizeBounds, _objectResizeCorner, _objectResizePointer, pointer);
        float factor = Math.Clamp(requested, _objectResizeLimits.Min, _objectResizeLimits.Max);
        if (MathF.Abs(factor - _objectResizeFactor) < 0.0001f) return;
        using var g = MeasureGfx();
        var resized = _objectResizeSource.Select(x => ObjectScale.Apply(x.Original, _objectResizeAnchor, factor, g)).ToArray();
        if (!_dragChanged) { PushUndo(); _dragChanged = true; }
        _objectSelection.Clear();
        for (int i = 0; i < resized.Length; i++)
        {
            _items[_objectResizeSource[i].Index] = resized[i];
            _objectSelection.Add(resized[i]);
        }
        _objectResizeFactor = factor;
        RebuildCommitted();
    }

    void FinishObjectResize()
    {
        _objectResizeSource = null;
        ShowStatus(T($"크기를 {MathF.Round(_objectResizeFactor * 100)}%로 바꿨어요. Ctrl+Z로 되돌릴 수 있어요.", $"Resized to {MathF.Round(_objectResizeFactor * 100)}%. Press Ctrl+Z to undo."));
        Invalidate();
    }

    void CancelObjectResize()
    {
        var indices = _objectResizeSource?.Select(x => x.Index).ToArray() ?? [];
        _dragging = false;
        _mode = DragMode.None;
        User32.ReleaseCapture();
        if (_dragChanged)
        {
            Undo();
            SetObjectSelection(indices.Select(x => _items[x]));
        }
        _objectResizeSource = null;
        Invalidate();
    }

    void CopyObjects()
    {
        var items = SelectedObjects();
        if (items.Count == 0) { ShowStatus(T("복사할 객체 선택 필요", "Select an object to copy")); return; }
        try
        {
            byte[] data = ObjectTransfer.Encode(items);
            var preview = Composer.Compose(new PixelImage(_base.Width, _base.Height), items);
            bool copied = _output.Copy(Handle, preview, data, complete: false);
            ShowOutputStatus(copied ? T($"객체 {items.Count}개를 복사했어요. Ctrl+V로 붙여넣을 수 있어요.", $"Copied {Qty(items.Count, "object")}. Press Ctrl+V to paste.") : T("선택한 객체를 복사하지 못했어요. 다시 시도해 주세요.", "Couldn't copy the selected objects. Please try again."));
        }
        catch (Exception ex) { Log.Error(ex); ShowOutputStatus(T("선택한 객체를 복사하지 못했어요. 다시 시도해 주세요.", "Couldn't copy the selected objects. Please try again.")); }
    }

    bool TryPasteObjects()
    {
        if (!ClipboardService.HasObjects) return false;
        try
        {
            byte[] data = ClipboardService.GetObjects(Handle) ?? throw new InvalidDataException("객체 읽기 실패");
            var items = ObjectTransfer.Decode(data);
            using var g = MeasureGfx();
            if (items.All(a => a is ImageAnnotation))
            {
                var area = RegionRect();
                if (!ImagePlacement.FitGroup(items, ObjectTransfer.Bounds(items, g), area ?? CanvasRect, area != null))
                {
                    ShowStatus(T("공간이 부족해요. 영역을 넓히거나 그림을 나눠서 붙여넣어 주세요.", "Not enough room. Make the area larger or paste fewer pictures at a time."));
                    return true;
                }
            }
            ObjectTransfer.FitInto(items, _base.Width, _base.Height, g);
            CommitText();
            PushUndo();
            if ((OutsideMask ?? items.OfType<MosaicAnnotation>().FirstOrDefault(m => m.Outside)) is { } existingMask)
            {
                foreach (var mask in items.OfType<MosaicAnnotation>().Where(m => m.Outside))
                {
                    mask.Method = existingMask.Method;
                    mask.DimStrength = existingMask.DimStrength;
                    mask.BlockSize = existingMask.BlockSize;
                    mask.Highlight = existingMask.Highlight;
                    mask.GlowStrength = existingMask.GlowStrength;
                }
            }
            _items.AddRange(items);
            _tool = Tool.Objects;
            _marquee = null;
            _stripOpen = false;
            SetObjectSelection(items);
            RebuildCommitted();
            ShowStatus(T($"객체 {items.Count}개를 붙여넣었어요. 드래그하면 함께 움직여요.", $"Pasted {Qty(items.Count, "object")}. Drag to move them together."));
        }
        catch (Exception ex) { Log.Error(ex); ShowStatus(T("객체 붙여넣기 실패", "Couldn't paste the objects")); }
        return true;
    }

    List<Annotation> Overlaps(PointF p)
    {
        using var g = MeasureGfx();
        return _items.AsEnumerable().Reverse().Where(a => a.HitTest(p, HitTolerance, g) ||
            a is RectAnnotation shape && shape.ContainsInside(p)).ToList();
    }

    bool CycleOverlap(PointF p)
    {
        var hits = Overlaps(p);
        if (hits.Count == 0) return false;
        int index = _selected == null ? 0 : (hits.IndexOf(_selected) + 1) % hits.Count;
        SetObjectSelection([hits[index]]);
        _overlapPick = _selected;
        _lastClickItem = null;
        _lastClickTick = 0;
        ShowStatus(T($"Alt를 누르고 클릭하면 겹친 객체를 차례로 선택해요. ({index + 1}/{hits.Count})", $"Alt+click again to select the next object underneath. ({index + 1}/{hits.Count})"));
        return true;
    }

    void ShowObjectMenu(int x, int y)
    {
        nint menu = User32.CreatePopupMenu();
        try
        {
            if (_selected is RectAnnotation or BubbleAnnotation)
            {
                User32.AppendMenuW(menu, Win.MF_STRING, 5, T("도형 모양 바꾸기\tR", "Change shape\tR"));
                if (_selected is RectAnnotation)
                {
                    User32.AppendMenuW(menu, Win.MF_STRING, 14, T("기본 사각형으로 되돌리기", "Reset to basic rectangle"));
                    User32.AppendMenuW(menu, Win.MF_STRING, 15, T("이미지 전체에 맞추기", "Fit to whole image"));
                }
                User32.AppendMenuW(menu, Win.MF_SEPARATOR, 0, null);
            }
            if (HasObjectSelection)
            {
                if (AnnotationStyle.Read(_selected) != null)
                    User32.AppendMenuW(menu, Win.MF_STRING, 32, T("서식 복사\tCtrl+Alt+C", "Copy style\tCtrl+Alt+C"));
                if (_copiedStyle != null && SelectedObjects().Any(item => AnnotationStyle.Read(item)?.Kind == _copiedStyle.Kind))
                    User32.AppendMenuW(menu, Win.MF_STRING, 33, T("서식 붙여넣기\tCtrl+Alt+V", "Paste style\tCtrl+Alt+V"));
                if (_selected is RectAnnotation || MixedShapes)
                    User32.AppendMenuW(menu, Win.MF_STRING, 34, T("도형 스타일…", "Shape styles…"));
                AppendArrangementMenu(menu);
                string[] keys = ["Ctrl+Shift+↑", "Ctrl+↑", "Ctrl+↓", "Ctrl+Shift+↓"];
                for (int i = 0; i < OrderNames.Length; i++)
                    User32.AppendMenuW(menu, Win.MF_STRING, (nuint)(10 + i), OrderNames[i] + "\t" + keys[i]);
                if (Overlaps(ToImage(x, y)).Count > 1)
                    User32.AppendMenuW(menu, Win.MF_STRING, 6, T("겹친 다음 객체 선택\tAlt+클릭", "Select next object underneath\tAlt+Click"));
                User32.AppendMenuW(menu, Win.MF_SEPARATOR, 0, null);
            }
            uint available = Win.MF_STRING | (HasObjectSelection ? 0u : 1u);
            User32.AppendMenuW(menu, available, 16, T("객체 복제\tCtrl+D", "Duplicate\tCtrl+D"));
            User32.AppendMenuW(menu, available, 1, T("객체 복사\tCtrl+C", "Copy object\tCtrl+C"));
            User32.AppendMenuW(menu, Win.MF_STRING, 7, T("그림 삽입…\tCtrl+I", "Insert picture…\tCtrl+I"));
            if (_selected is ImageAnnotation)
            {
                AppendPhotoCommands(menu, T("선택한 그림 ", "Selected picture: "));
                User32.AppendMenuW(menu, Win.MF_STRING, 8, T("이미지를 캔버스에 맞추기", "Fit picture to canvas"));
                User32.AppendMenuW(menu, Win.MF_STRING, 9, T("이미지를 원본 크기로", "Picture at original size"));
            }
            User32.AppendMenuW(menu, Win.MF_STRING | (ClipboardService.CanPaste ? 0u : 1u), 2, T("붙여넣기\tCtrl+V", "Paste\tCtrl+V"));
            if (!HasObjectSelection) AppendCanvasCommands(menu);
            User32.AppendMenuW(menu, Win.MF_STRING, 3, T("추가한 객체 모두 선택", "Select all added objects"));
            User32.AppendMenuW(menu, available, 4, T("선택 객체 삭제\tDel", "Delete selected\tDel"));
            POINT point = new() { X = x, Y = y };
            User32.ClientToScreen(Handle, &point);
            int command = LunaMenu.Track(menu, point.X, point.Y, Handle);
            switch (command)
            {
                case 30 or 31: OpenCanvas(command == 31); break;
                case 40: JoinFiles?.Invoke(); break;
                case 41: PinPhoto(); break;
                case 42: OpenCanvas(false,resize:true); break;
                case (int)PhotoTool.Cutout or (int)PhotoTool.Enhance: OpenPhotoTool((PhotoTool)command); break;
                case 32: CopyStyle(paint: false); break;
                case 33: PasteStyle(); break;
                case 34: ToggleStyles(); break;
                case 16: DuplicateObjects(); break;
                case >= 20 and <= 27: ArrangeObjects((Arrangement)(command - 20)); break;
                case 1: CopyObjects(); break;
                case 2: Paste(); break;
                case 3: SelectAllObjects(); break;
                case 4: DeleteObjects(); break;
                case 5: _stripOpen = true; Invalidate(); break;
                case 6: CycleOverlap(ToImage(x, y)); break;
                case 7: PickImages(); break;
                case 8: FitSelectedImage(false); break;
                case 9: FitSelectedImage(true); break;
                case 14: ChangeShape(ShapeKind.Rect, DefaultStroke, DefaultStroke & 0xFFFFFF, resetTail: true); break;
                case 15: FullImageRectangle(); break;
                case >= 10 and <= 13: Reorder((ZMove)(command - 10)); break;
            }
        }
        finally { User32.DestroyMenu(menu); }
    }

    void DrawObjectSelection(Gfx g)
    {
        if (_objectSelection.Count > 1)
        {
            using var mg = MeasureGfx();
            foreach (var item in SelectedObjects())
            {
                var b = item.Bounds(mg);
                g.Rect(Toolbar.Accent, _scale, _imgX + b.X * _zoom, _imgY + b.Y * _zoom,
                    b.Width * _zoom, b.Height * _zoom);
            }
            var bounds = ObjectTransfer.Bounds(SelectedObjects(), mg);
            g.Rect(0xFFFFFFFF, _scale, _imgX + bounds.X * _zoom - 3, _imgY + bounds.Y * _zoom - 3,
                bounds.Width * _zoom + 6, bounds.Height * _zoom + 6);
            float size = 9 * _scale;
            foreach (var corner in Corners(bounds))
            {
                float x = _imgX + corner.X * _zoom, y = _imgY + corner.Y * _zoom;
                g.FillRoundRect(0xFFFFFFFF, x - size / 2, y - size / 2, size, size, 2 * _scale);
                g.RoundRect(Toolbar.Accent, 1.5f * _scale, x - size / 2, y - size / 2, size, size, 2 * _scale);
            }
        }
        if (_objectMarquee is { } rectangle)
        {
            float x = _imgX + rectangle.X * _zoom, y = _imgY + rectangle.Y * _zoom;
            g.FillRect(0x228B7CF6, x, y, rectangle.Width * _zoom, rectangle.Height * _zoom);
            g.Rect(Toolbar.Accent, _scale, x, y, rectangle.Width * _zoom, rectangle.Height * _zoom);
        }
    }
}

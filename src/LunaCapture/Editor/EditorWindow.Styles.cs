using LunaCapture.Interop;
using LunaCapture.Services;

namespace LunaCapture.Editor;

internal sealed unsafe partial class EditorWindow
{
    static AnnotationStyle? _copiedStyle;
    bool _paintingStyle, _stylesOpen, _removeStyle;
    float? _shapeWidth, _shapeFont;
    int ToolbarSelectionCount => _selected != null ? 1 : _objectSelection.Count;
    bool MixedShapes => _objectSelection.Count > 1 && _objectSelection.Any(a => a is RectAnnotation);
    float DrawingWidth => _shapeWidth ?? LineWidths[_thickness] * _scale;
    float DrawingFont => _shapeFont ?? _textSize * _scale;

    int DisplayThickness(Annotation? target)
    {
        if (target is not (RectAnnotation or ArrowAnnotation or PenAnnotation or NumberAnnotation) && !ShapeColorsActive)
            return _thickness;
        float value = (target?.Width ?? DrawingWidth) / (_scale * (target?.DetailScale ?? 1));
        if (target is PenAnnotation { Highlighter: true }) value = (value - 8) / 3;
        for (int i = 0; i < LineWidths.Length; i++)
            if (MathF.Abs(value - LineWidths[i]) < 0.01f) return i;
        return -1;
    }

    void CopyStyle(bool paint)
    {
        if (Editing != null || ViewBusy) return;
        if (AnnotationStyle.Read(_selected) is not { } style)
        {
            ShowOutputStatus(T("서식을 복사할 도형, 선, 글자, 번호, 펜 중 하나를 선택하세요.", "Select one shape, line, text, number or pen stroke to copy its style."));
            return;
        }
        _stripOpen = false;
        _copiedStyle = style;
        _paintingStyle = paint;
        _lastClickItem = null;
        ShowOutputStatus(paint ? PaintGuide : T("서식을 복사했어요. 대상을 선택하고 Ctrl+Alt+V를 누르세요.", "Style copied. Select a target and press Ctrl+Alt+V."));
    }

    static string PaintGuide => T("대상을 클릭하세요. Shift로 연속 적용, Esc로 취소할 수 있어요.", "Click a target. Hold Shift to apply to several, Esc to cancel.");

    void StopPainting()
    {
        if (!_paintingStyle) return;
        _paintingStyle = false;
        _toolbar.Status = "";
        Invalidate();
    }

    void PaintTarget(PointF point, bool again)
    {
        var hit = HitItem(point);
        if (hit == null && _copiedStyle?.Kind == Tool.Rect)
            hit = _items.FindLast(a => a is RectAnnotation shape && shape.ContainsInside(point));
        if (hit == null) { StopPainting(); return; }
        if (_copiedStyle == null || AnnotationStyle.Read(hit)?.Kind != _copiedStyle.Kind)
        {
            ShowOutputStatus(T("같은 종류에만 적용할 수 있어요. Esc로 취소하세요.", "You can only apply this to the same kind of object. Esc to cancel."));
            return;
        }
        if (!again) StopPainting();
        SetObjectSelection([hit]);
        ApplyStyles(_copiedStyle);
        if (again) ShowOutputStatus(PaintGuide);
    }

    void PasteStyle()
    {
        if (Editing != null || ViewBusy) return;
        if (_copiedStyle is not { } style) { ShowOutputStatus(T("먼저 Ctrl+Alt+C로 서식을 복사하세요.", "Copy a style with Ctrl+Alt+C first.")); return; }
        ApplyStyles(style);
    }

    void ApplyStyles(AnnotationStyle style)
    {
        var selection = SelectedObjects();
        int matched = 0, changed = 0;
        foreach (var item in selection)
        {
            if (AnnotationStyle.Read(item) is not { } current || current.Kind != style.Kind) continue;
            matched++;
            // 기본 견본은 글자 크기를 바꾸지 않는다.
            var next = style.Shape is { FontSize: 0 } preset && current.Shape != null
                ? style with { Shape = preset with { FontSize = current.Shape.FontSize } } : style;
            if (current == next) continue;
            if (changed == 0) PushUndo();
            next.Apply(item);
            changed++;
        }
        if (changed > 0) RebuildCommitted();
        ShowOutputStatus(matched == 0 ? T("복사한 서식과 같은 종류의 대상을 선택하세요.", "Select the same kind of object as the copied style.") :
            matched != selection.Count ? T($"선택한 {selection.Count}개 중 같은 종류 {matched}개에만 적용했어요.", $"Applied only to the {matched} of {selection.Count} selected that are the same kind.") :
            changed == 0 ? T("이미 같은 서식이에요.", "It already has this style.") : T($"{changed}개에 서식을 적용했어요.", $"Style applied to {Qty(changed, "object")}."));
    }

    static (string Name, ShapePreset Style)[] BuiltIn =>
    [
        (T("강조", "Highlight"), new(0xFFE5484D, 0x00E5484D, 3, 0)),
        (T("추가", "Added"), new(0xFF189463, 0x4D30A46C, 3, 0)),
        (T("삭제 표시", "Removed"), new(0x00E5484D, 0x4DE5484D, 3, 0)),
        (T("설명", "Note"), new(0xFF282835, 0xFFFFFFFF, 2, 0))
    ];

    static List<ShapePreset> Presets => AppSettings.Current.ShapePresets;
    ShapePreset? CurrentPreset => ShapeTarget is { } shape ? ShapePreset.From(shape) :
        !HasObjectSelection && ShapeColorsActive ? new(DrawingStroke, DrawingFill, DrawingWidth, DrawingFont) : null;

    void ApplyPreset(ShapePreset preset)
    {
        _stripOpen = false;
        if (Editing is RectAnnotation editing)
        {
            preset.Apply(editing);
            RenderActive();
        }
        else if (HasObjectSelection)
            ApplyStyles(new(Tool.Rect, preset.Stroke, Shape: preset));
        else if (ShapeColorsActive)
        {
            (_shapeStroke, _shapeFill, _shapeWidth) = (preset.Stroke, preset.Fill, preset.Width);
            if (preset.FontSize > 0) _shapeFont = preset.FontSize;
            ShowOutputStatus(T("다음에 그리는 도형에 이 스타일을 사용해요.", "The next shapes you draw will use this style."));
        }
    }

    void ToggleStyles()
    {
        if (!ShapeColorsActive && !MixedShapes) return;
        bool open = !_stylesOpen;
        _stripOpen = open;
        _stylesOpen = open;
        Invalidate();
    }

    // 저장에 실패하면 메모리의 목록도 원래 상태로 되돌린다.
    bool UpdatePresets(List<ShapePreset> next)
    {
        var before = Presets;
        AppSettings.Current.ShapePresets = next;
        if (AppSettings.TrySave())
        {
            _stripOpen = false;
            RefreshToolbar();
            return true;
        }
        AppSettings.Current.ShapePresets = before;
        _stripOpen = false;
        ShowOutputStatus(T("스타일을 저장하지 못했어요. 설정 폴더를 확인하세요.", "Couldn't save the style. Check your settings folder."));
        return false;
    }

    void ClickStyle(int id)
    {
        if (id == Manage)
        {
            _removeStyle = !_removeStyle;
            _shapeHover = -1;
            Invalidate();
            return;
        }
        if (id < BuiltIn.Length) { ApplyPreset(BuiltIn[id].Style); return; }
        int index = id - BuiltIn.Length;
        if (index < Presets.Count)
        {
            if (!_removeStyle) { ApplyPreset(Presets[index]); return; }
            if (LunaPopup.Confirm(Handle, T("저장한 스타일을 지울까요? 이미 그린 도형은 그대로 남아요.", "Delete this saved style? Shapes you already drew will stay as they are."),
                T("스타일 삭제", "Delete style"), T("삭제", "Delete"), danger: true))
            {
                var next = Presets.ToList();
                next.RemoveAt(index);
                if (UpdatePresets(next)) ShowOutputStatus(T("스타일을 지웠어요.", "Style deleted."));
            }
            return;
        }
        if (CurrentPreset is not { Valid: true } style || Presets.Count >= ShapePreset.Limit) return;
        if (Presets.Contains(style))
        {
            _stripOpen = false;
            ShowOutputStatus(T("이미 저장한 스타일이에요.", "This style is already saved."));
            return;
        }
        if (UpdatePresets([.. Presets, style])) ShowOutputStatus(T("스타일을 저장했어요.", "Style saved."));
    }
}

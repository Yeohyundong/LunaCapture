using LunaCapture.Graphics;
using LunaCapture.Interop;
using LunaCapture.Services;

namespace LunaCapture.Editor;

internal enum MaskMethod { Mosaic, Blur, Dim }

internal sealed unsafe partial class EditorWindow
{
    readonly record struct MaskOptions(MaskMethod Method, bool Outside)
    {
        // 0~3은 기존 설정값을 유지하고 딤드 안쪽·바깥쪽은 4·5에 저장한다.
        public int SavedValue => Method == MaskMethod.Dim ? (Outside ? 5 : 4) : (int)Method + (Outside ? 2 : 0);
        public static MaskOptions Load(int mode) => new(mode >= 4 ? MaskMethod.Dim : (MaskMethod)(mode & 1), mode is 2 or 3 or 5);
    }
    const int MaskViewKey = 0x20; // Space
    const int MinMaskStrength = 4, MaxMaskStrength = 40;
    const int StrengthSlider = 6, GlowSlider = 7;
    const int StrengthLeft = 86, StrengthRight = 255, StrengthY = 90, GlowY = 156;
    const int MaskStripHeight = 200;
    static readonly float[] MaskStrokeWidths = [2, 4, 7];

    MosaicAnnotation? OutsideMask => _items.OfType<MosaicAnnotation>().FirstOrDefault(m => m.Outside);
    int? _documentMaskMode;

    void RestoreMaskView()
    {
        var mask = OutsideMask ?? _items.OfType<MosaicAnnotation>().FirstOrDefault();
        _documentMaskMode = mask == null ? null : new MaskOptions(mask.Method, mask.Outside).SavedValue;
        _showMaskResult = true;
    }

    void RememberMaskMode(MaskOptions options)
    {
        _documentMaskMode = options.SavedValue;
        AppSettings.Current.MosaicMode = options.SavedValue;
    }

    MaskOptions CurrentMaskOptions
    {
        get
        {
            // 기존 설정 파일에는 방식과 범위가 숫자 하나로 저장되어 있다.
            var saved = MaskOptions.Load(_documentMaskMode ?? AppSettings.Clamp(AppSettings.Current.MosaicMode, 6));
            if (_selected is MosaicAnnotation mask) return new(mask.Method, mask.Outside);
            return saved.Outside && OutsideMask is { } outside ? new(outside.Method, true) : saved;
        }
    }

    bool MaskHighlight => OutsideMask?.Highlight ?? AppSettings.Current.MaskHighlight;
    bool OutsideMaskTool => _tool == Tool.Mosaic && CurrentMaskOptions.Outside;
    bool ShowMaskViewControl => OutsideMaskTool && OutsideMask != null;
    bool _showMaskResult = true;
    bool _maskPlacementReady;
    bool MaskPlacementView => ShowMaskViewControl && !_showMaskResult;
    int? _maskStrengthDraft;
    bool _adjustingGlow;
    List<MosaicAnnotation>? _maskStrengthTargets;
    List<Annotation>? _maskStrengthPreview;
    bool _maskStrengthPreviewDirty;

    MosaicAnnotation? CurrentMask
    {
        get
        {
            var options = CurrentMaskOptions;
            if (options.Outside) return OutsideMask;
            return _selected as MosaicAnnotation ??
                _items.OfType<MosaicAnnotation>().FirstOrDefault(m => !m.Outside && m.Method == options.Method);
        }
    }
    bool Dimming => CurrentMaskOptions.Method == MaskMethod.Dim;
    int MaskStrength => (_adjustingGlow ? null : _maskStrengthDraft) ??
        (Dimming ? Math.Clamp(CurrentMask?.DimStrength ?? AppSettings.Current.DimStrength, 0, 100) :
        Math.Clamp(CurrentMask?.BlockSize ?? AppSettings.Current.MaskStrength, MinMaskStrength, MaxMaskStrength));
    bool CanAdjustMaskGlow => CurrentMaskOptions.Outside && MaskHighlight;
    int MaskGlowStrength => (_adjustingGlow ? _maskStrengthDraft : null) ??
        Math.Clamp(OutsideMask?.GlowStrength ?? AppSettings.Current.MaskGlowStrength, 0, 100);
    bool UsesMaskThickness => PropertyTool == Tool.Mosaic;
    int MaskStrokeIndex
    {
        get
        {
            if (CurrentMask is not { Outside: true } mask) return AppSettings.Clamp(AppSettings.Current.MaskStrokeIndex, 3);
            float width = mask.Width / (mask.DetailScale * _scale);
            return width < 3 ? 0 : width < 5.5f ? 1 : 2;
        }
    }

    MosaicAnnotation NewMask(PointF p, MaskOptions options)
    {
        var mask = new MosaicAnnotation
        {
            A = p, B = p, Method = options.Method, Outside = options.Outside,
            Highlight = MaskHighlight, Color = _color, Width = MaskStrokeWidths[MaskStrokeIndex] * _scale,
            BlockSize = Math.Clamp(AppSettings.Current.MaskStrength, MinMaskStrength, MaxMaskStrength),
            GlowStrength = MaskGlowStrength, DimStrength = Math.Clamp(AppSettings.Current.DimStrength, 0, 100),
        };
        if (mask.Outside && OutsideMask is { } outside)
        {
            mask.BlockSize = outside.BlockSize;
            mask.DimStrength = outside.DimStrength;
            mask.Width = outside.Width / outside.DetailScale;
        }
        return mask;
    }

    // 실제 메뉴와 클릭 영역을 같은 좌표로 배치한다.
    static (int X, int Y, int W, string Label)[] MaskButtons =>
    [
        (78, 8, 76, T("모자이크", "Mosaic")), (160, 8, 76, T("블러", "Blur")), (242, 8, 76, T("딤드", "Dim")),
        (78, 42, 117, T("안쪽", "Inside")), (201, 42, 117, T("바깥쪽", "Outside")),
        (78, 110, 240, T("영역 강조", "Highlight area")),
    ];

    int HitMaskStrip(RECT r, int x, int y)
    {
        float lx = (x - r.Left) / _scale, ly = (y - r.Top) / _scale;
        if (lx >= StrengthLeft - 8 && lx <= StrengthRight + 8)
        {
            if (MathF.Abs(ly - StrengthY) < 14) return StrengthSlider;
            if (MathF.Abs(ly - GlowY) < 14 && CanAdjustMaskGlow) return GlowSlider;
        }
        for (int i = 0; i < MaskButtons.Length; i++)
        {
            if (i == 5 && !CurrentMaskOptions.Outside) break;
            var option = MaskButtons[i];
            if (lx >= option.X && lx < option.X + option.W && ly >= option.Y && ly < option.Y + 28) return i;
        }
        return -1;
    }

    void DrawMaskStrip(Gfx g, RECT r)
    {
        using var label = new GdiFont(UiFonts.Medium, 14 * _scale, false);
        using var hint = new GdiFont(UiFonts.Medium, 12 * _scale, false);
        var options = CurrentMaskOptions;
        g.Text(T("가림 방식", "Style"), label, 0xFFCECED8, r.Left + 10 * _scale, r.Top + 14 * _scale);
        g.Text(T("적용 범위", "Apply to"), label, 0xFFCECED8, r.Left + 10 * _scale, r.Top + 48 * _scale);
        g.Text(Dimming ? T("어둡기", "Darkness") : T("적용 강도", "Strength"), label, 0xFFCECED8, r.Left + 10 * _scale, r.Top + 82 * _scale);
        g.Text(T("강조선", "Outline"), label, 0xFFCECED8, r.Left + 10 * _scale, r.Top + 116 * _scale);
        g.Text(T("발광 강도", "Glow"), label, CanAdjustMaskGlow ? 0xFFCECED8 : 0xFF9D9DAA,
            r.Left + 10 * _scale, r.Top + (GlowY - 8) * _scale);
        DrawMaskSlider(g, r, label, StrengthY, Dimming ? MaskStrength / 100f : (MaskStrength - MinMaskStrength) / (float)(MaxMaskStrength - MinMaskStrength),
            Dimming ? $"{MaskStrength}%" : $"{MaskStrength} px", enabled: true);
        DrawMaskSlider(g, r, label, GlowY, MaskGlowStrength / 100f, $"{MaskGlowStrength}%", CanAdjustMaskGlow);
        for (int i = 0; i < MaskButtons.Length; i++)
        {
            var option = MaskButtons[i];
            float x = r.Left + option.X * _scale, y = r.Top + option.Y * _scale;
            bool enabled = i != 5 || options.Outside;
            bool chosen = i == (int)options.Method || i == (options.Outside ? 4 : 3) || (i == 5 && enabled && MaskHighlight);
            g.FillRoundRect(chosen ? 0xFF51477B : 0xFF383840, x, y, option.W * _scale, 28 * _scale, 5 * _scale);
            string text = enabled ? option.Label : T("바깥쪽에서 사용", "Outside only");
            g.CenterText(text, label, enabled ? 0xFFF0F0F5 : 0xFF9D9DAA, x, y, option.W * _scale, 28 * _scale);
            if (i == 5) DrawMaskHighlightCheck(g, x + (option.W - 24) * _scale, y + 7 * _scale, enabled, chosen);
        }
        string help = options.Outside ? T("남길 영역을 그린 뒤 Space로 확인하세요.", "Draw the areas to keep, then press Space to check.") : T("가릴 영역을 드래그", "Drag over what you want to hide");
        g.Text(help, hint, 0xFFE4E0FF, r.Left + 10 * _scale, r.Top + 180 * _scale);
    }

    void DrawMaskSlider(Gfx g, RECT r, GdiFont label, int row, float fraction, string value, bool enabled)
    {
        float left = r.Left + StrengthLeft * _scale, right = r.Left + StrengthRight * _scale;
        float y = r.Top + row * _scale;
        float thumb = left + (right - left) * fraction;
        g.Line(0xFF62616E, 3 * _scale, left, y, right, y);
        g.Line(enabled ? Toolbar.Accent : 0xFF79758D, 3 * _scale, left, y, thumb, y);
        g.FillEllipse(enabled ? 0xFFF0EDFF : 0xFF9D9DAA, thumb - 5 * _scale, y - 5 * _scale, 10 * _scale, 10 * _scale);
        g.Text(value, label, enabled ? 0xFFF0F0F5 : 0xFF9D9DAA, r.Left + 268 * _scale, r.Top + (row - 8) * _scale);
    }

    void DrawMaskHighlightCheck(Gfx g, float x, float y, bool enabled, bool chosen)
    {
        float side = 14 * _scale;
        g.RoundRect(enabled ? 0xFFCAC4E1 : 0xFF757483, _scale, x, y, side, side, 3 * _scale);
        if (!chosen) return;
        g.FillRoundRect(Toolbar.Accent, x, y, side, side, 3 * _scale);
        g.Line(0xFFFFFFFF, 1.5f * _scale, x + 3 * _scale, y + 7 * _scale, x + 6 * _scale, y + 10 * _scale);
        g.Line(0xFFFFFFFF, 1.5f * _scale, x + 6 * _scale, y + 10 * _scale, x + 11 * _scale, y + 4 * _scale);
    }

    void TrackMaskStrength(int x)
    {
        float local = (x - StripRect().Left) / _scale;
        float fraction = Math.Clamp((local - StrengthLeft) / (StrengthRight - StrengthLeft), 0, 1);
        int strength = _adjustingGlow || Dimming ? (int)MathF.Round(fraction * 100) :
            MinMaskStrength + (int)MathF.Round(fraction * (MaxMaskStrength - MinMaskStrength));
        if (_maskStrengthDraft == strength) return;
        _maskStrengthDraft = strength;
        _maskStrengthPreviewDirty = true;
        Invalidate();
    }

    List<MosaicAnnotation> MaskTargets(bool outside)
    {
        if (!outside && _selected is MosaicAnnotation { Outside: false } selected) return [selected];
        return _items.OfType<MosaicAnnotation>().Where(mask => mask.Outside == outside).ToList();
    }

    void BeginMaskStrength(int x, bool glow)
    {
        _adjustingGlow = glow;
        var options = CurrentMaskOptions;
        _maskStrengthTargets = MaskTargets(options.Outside).Where(m => m.Method == options.Method).ToList();
        if (_maskStrengthTargets.Count > 0)
        {
            _maskStrengthPreview = _items.Select(a =>
                a is MosaicAnnotation mask && _maskStrengthTargets.Contains(mask) ? a.Clone() : a).ToList();
            _maskPlacementReady = false;
        }
        TrackMaskStrength(x);
        User32.SetCapture(Handle);
    }

    GdiSurface MaskStrengthSurface()
    {
        var work = _work!;
        if (!_maskStrengthPreviewDirty) return work;
        Gdi32.GdiFlush();
        CopyBaseInto(work);
        for (int i = 0; i < _items.Count; i++)
            if (!ReferenceEquals(_items[i], _maskStrengthPreview![i]) && _maskStrengthPreview[i] is MosaicAnnotation mask)
                SetSliderValue(mask, _maskStrengthDraft!.Value);
        Composer.DrawAll(work, _maskStrengthPreview!);
        _maskStrengthPreviewDirty = false;
        return work;
    }

    void EndMaskStrength(bool apply, bool releaseCapture = true)
    {
        if (_maskStrengthDraft is not { } strength) return;
        var targets = _maskStrengthTargets!;
        _maskStrengthDraft = null;
        _maskStrengthTargets = null;
        _maskStrengthPreview = null;
        if (releaseCapture) User32.ReleaseCapture();
        if (apply)
        {
            if (_adjustingGlow) AppSettings.Current.MaskGlowStrength = strength;
            else if (Dimming) AppSettings.Current.DimStrength = strength;
            else AppSettings.Current.MaskStrength = strength;
            if (ShowMaskViewControl) _showMaskResult = true;
            if (targets.Any(mask => (_adjustingGlow ? mask.GlowStrength : mask.Method == MaskMethod.Dim ? mask.DimStrength : mask.BlockSize) != strength))
            {
                PushUndo();
                foreach (var mask in targets) SetSliderValue(mask, strength);
                RebuildCommitted();
            }
            AppSettings.Save();
        }
        _adjustingGlow = false;
        Invalidate();
    }

    void SetSliderValue(MosaicAnnotation mask, int value)
    {
        if (_adjustingGlow) mask.GlowStrength = value;
        else if (mask.Method == MaskMethod.Dim) mask.DimStrength = value;
        else mask.BlockSize = value;
    }

    void ChooseMaskOption(int option)
    {
        var settings = AppSettings.Current;
        if (option == 5)
        {
            bool show = !MaskHighlight;
            settings.MaskHighlight = show;
            if (ShowMaskViewControl) _showMaskResult = true;
            ChangeOutsideMasks(highlight: show, color: show ? _color : null);
        }
        else
        {
            var prior = CurrentMaskOptions;
            var options = option < 3 ? prior with { Method = (MaskMethod)option }
                : prior with { Outside = option == 4 };
            RememberMaskMode(options);
            if (options.Outside != prior.Outside)
            {
                SetMaskScope(prior, options);
            }
            else if (options.Outside)
            {
                ChangeOutsideMasks(method: options.Method);
                if (ShowMaskViewControl) _showMaskResult = true;
            }
            else if (_selected is MosaicAnnotation { Outside: false } mask && mask.Method != options.Method)
            {
                PushUndo();
                mask.Method = options.Method;
                RebuildCommitted();
            }
        }
        AppSettings.Save();
        Invalidate();
    }

    void SetMaskScope(MaskOptions prior, MaskOptions next)
    {
        var targets = MaskTargets(prior.Outside);
        if (targets.Count == 0)
        {
            if (next.Outside) ChangeOutsideMasks(method: next.Method);
        }
        else
        {
            PushUndo();
            if (next.Outside)
            {
                var existing = OutsideMask;
                var style = existing ?? targets[0];
                var group = MaskTargets(outside: true);
                group.AddRange(targets);
                ApplyMaskScope(group, outside: true, method: next.Method,
                    strength: style.BlockSize, highlight: existing?.Highlight ?? AppSettings.Current.MaskHighlight);
                int glow = existing?.GlowStrength ?? AppSettings.Current.MaskGlowStrength;
                foreach (var mask in group) { mask.GlowStrength = glow; mask.DimStrength = style.DimStrength; }
            }
            else
            {
                ApplyMaskScope(targets, outside: false, method: next.Method,
                    strength: targets[0].BlockSize, highlight: false);
            }
            RebuildCommitted();
        }
        ClearSelection();
        _showMaskResult = true;
    }

    internal static void ApplyMaskScope(IEnumerable<MosaicAnnotation> masks, bool outside, MaskMethod method, int strength, bool highlight)
    {
        foreach (var mask in masks)
        {
            mask.Outside = outside;
            mask.Method = method;
            mask.BlockSize = strength;
            mask.Highlight = highlight;
        }
    }

    bool RestyleOutsideMask(bool color)
    {
        if (_selected is not MosaicAnnotation { Outside: true } &&
            !(_selected == null && OutsideMaskTool)) return false;
        if (color) ChangeOutsideMasks(color: _color);
        return true;
    }

    bool SetMaskThickness(int index)
    {
        if (!UsesMaskThickness) return false;
        if (!CurrentMaskOptions.Outside) return true;
        AppSettings.Current.MaskStrokeIndex = index;
        if (ShowMaskViewControl && MaskHighlight) _showMaskResult = true;
        ChangeOutsideMasks(stroke: MaskStrokeWidths[index] * _scale);
        AppSettings.Save();
        Invalidate();
        return true;
    }

    void ChangeOutsideMasks(MaskMethod? method = null, bool? highlight = null, uint? color = null, float? stroke = null)
    {
        var masks = _items.OfType<MosaicAnnotation>().Where(m => m.Outside).ToList();
        if (!masks.Any(m => (method.HasValue && m.Method != method) || (highlight.HasValue && m.Highlight != highlight) ||
            (color.HasValue && m.Color != color) ||
            (stroke.HasValue && m.Width != stroke.Value * m.DetailScale))) return;
        PushUndo();
        foreach (var mask in masks)
        {
            mask.Method = method ?? mask.Method;
            mask.Highlight = highlight ?? mask.Highlight;
            mask.Color = color ?? mask.Color;
            if (stroke.HasValue) mask.Width = stroke.Value * mask.DetailScale;
        }
        RebuildCommitted();
    }

    bool PreviewMask => _active is MosaicAnnotation { Outside: true } or MosaicAnnotation { Method: MaskMethod.Blur };

    void ToggleMaskView()
    {
        if (!ShowMaskViewControl || _dragging) return;
        _showMaskResult = !_showMaskResult;
        _stripOpen = false;
        Invalidate();
    }

    GdiSurface MaskPlacementSurface()
    {
        var work = _work!;
        if (_maskPlacementReady) return work;
        Gdi32.GdiFlush();
        CopyBaseInto(work);
        Composer.DrawAll(work, _items, applyOutsideMask: false);
        _maskPlacementReady = true;
        return work;
    }

    void DrawMaskPreview(Gfx g)
    {
        if (MaskPlacementView && _maskStrengthPreview == null)
        {
            foreach (var hole in _items.OfType<MosaicAnnotation>())
                if (hole.Outside) DrawMaskGuide(g, hole.Box, Toolbar.Accent);
        }
        if (PreviewMask && _active is MosaicAnnotation mask) DrawMaskGuide(g, mask.Box, 0xFFFFFFFF);
    }

    void DrawMaskGuide(Gfx g, RectF b, uint color)
    {
        if (b.Width <= 0 || b.Height <= 0) return;
        float l = Math.Clamp(b.X, 0, _base.Width), t = Math.Clamp(b.Y, 0, _base.Height);
        float r = Math.Clamp(b.X + b.Width, 0, _base.Width), bottom = Math.Clamp(b.Y + b.Height, 0, _base.Height);
        if (l >= r || t >= bottom) return;
        float x = _imgX + l * _zoom, y = _imgY + t * _zoom, w = (r - l) * _zoom, h = (bottom - t) * _zoom;
        g.Rect(0xB0000000, 3 * _scale, x, y, w, h);
        g.Rect(color, _scale, x, y, w, h);
    }
}

namespace LunaCapture.Editor;

// 설정 파일에는 도형의 서식만 남긴다. 픽셀 값은 확대 배율과 무관한 원본 이미지 기준이다.
internal sealed record ShapePreset(uint Stroke, uint Fill, float Width, float FontSize)
{
    internal const int Limit = 6;
    internal bool Valid => ((Stroke | Fill) >> 24) != 0 && Width is > 0 and <= 1024 && FontSize is >= 0 and <= 4096;

    internal static ShapePreset From(RectAnnotation shape) =>
        new(shape.Stroke, shape.Interior, shape.Width, shape.FontSize);

    internal void Apply(RectAnnotation shape)
    {
        shape.Color = Stroke;
        shape.FillColor = Fill;
        shape.Width = Width;
        if (FontSize > 0) shape.FontSize = FontSize;
    }
}

// 그림, 본문, 연결 정보, 좌표를 참조하지 않아 문서를 전환한 뒤에도 안전하게 쓸 수 있다.
internal sealed record AnnotationStyle(Tool Kind, uint Color, float Width = 0, float FontSize = 0,
    ShapePreset? Shape = null, LineEnd Start = default, LineEnd End = default, bool Square = false, bool Glow = false)
{
    internal static AnnotationStyle? Read(Annotation? item) => item switch
    {
        RectAnnotation r => new(Tool.Rect, r.Stroke, Shape: ShapePreset.From(r)),
        BubbleAnnotation => null,
        TextAnnotation t => new(Tool.Text, t.Color, FontSize: t.FontSize),
        PenAnnotation p => new(p.Highlighter ? Tool.Highlighter : Tool.Pen, p.Color, p.Width),
        ArrowAnnotation a => new(Tool.Arrow, a.Color, a.Width, Start: a.Start, End: a.End),
        NumberAnnotation n => new(Tool.Number, n.Color, n.Width, n.EffectiveFontSize, Square: n.Square, Glow: n.Glow),
        _ => null
    };

    internal void Apply(Annotation target)
    {
        switch (target)
        {
            case RectAnnotation r: Shape!.Apply(r); break;
            case TextAnnotation t: (t.Color, t.FontSize) = (Color, FontSize); break;
            case PenAnnotation p: (p.Color, p.Width) = (Color, Width); break;
            case ArrowAnnotation a: (a.Color, a.Width, a.Start, a.End) = (Color, Width, Start, End); break;
            case NumberAnnotation n: (n.Color, n.Width, n.FontSize, n.Square, n.Glow) = (Color, Width, FontSize, Square, Glow); break;
        }
    }
}

using LunaCapture.Interop;

namespace LunaCapture.Editor;

internal enum LineRoute { Straight, Elbow, Curve }
internal enum LineEnd { Plain, Dot, Arrow, Square }
internal enum Port { Left, Top, Right, Bottom }

internal readonly record struct Attachment(Guid Shape, Port Side)
{
    // 도형 없이 선만 옮겨도 꺾이는 방향과 곡선 모양은 유지한다.
    [System.Text.Json.Serialization.JsonIgnore]
    public bool IsBound => Shape != Guid.Empty;
    [System.Text.Json.Serialization.JsonIgnore]
    public Attachment Detached => new(Guid.Empty, Side);

    public static PointF Position(RectAnnotation shape, Port side)
    {
        var b = Geo.FromPoints(shape.A, shape.B);
        float x = b.X + b.Width / 2, y = b.Y + b.Height / 2;
        return side switch
        {
            Port.Left => new(b.X, y),
            Port.Top => new(x, b.Y),
            Port.Right => new(b.X + b.Width, y),
            _ => new(x, b.Y + b.Height)
        };
    }

    // 실행 취소용 스냅샷은 ID를 유지하고, 복제하거나 붙여넣을 때만 새 ID를 발급한다.
    public static void RemapPaste(List<Annotation> items)
    {
        var ids = new Dictionary<Guid, Guid>();
        foreach (var shape in items.OfType<RectAnnotation>())
        {
            var id = Guid.NewGuid();
            if (!ids.TryAdd(shape.ShapeId, id)) throw new InvalidDataException("중복된 도형 ID입니다.");
            shape.ShapeId = id;
        }
        Attachment? Map(Attachment? link) => link is { } a && ids.TryGetValue(a.Shape, out var id)
            ? new(id, a.Side) : link?.Detached;
        foreach (var line in items.OfType<ArrowAnnotation>())
        {
            line.StartLink = Map(line.StartLink);
            line.EndLink = Map(line.EndLink);
        }
    }

    public static void Refresh(List<Annotation> items, RectAnnotation? editing = null)
    {
        if (!items.Exists(x => x is ArrowAnnotation { StartLink.IsBound: true } or ArrowAnnotation { EndLink.IsBound: true })) return;
        var shapes = new Dictionary<Guid, RectAnnotation>();
        foreach (var item in items)
            if (item is RectAnnotation shape) shapes[shape.ShapeId] = shape;
        if (editing != null) shapes[editing.ShapeId] = editing;
        foreach (var item in items)
        {
            if (item is not ArrowAnnotation line) continue;
            Update(ref line.StartLink, ref line.From);
            Update(ref line.EndLink, ref line.To);
        }
        void Update(ref Attachment? link, ref PointF point)
        {
            if (link is not { IsBound: true } a) return;
            if (shapes.TryGetValue(a.Shape, out var shape)) point = Position(shape, a.Side);
            else link = a.Detached; // 도형 삭제 시 마지막 위치에 선만 남긴다.
        }
    }

    public static void DetachOutside(IReadOnlyList<Annotation> selection)
    {
        var ids = selection.OfType<RectAnnotation>().Select(s => s.ShapeId).ToHashSet();
        foreach (var line in selection.OfType<ArrowAnnotation>())
        {
            if (line.StartLink is { } a && !ids.Contains(a.Shape)) line.StartLink = a.Detached;
            if (line.EndLink is { } b && !ids.Contains(b.Shape)) line.EndLink = b.Detached;
        }
    }
}

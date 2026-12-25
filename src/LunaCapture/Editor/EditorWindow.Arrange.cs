using LunaCapture.Interop;

namespace LunaCapture.Editor;

internal enum Arrangement { Left, CenterX, Right, Top, CenterY, Bottom, SpaceX, SpaceY }

internal sealed unsafe partial class EditorWindow
{
    internal static string[] ArrangeNames =>
    [
        T("왼쪽 맞춤", "Align left"), T("가로 가운데 맞춤", "Center horizontally"), T("오른쪽 맞춤", "Align right"), T("위쪽 맞춤", "Align top"), T("세로 가운데 맞춤", "Center vertically"), T("아래쪽 맞춤", "Align bottom"),
        T("가로 간격 같게", "Space evenly across"), T("세로 간격 같게", "Space evenly down")
    ];

    static List<Annotation> DuplicateSelection(List<Annotation> selection)
    {
        var copies = selection.ConvertAll(a => a.Clone());
        Attachment.RemapPaste(copies);
        return copies;
    }

    void DuplicateObjects()
    {
        if (ViewBusy || Editing != null || !HasObjectSelection) return;
        var copies = DuplicateSelection(SelectedObjects());
        if (copies.Count == 0) return;
        using var g = MeasureGfx();
        var box = ObjectTransfer.Bounds(copies, g);
        static float Step(float start, float length, int limit)
        {
            float room = limit - start - length;
            if (room >= 12) return 12;
            if (start >= 12) return -12;
            return room >= start ? Math.Max(0, room) : -Math.Max(0, start);
        }
        float dx = Step(box.X, box.Width, _base.Width), dy = Step(box.Y, box.Height, _base.Height);
        foreach (var item in copies) item.Offset(dx, dy);
        PushUndo();
        _items.AddRange(copies);
        _tool = Tool.Objects;
        _stripOpen = false;
        _marquee = null;
        SetObjectSelection(copies);
        RebuildCommitted();
        ShowStatus(T("복제한 객체를 방향키로 옮길 수 있어요.", "Use the arrow keys to move the copy."));
    }

    // 묶음에 연결된 선은 도형을 따라가므로 정렬 기준이나 간격 계산에서 제외한다.
    void ArrangeObjects(Arrangement action)
    {
        if (ViewBusy || Editing != null || !HasObjectSelection) return;
        var selection = SelectedObjects();
        var ids = selection.OfType<RectAnnotation>().Select(r => r.ShapeId).ToHashSet();
        bool FollowsSelection(Attachment? a) => a is { IsBound: true } link && ids.Contains(link.Shape);
        var items = selection.Where(a => a is not ArrowAnnotation line ||
            !(FollowsSelection(line.StartLink) || FollowsSelection(line.EndLink))).ToArray();
        bool spacing = action is Arrangement.SpaceX or Arrangement.SpaceY;
        bool vertical = action is Arrangement.Top or Arrangement.CenterY or Arrangement.Bottom or Arrangement.SpaceY;
        if (items.Length < (spacing ? 3 : selection.Count > 1 ? 2 : 1))
        {
            ShowStatus(spacing ? T("간격을 맞추려면 연결선을 제외하고 세 개 이상 선택하세요.", "To space evenly, select three or more objects, not counting connectors.") :
                T("연결선을 제외하고 두 개 이상 선택하세요.", "Select two or more objects, not counting connectors."));
            return;
        }
        using var g = MeasureGfx();
        var parts = items.Select(item =>
        {
            var b = item.Bounds(g);
            return (Item: item, Start: vertical ? b.Y : b.X, Size: vertical ? b.Height : b.Width);
        }).OrderBy(p => p.Start).ToArray();
        float min = items.Length == 1 ? 0 : parts[0].Start;
        float max = items.Length == 1 ? (vertical ? _base.Height : _base.Width) : parts.Max(p => p.Start + p.Size);
        var moves = new List<(Annotation Item, float Delta)>();
        if (spacing)
        {
            float gap = (parts[^1].Start - min - parts[..^1].Sum(p => p.Size)) / (parts.Length - 1);
            if (gap < 0) { ShowStatus(T("양 끝 객체를 조금 더 벌려 주세요. 간격을 맞추면 겹쳐요.", "Move the outer objects further apart. They would overlap if spaced evenly.")); return; }
            float next = min;
            for (int i = 0; i < parts.Length - 1; i++)
            {
                var part = parts[i];
                if (i > 0) moves.Add((part.Item, next - part.Start));
                next += part.Size + gap;
            }
        }
        else
        {
            float factor = action switch
            {
                Arrangement.Left or Arrangement.Top => 0,
                Arrangement.Right or Arrangement.Bottom => 1,
                _ => 0.5f
            };
            foreach (var part in parts)
                moves.Add((part.Item, min + (max - min - part.Size) * factor - part.Start));
        }
        moves.RemoveAll(m => MathF.Abs(m.Delta) < 0.0001f);
        if (moves.Count == 0) { ShowStatus(T("이미 정렬되어 있어요.", "Already aligned.")); return; }
        PushUndo();
        foreach (var (item, delta) in moves)
        {
            if (item is ArrowAnnotation arrow) arrow.Detach();
            item.Offset(vertical ? 0 : delta, vertical ? delta : 0);
        }
        _stripOpen = false;
        RebuildCommitted();
        ShowStatus(spacing ? T("객체 사이의 간격을 맞췄어요.", "Spacing is now even.") : T("Ctrl+Z로 정렬을 되돌릴 수 있어요.", "Press Ctrl+Z to undo the alignment."));
    }

    void AppendArrangementMenu(nint parent)
    {
        nint menu = User32.CreatePopupMenu();
        if (menu == 0) return;
        for (int i = 0; i < (_objectSelection.Count >= 3 ? 8 : 6); i++)
        {
            if (i is 3 or 6) User32.AppendMenuW(menu, Win.MF_SEPARATOR, 0, null);
            User32.AppendMenuW(menu, Win.MF_STRING, (nuint)(20 + i), ArrangeNames[i]);
        }
        if (User32.AppendMenuW(parent, 0x0010 /* MF_POPUP */, (nuint)menu,
                _selected != null ? T("이미지에 맞춰 정렬", "Align to image") : T("선택한 객체 정렬", "Align selected objects")) == 0)
            User32.DestroyMenu(menu);
    }

    // 키를 누르고 있는 동안 발생한 반복 입력만 하나의 실행 취소로 묶는다.
    List<Annotation>? _nudgeSnapshot;
    int _nudgeKey;
    void Nudge(int key, bool shift, bool repeat)
    {
        if (!repeat || key != _nudgeKey || !_undo.TryPeek(out var previous) || previous.Items != _nudgeSnapshot)
        {
            PushUndo();
            _nudgeSnapshot = _undo.Peek().Items;
            _nudgeKey = key;
        }
        int step = shift ? 10 : 1;
        var items = SelectedObjects();
        Attachment.DetachOutside(items);
        foreach (var item in items)
            item.Offset(key == 0x25 ? -step : key == 0x27 ? step : 0, key == 0x26 ? -step : key == 0x28 ? step : 0);
        RebuildCommitted();
    }
}

using LunaCapture.Graphics;
using LunaCapture.Interop;
using LunaCapture.Services;

namespace LunaCapture.Editor;

internal static class ConnectorSelfTest
{
    static void Check(bool ok, string detail)
    {
        if (!ok) throw new Exception("연결선 검사 실패 · " + detail);
    }

    public static void Run(PixelImage background)
    {
        using var surface = new GdiSurface(20, 20);
        using var g = new Gfx(surface.Dc, forImage: true);
        const uint ink = 0xFF194ABD;
        var original = ObjectTransfer.Decode("""{"Items":[{"Type":"arrow","Pts":[10,10,50,20],"Width":3}]}"""u8.ToArray());
        Check(original[0] is ArrowAnnotation { Route: LineRoute.Straight, Start: LineEnd.Plain, End: LineEnd.Arrow }, "구버전 기본값");

        var image = new PixelImage(180, 120);
        foreach (var route in Enum.GetValues<LineRoute>())
        foreach (var start in Enum.GetValues<LineEnd>())
        foreach (var end in Enum.GetValues<LineEnd>())
        {
            var probe = new ArrowAnnotation { Color = ink, Width = 4, From = new(20, 20), To = new(155, 95),
                Route = route, Start = start, End = end };
            var points = probe.Path();
            var box = probe.Bounds(g);
            Check(points.All(p => Geo.Inside(box, p) && probe.HitTest(p, 1, g)), "경로 선택·테두리");
            if (route == LineRoute.Elbow)
                Check(probe.HitTest(new(155, 45), 1, g) && !probe.HitTest(new(87, 57), 1, g), "직각선 판정");
            var expected = Composer.Compose(image, [probe]);
            var restored = ObjectTransfer.Decode(ObjectTransfer.Encode([probe]));
            Check(restored[0] is ArrowAnnotation a && a.Start == start && a.End == end && a.Route == route &&
                !expected.Bgra.SequenceEqual(image.Bgra) && expected.Bgra.SequenceEqual(Composer.Compose(image, restored).Bgra), "선 조합 복원");
        }

        var left = new RectAnnotation { A = new(30, 40), B = new(120, 100), Color = ink, Width = 2 };
        var right = new RectAnnotation { A = new(320, 170), B = new(420, 250), Shape = ShapeKind.Ellipse, Color = ink, Width = 2 };
        var line = new ArrowAnnotation { StartLink = new(left.ShapeId, Port.Right), EndLink = new(right.ShapeId, Port.Left),
            Width = 4, Color = ink, Route = LineRoute.Curve, Start = LineEnd.Dot, End = LineEnd.Square };
        List<Annotation> items = [left, line, right];
        Attachment.Refresh(items);
        Check(line.From.X == 120 && line.From.Y == 70 && line.To.X == 320 && line.To.Y == 210, "도형 접점");
        var expectedImage = Composer.Compose(background, items);
        var snapshot = items.ConvertAll(x => x.Clone());
        left.Offset(30, 10);
        right.B.Y += 40;
        Attachment.Refresh(items);
        Check(line.From.X == 150 && line.From.Y == 80 && line.To.Y == 230, "이동·크기 변경");
        Attachment.Refresh(snapshot);
        Check(Composer.Compose(background, snapshot).Bgra.SequenceEqual(expectedImage.Bgra), "실행 취소 스냅샷");
        var group = items.ConvertAll(x => ObjectScale.Apply(x, default, 2, g));
        Attachment.Refresh(group);
        Check(group[1] is ArrowAnnotation scaled && scaled.Width == 8 && scaled.DetailScale == 2 &&
            scaled.From.X == 300 && scaled.To.Y == 460, "그룹 확대");
        var copy = ObjectTransfer.Decode(ObjectTransfer.Encode(items));
        var copiedLine = (ArrowAnnotation)copy[1];
        copy[0].Offset(-20, 0);
        Attachment.Refresh(copy);
        Check(copiedLine.StartLink?.Shape != left.ShapeId && copiedLine.From.X == 130 && line.From.X == 150, "붙여넣기 분리");
        var elbow = (ArrowAnnotation)line.Clone();
        elbow.Route = LineRoute.Elbow;
        var before = (ArrowAnnotation)elbow.Clone();
        Check(elbow.Handles()[2].Equals(new PointF(235, 155)) && elbow.MovesAlongX(2) == true, "세로 구간 손잡이");
        elbow.Bends = elbow.DragBend(2, -45, 80);
        Check(elbow.Handles()[2].Equals(new PointF(190, 155)) && !elbow.HitTest(new(235, 155), 1, g) &&
            elbow.HitTest(new(190, 155), 1, g) && elbow.From.Equals(before.From) && elbow.To.Equals(before.To) &&
            elbow.StartLink == before.StartLink && elbow.EndLink == before.EndLink && before.Bends == null, "접점 고정·선분 이동");
        var outside = (ArrowAnnotation)elbow.Clone();
        outside.Bends = outside.DragBend(2, 200, 0);
        Check(Geo.Inside(outside.Bounds(g), new(390, 155)), "끝점 바깥으로 이동");
        var vertical = new ArrowAnnotation { From = new(15, 35), To = new(115, 105), Route = LineRoute.Elbow,
            StartLink = new(Guid.Empty, Port.Bottom), EndLink = new(Guid.Empty, Port.Top) };
        vertical.Bends = vertical.DragBend(2, 40, 15);
        Check(vertical.MovesAlongX(2) == false && vertical.Handles()[2].Equals(new PointF(65, 85)), "가로 구간 손잡이");
        vertical.To.X = vertical.From.X;
        vertical.Bends = null;
        Check(vertical.MovesAlongX(2) == true, "일직선 접점 손잡이 방향");
        vertical.Bends = vertical.DragBend(2, 20, 0);
        Check(vertical.Handles()[3].Equals(new PointF(35, 70)), "일직선 접점 우회");
        var corner = new ArrowAnnotation { From = new(10, 20), To = new(150, 90), Route = LineRoute.Elbow };
        corner.Bends = corner.DragBend(2, -30, 35);
        Check(corner.Path()[2].Equals(new PointF(120, 55)) && corner.Handles().Length == 4, "한 모서리 이동");
        var detour = new ArrowAnnotation { From = new(120, 20), To = new(10, 90), Route = LineRoute.Elbow,
            StartLink = new(Guid.Empty, Port.Right), EndLink = new(Guid.Empty, Port.Left) };
        for (int h = 2; h <= 4; h++)
        {
            var old = detour.Handles()[h];
            detour.Bends = detour.DragBend(h, 7, -3);
            var moved = detour.Handles()[h];
            Check(h == 3 ? moved.Y == old.Y - 3 : moved.X == old.X + 7, "우회 구간 개별 이동");
        }
        List<Annotation> adjusted = [left, elbow, right];
        var enlarged = adjusted.ConvertAll(x => ObjectScale.Apply(x, new(10, 20), 2, g));
        Attachment.Refresh(enlarged);
        Check(((ArrowAnnotation)enlarged[1]).Handles()[2].Equals(new PointF(370, 290)), "꺾임 그룹 확대");
        var pasted = ObjectTransfer.Decode(ObjectTransfer.Encode(adjusted));
        foreach (var item in pasted) item.Offset(15, 25);
        Attachment.Refresh(pasted);
        Check(pasted[1] is ArrowAnnotation movedLine && movedLine.Handles()[2].Equals(new PointF(205, 180)) &&
            movedLine.StartLink?.Shape == ((RectAnnotation)pasted[0]).ShapeId, "꺾임 복사 및 이동");
        var alone = (ArrowAnnotation)ObjectTransfer.Decode(ObjectTransfer.Encode([elbow]))[0];
        Check(alone.StartLink?.IsBound != true && alone.EndLink?.IsBound != true &&
            alone.Path().SequenceEqual(elbow.Path()), "선만 복사해도 경로 유지");
        copy.RemoveAt(0);
        Attachment.Refresh(copy);
        Check(copiedLine.StartLink?.IsBound != true && copiedLine.EndLink?.IsBound == true && copiedLine.From.X == 130, "도형 삭제");
        string id = HistoryStore.AddImage(background, null) ?? throw new Exception("연결선 기록 생성 실패");
        try
        {
            HistoryStore.UpdateImage(id, expectedImage, snapshot, null);
            var reopened = HistoryStore.LoadItems(HistoryStore.LoadAll().Single(e => e.Id == id));
            Attachment.Refresh(reopened);
            Check(Composer.Compose(background, reopened).Bgra.SequenceEqual(expectedImage.Bgra), "기록 합성");
            reopened[2].Offset(12, 14);
            Attachment.Refresh(reopened);
            Check(reopened[1] is ArrowAnnotation saved && saved.To.X == 332 && saved.To.Y == 224, "기록 재연결");
            var rendered = Composer.Compose(background, adjusted);
            HistoryStore.UpdateImage(id, rendered, adjusted, null);
            var restoredBend = HistoryStore.LoadItems(HistoryStore.LoadAll().Single(e => e.Id == id));
            Attachment.Refresh(restoredBend);
            Check(restoredBend[1] is ArrowAnnotation bent && bent.Path().SequenceEqual(elbow.Path()) &&
                Composer.Compose(background, restoredBend).Bgra.SequenceEqual(rendered.Bgra), "꺾임 기록 복원");
        }
        finally { HistoryStore.Delete(id); }
    }
}

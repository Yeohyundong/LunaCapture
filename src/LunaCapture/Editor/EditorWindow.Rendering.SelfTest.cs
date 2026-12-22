using LunaCapture.Graphics;
using LunaCapture.Interop;

namespace LunaCapture.Editor;

internal sealed unsafe partial class EditorWindow
{
    static void TestCanvasHistory()
    {
        // 실제 잘라내기/확장으로 만든 픽셀과 복원용 기록을 대조한다.
        var random = new Random(147);
        for (int run = 0; run < 8; run++)
        {
            var original = new PixelImage(32, 19);
            random.NextBytes(original.Bgra);
            var image = original;
            CanvasHistory? history = null;
            for (int i = 0; i < 40; i++)
            {
                if (i % 3 != 2)
                {
                    int left = random.Next(16), top = random.Next(16);
                    uint color = i % 5 == 0 ? 0u : (uint)random.NextInt64(1L << 32);
                    image = new CanvasSpec(false, image.Width + left + random.Next(16),
                        image.Height + top + random.Next(16), left, top, color).Build(image);
                    history = new(history, image.Width, image.Height, left, top, color);
                }
                else
                {
                    int x = random.Next(image.Width), y = random.Next(image.Height);
                    image = Composer.Crop(image, new(x, y, random.Next(x+1, image.Width+1), random.Next(y+1, image.Height+1)));
                    history = new(history, image.Width, image.Height, -x, -y, 0);
                }
                if (!history.Restore(original).Bgra.SequenceEqual(image.Bgra))
                    throw new InvalidOperationException($"여백 및 자르기 복원 불일치 {run}/{i}");
            }
        }
    }

    void TestRendering()
    {
        static void Check(bool ok, string step)
        {
            if (!ok) throw new InvalidOperationException("화면 갱신 검사 실패 " + step);
        }
        PixelImage Frame()
        {
            Paint();
            Gdi32.GdiFlush();
            return _back!.Crop(new(0,0,_clientW,_clientH));
        }
        void CompareView()
        {
            var first = Frame();
            Check(_scaledView != null, "축소 화면 보관");
            Check(first.Bgra.SequenceEqual(Frame().Bgra), "반복 표시");
            ResetWork();
            Check(first.Bgra.SequenceEqual(Frame().Bgra), "전부 다시 그린 화면과 비교");
            Check(Composite().Bgra.SequenceEqual(Composer.Compose(_base, _items).Bgra), "원본 크기 합성");
        }

        ApplyScale(1);
        OnResize(900, 475);
        SetTool(Tool.Objects);
        for (int i = 0; i < 24; i++)
        {
            var image = new PixelImage(960 + i%3, 540);
            Array.Fill(image.Bgra, (byte)255);
            image.Bgra[3] = (byte)(i%2 == 0 ? 100 : 255);
            image.Bgra[4] = (byte)i;
            var doc = new EditorDocument { Original = image, Save = (_,_,_,_) => { } };
            SwitchTo(doc);
            Check(_doc == doc && _undo.Count == 0 && _redo.Count == 0 && _canvasHistory == null &&
                _scaledView == null && _items.Count == 0 && !HasObjectSelection, "연속 전환");
        }

        foreach (bool transparent in new[] { false, true })
        {
            var image = new PixelImage(960, 540);
            Array.Fill(image.Bgra, (byte)(transparent ? 104 : 255));
            var doc = new EditorDocument { Original = image, Save = (_,_,_,_) => { } };
            SwitchTo(doc);
            var target = new RectAnnotation { A = new(170,80), B = new(250,180), Color = 0xFFFF5500, Width = 3 };
            var line = new ArrowAnnotation { From = Attachment.Position(target,Port.Right), To = new(560,103),
                StartLink = new(target.ShapeId,Port.Right), Width = 4, Color = 0xFF111111 };
            _items.AddRange([
                new RectAnnotation { A = new(80,40), B = new(400,300), Color = 0xFFBB2244, FillColor = 0x6633AAFF, Width = 3 },
                line, target,
                new RectAnnotation { A = new(190,100), B = new(290,170), Color = 0xFF227744, FillColor = 0x5588BBFF, Width = 4 }
            ]);
            RebuildCommitted();
            CompareView();
            SetObjectSelection([target]);
            _dragLast = new(200,150);
            _mode = DragMode.ObjectMove;
            _dragging = true;
            foreach (int dx in new[] { 13, 47, -31 })
            {
                DragObjects(new(200+dx,170), true);
                Check(_movePrefix == 1 && _scaledView == null && line.From.X == 250+dx, "연결선부터 갱신");
                Check(Composite().Bgra.SequenceEqual(Composer.Compose(image,_items).Bgra), "이동 중 합성 순서");
            }
            CancelMove(release:false);
            CompareView();
            ClearSelection();
            Commit(new MosaicAnnotation { A = new(120,120), B = new(200,195), Outside = true,
                Method = MaskMethod.Dim, DimStrength = 65 });
            CompareView();
            var masked = Frame();
            MaskPlacementSurface();
            Check(_scaledView == null && _maskPlacementReady, "가리기 위치 화면");
            Check(masked.Bgra.SequenceEqual(Frame().Bgra), "가리기 위치 화면 잔상 없음");
            SetObjectSelection([_items[2]]);
            _mode = DragMode.ObjectMove;
            _dragging = true;
            DragObjects(new(246,156), true);
            Check(_movePrefix == 0 && Composite().Bgra.SequenceEqual(Composer.Compose(image,_items).Bgra), "가리기 전체 합성");
            CancelMove(release:false);
            Undo();
            CompareView();
            Redo();
            CompareView();
            Undo();
        }
    }
}

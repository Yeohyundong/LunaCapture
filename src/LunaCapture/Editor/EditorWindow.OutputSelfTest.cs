using LunaCapture.Graphics;
using LunaCapture.Interop;
using LunaCapture.Services;

namespace LunaCapture.Editor;

internal sealed unsafe partial class EditorWindow
{
    // 실제 창의 입력·합성·문서 전환·완료를 검사하되 사용자 클립보드와 대화상자는 대역으로 격리한다.
    internal static void TestOutputs(string root)
    {
        if (string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("LUNA_SETTINGS_DIR")) ||
            string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("LUNA_HISTORY_DIR")))
            throw new InvalidOperationException("출력 검사는 격리된 설정·기록 경로가 필요합니다.");
        static void Check(bool ok, string test)
        {
            if (!ok) throw new InvalidOperationException("편집 출력 검사 실패 · " + test);
        }

        var s = AppSettings.Current;
        bool oldKeys = s.ShowToolbarShortcuts;
        var previous = (s.AutoSaveImage, s.AutoCopyImage, s.HistoryMax, s.ImageFolder);
        string dir = Directory.CreateDirectory(Path.Combine(root, "editor-" + Guid.NewGuid().ToString("N"))).FullName;
        var original = new PixelImage(240, 180);
        Array.Fill(original.Bgra, (byte)255);
        static RectAnnotation Box() => new() { A = new(12, 12), B = new(35, 35), Width = 4, Color = 0xFFFF0000 };
        var expected = Composer.Compose(original, [Box()]);
        var copies = new List<PixelImage>();
        byte[]? objects = null;
        uint sequence = 1;
        int confirms = 0, errors = 0;
        bool failCopy = false, discard = false;
        string? destination = null;
        string suggested = "";
        bool Copy(PixelImage img) { copies.Add(img); sequence++; return true; }
        var io = new EditorOutput
        {
            SetClipboard = (_, image, data) => { if (failCopy) return false; objects = data; return Copy(image); },
            Sequence = () => sequence,
            PickFile = (_, name) => { suggested = name; return destination; },
            Confirm = (_, _, _, _) => { confirms++; return discard; },
            Error = (_, _) => errors++
        };
        EditorDocument Doc(PhotoOutput photo, bool pending = false) => new()
        {
            Original = original, PendingCapture = pending, AutomaticPath = photo.SavedPath,
            Save = (image, source, items, skip) =>
            {
                var result = photo.Write(image, source, items, Copy, !ReferenceEquals(original, source), skip);
                if (result.RequiresAttention) throw new IOException(result.Status);
            }
        };
        EditorWindow? w = null;
        EditorWindow Start(PhotoOutput photo, bool pending = false)
        {
            w?.Destroy();
            io.Reset();
            copies.Clear();
            confirms = errors = 0;
            failCopy = discard = false;
            destination = null;
            w = new EditorWindow(Doc(photo, pending), "", () => { }, output: io);
            w.Commit(Box());
            w._marquee = new RectF(10, 10, 32, 32);
            return w;
        }
        try
        {
            s.ImageFolder = dir;
            s.ShowToolbarShortcuts = false;
            var barTest = Start(new PhotoOutput("toolbar.png"));
            barTest.OnResize(1180, 720);
            int plainHeight = barTest._toolbar.Height;
            barTest.OnKeyDown('P', false, false);
            Check(barTest._tool == Tool.Pen, "단축키 표시를 꺼도 펜 선택");
            barTest.OnKeyDown('R', false, false);
            s.ShowToolbarShortcuts = true;
            barTest.RefreshToolbar();
            Check(barTest._toolbar.Height > plainHeight, "편집 중 단축키 표시 켜기");
            var done = barTest._toolbar.Items.Single(i => i.Kind == ItemKind.Done).Bounds;
            foreach (var tool in Toolbar.Tools)
            {
                barTest.OnKeyDown(tool.Key[0], false, false);
                Check(barTest._tool == tool.Tool &&
                    barTest._toolbar.Items.Single(i => i.Kind == ItemKind.Done).Bounds.Equals(done),
                    $"도구 단축키와 완료 버튼 위치 {tool.Key}");
            }
            var pointer = barTest._toolbar.Items.Single(t => t.Kind == ItemKind.Tool && t.Key == "V").Bounds;
            barTest.OnMouseDown((pointer.Left + pointer.Right) / 2, pointer.Bottom - 5);
            Check(barTest._tool == Tool.Objects, "단축키 표시 부분 클릭");
            barTest._selected = barTest._items[0];
            barTest.Invalidate();
            Check(barTest._toolbar.ShapeControls, "선택한 도형의 속성");
            barTest.OnKeyDown('3', false, false);
            Check(barTest._items[0].Width == LineWidths[2] * barTest._scale, "굵기 단축키");
            barTest.OnKeyDown('Z', true, false);
            Check(barTest._items[0].Width == 4, "굵기 변경 취소");
            s.ShowToolbarShortcuts = false;
            barTest.RefreshToolbar();
            Check(barTest._toolbar.Height == plainHeight && barTest._items[0].Width == 4, "단축키 표시 끄기와 작업 유지");
            var b = Start(new PhotoOutput("shape-toolbar.png"));
            b.OnResize(1180, 720);
            b._marquee = null;
            b._selected = b._items[0];
            b.Invalidate();
            void ClickButton(ItemKind kind, int value = 0)
            {
                var bounds = b._toolbar.Items.Single(i => i.Kind == kind && (kind == ItemKind.Options || i.Value == value)).Bounds;
                b.OnMouseDown((bounds.Left + bounds.Right) / 2, (bounds.Top + bounds.Bottom) / 2);
            }
            void ClickCell(RectF cell)
            {
                var rect = b.StripRect();
                b.OnMouseDown(rect.Left + (int)((cell.X + cell.Width/2)*b._scale),
                    rect.Top + (int)((cell.Y + cell.Height/2)*b._scale));
            }
            foreach (int id in new[] { 3, 2, 1, 0 })
            {
                ClickButton(ItemKind.Options);
                ClickCell(ShapeCell(id));
                Check(b.ShapeTarget is { } shape && shape.Shape == ShapeKinds[id] &&
                    (shape.Tail != null) == (id == 3) && !b.HasStrip, $"도형 선택 {id}");
            }
            ClickButton(ItemKind.ShapeColor);
            Check(b.PaintOpen && b._paintInside == true, "채우기 메뉴");
            ClickCell(PaintCell(4));
            var fill = b.ShapeFill;
            var track = b.OpacityTrack(b.StripRect());
            int undoCount = b._undo.Count;
            Check(fill == Toolbar.Palette[4] && b.ShapeStroke == 0xFFFF0000, "채우기만 변경");
            foreach (bool apply in new[] { false, true })
            {
                b._opacityDrag = (track, true);
                b._opacityPercent = -1;
                b.TrackOpacity((track.Left + track.Right) / 2);
                Check(b.PreviewPaint().Fill == WithOpacity(fill, 50) && b.ShapeFill == fill, "불투명도 미리보기");
                b.EndOpacity(apply, releaseCapture: false);
                Check(b._undo.Count == undoCount + (apply ? 1 : 0) &&
                    b.ShapeFill == (apply ? WithOpacity(fill, 50) : fill), "불투명도 취소와 적용");
            }
            ClickButton(ItemKind.ShapeColor, 1);
            ClickCell(PaintCell(ClearPaint));
            Check(b.ShapeStroke >> 24 == 0 && b.ShapeFill == WithOpacity(fill, 50), "테두리만 제거");
            b.OnKeyDown(Win.VK_ESCAPE, false, false);
            Check(!b.HasStrip, "색상 메뉴 닫기");
            ClickButton(ItemKind.FontSize);
            b.OnChar('3'); b.OnChar('6'); b.OnChar('\r');
            Check(b.CurrentTextSize == 36 && b._toolbar.SizeDraft == null, "글자 크기 직접 입력");
            ClickButton(ItemKind.FontSize);
            b.OnChar('9'); b.OnKeyDown(Win.VK_ESCAPE, false, false);
            Check(b.CurrentTextSize == 36, "글자 크기 취소");
            ClickButton(ItemKind.FontSize);
            b.OnChar('1'); b.OnChar('4'); b.OnChar('5'); b.OnChar('\r');
            Check(b.CurrentTextSize == 36, "글자 크기 범위 검사");
            b.SetTool(Tool.Text);
            b.StartText(new PointF(25, 25));
            b.OnChar('x');
            ClickButton(ItemKind.FontSize);
            b.OnChar('4'); b.OnChar('2'); b.OnChar('\r');
            Check(b.Editing?.Text == "x" && b.CurrentTextSize == 42, "크기 입력 중 본문 유지");
            b.CommitText();

            for (int mask = 0; mask < 8; mask++)
            {
                s.AutoSaveImage = (mask & 1) != 0;
                s.AutoCopyImage = (mask & 2) != 0;
                s.HistoryMax = (mask & 4) != 0 ? 100 : 0;
                var photo = new PhotoOutput($"자동-{mask}.png");
                var editor = Start(photo);
                string before = editor.CompletionTip();
                Check(!before.Contains('·') && before.Contains("복사해요") == s.AutoCopyImage &&
                    before.Contains("기록") == s.KeepHistory && before.Contains("먼저 물어봐요") == s.ManualOnly,
                    $"편집 후 완료 안내 {mask}");
                editor.OnKeyDown('C', true, false);
                Check(copies.Count == 1 && copies[0].Width == 32 && copies[0].Height == 32 &&
                    copies[0].Bgra.Contains((byte)0) && !io.HasWholeResult, $"영역 합성 {mask}");
                bool persistent = s.AutoSaveImage || s.KeepHistory;
                string tip = editor.CompletionTip();
                Check(!tip.Contains('·') && tip.Contains("붙여넣을 수 있어요") && !tip.Contains("복사해요") &&
                    tip.Contains("파일") == s.AutoSaveImage && tip.Contains("기록") == s.KeepHistory &&
                    tip.Contains("먼저 물어봐요") == !persistent, $"직접 복사 후 완료 안내 {mask}");
                Check(editor.Close(true) == persistent && confirms == (persistent ? 0 : 1), $"완료 확인 {mask}");
                Check(copies.Count == 1 && File.Exists(photo.SavedPath) == s.AutoSaveImage &&
                    (photo.HistoryId != null) == s.KeepHistory, $"직접 복사 유지 {mask}");
                if (s.AutoSaveImage) Check(GdiPlus.LoadImage(photo.SavedPath!)!.Bgra.SequenceEqual(expected.Bgra), "전체 PNG");
                if (s.KeepHistory) Check(HistoryStore.LoadAll().Single(e => e.Id == photo.HistoryId).Items.Count == 1, "주석 보관");
                if (!persistent)
                {
                    Check(editor.Handle != 0 && editor._undo.Count == 1, "계속 편집");
                    editor.OnKeyDown('C', true, true);
                    Check(copies.Last().Bgra.SequenceEqual(expected.Bgra) && editor.Close() && copies.Count == 2, "전체 복사 후 완료");
                }
            }

            s.AutoSaveImage = false; s.AutoCopyImage = true; s.HistoryMax = 0;
            var e = Start(new());
            e._marquee = null;
            e.SetObjectSelection(e._items);
            e.OnToolbarClick(new ToolbarItem { Kind = ItemKind.Copy });
            Check(objects != null && ObjectTransfer.Decode(objects).Count == 1 && !e.Close(), "객체 복사와 전체 구분");
            sequence++;
            Check(!e.CompletionTip().Contains("붙여넣을 수 있어요"), "다른 복사 후 객체 붙여넣기 안내 생략");
            e.OnKeyDown('C', true, true);
            Check(objects == null && copies.Last().Bgra.SequenceEqual(expected.Bgra) && e.HasObjectSelection, "객체 선택 중 전체 복사");
            e.Commit(Box());
            Check(e.CompletionTip().Contains("복사해요") && e.Close() && copies.Count == 3, "추가 편집 후 자동 복사 재개");

            e = Start(new());
            e.SwitchTo(Doc(new()));
            Check(e.CompletionTip() == "편집 창 닫기 (Enter)", "수정하지 않은 문서에서 자동 복사 안내 생략");

            e = Start(new());
            failCopy = true;
            e.OnKeyDown('C', true, false);
            Check(!io.Copied && e.Close() && copies.Single().Width == 240, "직접 복사 실패 시 정상 자동 출력");

            s.AutoCopyImage = false;
            e = Start(new(), true);
            e.OnKeyDown('S', true, false);
            Check(!io.HasWholeResult && !io.Partial, "저장 취소");
            destination = Path.Combine(dir, "부분.png");
            e.OnToolbarClick(new ToolbarItem { Kind = ItemKind.SaveAs });
            Check(suggested.EndsWith("_영역.png") && GdiPlus.LoadImage(destination)!.Width == 32 && !e.Close(), "부분 저장 후 보호");
            var first = e._doc;
            var second = Doc(new(), true);
            e.SwitchTo(second);
            Check(e._doc == first && e._items.Count == 1 && e._undo.Count == 1, "전환 취소 시 문서 유지");
            destination = Path.Combine(dir, "전체.png");
            e.OnKeyDown('S', true, true);
            Check(GdiPlus.LoadImage(destination)!.Bgra.SequenceEqual(expected.Bgra) && io.HasWholeResult, "영역 선택 중 전체 저장");
            e.CopyRegion();
            Check(io.HasWholeResult, "전체 파일 저장 후 부분 복사");
            e.SwitchTo(second);
            Check(e._doc == second && !io.HasWholeResult && !io.Copied && !e.Close(), "문서마다 내보내기 상태 분리");
            e.OnKeyDown('C', true, false);
            sequence++;
            Check(!e.CompletionTip().Contains("붙여넣을 수 있어요") && !e.Close(), "다른 복사로 사라진 유일한 전체 결과");
            discard = true;
            Check(e.Close(), "명시적 버리기");

            e = Start(new(), true);
            destination = Path.Combine(dir, "덮어쓰기.png");
            e.OnKeyDown('S', true, true);
            Check(io.HasWholeResult, "전체 수동 저장");
            e.SaveRegion();
            Check(!io.HasWholeResult && !e.Close(), "전체 파일을 영역으로 덮어쓴 뒤 닫기 보호");

            e = Start(new());
            e.OnKeyDown('C', true, true);
            e.Undo();
            e.Redo();
            Check(!io.Copied && !e.Close(), "실행 취소 및 다시 실행 후 보호");
            e._marquee = new RectF(0, 0, original.Width, original.Height);
            e.CopyRegion();
            Check(io.HasWholeResult && e.Close(), "전체 영역 복사");

            s.AutoSaveImage = true;
            string existing = Path.Combine(dir, "previous.png");
            PngEncoder.Save(original, existing);
            e = Start(new(savedPath: existing));
            destination = existing;
            e.SaveRegion();
            Check(errors == 1 && GdiPlus.LoadImage(existing)!.Bgra.SequenceEqual(original.Bgra), "전체 파일을 부분 저장에서 보호");
            using (File.OpenRead(existing))
            {
                e.OnKeyDown('S', true, true);
                Check(errors == 2 && !io.HasWholeResult, "잠긴 저장 파일");
                e.SwitchTo(second);
                Check(errors == 3 && e._doc != second && !e.Close(true) && e._undo.Count == 1, "자동 저장 실패 시 전환·닫기 차단");
            }
            Check(GdiPlus.LoadImage(existing)!.Bgra.SequenceEqual(original.Bgra) && e.Close() &&
                GdiPlus.LoadImage(existing)!.Bgra.SequenceEqual(expected.Bgra), "기존 파일 보존 후 재시도");

            var collision = new PhotoOutput("previous.png").Write(original, original, [], Copy);
            Check(collision.Path != existing && File.Exists(collision.Path) &&
                GdiPlus.LoadImage(existing)!.Bgra.SequenceEqual(expected.Bgra), "같은 이름 새 캡처");
            TestWriteRecovery(dir, original, expected);
        }
        finally
        {
            w?.Destroy();
            s.ShowToolbarShortcuts = oldKeys;
            (s.AutoSaveImage, s.AutoCopyImage, s.HistoryMax, s.ImageFolder) = previous;
        }
    }

    static void TestWriteRecovery(string dir, PixelImage original, PixelImage edited)
    {
        string path = Path.Combine(dir, "safe.png");
        PngEncoder.Save(original, path);
        var bytes = File.ReadAllBytes(path);
        try
        {
            using var batch = new FileWriteBatch();
            batch.Stage(path, stream => { stream.WriteByte(42); throw new IOException("저장 도중 오류 모의"); });
            throw new Exception("쓰기 실패 감지 누락");
        }
        catch (IOException) { }
        if (!bytes.SequenceEqual(File.ReadAllBytes(path))) throw new Exception("기존 PNG 손상");

        AppSettings.Current.HistoryMax = 100;
        var id = HistoryStore.AddImage(original, null) ?? throw new Exception("기록 생성 실패");
        var json = Path.Combine(HistoryStore.Dir, id + ".json");
        string[] files = [json, HistoryStore.Thumb(id), Path.Combine(HistoryStore.Dir, id + ".orig.png")];
        var before = files.Select(File.ReadAllBytes).ToArray();
        using (File.OpenRead(json))
            if (HistoryStore.UpdateImage(id, edited, [], null, edited)) throw new Exception("잠긴 기록을 교체함");
        if (files.Where((f, i) => !File.ReadAllBytes(f).SequenceEqual(before[i])).Any() ||
            new[] { dir, HistoryStore.Dir }.Any(d => Directory.EnumerateFiles(d, ".luna-*").Any()))
            throw new Exception("기록 복구 또는 임시 파일 정리 실패");
    }
}

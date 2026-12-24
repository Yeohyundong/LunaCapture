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
            TestPinAndResize(dir);
            TestPhotoTools(dir);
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
            Start(new PhotoOutput("styles.png")).TestStyles();
            Check(copies.Count == 0 && objects == null && sequence == 1, "서식 복사 중 클립보드 유지");
            TestCanvasHistory();
            var rendering = Start(new PhotoOutput("rendering.png"));
            rendering._undo.Clear();
            rendering.TestRendering();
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

            CanvasDialog.TestCanvas();
            var tinted = new CanvasSpec(false, 256, 200, 8, 10, 0x806248C2).Build(original);
            string tintedPath = Path.Combine(dir, "캔버스-반투명.png");
            PngEncoder.Save(tinted, tintedPath);
            var reopened = GdiPlus.LoadImage(tintedPath)!;
            Check(BitConverter.ToUInt32(reopened.Bgra) == 0x806248C2 &&
                reopened.Bgra[10*reopened.Stride+8*4+3] == 255, "반투명 여백 PNG 저장과 원본 보존");
            s.AutoSaveImage = true; s.AutoCopyImage = false; s.HistoryMax = 100;
            var expandedPhoto = new PhotoOutput("canvas.png");
            var canvas = Start(expandedPhoto);
            canvas.OnResize(1180,720);
            canvas.TestExpansion();
            canvas.OnKeyDown('C',true,false);
            Check(copies.Single().Width == 300 && copies[0].Bgra[3] == 0 && canvas.Close(), "투명 여백 복사");
            var entry = HistoryStore.LoadAll().Single(i => i.Id == expandedPhoto.HistoryId);
            var restored = HistoryStore.LoadOriginal(entry.Id)!;
            var layers = HistoryStore.LoadItems(entry);
            Check(restored.Width == 300 && restored.Height == 240 && layers.Count == 2 &&
                ((ArrowAnnotation)layers[1]).StartLink?.Shape == ((RectAnnotation)layers[0]).ShapeId &&
                GdiPlus.LoadImage(expandedPhoto.SavedPath!)!.Bgra[3] == 0, "여백과 주석 기록 및 PNG 저장");
            var old = Start(new());
            var empty = new EditorDocument
            {
                Original = new CanvasSpec(true,320,200,0,0,0).Build(null),
                BlankCanvas = true, Save = (_,_,_,_) => throw new Exception("빈 화면 자동 저장")
            };
            s.AutoSaveImage = false; s.HistoryMax = 0;
            old.SwitchTo(empty);
            Check(old._doc != empty && old._items.Count == 1, "새 캔버스 전환 취소");
            discard = true;
            old.SwitchTo(empty);
            Check(old._doc == empty && old._base.HasTransparency() && !old.HasEdits && old._items.Count == 0, "새 캔버스 전환");
            old.InsertImages([original]);
            Check(old.HasEdits && old._items.Single() is ImageAnnotation, "빈 캔버스에 그림 삽입");
            old.Undo();
            s.AutoSaveImage = true;
            Check(!old.HasEdits && old.Close(), "수정하지 않은 빈 캔버스는 자동 저장 생략");

            // 기록 목록에서 다른 이미지로 바꿔도 자르기 전 원본과 수정본이 따로 남는다.
            s.HistoryMax = 100;
            var source = new PhotoOutput("list.png");
            source.Write(original, original, [], Copy);
            string sourceId = source.HistoryId!;
            EditorDocument listed = null!;
            listed = new()
            {
                Original = original, HistoryId = sourceId,
                Save = (image, changed, items, skip) =>
                {
                    var result = source.Write(image, changed, items, Copy, !ReferenceEquals(original, changed), skip, original);
                    if (!result.Recorded) throw new IOException(result.Status);
                    listed.HistoryId = source.HistoryId;
                }
            };
            w?.Destroy();
            var list = w = new EditorWindow(listed, "", () => { }, _ => null, output: io);
            list.OnResize(1180, 720);
            list.Commit(Box());
            list._marquee = new RectF(10, 10, 100, 80);
            list.CropToRegion();
            var nextDoc = Doc(new());
            Check(list.SwitchTo(nextDoc) && list._doc == nextDoc && listed.HistoryId != sourceId, "자른 뒤 이미지 전환");
            var versions = HistoryStore.LoadAll();
            Check(versions.Single(i => i.Id == sourceId) is { EditedFrom: null, Width: 240, Items.Count: 0 } &&
                versions.Single(i => i.Id == listed.HistoryId) is { Width: 100, Height: 80, Items.Count: 1 } edited && edited.EditedFrom == sourceId &&
                HistoryStore.LoadOriginal(sourceId)!.Bgra.SequenceEqual(original.Bgra) &&
                list._panel!.EntryAt(0)?.Id == listed.HistoryId, "목록의 원본과 수정본");

            var lineEditor = Start(new PhotoOutput("line.png"));
            lineEditor.OnResize(1180, 720);
            lineEditor._marquee = null;
            lineEditor.TestLineAngles();

            var penEditor = Start(new PhotoOutput("pen.png"));
            penEditor.OnResize(1180, 720);
            penEditor._marquee = null;
            penEditor.TestStraightPen();

            var selection = Start(new PhotoOutput("selection.png"));
            selection.OnResize(1180, 720);
            selection._marquee = null;
            selection.TestCtrlSelection();
            Check(copies.Count == 0, "Ctrl+클릭과 끌기 시 클립보드 보존");

            var arrange = Start(new PhotoOutput("arrange.png"));
            arrange.OnResize(1180, 720);
            arrange._marquee = null;
            arrange.TestArrangement();
            Check(copies.Count == 0, "객체 복제 시 클립보드 보존");

            for (int mask = 0; mask < 8; mask++)
            {
                s.AutoSaveImage = (mask & 1) != 0;
                s.AutoCopyImage = (mask & 2) != 0;
                s.HistoryMax = (mask & 4) != 0 ? 100 : 0;
                // 이어 붙인 직후 아무것도 그리지 않고 완료해도 독립된 새 문서로 처리한다.
                var joined = new PhotoOutput($"이어붙이기-{mask}.png");
                var incoming = Doc(joined,pending:true);
                var win = Start(new());
                var saved = win._doc;
                discard = false;
                if (mask == 0)
                    Check(!win.OpenJoined(incoming,() => true) && win._doc == saved && win.HasEdits,
                        "이어 붙이기 전환 취소");
                discard = true;
                Check(!win.OpenJoined(incoming,() => false) && win._doc == saved,"기록 변경 시 전환 중단");
                Check(win.OpenJoined(incoming,() => true) && win._doc == incoming &&
                    !win.HasEdits && win._items.Count == 0,"이어 붙이기 전환");
                copies.Clear();
                discard = false;
                Check(win.Close() == (mask != 0) && copies.Count == (s.AutoCopyImage ? 1 : 0) &&
                    File.Exists(joined.SavedPath) == s.AutoSaveImage && (joined.HistoryId != null) == s.KeepHistory,
                    $"이어 붙이기 완료 {mask}");
                if (mask == 0) { discard = true; Check(win.Close(),"이어 붙이기 버리기"); }

                var resized = new PhotoOutput($"크기-{mask}.png");
                var changed = Start(resized);
                changed.ResizeImage(new CanvasSpec(false,120,90,0,0,0) { Resize=true });
                Check(changed.Close() == (mask != 0) && copies.Count == (s.AutoCopyImage ? 1 : 0) &&
                    File.Exists(resized.SavedPath) == s.AutoSaveImage && (resized.HistoryId != null) == s.KeepHistory,
                    $"크기 변경 후 완료 {mask}");
                if (s.AutoCopyImage) Check(copies[0].Width == 120 && copies[0].Height == 90,"변경된 크기로 복사");
                if (s.AutoSaveImage) Check(GdiPlus.LoadImage(resized.SavedPath!) is { Width:120,Height:90 },"변경된 크기로 저장");
                if (s.KeepHistory)
                {
                    var record = HistoryStore.LoadAll().Single(x => x.Id == resized.HistoryId);
                    Check(HistoryStore.LoadOriginal(record.Id) is { Width:120,Height:90 } &&
                        HistoryStore.LoadItems(record).Single() is RectAnnotation { A.X:6, A.Y:6, Width:2 },"변경된 크기와 객체 복원");
                }
                if (mask == 0) { discard = true; Check(changed.Close(),"변경한 크기 버리기"); }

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
            Services.ImageSaveSelfTest.Run(dir, expected);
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

    void TestLineAngles()
    {
        static void Check(bool ok, string reason)
        {
            if (!ok) throw new InvalidOperationException("선 각도 검사 실패 " + reason);
        }
        void Mouse(uint message, int x, int y, bool shift = true)
        {
            int sx = _imgX + (int)(x * _zoom), sy = _imgY + (int)(y * _zoom);
            WndProc(message, shift ? MouseShift : 0, (sy << 16) | (sx & 0xffff));
        }
        var anchor = new PointF(100, 80);
        int? step = null;
        for (int i = 0; i < 24; i++)
        {
            double radians = i * Math.PI / 12;
            var pointer = new PointF(100 + (float)Math.Cos(radians + 0.04) * 80, 80 + (float)Math.Sin(radians + 0.04) * 80);
            var end = SnapLine(anchor, pointer, ref step);
            Check((step + 24) % 24 == i &&
                Math.Abs((end.Y - 80)*Math.Cos(radians) - (end.X - 100)*Math.Sin(radians)) < 0.0001, $"방향 {i}");
        }
        step = 0;
        Check(SnapLine(anchor, new(200, 94), ref step).Y == 80 && step == 0, "경계 떨림 방지");
        SnapLine(anchor, new(200, 97), ref step);
        Check(step == 1, "다음 각도 전환");
        Check(SnapLine(anchor, anchor, ref step).Equals(anchor) && step == null, "시작점 복귀");
        foreach (float zoom in new[] { 0.5f, 1f, 2f })
        {
            _zoom = zoom;
            PointF At(double degrees)
            {
                var (sin, cos) = Math.SinCos(degrees * Math.PI / 180);
                float radius = 1000 * _scale / zoom;
                return new(anchor.X + (float)cos * radius, anchor.Y + (float)sin * radius);
            }
            step = 0;
            SnapLine(anchor, At(7.55), ref step);
            Check(step == 0, "긴 선 경계에서 작은 떨림 무시");
            SnapLine(anchor, At(7.6), ref step);
            Check(step == 1, "긴 선 각도 전환 지연 제한");
            SnapLine(anchor, At(7.45), ref step);
            Check(step == 1, "긴 선 반대 방향 떨림 무시");
            SnapLine(anchor, At(7.4), ref step);
            Check(step == 0, "긴 선 수평 복귀");
            foreach (double angle in new[] { 10.0, 15, 21, 30, 44, 81, 132, -35 })
            {
                var end = SnapLine(anchor, At(angle), ref step);
                double length = double.Hypot(end.X - anchor.X, end.Y - anchor.Y) * zoom / _scale;
                Check(Math.Abs(length - 1000) < 0.001, "대각선 회전 시 길이 유지");
            }
            step = 12;
            var reverse = At(-179);
            Check(SnapLine(anchor, reverse, ref step).Equals(new PointF(reverse.X, anchor.Y)), "왼쪽 수평선 끝점 유지");
        }

        var settings = AppSettings.Current;
        int previousRoute = settings.LineRoute;
        try
        {
            settings.LineRoute = (int)LineRoute.Straight;
            foreach (float zoom in new[] { 0.5f, 1f, 2f })
            {
                _tool = Tool.Arrow;
                _zoom = zoom;
                int before = _undo.Count;
                Mouse(Win.WM_LBUTTONDOWN, 60, 60, false);
                Mouse(Win.WM_MOUSEMOVE, 180, 70, false);
                var active = (ArrowAnnotation)_active!;
                WndProc(Win.WM_KEYDOWN, Win.VK_SHIFT, 0);
                Check(active.To.Y == 60 && _angleStep == 0, "정지 중 Shift 누르기");
                WndProc(0x0101, Win.VK_SHIFT, 0);
                Check(active.To.Y == 70 && _angleStep == null, "정지 중 Shift 놓기");
                Mouse(Win.WM_LBUTTONUP, 180, 70);
                Check(_items.Count == 2 && _undo.Count == before + 1 && active.To.Y == 60 && _angleStep == null, "가로선 확정");
                _tool = Tool.Objects;
                SetObjectSelection([active]);
                Mouse(Win.WM_LBUTTONDOWN, 180, 60);
                Mouse(Win.WM_MOUSEMOVE, 68, 150);
                Mouse(Win.WM_LBUTTONUP, 68, 150);
                Check(active.From.X == 60 && active.To.X == 60 && active.To.Y == 150, "끝점 세로 맞춤");
                Mouse(Win.WM_LBUTTONDOWN, 60, 60);
                Mouse(Win.WM_LBUTTONUP, 190, 144);
                Check(active.From.Y == 150 && active.To.Y == 150 && active.To.X == 60, "시작점 가로 맞춤");
                Undo(); Undo(); Undo();
                Check(_items.Count == 1 && _undo.Count == before, "그리기와 끝점 이동 되돌리기");
            }
            _tool = Tool.Arrow;
            _zoom = 1;
            var box = (RectAnnotation)_items[0];
            Mouse(Win.WM_LBUTTONDOWN, 180, 30);
            Mouse(Win.WM_MOUSEMOVE, 35, 24);
            Check(_active is ArrowAnnotation { To.Y: 30, EndLink: null }, "각도에서 벗어난 접점 무시");
            Mouse(Win.WM_LBUTTONUP, 35, 24, false);
            Check(((ArrowAnnotation)_items[1]).EndLink?.Shape == box.ShapeId, "Shift 해제 후 접점 연결");
            Undo();
            Mouse(Win.WM_LBUTTONDOWN, 35, 24);
            Mouse(Win.WM_LBUTTONUP, 180, 28);
            var line = (ArrowAnnotation)_items[1];
            Check(line.StartLink?.IsBound == true && line.From.Y == line.To.Y, "접점에서 직선 시작");
            var restored = (ArrowAnnotation)ObjectTransfer.Decode(ObjectTransfer.Encode([line]))[0];
            Check(restored.From.Equals(line.From) && restored.To.Equals(line.To), "보정 좌표 복원");
            Undo();
            foreach (var route in new[] { LineRoute.Elbow, LineRoute.Curve })
            {
                settings.LineRoute = (int)route;
                Mouse(Win.WM_LBUTTONDOWN, 60, 60);
                Mouse(Win.WM_LBUTTONUP, 180, 70);
                Check(((ArrowAnnotation)_items[1]).To.Y == 70 && _angleStep == null, "꺾인선과 곡선 유지");
                Undo();
            }
        }
        finally { settings.LineRoute = previousRoute; }
    }

    void TestStraightPen()
    {
        static void Check(bool ok, string reason)
        {
            if (!ok) throw new InvalidOperationException("펜 직선 검사 실패 " + reason);
        }
        void Mouse(uint message, int x, int y, bool shift = true)
        {
            int sx = _imgX + (int)(x * _zoom), sy = _imgY + (int)(y * _zoom);
            WndProc(message, shift ? MouseShift : 0, (sy << 16) | (sx & 0xffff));
        }
        foreach (var tool in new[] { Tool.Pen, Tool.Highlighter })
        foreach (float zoom in new[] { 0.5f, 1f, 2f })
        {
            SetTool(tool);
            _zoom = zoom;
            int before = _undo.Count;
            Mouse(Win.WM_LBUTTONDOWN, 12, 12); // 기존 사각형 위에서도 새 선으로 시작한다.
            Mouse(Win.WM_MOUSEMOVE, 12, 14);
            Mouse(Win.WM_MOUSEMOVE, 76, 18);
            Mouse(Win.WM_MOUSEMOVE, 40, 92);
            Mouse(Win.WM_LBUTTONUP, 120, 36, false);
            Check(_items.Count == 2 && _undo.Count == before + 1 && ((RectAnnotation)_items[0]).A.X == 12,
                "기존 도형 보존과 실행 취소 단위");
            var pen = (PenAnnotation)_items[1];
            Check(pen.Points is [{ X: 12, Y: 12 }, { X: 120, Y: 12 }] && pen.Highlighter == (tool == Tool.Highlighter),
                "가로 방향 유지와 끝점 갱신");
            var restored = (PenAnnotation)ObjectTransfer.Decode(ObjectTransfer.Encode([pen]))[0];
            Check(restored.Points.SequenceEqual(pen.Points) && restored.Color == pen.Color &&
                restored.Width == pen.Width && restored.Highlighter == pen.Highlighter, "펜과 형광펜 속성 복원");
            Undo(); Redo();
            Check(((PenAnnotation)_items[1]).Points.SequenceEqual(pen.Points), "다시 실행");
            Undo();
            Mouse(Win.WM_LBUTTONDOWN, 148, 130);
            Mouse(Win.WM_MOUSEMOVE, 152, 84);
            Mouse(Win.WM_LBUTTONUP, 110, 30);
            Check(((PenAnnotation)_items[1]).Points is [{ X: 148, Y: 130 }, { X: 148, Y: 30 }], "위로 긋기");
            Undo();
            Mouse(Win.WM_LBUTTONDOWN, 160, 50);
            Mouse(Win.WM_LBUTTONUP, 164, 88);
            Check(((PenAnnotation)_items[1]).Points is [{ X: 160, Y: 50 }, { X: 160, Y: 88 }], "빠르게 아래로 긋기");
            Undo();
            Mouse(Win.WM_LBUTTONDOWN, 184, 100, false);
            Mouse(Win.WM_MOUSEMOVE, 152, 94, false);
            Mouse(Win.WM_MOUSEMOVE, 110, 100);
            Mouse(Win.WM_MOUSEMOVE, 80, 102);
            Mouse(Win.WM_MOUSEMOVE, 80, 102, false);
            Mouse(Win.WM_LBUTTONUP, 68, 108, false);
            Check(((PenAnnotation)_items[1]).Points is [{ X: 184, Y: 100 }, { X: 152, Y: 94 },
                { X: 80, Y: 94 }, { X: 68, Y: 108 }], "자유선과 직선 전환");
            Undo();
            Mouse(Win.WM_LBUTTONDOWN, 80, 60);
            Mouse(Win.WM_MOUSEMOVE, 126, 72);
            Mouse(Win.WM_MOUSEMOVE, 126, 72, false);
            Mouse(Win.WM_LBUTTONUP, 126, 72, false);
            Check(((PenAnnotation)_items[1]).Points is [{ X: 80, Y: 60 }, { X: 126, Y: 60 }], "Shift를 먼저 놓아도 끝점 유지");
            Undo();
            Mouse(Win.WM_LBUTTONDOWN, 80, 60);
            Mouse(Win.WM_MOUSEMOVE, 86, 112);
            Mouse(Win.WM_LBUTTONUP, 84, 60);
            Check(_items.Count == 1 && _undo.Count == before, "시작점으로 돌아오면 무시");
            Mouse(Win.WM_LBUTTONDOWN, 80, 60);
            Mouse(Win.WM_MOUSEMOVE, 100, 66);
            OnKeyDown(Win.VK_ESCAPE, false, true);
            Check(!_dragging && _active == null && _items.Count == 1 && _undo.Count == before, "그리기 취소");
        }
    }

    void TestCtrlSelection()
    {
        static void Check(bool ok, string reason)
        {
            if (!ok) throw new InvalidOperationException("Ctrl 선택 검사 실패 " + reason);
        }
        void Mouse(uint message, int x, int y, int keys = MouseCtrl)
        {
            int sx = _imgX + (int)(x * _zoom), sy = _imgY + (int)(y * _zoom);
            WndProc(message, keys, (sy << 16) | (sx & 0xffff));
        }
        void Click(int x, int y, int keys = MouseCtrl)
        {
            Mouse(Win.WM_LBUTTONDOWN, x, y, keys);
            Mouse(Win.WM_LBUTTONUP, x, y, keys);
        }
        bool Chosen(params int[] indices) => SelectedObjects().SequenceEqual(indices.Select(i => _items[i]));
        SetTool(Tool.Objects);
        _items.Add(new RectAnnotation { A = new(76, 60), B = new(116, 100), Width = 3, Color = 0xFFFF0000 });
        _items.Add(new RectAnnotation { A = new(150, 120), B = new(190, 160), FillColor = 0xFF0055FF });
        int before = _undo.Count;
        Click(12, 24, 0);
        Click(170, 140);
        Check(Chosen(0, 2) && _toolbar.SelectionCount == 2, "일반 클릭에 Ctrl로 추가");
        Mouse(Win.WM_LBUTTONDOWN, 96, 80);
        Mouse(Win.WM_LBUTTONUP, 98, 80, 0);
        Check(Chosen(0, 1, 2), "빈 도형 안쪽 클릭, 미세 이동과 Ctrl 먼저 놓기");
        Click(96, 80);
        Check(Chosen(0, 2), "중간 도형만 해제");
        Click(170, 140);
        Check(Chosen(0) && _selected == _items[0], "단일 선택으로 복귀");
        Click(23, 23);
        Check(!HasObjectSelection, "마지막 선택 해제");
        Click(96, 80);
        Click(170, 140, MouseShift);
        Check(Chosen(1, 2), "Ctrl과 Shift 선택 혼용");
        Click(220, 104);
        Check(Chosen(1, 2), "Ctrl로 빈 곳 클릭");
        Mouse(Win.WM_LBUTTONDOWN, 12, 24);
        OnKeyDown(Win.VK_ESCAPE, true, false);
        Mouse(Win.WM_LBUTTONUP, 12, 24);
        Check(Chosen(1, 2) && _items.Count == 3 && _undo.Count == before, "선택 취소와 편집 내역 유지");
        Mouse(Win.WM_LBUTTONDOWN, 170, 140);
        Mouse(Win.WM_LBUTTONUP, 192, 114);
        Check(Chosen(3, 4) && _items.Count == 5 && _undo.Count == before + 1, "Ctrl로 선택한 묶음 복제");
        Undo();
        Click(96, 80);
        Click(170, 140);
        Mouse(Win.WM_LBUTTONDOWN, 12, 24);
        Mouse(Win.WM_LBUTTONUP, 40, 50);
        Check(Chosen(3) && _items.Count == 4 && _undo.Count == before + 1, "선택 밖 객체만 끌어 복제");
        Undo();
        Click(96, 80);
        Click(170, 140);
        Mouse(Win.WM_LBUTTONDOWN, 170, 140, 0);
        Mouse(Win.WM_LBUTTONUP, 190, 140, 0);
        Check(Chosen(1, 2) && _items.Count == 3 && ((RectAnnotation)_items[1]).A.X == 96 &&
            ((RectAnnotation)_items[2]).A.X == 170, "선택 묶음 일반 이동");
        ArrangeObjects(Arrangement.Top);
        Check(((RectAnnotation)_items[2]).A.Y == 60 && ((RectAnnotation)_items[0]).A.Y == 12, "선택한 도형만 정렬");
        Click(180, 80, 0);
        Check(Chosen(2), "일반 클릭으로 하나만 선택");
        Mouse(Win.WM_LBUTTONDOWN, 4, 4);
        Mouse(Win.WM_MOUSEMOVE, 48, 48);
        Mouse(Win.WM_LBUTTONUP, 48, 48);
        Check(Chosen(0, 2), "Ctrl로 빈 곳에서 감싸서 추가");
        Mouse(Win.WM_LBUTTONDOWN, 180, 80);
        User32.ReleaseCapture();
        Mouse(Win.WM_LBUTTONUP, 180, 80);
        Check(Chosen(0, 2) && !_copyDrag && !_dragging, "마우스 캡처 해제 시 선택 보존");
    }

    void TestArrangement()
    {
        static void Check(bool ok, string reason)
        {
            if (!ok) throw new InvalidOperationException("객체 편집 검사 실패 " + reason);
        }
        _tool = Tool.Objects;
        RectAnnotation BoxAt(int i) => (RectAnnotation)_items[i];
        var first = BoxAt(0);
        var second = new RectAnnotation { A = new(80, 52), B = new(120, 92), Color = first.Color, Width = 3 };
        var last = new RectAnnotation { A = new(180, 125), B = new(210, 145), Color = first.Color, Width = 3 };
        var arrow = new ArrowAnnotation
        {
            StartLink = new(first.ShapeId, Port.Right), EndLink = new(second.ShapeId, Port.Left),
            From = Attachment.Position(first, Port.Right), To = Attachment.Position(second, Port.Left),
            Color = first.Color, Width = 2
        };
        _items.AddRange([second, last, arrow]);
        SetObjectSelection(_items);
        int before = _undo.Count;
        OnKeyDown('D', true, false);
        var copyLine = (ArrowAnnotation)_items[7];
        Check(_items.Count == 8 && SelectedObjects().Count == 4 && _undo.Count == before + 1 &&
            BoxAt(4).ShapeId != first.ShapeId && BoxAt(4).A.X == first.A.X + 12 &&
            copyLine.StartLink?.Shape == BoxAt(4).ShapeId && copyLine.EndLink?.Shape == BoxAt(5).ShapeId &&
            copyLine.From.X == arrow.From.X + 12, "복제 순서와 연결");
        var roundtrip = ObjectTransfer.Decode(ObjectTransfer.Encode(SelectedObjects()));
        Check(((ArrowAnnotation)roundtrip[3]).EndLink?.Shape == ((RectAnnotation)roundtrip[1]).ShapeId, "복제본 직렬화");
        Undo();
        Check(_items.Count == 4 && _undo.Count == before, "복제 취소");
        Redo();
        Check(_items.Count == 8, "복제 다시 실행");
        Undo();
        SetObjectSelection(_items);
        void Arrange(Arrangement a)
        {
            var rect = _toolbar.Items.Single(t => t.Kind == ItemKind.Arrange && t.Value == (int)a).Bounds;
            OnMouseDown(rect.Left + rect.Width / 2, rect.Top + rect.Height / 2);
        }
        Arrange(Arrangement.Top);
        Check(BoxAt(0).A.Y == 12 && BoxAt(1).A.Y == 12 && BoxAt(2).A.Y == 12 &&
            ((ArrowAnnotation)_items[3]).To.Y == 32 && _undo.Count == before + 1, "위 정렬과 연결 유지");
        Arrange(Arrangement.Top);
        Check(_undo.Count == before + 1, "같은 위치는 실행 취소 생략");
        Arrange(Arrangement.SpaceX);
        Check(BoxAt(0).A.X == 12 && BoxAt(2).A.X == 180 &&
            BoxAt(1).A.X - BoxAt(0).B.X == BoxAt(2).A.X - BoxAt(1).B.X, "너비가 다른 도형의 간격");
        Undo(); Undo();
        SetObjectSelection(_items);
        Arrange(Arrangement.SpaceY);
        Check(BoxAt(1).A.Y - BoxAt(0).B.Y == BoxAt(2).A.Y - BoxAt(1).B.Y, "세로 간격");
        Undo();
        SetObjectSelection(_items);
        foreach (float zoom in new[] { 0.25f, 1f, 4f })
        {
            _zoom = zoom;
            before = _undo.Count;
            OnKeyDown(0x27, false, false);
            OnKeyDown(0x27, false, false, repeat: true);
            OnKeyDown(0x28, false, true);
            Check(BoxAt(0).A.X == 14 && BoxAt(1).A.Y == 62 && _undo.Count == before + 2, "배율별 원본 픽셀과 키 반복");
            Undo(); Undo();
            SetObjectSelection(_items);
        }
        _zoom = 1;
        SetObjectSelection([BoxAt(0)]);
        ArrangeObjects(Arrangement.CenterX);
        Check(BoxAt(0).A.X + BoxAt(0).B.X == _base.Width, "이미지 가운데 정렬");
        Undo();
        SetObjectSelection([BoxAt(0)]);
        void StartDrag(bool copy)
        {
            _dragging = true;
            _mode = _selected == null ? DragMode.ObjectMove : DragMode.Move;
            _copyDrag = copy;
            _dragLast = default;
            _dragChanged = false;
        }
        StartDrag(false);
        DragObjects(new(66, 39), free: false);
        Check(_move?.GuideX == 80 && _move?.GuideY == 52 && BoxAt(0).A.X == 80 && BoxAt(0).A.Y == 52, "가장자리 스냅");
        DragObjects(new(66, 39), free: true);
        Check(_move?.GuideX == null && BoxAt(0).A.X == 78 && BoxAt(0).A.Y == 51, "스냅 해제");
        int redo = _redo.Count;
        CancelMove(false);
        Check(BoxAt(0).A.X == 12 && _move == null && _redo.Count == redo, "이동 취소");
        SetObjectSelection(_items);
        StartDrag(true);
        DragObjects(new(7, 3), true);
        DragObjects(new(25, 10), true);
        before = _undo.Count;
        OnMouseUp();
        Check(_items.Count == 8 && BoxAt(4).A.X == 37 && BoxAt(0).A.X == 12 &&
            _undo.Count == before + 1 && ((ArrowAnnotation)_items[7]).StartLink?.Shape == BoxAt(4).ShapeId, "여러 객체 끌어 복제");
        Undo();
        SetObjectSelection([BoxAt(2)]);
        StartDrag(false);
        DragObjects(new(28, 34), false);
        Check(_move?.GuideX == 240 && _move?.GuideY == 180, "이미지 끝 스냅");
        OnMouseUp();
        OnKeyDown(0x25, false, false);
        Check(BoxAt(2).B.X == 239, "단일 객체 정밀 이동");
        OnKeyDown('D', true, false);
        Check(BoxAt(4).B.X <= 240 && BoxAt(4).B.Y <= 180, "가장자리에서 복제");
        RectF[] targets = [new(0, 0, 240, 180), new(205, 150, 35, 30)];
        Check(SnapAxis(238, 20, targets, false, 5, out var gx) == 0 && gx == null &&
              SnapAxis(-18, 20, targets, true, 5, out var gy) == 0 && gy == null, "이미지 바깥 자동 맞춤 방지");
        StartDrag(true);
        DragObjects(new(-24, -15), true);
        OnKeyDown(Win.VK_ESCAPE, false, false);
        Check(_items.Count == 5 && !MovingObjects && _move == null, "끌어 복제하다가 Esc로 취소");
    }

    static void TestWriteRecovery(string dir, PixelImage original, PixelImage edited)
    {
        string path = Path.Combine(dir, "safe.png");
        PngEncoder.Save(original, path);
        var bytes = File.ReadAllBytes(path);
        foreach (var failure in new Exception[] { new IOException("용량 부족 모의", unchecked((int)0x80070070)),
            new UnauthorizedAccessException("폴더 쓰기 거부 모의") })
        {
            try
            {
                using var batch = new FileWriteBatch();
                batch.Stage(path, stream => { stream.WriteByte(42); throw failure; });
                throw new Exception("쓰기 실패 감지 누락");
            }
            catch (Exception ex) when (ReferenceEquals(ex, failure)) { }
            if (!bytes.SequenceEqual(File.ReadAllBytes(path))) throw new Exception("기존 PNG 손상");
        }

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

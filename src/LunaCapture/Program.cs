using System.Runtime.InteropServices;
using LunaCapture;
using LunaCapture.Editor;
using LunaCapture.Interop;

internal static unsafe class Program
{
    // Windows 폴더 선택 창은 메시지를 처리하는 UI 스레드가 처음부터 STA여야 한다.
    [STAThread]
    static void Main(string[] args)
    {
        if(args is ["--photo-worker"]) { Environment.ExitCode=LunaCapture.Imaging.PhotoWorker.Execute(); return; }
        // 자체 검사는 한국어 문구를 비교하므로 PC의 표시 언어와 관계없이 한국어로 실행한다.
        if (args.Length > 0 && args[0].EndsWith("-selftest")) Fixed = "ko";
        if (args.Length == 2 && args[0] == "--feedback-selftest") { LunaCapture.Services.FeedbackSelfTest.Run(args[1]); return; }
        if (args.Length == 2 && args[0] == "--store-selftest") { LunaCapture.Services.StoreSelfTest.Run(args[1]); return; }
        if (args.Length == 2 && args[0] == "--recording-selftest")
        {
            // 실제 MP4 인코더처럼 UI와 분리된 MTA 스레드에서 검사한다.
            var worker = new Thread(() => LunaCapture.Recording.RecordingSelfTest.Run(args[1]));
            worker.SetApartmentState(ApartmentState.MTA);
            worker.Start();
            worker.Join();
            return;
        }
        if (args.Length > 0 && args[0] == "--apply-update") return; // 교체는 별도 도우미만 수행한다.
        if (args.Length == 2 && args[0] == "--update-selftest") { LunaCapture.Services.UpdateSelfTest.Run(args[1]); return; }
        if (args.Length == 2 && args[0] == "--update-download-selftest")
        {
            string cache = Path.Combine(Path.GetDirectoryName(Path.GetFullPath(args[1]))!, "download-test");
            var result = LunaCapture.Services.UpdateService.CheckAsync(new Version(0, 0, 0), cache).GetAwaiter().GetResult();
            if (result.Update == null) throw new Exception(result.Message);
            File.WriteAllText(args[1], $"GitHub Release 실제 다운로드·ZIP SHA-256·실행 파일 버전 검증 통과: {result.Update.Version}\n");
            return;
        }
        if (args.Length == 2 && args[0] == "--gif-selftest")
        {
            LunaCapture.Gif.GifSelfTest.Run(args[1]);
            return;
        }
        if (args.Length == 2 && args[0] == "--make-icon")
        {
            GdiPlus.Startup();
            UiFonts.LoadEmbedded();
            LunaCapture.Services.AppIcon.WriteIco(args[1]);
            GdiPlus.Shutdown();
            return;
        }
        if (args.Length is 3 or 4 && args[0] == "--font-sample")
        {
            // 개발용: 후보 글꼴들을 앱과 같은 방식(GDI+, ClearType)으로 그려 비교 이미지를 만든다.
            // 4번째 인자: 설치하지 않고 불러올 글꼴 파일들 ("a.ttf|b.ttf")
            GdiPlus.Startup();
            UiFonts.LoadEmbedded();
            if (args.Length == 4)
                foreach (var file in args[3].Split('|')) UiFonts.AddFontFile(file);
            string[] families = args[2].Split('|');
            int rowH = 150, w = 560;
            using var surf = new LunaCapture.Graphics.GdiSurface(w, rowH * families.Length);
            using (var g = new Gfx(surf.Dc))
            {
                g.FillRect(0xFF232329, 0, 0, w, rowH * families.Length);
                for (int i = 0; i < families.Length; i++)
                {
                    float y = i * rowH + 14;
                    if (i > 0) g.FillRect(0xFF3A3A44, 0, i * rowH, w, 1);
                    using var tag = new GdiFont("Consolas", 12, false);
                    using var title = new GdiFont(families[i], 16, true);
                    using var body = new GdiFont(families[i], 14, false);
                    using var small = new GdiFont(families[i], 13, false);
                    g.Text($"{i + 1}. {families[i]}", tag, 0xFFFFC53D, 20, y);
                    g.Text("PrtSc 키 설정 · GIF 녹화 1234", title, 0xFFECECF1, 20, y + 24);
                    g.Text("PrtSc 키를 다른 프로그램(PicPick)이 쓰고 있어요.", body, 0xFFECECF1, 20, y + 54);
                    g.Text("LunaCapture가 PrtSc를 우선 사용하도록 할까요?", body, 0xFFECECF1, 20, y + 78);
                    g.Text("· 10초 녹화 시 예상 약 2.2MB · 0.6 Mbps · 화질 보통", small, 0xFF9A9AA6, 20, y + 106);
                }
            }
            LunaCapture.Graphics.PngEncoder.Save(surf.Crop(new RECT(0, 0, surf.Width, surf.Height)), args[1]);
            GdiPlus.Shutdown();
            return;
        }
        if (args.Length == 2 && args[0] == "--preview-record-setup")
        {
            // 개발용: 녹화 설정 창만 띄워 본다. 형식은 인자(gif/mp4)로, 설정은 저장하지 않음.
            User32.SetProcessDpiAwarenessContext(Win.DPI_AWARENESS_CONTEXT_PER_MONITOR_AWARE_V2);
            GdiPlus.Startup();
            UiFonts.LoadEmbedded();
            LunaCapture.Services.AppSettings.Load();
            LunaCapture.Services.AppSettings.Current.RecordFormat = args[1] == "mp4" ? 1 : 0;
            var rect = new RECT(300, 200, 1000, 600);
            _ = new LunaCapture.Recording.RecordSetupWindow(LunaCapture.Recording.GifEstimator.Measure(rect), [],
                (_, _) => User32.PostQuitMessage(0), () => User32.PostQuitMessage(0));
            MSG m;
            while (User32.GetMessageW(&m, 0, 0, 0) > 0) { User32.TranslateMessage(&m); User32.DispatchMessageW(&m); }
            GdiPlus.Shutdown();
            return;
        }
        if (args.Length == 2 && args[0] == "--number-style-sample")
        {
            GdiPlus.Startup(); UiFonts.LoadEmbedded();
            using var surface = new LunaCapture.Graphics.GdiSurface(900, 360);
            using (var g = new Gfx(surface.Dc))
            {
                for (int y = 0; y < 360; y += 20) for (int x = 0; x < 900; x += 20)
                {
                    uint[] palette = [0xFF434349, 0xFFF3E8D5, 0xFFACAFB8, 0xFF7E9F8A, 0xFF8F6D85, 0xFFD39568];
                    g.FillRect(palette[(x / 20 * 3 + y / 20) % palette.Length], x, y, 20, 20);
                }
                for (int style = 0; style < 3; style++)
                {
                    var n = new LunaCapture.Editor.NumberAnnotation { Number = style + 1, Center = new(30 + style * 300, 55), End = new(275 + style * 300, 320), Size = 34, Width = 4, Color = 0xFFFF2020, Square = style > 0, Glow = style == 2, HasBox = true };
                    n.Draw(surface, g);
                }
            }
            Gdi32.GdiFlush();
            LunaCapture.Graphics.PngEncoder.Save(surface.Crop(new RECT(0, 0, 900, 360)), args[1]);
            GdiPlus.Shutdown(); return;
        }
        if (args.Length == 2 && args[0] == "--editor-sample")
        {
            // 개발용: 편집기 툴바와 스티커·번호·말풍선을 화면에 띄우지 않고 이미지로 그려 본다.
            GdiPlus.Startup();
            UiFonts.LoadEmbedded();
            int w = 980, h = 400;
            using var surf = new LunaCapture.Graphics.GdiSurface(w, h);
            using (var g = new Gfx(surf.Dc))
            {
                g.FillRect(0xFF1C1C20, 0, 0, w, h);
                var tb = new LunaCapture.Editor.Toolbar();
                tb.SetScale(1f);
                tb.Layout(w, LunaCapture.Editor.Tool.Rect, true);
                tb.ShapeStroke = 0xFFE5484D;
                tb.CurrentTool = LunaCapture.Editor.Tool.Rect;
                tb.CurrentColor = 0xFFE5484D;
                tb.ThicknessIndex = 1;
                tb.Draw(g, w);
                // 캡처 이미지처럼 밝은 바탕
                g.FillRect(0xFFF4F5F7, 16, tb.Height + 12, w - 32, h - tb.Height - 28);
                g.FillRect(0xFF2F3A4A, 16, tb.Height + 12, (w - 32) / 2, h - tb.Height - 28); // 어두운 바탕 절반 (흰 풍선 경계 확인용)
            }
            using (var g = new Gfx(surf.Dc, forImage: true))
            {
                // 꼬리 방향별 흰 말풍선 (빨간 점 = 클릭한 곳)
                var dirs = LunaCapture.Editor.Stickers.Tails;
                for (int i = 0; i < dirs.Length; i++)
                {
                    var tail = new PointF(110 + (i % 4) * 230, i < 4 ? 190 : 330);
                    new LunaCapture.Editor.BubbleAnnotation { Color = LunaCapture.Editor.Toolbar.Palette[7], FontSize = 16, Tail = tail, Dir = dirs[i], Text = dirs[i].ToString() }.Draw(surf, g);
                    g.FillEllipse(0xFFE5484D, tail.X - 3, tail.Y - 3, 6, 6);
                }
            }
            LunaCapture.Graphics.PngEncoder.Save(surf.Crop(new RECT(0, 0, w, h)), args[1]);
            GdiPlus.Shutdown();
            return;
        }
        if (args.Length == 2 && args[0] == "--shape-sample")
        {
            // 개발용: 도형 6가지 + 안에 글자 (화면에 띄우지 않고 이미지로)
            GdiPlus.Startup();
            UiFonts.LoadEmbedded();
            int w = 900, h = 320;
            using var surf = new LunaCapture.Graphics.GdiSurface(w, h);
            using (var g0 = new Gfx(surf.Dc)) { g0.FillRect(0xFFF4F5F7, 0, 0, w, h); g0.FillRect(0xFF2F3A4A, 0, h / 2, w, h / 2); }
            using (var g = new Gfx(surf.Dc, forImage: true))
            {
                var styles = new (LunaCapture.Editor.ShapeKind, LunaCapture.Editor.FillStyle, uint, string)[]
                {
                    (LunaCapture.Editor.ShapeKind.Rect, LunaCapture.Editor.FillStyle.Outline, LunaCapture.Editor.Toolbar.Palette[0], "테두리"),
                    (LunaCapture.Editor.ShapeKind.Rect, LunaCapture.Editor.FillStyle.Solid, LunaCapture.Editor.Toolbar.Palette[4], "채움\n두 줄"),
                    (LunaCapture.Editor.ShapeKind.Rect, LunaCapture.Editor.FillStyle.Tint, LunaCapture.Editor.Toolbar.Palette[5], "반투명"),
                    (LunaCapture.Editor.ShapeKind.Ellipse, LunaCapture.Editor.FillStyle.Outline, LunaCapture.Editor.Toolbar.Palette[3], "원 테두리"),
                    (LunaCapture.Editor.ShapeKind.Ellipse, LunaCapture.Editor.FillStyle.Solid, LunaCapture.Editor.Toolbar.Palette[2], "노랑 원"),
                    (LunaCapture.Editor.ShapeKind.Ellipse, LunaCapture.Editor.FillStyle.Tint, LunaCapture.Editor.Toolbar.Palette[1], "반투명 원"),
                };
                for (int i = 0; i < styles.Length; i++)
                {
                    float x = 20 + (i % 3) * 290, y = i < 3 ? 25 : 185;
                    var (shape, fill, color, text) = styles[i];
                    new LunaCapture.Editor.RectAnnotation { A = new(x, y), B = new(x + 250, y + 110), Shape = shape, Fill = fill, Color = color, Width = 4, FontSize = 22, Text = text }.Draw(surf, g);
                }
            }
            LunaCapture.Graphics.PngEncoder.Save(surf.Crop(new RECT(0, 0, w, h)), args[1]);
            GdiPlus.Shutdown();
            return;
        }
        if (args.Length == 2 && args[0] == "--history-selftest")
        {
            // 개발용: 캡처 기록 저장·불러오기·밀어내기 시험 (LUNA_HISTORY_DIR 임시 폴더에서). 결과는 args[1] 텍스트 파일로.
            GdiPlus.Startup();
            UiFonts.LoadEmbedded();
            LunaCapture.Services.AppSettings.Load();
            var log = new System.Text.StringBuilder();
            string bubbleTestDirectory = Path.GetDirectoryName(Path.GetFullPath(args[1]))!;
            LunaCapture.Services.HistoryManagementSelfTest.Run(bubbleTestDirectory);
            log.AppendLine("기록 관리 · 개수와 용량 · 종류/날짜 필터 · 기간 정리 · 전체 삭제 · 별도 파일 보존 통과");
            LunaCapture.Services.UninstallSelfTest.Run(bubbleTestDirectory);
            log.AppendLine("앱 제거 · 데이터 선택 8조합 · 저장 폴더 중복 · 잠긴 파일과 별도 저장 파일 보존 통과");
            LunaCapture.Services.PhotoOutputSelfTest.Run(bubbleTestDirectory);
            log.AppendLine("자동 저장·클립보드 복사·기록 8조합 · 편집 완료 · 파일 열기 · 이전 설정 및 보관 중단 검사 통과");
            LunaCapture.Editor.EmojiSelfTest.Run();
            LunaCapture.Editor.EditorWindow.TestOutputs(bubbleTestDirectory);
            log.AppendLine("배경 제거와 화질 개선의 버튼 배치, 결과 적용, 주석과 가림 복원 검사 통과");
            log.AppendLine("화면 고정, 클릭 통과와 복구, 영역 고정, 이미지 크기 변경, 실행 취소와 투명도 검사 통과");
            log.AppendLine("축소 화면 재사용, 객체 이동, 여백과 자르기 복원, 연속 문서 전환 검사 통과");
            log.AppendLine("스타일 저장, 서식 복사, 여러 도형 적용과 실행 취소 검사 통과");
            log.AppendLine("캔버스 여백과 새 캔버스, 색상 선택 팝업, 투명 배경, 연결선과 기록 복원 검사 통과");
            log.AppendLine("직선 15도 맞춤, 양 끝 조정과 도형 연결 검사 통과");
            log.AppendLine("펜과 형광펜 직선, 자유선 전환, 실행 취소와 복원 검사 통과");
            log.AppendLine("Ctrl 다중 선택, 객체 복제, 정밀 이동, 정렬, 간격 조절, 안내선과 취소 검사 통과");
            log.AppendLine("편집창 복사·저장·완료 8조합, 전환 취소, 잠금·쓰기 실패 및 기록 복구 통과");
            LunaCapture.Capture.RegionOverlay.TestCapture();
            log.AppendLine("영역 조정, 직전 영역, 지연 캡처, 기존 즉시 캡처 및 녹화 전환 통과");
            LunaCapture.Editor.Toolbar.TestLayout();
            LunaCapture.Services.LangSelfTest.Run();
            LunaCapture.Editor.LunaMenuSelfTest.Run();
            log.AppendLine("툴바 100~200% 배율 · 창 너비별 모든 버튼 클릭 영역 통과 (한국어와 영어)");
            log.AppendLine("이모지 300개 · 기본 스티커 · 최근 목록 · 라이선스 통과");
            LunaCapture.Editor.JoinDialog.TestJoin(bubbleTestDirectory);
            log.AppendLine("이어 붙이기 배치, 가림과 투명도, 순서 변경, 사진 갱신, 실패 후 재시도, 기록 선택과 배율 검사 통과");
            LunaCapture.Editor.ImageInsertionSelfTest.Run(bubbleTestDirectory);
            log.AppendLine("파일 열기 · 원본 및 편집본 보존 · 이미지 삽입 · 투명 PNG · 여러 그림 배치 · 영역 맞춤 · 객체 복원 통과");
            LunaCapture.Editor.BubbleSelfTest.Run(bubbleTestDirectory);
            log.AppendLine("도형 꼬리 18종 · 말풍선 클릭 위치 · 꼬리 시작/끝/폭 독립 조절 · 이전 기록 호환 통과");
            var orig = new LunaCapture.Graphics.PixelImage(640, 400);
            for (int i = 0; i < orig.Bgra.Length; i += 4) { orig.Bgra[i] = (byte)(i / 4 % 640 * 255 / 640); orig.Bgra[i + 1] = 180; orig.Bgra[i + 2] = 90; orig.Bgra[i + 3] = 255; }
            var piece = new LunaCapture.Graphics.PixelImage(30, 20); // 반투명 그라데이션 조각 (붙여넣기 그림 시험)
            for (int i = 0; i < piece.Bgra.Length; i += 4) { piece.Bgra[i] = 240; piece.Bgra[i + 1] = (byte)(i / 4 % 30 * 8); piece.Bgra[i + 2] = 40; piece.Bgra[i + 3] = (byte)(i / 4 / 30 * 12 + 20); }
            var items = new List<LunaCapture.Editor.Annotation>
            {
                new LunaCapture.Editor.ArrowAnnotation { Color = 0xFFE5484D, Width = 4, From = new(30, 300), To = new(200, 120) },
                new LunaCapture.Editor.RectAnnotation { Color = 0xFF0090FF, Width = 4, A = new(250, 40), B = new(450, 140), Shape = LunaCapture.Editor.ShapeKind.Rect, Fill = LunaCapture.Editor.FillStyle.Solid, Text = "도형 글자", FontSize = 22 },
                new LunaCapture.Editor.PenAnnotation { Color = 0xFF30A46C, Width = 5, Points = [new(40, 40), new(80, 60), new(120, 40)] },
                new LunaCapture.Editor.PenAnnotation { Color = 0x70FFC53D, Width = 22, Highlighter = true, Points = [new(40, 200), new(300, 200)] },
                new LunaCapture.Editor.TextAnnotation { Color = 0xFFFFFFFF, Position = new(480, 40), Text = "텍스트", FontSize = 24 },
                new LunaCapture.Editor.BubbleAnnotation { Color = 0xFF8B7CF6, Tail = new(500, 330), Dir = LunaCapture.Editor.TailDir.BottomRight, Text = "말풍선", FontSize = 20 },
                new LunaCapture.Editor.BubbleAnnotation { Color = 0xFF30A46C, BodyPosition = new(20, 220), TailTip = new(15, 320), TailSide = LunaCapture.Editor.TailDir.Left, TailPosition = 0.5f, TailWidth = 8, Text = "자유 꼬리", FontSize = 18 },
                new LunaCapture.Editor.StickerAnnotation { Kind = LunaCapture.Editor.StickerKind.Star, Center = new(560, 200), Size = 52 },
                new LunaCapture.Editor.StickerAnnotation { Kind = (LunaCapture.Editor.StickerKind)0x1F929, Center = new(320, 180), Size = 50 },
                new LunaCapture.Editor.NumberAnnotation { Number = 3, Color = 0xFFF76B15, Center = new(380, 250), Size = 34, Square = true, Glow = true, HasBox = true, End = new(450, 290), Width = 3 },
                new LunaCapture.Editor.MosaicAnnotation { A = new(250, 300), B = new(360, 380), BlockSize = 12 },
                new LunaCapture.Editor.PatchAnnotation { Color = 0xFF202024, A = new(470, 250), B = new(540, 300) },
                new LunaCapture.Editor.ImageAnnotation { Image = piece, A = new(470.5f, 250), B = new(530.5f, 290) },
                new LunaCapture.Editor.SpotlightAnnotation { A = new(20, 20), B = new(460, 390) },
                new LunaCapture.Editor.SpotlightAnnotation { A = new(480, 20), B = new(620, 120) },
            };
            foreach (var shape in Enum.GetValues<LunaCapture.Editor.ShapeKind>())
                foreach (var fill in Enum.GetValues<LunaCapture.Editor.FillStyle>())
                    items.Add(new LunaCapture.Editor.RectAnnotation { A = new(30 + (int)fill * 65, 40 + (int)shape * 65), B = new(85 + (int)fill * 65, 90 + (int)shape * 65), Shape = shape, Fill = fill, Color = 0x9F0090FF, Width = 3 });
            items.Add(new LunaCapture.Editor.RectAnnotation { A = new(0, 0), B = new(640, 400), Color = 0xFFEC2626, Width = 4, FillColor = 0 });
            items.Add(new LunaCapture.Editor.RectAnnotation { A = new(170, 190), B = new(350, 290), Color = 0x0000FF00, Width = 8, FillColor = 0x4DFF2222 });
            items.Add(new LunaCapture.Editor.RectAnnotation { A = new(210, 210), B = new(390, 325), Color = 0xFF2255CC, Width = 6, FillColor = 0x9900ADDA, Shape = LunaCapture.Editor.ShapeKind.RoundedRect });
            items.Add(new LunaCapture.Editor.RectAnnotation { A = new(400, 200), B = new(530, 275), Color = 0xAA553311, Width = 5, FillColor = 0x40EEDD77, Shape = LunaCapture.Editor.ShapeKind.Ellipse });
            items.Add(new LunaCapture.Editor.RectAnnotation { A = new(230, 48), B = new(410, 138), Color = 0xFF483C84, FillColor = 0x99FFFFFF,
                Width = 3, Shape = LunaCapture.Editor.ShapeKind.RoundedRect, Tail = new LunaCapture.Editor.ShapeTail(LunaCapture.Editor.TailDir.BottomLeft, 0.4f, 20, new(275, 194)) });
            items.Add(new LunaCapture.Editor.MosaicAnnotation { A = new(16, 120), B = new(98, 225), Method = LunaCapture.Editor.MaskMethod.Dim, DimStrength = 63 });
            var expected = LunaCapture.Editor.Composer.Compose(orig, items);
            LunaCapture.Editor.ObjectTransferSelfTest.Run(orig, items);
            LunaCapture.Editor.ObjectScaleSelfTest.Run(orig, items);
            LunaCapture.Editor.MaskSelfTest.Run();
            LunaCapture.Editor.ConnectorSelfTest.Run(orig);
            log.AppendLine("연결선 48종 · 구버전 화살표 · 꺾임 조절 · 이동·크기 조절 · 기록과 복사 연결 통과");
            var scrollArea = new RECT(100, 77, 328, 777);
            const int contentHeight = 24000;
            var topScroll = LunaCapture.Editor.HistoryPanel.GetScrollbar(scrollArea, 36, contentHeight, 0, 1)!.Value;
            var bottomScroll = LunaCapture.Editor.HistoryPanel.GetScrollbar(scrollArea, 36, contentHeight, contentHeight, 1)!.Value;
            if (topScroll.Thumb.Height < 44 || topScroll.Thumb.Top != topScroll.Track.Top ||
                bottomScroll.Thumb.Bottom != bottomScroll.Track.Bottom ||
                topScroll.ScrollAt(topScroll.Track.Top - 50) != 0 ||
                topScroll.ScrollAt(topScroll.Track.Bottom + 50) != contentHeight - scrollArea.Height ||
                LunaCapture.Editor.HistoryPanel.GetScrollbar(scrollArea, 36, 200, 0, 1).HasValue)
                throw new Exception("기록 스크롤바 범위 또는 최소 손잡이 크기가 잘못됐어요.");
            log.AppendLine("기록 스크롤바 손잡이 최소 크기 · 처음/끝 이동 · 짧은 목록 통과");
            log.AppendLine("영역 블러 · 딤드 · 복수 예외 · 기록 복원 · 범위 전환 · 네온 강조선 밝기와 퍼짐 검증 통과");
            log.AppendLine("멀티 선택 4개 모서리 · 글자·선·번호·말풍선 확대 · 복사·저장 모양 유지 통과");
            log.AppendLine("객체 복사 · 개별 편집 · 겹침 순서 · 반복 붙여넣기 · 상대 위치·크기 유지 통과");

            LunaCapture.Services.AppSettings.Current.HistoryMax = 3;
            LunaCapture.Editor.TransparencySelfTest.Run(bubbleTestDirectory);
            log.AppendLine("투명 PNG · 알파 256단계 · 반투명 도형과 그림 겹침 · 마스크 · 오려내기 · 저장 및 기록 복원 통과");
            string deletionFile = Path.Combine(Path.GetDirectoryName(Path.GetFullPath(args[1]))!, "delete-test-saved.png");
            LunaCapture.Graphics.PngEncoder.Save(orig, deletionFile);
            byte[] savedFileBytes = File.ReadAllBytes(deletionFile);
            string deletionId = LunaCapture.Services.HistoryStore.AddImage(orig, deletionFile)!;
            if (!LunaCapture.Services.HistoryStore.Delete(deletionId) ||
                LunaCapture.Services.HistoryStore.LoadAll().Any(e => e.Id == deletionId) ||
                LunaCapture.Services.HistoryStore.LoadOriginal(deletionId) != null ||
                File.Exists(LunaCapture.Services.HistoryStore.Thumb(deletionId)) ||
                !File.ReadAllBytes(deletionFile).SequenceEqual(savedFileBytes))
                throw new Exception("캡처 기록 삭제 범위 검증 실패");
            LunaCapture.Services.HistoryStore.UpdateImage(deletionId, expected, items, deletionFile, orig);
            if (LunaCapture.Services.HistoryStore.LoadAll().Any(e => e.Id == deletionId))
                throw new Exception("삭제된 기록이 편집 저장으로 복구됨");
            log.AppendLine("캡처 기록 원본·편집·미리보기 삭제 · 저장 파일 유지 · 삭제 후 편집 시 기록 재생성 방지 통과");
            string? id = LunaCapture.Services.HistoryStore.AddImage(orig, "C:\\nowhere\\a.png");
            LunaCapture.Services.HistoryStore.UpdateImage(id!, expected, items, null);
            var entry = LunaCapture.Services.HistoryStore.LoadAll().First(e => e.Id == id);
            var loaded = LunaCapture.Services.HistoryStore.LoadItems(entry);
            var reOrig = LunaCapture.Services.HistoryStore.LoadOriginal(id!)!;
            var actual = LunaCapture.Editor.Composer.Compose(reOrig, loaded);
            int diff = 0;
            for (int i = 0; i < expected.Bgra.Length; i++) if (expected.Bgra[i] != actual.Bgra[i]) diff++;
            log.AppendLine($"주석 {items.Count}개 저장 → 다시 읽음 {loaded.Count}개, 종류: {string.Join(",", loaded.Select(a => a.GetType().Name.Replace("Annotation", "")))}");
            log.AppendLine($"원본+주석 다시 합성: 다른 바이트 {diff}개 / {expected.Bgra.Length}");
            if (diff != 0 || loaded.Count != items.Count) throw new Exception("주석 저장·복원 불일치");
            var badge = loaded.OfType<LunaCapture.Editor.NumberAnnotation>().Single();
            if (!badge.Glow || !badge.Square || !badge.HasBox || badge.End.X != 450 || badge.Width != 3) throw new Exception("번호 영역 복원 실패");
            badge.Offset(10, 20);
            if (badge.End.X != 460 || badge.Center.X != 390 || !badge.HitBadge(badge.BadgeCenter, 0)) throw new Exception("번호 이동 실패");
            foreach (int dx in new[] { -100, 100 }) foreach (int dy in new[] { -100, 100 })
            {
                badge.Center = new(200, 200); badge.End = new(200 + dx, 200 + dy);
                foreach (bool square in new[] { false, true })
                {
                    badge.Square = square;
                    var box = LunaCapture.Editor.Geo.FromPoints(badge.Center, badge.End);
                    var c = badge.BadgeCenter;
                    if (!LunaCapture.Editor.Geo.Inside(box, new(c.X - badge.BadgeSize / 2, c.Y - badge.BadgeSize / 2)) || !LunaCapture.Editor.Geo.Inside(box, new(c.X + badge.BadgeSize / 2, c.Y + badge.BadgeSize / 2))) throw new Exception("번호 배지 안쪽 배치 실패");
                }
            }
            if (LunaCapture.Editor.ColorPaletteWindow.Hsv(0, 1, 1, 128) != 0x80FF0000 || LunaCapture.Editor.ColorPaletteWindow.Hsv(120, 1, 1) != 0xFF00FF00) throw new Exception("HSV 변환 실패");
            var oldBadge = LunaCapture.Editor.AnnotationJson.FromDto(new LunaCapture.Editor.AnnotationDto { Type = "number", Number = 1, Size = 32, Pts = [10, 20] }) as LunaCapture.Editor.NumberAnnotation;
            var resizeBadge = new LunaCapture.Editor.NumberAnnotation { Center = new(100, 100), End = new(240, 220), Size = 44, Width = 4, HasBox = true, Square = true, Outside = true };
            for (int handle = 0; handle < 4; handle++)
            {
                foreach (bool reversed in new[] { false, true })
                {
                    resizeBadge.Center = reversed ? new(240, 220) : new(100, 100);
                    resizeBadge.End = reversed ? new(100, 100) : new(240, 220);
                    var opposite = handle switch { 0 => new PointF(240, 220), 1 => new PointF(100, 220), 2 => new PointF(240, 100), _ => new PointF(100, 100) };
                    resizeBadge.ResizeBox(handle, new(handle is 0 or 2 ? 80 : 270, handle is 0 or 1 ? 70 : 250));
                    var box = LunaCapture.Editor.Geo.FromPoints(resizeBadge.Center, resizeBadge.End);
                    if (resizeBadge.Size != 44 || !LunaCapture.Editor.Geo.Inside(box, opposite)
                        || (reversed ? resizeBadge.Center.X <= resizeBadge.End.X : resizeBadge.Center.X >= resizeBadge.End.X)) throw new Exception("네 모서리 크기 조절 실패");
                    if (LunaCapture.Editor.Geo.Inside(box, resizeBadge.BadgeCenter)) throw new Exception("바깥쪽 배치 실패");
                }
            }
            var restoredOutside = (LunaCapture.Editor.NumberAnnotation)LunaCapture.Editor.AnnotationJson.FromDto(LunaCapture.Editor.AnnotationJson.ToDto(resizeBadge))!;
            if (!restoredOutside.Outside || restoredOutside.Size != 44) throw new Exception("위치·크기 기록 복원 실패");
            log.AppendLine("안쪽/바깥쪽 배치 · 네 모서리 크기 조절 · 배지 크기 유지 통과");
            var fontBadge = new LunaCapture.Editor.NumberAnnotation { Number = 1, FontSize = 24, Size = 32, Center = new(100, 100), End = new(600, 500), HasBox = true, Square = true };
            float oneDigitSize = fontBadge.BadgeSize;
            fontBadge.Number = 88888;
            if (fontBadge.BadgeSize <= oneDigitSize || fontBadge.EffectiveFontSize != 24) throw new Exception("글자 크기 기반 배지 자동 조절 실패");
            foreach (bool outside in new[] { false, true }) for (int corner = 0; corner < 4; corner++)
            {
                fontBadge.Corner = corner; fontBadge.Outside = outside;
                var c = fontBadge.BadgeCenter;
                if (((corner & 1) == 0 ? c.X >= 350 : c.X <= 350) || ((corner & 2) == 0 ? c.Y >= 300 : c.Y <= 300)) throw new Exception("4개 모서리 배치 실패");
                if (LunaCapture.Editor.Geo.Inside(LunaCapture.Editor.Geo.FromPoints(fontBadge.Center, fontBadge.End), c) == outside) throw new Exception("모서리 안쪽/바깥쪽 실패");
            }
            var fontRestored = (LunaCapture.Editor.NumberAnnotation)LunaCapture.Editor.AnnotationJson.FromDto(LunaCapture.Editor.AnnotationJson.ToDto(fontBadge))!;
            if (fontRestored.Corner != 3 || fontRestored.FontSize != 24 || fontRestored.BadgeSize != fontBadge.BadgeSize) throw new Exception("번호 폰트·모서리 복원 실패");
            log.AppendLine("4개 모서리 × 안/밖 · 폰트 고정 및 여러 자리 배지 자동 확장 통과");
            for (int q = 0; q < 4; q++) foreach (int sx in new[] { -1, 1 }) foreach (int sy in new[] { -1, 1 })
            {
                fontBadge.Center = new(300, 300); fontBadge.End = new(300 + sx * 250, 300 + sy * 200); fontBadge.Quadrant = q;
                var c = fontBadge.BadgeCenter;
                int actualX = Math.Sign((c.X - 300) * sx), actualY = Math.Sign((c.Y - 300) * sy);
                if (actualX != (q is 0 or 3 ? -1 : 1) || actualY != (q is 0 or 1 ? -1 : 1)) throw new Exception("드래그 방향별 사분면 반전 실패");
                var restoredQ = (LunaCapture.Editor.NumberAnnotation)LunaCapture.Editor.AnnotationJson.FromDto(LunaCapture.Editor.AnnotationJson.ToDto(fontBadge))!;
                if (restoredQ.Quadrant != q || restoredQ.BadgeCenter.X != c.X || restoredQ.BadgeCenter.Y != c.Y) throw new Exception("사분면 복원 실패");
            }
            log.AppendLine("시작 꼭짓점 기준 4사분면 × 드래그 4방향 반전 및 기록 복원 통과");
            var movableBadge = new LunaCapture.Editor.NumberAnnotation
            {
                Number = 3, Center = new(100, 100), End = new(300, 240),
                HasBox = true, Size = 32, Square = true, Quadrant = 2,
            };
            var originalBadge = movableBadge.BadgeCenter;
            var beforeBadgeMove = (LunaCapture.Editor.NumberAnnotation)movableBadge.Clone();
            movableBadge.MoveBadge(-55, 37);
            if (movableBadge.Center.X != 100 || movableBadge.Center.Y != 100 ||
                movableBadge.End.X != 300 || movableBadge.End.Y != 240 ||
                movableBadge.BadgeCenter.X != originalBadge.X - 55 ||
                movableBadge.BadgeCenter.Y != originalBadge.Y + 37 ||
                beforeBadgeMove.BadgePosition != null)
                throw new Exception("번호 단독 이동 및 되돌리기 복사 실패");
            var savedBadge = LunaCapture.Editor.AnnotationJson.ToDto(movableBadge);
            var reopenedBadge = (LunaCapture.Editor.NumberAnnotation)LunaCapture.Editor.AnnotationJson.FromDto(savedBadge)!;
            if (reopenedBadge.BadgeCenter.X != movableBadge.BadgeCenter.X ||
                reopenedBadge.BadgeCenter.Y != movableBadge.BadgeCenter.Y ||
                !reopenedBadge.HitBadge(reopenedBadge.BadgeCenter, 0))
                throw new Exception("번호 이동 위치 저장 및 클릭 판정 실패");
            reopenedBadge.Offset(20, 30);
            if (reopenedBadge.Center.X != 120 || reopenedBadge.End.Y != 270 ||
                reopenedBadge.BadgeCenter.X != movableBadge.BadgeCenter.X + 20 ||
                reopenedBadge.BadgeCenter.Y != movableBadge.BadgeCenter.Y + 30)
                throw new Exception("박스와 번호 함께 이동 실패");
            var movedPosition = reopenedBadge.BadgeCenter;
            reopenedBadge.ResizeBox(3, new(400, 350));
            if (reopenedBadge.BadgeCenter.X != movedPosition.X || reopenedBadge.BadgeCenter.Y != movedPosition.Y)
                throw new Exception("박스 크기 변경 시 사용자 번호 위치 유지 실패");
            reopenedBadge.BadgePosition = null;
            if (reopenedBadge.BadgeCenter.X == movedPosition.X && reopenedBadge.BadgeCenter.Y == movedPosition.Y)
                throw new Exception("번호 기본 위치 복원 실패");
            log.AppendLine("번호 독립 드래그 · 박스 동반 이동 · 위치 저장/복원 · 크기 변경 · 기본 위치 복원 통과");
            if (oldBadge == null || oldBadge.Square || oldBadge.HasBox) throw new Exception("이전 기록 호환 실패");
            if (LunaCapture.Editor.EditorWindow.NextNumber([new LunaCapture.Editor.NumberAnnotation { Number = 7 }, new LunaCapture.Editor.NumberAnnotation { Number = 7 }, new LunaCapture.Editor.NumberAnnotation { Number = 2 }]) != 8) throw new Exception("중복 번호 후 다음 번호 실패");
            var numberingWithHidden = new List<LunaCapture.Editor.Annotation>
            {
                new LunaCapture.Editor.NumberAnnotation { Number = 1, Center = new(50, 50), Size = 32 },
                new LunaCapture.Editor.NumberAnnotation { Number = 2, Center = new(100, 50), Size = 32 },
                new LunaCapture.Editor.NumberAnnotation { Number = 4, Center = new(-100, 50), Size = 32 },
                new LunaCapture.Editor.NumberAnnotation { Number = 5, Center = new(500, 50), Size = 32 }
            };
            if (LunaCapture.Editor.EditorWindow.NextNumber(numberingWithHidden, new RectF(0, 0, 300, 200)) != 3) throw new Exception("화면 밖 숨은 번호 배제 실패");
            numberingWithHidden.Add(new LunaCapture.Editor.NumberAnnotation { Number = 7, Center = new(295, 150), Size = 32 });
            if (LunaCapture.Editor.EditorWindow.NextNumber(numberingWithHidden, new RectF(0, 0, 300, 200)) != 8) throw new Exception("일부 보이는 번호 유지 실패");
            log.AppendLine("화면 밖 숨은 번호 배제 및 가장자리 번호 유지 통과");
            if (!LunaCapture.Editor.ColorPaletteWindow.TryParseHex("#12AB3480", out uint rgba) || rgba != 0x8012AB34
                || !LunaCapture.Editor.ColorPaletteWindow.TryParseHex("112233", out uint rgb) || rgb != 0xFF112233
                || LunaCapture.Editor.ColorPaletteWindow.TryParseHex("#oops", out _)) throw new Exception("HEX 변환 실패");
            if (Environment.GetEnvironmentVariable("LUNA_SETTINGS_DIR") != null)
            {
                if (Thread.CurrentThread.GetApartmentState() != ApartmentState.STA)
                    throw new Exception("폴더 선택 창에 필요한 STA 초기화 실패");
                string photos = Path.Combine(bubbleTestDirectory, "사진 및 GIF");
                string videos = Path.Combine(bubbleTestDirectory, "동영상 저장");
                LunaCapture.Services.AppSettings.Current.ImageFolder = photos;
                LunaCapture.Services.AppSettings.Current.VideoFolder = videos;
                var captureTime = new DateTime(2026, 11, 13, 14, 30, 52, 123);
                if (LunaCapture.Capture.CaptureFileName.Create("Chrome", captureTime, "png", LunaCapture.Capture.CaptureNameStyle.AppFirst) != "Chrome_20261113_143052_123.png" ||
                    LunaCapture.Capture.CaptureFileName.Create("Chrome", captureTime, "gif", LunaCapture.Capture.CaptureNameStyle.DateFirst) != "20261113_143052_123_Chrome.gif" ||
                    LunaCapture.Capture.CaptureFileName.Create("Chrome", captureTime, "mp4", LunaCapture.Capture.CaptureNameStyle.LunaOnly) != "Luna_20261113_143052_123.mp4")
                    throw new Exception("저장 파일 이름 형식 오류");
                LunaCapture.Services.AppSettings.Current.FileNameStyle = LunaCapture.Capture.CaptureNameStyle.DateFirst;
                LunaCapture.Services.AppSettings.Current.SelectedColor = rgba;
                LunaCapture.Services.AppSettings.Current.CustomColors = [rgba, rgb];
                LunaCapture.Services.AppSettings.Current.NumberSquare = true;
                LunaCapture.Services.AppSettings.Current.NumberOutside = true;
                LunaCapture.Services.AppSettings.Current.NumberSize = 2;
                LunaCapture.Services.AppSettings.Current.NumberCorner = 3;
                LunaCapture.Services.AppSettings.Current.NumberQuadrant = 1;
                LunaCapture.Services.AppSettings.Current.NumberFontSize = 28;
                var captureShortcut = new LunaCapture.Services.CaptureHotkey('S',
                    LunaCapture.Services.CaptureHotkey.Windows | LunaCapture.Services.CaptureHotkey.Shift);
                var historyShortcut = new LunaCapture.Services.CaptureHotkey(0x77, 0); // F8
                var duplicate = LunaCapture.Services.CaptureHotkey.Normalize(captureShortcut, captureShortcut);
                if (!captureShortcut.IsWindowsSnip || captureShortcut.ToString() != "Win+Shift+S" ||
                    !historyShortcut.IsValid || new LunaCapture.Services.CaptureHotkey('S', 0).IsValid ||
                    new LunaCapture.Services.CaptureHotkey(0x7B, 0).IsValid ||
                    duplicate.Capture != captureShortcut || duplicate.History != LunaCapture.Services.CaptureHotkey.DefaultHistory)
                    throw new Exception("캡처 단축키 검사 실패");
                LunaCapture.Services.AppSettings.Current.CaptureShortcut = captureShortcut;
                LunaCapture.Services.AppSettings.Current.HistoryShortcut = historyShortcut;
                LunaCapture.Services.AppSettings.Current.AdjustCaptureArea = true;
                LunaCapture.Services.AppSettings.Current.RepeatShortcut = new LunaCapture.Services.CaptureHotkey(0x78, 0);
                var game = LunaCapture.Capture.SavedRegion.Create("게임 화면", new RECT(-1500, 210, -220, 930),
                    "Unity", new RECT(-1600, 10, 0, 960));
                var fixedArea = LunaCapture.Capture.SavedRegion.Create("고정", new RECT(100, 30, 500, 330), null, default);
                LunaCapture.Services.AppSettings.Current.SavedRegions = [game, fixedArea];
                LunaCapture.Services.AppSettings.Current.RememberSticker(0x1F929);
                LunaCapture.Services.AppSettings.Save();
                LunaCapture.Services.AppSettings.Load();
                if (!LunaCapture.Services.AppSettings.Current.AdjustCaptureArea ||
                    LunaCapture.Services.AppSettings.Current.RepeatShortcut.ToString() != "F9")
                    throw new Exception("영역 조정과 재캡처 단축키 복원 실패");
                if (LunaCapture.Services.AppSettings.Current.ImageFolderOrDefault != photos ||
                    LunaCapture.Services.AppSettings.Current.VideoFolderOrDefault != videos)
                    throw new Exception("이미지와 동영상 저장 폴더 복원 실패");
                log.AppendLine("폴더 선택 STA · 이미지/GIF와 동영상 저장 경로 분리 복원 통과");
                if (LunaCapture.Services.AppSettings.Current.Sticker != 0x1F929 || LunaCapture.Services.AppSettings.Current.RecentStickers.FirstOrDefault() != 0x1F929)
                    throw new Exception("최근 이모지 설정 복원 실패");
                var regions = LunaCapture.Services.AppSettings.Current.SavedRegions;
                var desktop = new RECT(-1920, 0, 1920, 1080);
                if (!regions.SequenceEqual([game, fixedArea]) ||
                    regions[0].Place(desktop, new RECT(50, 30, 1600, 1000)) is not { Left: 150, Top: 230, Width: 1280, Height: 720 } ||
                    regions[0].Place(desktop) is not { Left: -1500, Top: 210 } ||
                    regions[0].Place(new RECT(0, 0, 1920, 1080)) is not { Left: 0, Width: 1280, Height: 720 } ||
                    regions[0].Place(new RECT(0, 0, 800, 600)) != null ||
                    regions[1].Place(desktop) is not { Left: 100, Top: 30, Width: 400, Height: 300 })
                    throw new Exception("저장 영역의 위치·크기 복원 실패");
                log.AppendLine("저장 영역 · 창 이동 · 고정 위치 · 모니터 변경 · 크기 유지 통과");
                if (LunaCapture.Services.AppSettings.Current.CaptureShortcut != captureShortcut ||
                    LunaCapture.Services.AppSettings.Current.HistoryShortcut != historyShortcut)
                    throw new Exception("캡처·기록 단축키 저장/복원 실패");
                log.AppendLine("캡처·기록 단축키 구분 · Win+Shift+S · 중복 방지 · 설정 저장/복원 통과");
                if (LunaCapture.Capture.CaptureFileName.Create(null, captureTime, "png") != "20261113_143052_123_Luna.png")
                    throw new Exception("파일 이름 설정 복원 또는 전체 화면 이름 오류");
                log.AppendLine("저장 파일 이름 3종 · 설정 복원 · 전체 화면 기본 이름 통과");
                if (!LunaCapture.Services.AppSettings.Current.NumberOutside || LunaCapture.Services.AppSettings.Current.NumberSize != 2) throw new Exception("번호 기본 위치·크기 설정 저장 실패");
                if (LunaCapture.Services.AppSettings.Current.NumberCorner != 3 || LunaCapture.Services.AppSettings.Current.NumberFontSize != 28) throw new Exception("번호 폰트·모서리 설정 저장 실패");
                if (LunaCapture.Services.AppSettings.Current.NumberQuadrant != 1) throw new Exception("사분면 설정 저장 실패");
                if (LunaCapture.Services.AppSettings.Current.SelectedColor != rgba || LunaCapture.Services.AppSettings.Current.CustomColors.Count != 2 || !LunaCapture.Services.AppSettings.Current.NumberSquare) throw new Exception("팔레트 설정 저장 실패");
                log.AppendLine("선택 색상·맞춤 팔레트·번호 스타일 설정 저장/복원 통과");
            }
            log.AppendLine("9가지 도형 · 번호 영역/이동 · 이전 기록 호환 · HSV 변환 통과");
            LunaCapture.Graphics.PngEncoder.Save(actual, Path.Combine(LunaCapture.Services.HistoryStore.Dir, "_recomposed.png"));

            for (int i = 0; i < 4; i++) { Thread.Sleep(5); LunaCapture.Services.HistoryStore.AddRecording(i % 2 == 0 ? "gif" : "mp4", $"C:\\nowhere\\r{i}.gif", expected, 640, 400); }
            var all = LunaCapture.Services.HistoryStore.LoadAll();
            log.AppendLine($"최대 3개 설정 후 5건 추가 → 남은 기록 {all.Count}개 (최신: {string.Join(",", all.Select(e => e.Kind))}), 처음 사진 기록 남아 있음: {all.Any(e => e.Id == id)}");
            File.WriteAllText(args[1], log.ToString());
            GdiPlus.Shutdown();
            return;
        }
        if (args.Length == 2 && args[0] == "--clipboard-read")
        {
            // 개발용: 지금 클립보드의 그림을 읽어 PNG로 저장 (붙여넣기 시험)
            GdiPlus.Startup();
            var img = LunaCapture.Services.ClipboardService.GetImage(0);
            File.WriteAllText(args[1] + ".txt", img == null ? "없음" : $"{img.Width}x{img.Height} alpha0={img.Bgra.Where((b, i) => i % 4 == 3 && b == 0).Count()}");
            if (img != null) LunaCapture.Graphics.PngEncoder.Save(img, args[1]);
            GdiPlus.Shutdown();
            return;
        }
        if (args.Length == 1 && args[0] == "--preview-editor")
        {
            // 개발용: 기록 패널이 붙은 편집 창 (LUNA_HISTORY_DIR 임시 폴더에 예시 사진 3장을 만들어서)
            User32.SetProcessDpiAwarenessContext(Win.DPI_AWARENESS_CONTEXT_PER_MONITOR_AWARE_V2);
            GdiPlus.Startup();
            UiFonts.LoadEmbedded();
            LunaCapture.Services.AppSettings.Load();
            LunaCapture.Services.AppSettings.Current.EditorHistoryPanel = true;
            uint[] colors = [0xFF4F8EF7, 0xFF35B37E, 0xFFF0A23A];
            for (int n = 0; n < 3; n++)
            {
                var img = new LunaCapture.Graphics.PixelImage(800, 500);
                uint c = colors[n];
                for (int i = 0; i < img.Bgra.Length; i += 4) { img.Bgra[i] = (byte)c; img.Bgra[i + 1] = (byte)(c >> 8); img.Bgra[i + 2] = (byte)(c >> 16); img.Bgra[i + 3] = 255; }
                var id = LunaCapture.Services.HistoryStore.AddImage(img, null)!;
                var items = new List<LunaCapture.Editor.Annotation>
                {
                    new LunaCapture.Editor.RectAnnotation { Color = 0xFFFFFFFF, Width = 4, A = new(80, 80), B = new(420, 220), Fill = LunaCapture.Editor.FillStyle.Solid, Text = $"사진 {3 - n}", FontSize = 40 },
                    new LunaCapture.Editor.ArrowAnnotation { Color = 0xFFE5484D, Width = 6, From = new(600, 420), To = new(440, 240) },
                };
                LunaCapture.Services.HistoryStore.UpdateImage(id, LunaCapture.Editor.Composer.Compose(img, items), items, null);
                Thread.Sleep(5);
            }
            LunaCapture.Editor.EditorDocument? Open(LunaCapture.Services.HistoryEntry e)
            {
                var o = LunaCapture.Services.HistoryStore.LoadOriginal(e.Id);
                return o == null ? null : new LunaCapture.Editor.EditorDocument
                {
                    Original = o, Items = LunaCapture.Services.HistoryStore.LoadItems(e), HistoryId = e.Id,
                    Save = (img, orig, its, _) => LunaCapture.Services.HistoryStore.UpdateImage(e.Id, img, its, null, orig),
                };
            }
            var first = Open(LunaCapture.Services.HistoryStore.LoadAll()[0])!;
            _ = new LunaCapture.Editor.EditorWindow(first, "미리보기", () => User32.PostQuitMessage(0), Open);
            MSG m;
            while (User32.GetMessageW(&m, 0, 0, 0) > 0) { User32.TranslateMessage(&m); User32.DispatchMessageW(&m); }
            GdiPlus.Shutdown();
            return;
        }
        if (args.Length == 1 && args[0] == "--preview-history")
        {
            // 개발용: 기록 창만 띄워 본다 (LUNA_HISTORY_DIR 임시 폴더와 함께)
            User32.SetProcessDpiAwarenessContext(Win.DPI_AWARENESS_CONTEXT_PER_MONITOR_AWARE_V2);
            GdiPlus.Startup();
            UiFonts.LoadEmbedded();
            LunaCapture.Services.AppSettings.Load();
            _ = new LunaCapture.Editor.HistoryWindow(_ => { }, _ => { }, () => User32.PostQuitMessage(0), () => { }, () => null)
                { JoinImages = _ => { } };
            MSG m;
            while (User32.GetMessageW(&m, 0, 0, 0) > 0) { User32.TranslateMessage(&m); User32.DispatchMessageW(&m); }
            GdiPlus.Shutdown();
            return;
        }
        if (args.Length == 2 && args[0] == "--preview-feedback")
        {
            // 개발용: 의견 보내기 창만 ko 또는 en으로 띄워 본다
            User32.SetProcessDpiAwarenessContext(Win.DPI_AWARENESS_CONTEXT_PER_MONITOR_AWARE_V2);
            GdiPlus.Startup();
            UiFonts.LoadEmbedded();
            LunaCapture.Services.Lang.Use(args[1]);
            _ = new LunaCapture.Editor.FeedbackWindow(0, () => User32.PostQuitMessage(0));
            MSG m;
            while (User32.GetMessageW(&m, 0, 0, 0) > 0) { User32.TranslateMessage(&m); User32.DispatchMessageW(&m); }
            GdiPlus.Shutdown();
            return;
        }
        if (args.Length == 2 && args[0] == "--test-shortcut")
        {
            LunaCapture.Services.Installer.TestShortcut(args[1]);
            return;
        }
        if (args.Length == 2 && args[0] == "--preview-install")
        {
            // 개발용: 설치/업데이트 창만 띄워 본다 (설치하지 않음)
            User32.SetProcessDpiAwarenessContext(Win.DPI_AWARENESS_CONTEXT_PER_MONITOR_AWARE_V2);
            GdiPlus.Startup();
            UiFonts.LoadEmbedded();
            _ = new LunaCapture.Capture.InstallPrompt(args[1] == "update", "0.9.0", (_, _) => User32.PostQuitMessage(0));
            MSG m;
            while (User32.GetMessageW(&m, 0, 0, 0) > 0) { User32.TranslateMessage(&m); User32.DispatchMessageW(&m); }
            GdiPlus.Shutdown();
            return;
        }
        if (args.Length == 1 && args[0] == "--preview-prompt")
        {
            // 개발용: PrtSc 설정 팝업만 띄워 본다 (답은 저장하지 않음)
            User32.SetProcessDpiAwarenessContext(Win.DPI_AWARENESS_CONTEXT_PER_MONITOR_AWARE_V2);
            GdiPlus.Startup();
            UiFonts.LoadEmbedded();
            _ = new LunaCapture.Capture.TakeoverPrompt("PicPick", _ => User32.PostQuitMessage(0));
            MSG m;
            while (User32.GetMessageW(&m, 0, 0, 0) > 0) { User32.TranslateMessage(&m); User32.DispatchMessageW(&m); }
            GdiPlus.Shutdown();
            return;
        }
        if (args.Length == 2 && args[0] == "--gif-bench")
        {
            User32.SetProcessDpiAwarenessContext(Win.DPI_AWARENESS_CONTEXT_PER_MONITOR_AWARE_V2);
            LunaCapture.Gif.GifSelfTest.Bench(args[1]);
            return;
        }

        User32.SetProcessDpiAwarenessContext(Win.DPI_AWARENESS_CONTEXT_PER_MONITOR_AWARE_V2);
        GdiPlus.Startup();
        UiFonts.LoadEmbedded();
        LunaCapture.Services.AppSettings.Load();

        // "설치된 앱"에서 제거를 누르면 이 인자로 실행된다
        if (args.Length == 1 && args[0] == "--uninstall")
        {
            UninstallFlow.Run(0);
            GdiPlus.Shutdown();
            return;
        }

        NativeWindow.DefaultIcon = LunaCapture.Services.AppIcon.Load(User32.GetSystemMetrics(11 /* SM_CXICON */));
        NativeWindow.DefaultSmallIcon = LunaCapture.Services.AppIcon.Load(User32.GetSystemMetrics(49 /* SM_CXSMICON */));

        // 처음 실행(또는 새 버전 실행)이면 설치/업데이트를 권한다
        var offer = LunaCapture.Services.Installer.ShouldOffer();
        if (offer != LunaCapture.Services.Installer.Offer.None)
        {
            bool install = false, autoStart = false;
            _ = new LunaCapture.Capture.InstallPrompt(
                offer == LunaCapture.Services.Installer.Offer.Update,
                LunaCapture.Services.Installer.InstalledVersion?.ToString(3) ?? "",
                (ok, auto) => { install = ok; autoStart = auto; User32.PostQuitMessage(0); });
            MSG pm;
            while (User32.GetMessageW(&pm, 0, 0, 0) > 0) { User32.TranslateMessage(&pm); User32.DispatchMessageW(&pm); }

            if (install)
            {
                try
                {
                    LunaCapture.Services.Installer.Install(autoStart);
                    LunaCapture.Services.Installer.LaunchInstalled(); // 설치된 위치의 exe로 다시 시작
                }
                catch (Exception ex)
                {
                    Log.Error(ex);
                    LunaPopup.Alert(0, T("설치하지 못했어요:\n" + ex.Message, "Couldn't install LunaCapture:\n" + ex.Message), "LunaCapture", warning: true);
                }
                GdiPlus.Shutdown();
                return;
            }
            if (offer == LunaCapture.Services.Installer.Offer.Install)
            {
                LunaCapture.Services.AppSettings.Current.InstallDeclinedVersion = LunaCapture.Services.Installer.Version;
                LunaCapture.Services.AppSettings.Save();
            }
        }

        // 중복 실행 방지
        nint mutex = Kernel32.CreateMutexW(0, 1, "LunaCapture.SingleInstance");
        const int ERROR_ALREADY_EXISTS = 183;
        if (mutex == 0 || Marshal.GetLastPInvokeError() == ERROR_ALREADY_EXISTS)
        {
            LunaPopup.Alert(0, LunaCapture.Services.StorePackage.IsPackaged && LunaCapture.Services.Installer.IsInstalled
                ? T("예전에 설치한 LunaCapture가 실행 중이에요.\n트레이에서 종료한 뒤 다시 열어 주세요.", "An older installed copy of LunaCapture is running.\nQuit it from the tray, then open this one again.")
                : T("LunaCapture가 이미 실행 중입니다.\n트레이 아이콘을 확인하세요.", "LunaCapture is already running.\nLook for its icon in the tray."), "LunaCapture");
            GdiPlus.Shutdown();
            return;
        }

        try
        {
            var app = new TrayApp(args.Contains("--skip-update-once"));
            if (args.Contains("--update-failed")) app.ReportRollback();
            LunaCapture.Services.Installer.RefreshInstalledVersion();
            if (LunaCapture.Services.Installer.IsRunningInstalled)
                LunaCapture.Services.UpdateInstaller.SignalHealthy(args, LunaCapture.Services.Installer.Version);
            app.SuggestRemovingOldInstall();
            GC.KeepAlive(app);
            LunaCapture.Services.MemoryTrimmer.Trim(); // 시작 준비에 쓴 메모리를 돌려주고 트레이에서 가볍게 대기

            MSG msg;
            while (User32.GetMessageW(&msg, 0, 0, 0) > 0)
            {
                User32.TranslateMessage(&msg);
                User32.DispatchMessageW(&msg);
            }
        }
        catch (Exception ex)
        {
            Log.Error(ex);
            LunaPopup.Alert(0, T("오류가 발생했습니다:\n" + ex.Message, "Something went wrong:\n" + ex.Message), "LunaCapture", warning: true);
        }

        GdiPlus.Shutdown();
        GC.KeepAlive(mutex);
    }
}

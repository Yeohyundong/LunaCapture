using LunaCapture.Interop;

namespace LunaCapture.Editor;

internal enum ItemKind { Tool, Options, Styles, Favorite, Painter, Arrange, Duplicate, Line, InsertImage, Photo, Color, ShapeColor, Thickness, FontSize, MaskView, Undo, Redo, Zoom, Canvas, Pin, OpenImage, History, Copy, SaveAs, OpenFolder, Settings, Done }

internal struct ToolbarItem
{
    public ItemKind Kind;
    public int Value;
    public bool Inside;
    public RECT Bounds;
    public string Tip;
    public string? Key;
}

/// <summary>편집기 상단 툴바: 배치, 그리기, 클릭 판정.</summary>
internal sealed partial class Toolbar : IDisposable
{
    public static readonly uint[] Palette =
    [
        0xFFE5484D, // 빨강
        0xFFF76B15, // 주황
        0xFFFFC53D, // 노랑
        0xFF30A46C, // 초록
        0xFF0090FF, // 파랑
        0xFF8B7CF6, // 보라
        0xFF1C1C1C, // 검정
        0xFFFFFFFF, // 흰색
    ];
    static string[] PaletteNames => [T("빨강", "Red"), T("주황", "Orange"), T("노랑", "Yellow"), T("초록", "Green"), T("파랑", "Blue"), T("보라", "Purple"), T("검정", "Black"), T("흰색", "White")];

    public const uint Accent = 0xFF8B7CF6;
    const uint Bg = 0xFF25252D, Hover = 0xFF393942, IconColor = 0xFFF2F2F8, Dim = 0xFF797987, Separator = 0xFF42424F;

    public readonly List<ToolbarItem> Items = new();
    public int Height { get; private set; }
    public int MinWidth { get; private set; }

    // 그리기에 필요한 현재 상태 (편집기가 채워 넣음)
    public Tool CurrentTool;
    public int ThicknessIndex;
    public uint CurrentColor = 0xFFE5484D;
    public float TextSize = 24;
    public bool CanUndo, CanRedo;
    public int HoverIndex = -1;
    public string Status = "";
    public bool OutputStatus;
    bool _statusBelow;
    string? _hoverTip;
    int _statusLeft, _statusRight;
    public Tool Context { get; private set; }
    internal int SelectionCount { get; private set; }
    public bool Typing, EditingNumber;
    public bool PaintingStyle, StylesOpen, MixedShapes;
    public (LineRoute Route, LineEnd Start, LineEnd End) LineStyle;
    public int ShapeIndex;
    public string? SizeDraft;
    public bool ReplaceSize;
    public Func<string?>? RepeatKey;
    public bool PanelVisible;
    public OutputTarget CopyTarget;
    public bool SaveRegion, ImageSelected;
    public string DoneTip = "";
    string CopyLabel => CopyTarget switch
    {
        OutputTarget.Objects => T("객체 복사", "Copy item"),
        OutputTarget.Region => T("영역 복사", "Copy area"),
        _ => T("복사", "Copy")
    };
    string SaveLabel => SaveRegion ? T("영역 저장", "Save area") : T("저장", "Save");
    public bool ShowMaskView, MaskResultVisible;
    public bool MaskThickness, MaskThicknessEnabled;

    float _s = 1f, _dpi = 1f;
    GdiFont? _label, _iconT, _action, _preset;
    bool _actionNames, _showKeys; // _actionNames: 오른쪽 위 버튼에 아이콘과 이름을 함께 표시할 만큼 창이 넓다.
    int ToolRowHeight => S(_showKeys ? 62 : 46);
    public int ZoomPercent = 100;

    public void SetScale(float scale)
    {
        _dpi = scale;
        MinWidth = (int)MathF.Round(820 * scale);
        SetDrawingScale(scale);
    }

    void SetDrawingScale(float scale)
    {
        _s = scale;
        Dispose();
        _preset = new GdiFont(UiFonts.Medium, 12 * scale, bold: false);
        _label = new GdiFont(UiFonts.Medium, 14 * scale, bold: false);
        _action = new GdiFont(UiFonts.Medium, 16 * scale, bold: false);
        _iconT = new GdiFont(UiFonts.Family, 17 * scale, bold: true);
        Height = ToolRowHeight;
    }

    int S(float v) => (int)MathF.Round(v * _s);

    internal static (Tool Tool, string Key, string Tip)[] Tools =>
    [
        (Tool.Objects, "V", T("Ctrl+클릭이나 드래그로 여러 객체 선택하기", "Select objects with Ctrl+click or by dragging")),
        (Tool.Select, "E", T("복사하거나 자를 영역 선택하기", "Select an area to copy or crop")),
        (Tool.Rect, "R", T("도형과 말풍선 그리기", "Draw shapes and speech bubbles")),
        (Tool.Arrow, "A", T("선 그리기 — 직선은 Shift를 누르고 끌면 15°씩 맞춰져요.", "Draw lines. Hold Shift to snap straight lines to 15° steps.")),
        (Tool.Pen, "P", T("펜 — Shift를 누르고 끌면 가로선이나 세로선을 그려요.", "Pen. Hold Shift to draw horizontal or vertical lines.")),
        (Tool.Highlighter, "H", T("형광펜 — Shift를 누르고 끌면 가로선이나 세로선을 그려요.", "Highlighter. Hold Shift to draw horizontal or vertical lines.")),
        (Tool.Text, "T", T("텍스트", "Text")),
        (Tool.Number, "N", T("번호 넣기", "Add numbers")),
        (Tool.Sticker, "S", T("이모지와 스티커 넣기", "Add emoji and stickers")),
        (Tool.Mosaic, "M", T("모자이크, 블러, 딤드로 가리기", "Hide with mosaic, blur or dim"))
    ];

    public void Layout(int width, Tool context, bool shapes, int selectionCount = 0) =>
        Layout(width, context, shapes, Services.AppSettings.Current.ShowToolbarShortcuts, selectionCount);

    void Layout(int width, Tool context, bool shapes, bool showKeys, int selectionCount)
    {
        _showKeys = showKeys;
        if (ShapeControls != shapes || Context != context || SelectionCount != selectionCount) HoverIndex = -1;
        SelectionCount = selectionCount;
        Context = context;
        ShapeControls = shapes;
        Items.Clear();
        // 작은 모니터에 최대화하면 Windows가 최소 너비보다 좁은 창을 줄 수 있다.
        float scale = width < MinWidth ? Math.Max(0.5f, width / 840f) : _dpi;
        if (scale != _s) SetDrawingScale(scale);
        MainHeight = ToolRowHeight;
        Height = MainHeight + S(44);
        bool compact = width < S(1320);
        bool tight = width < S(990);
        int top = S(4), bottom = MainHeight - S(4), gap = S(2), x = S(8);
        void Add(ItemKind kind, int value, int w, string tip, string? key = null)
        {
            Items.Add(new ToolbarItem { Kind = kind, Value = value, Bounds = new RECT(x, top, x + S(w), bottom), Inside = kind == ItemKind.ShapeColor && value == 0,
                Tip = tip, Key = key });
            x += S(w) + gap;
        }

        // 도구와 파일 작업은 선택 대상에 따라 이동하지 않는다.
        int button = tight ? 29 : width < S(1340) ? 35 : width < S(1450) ? 40 : 44;
        // 오른쪽 위 버튼 일곱 개는 항상 같은 너비다. 창이 좁아지면 이름을 빼고 아이콘만 남긴다.
        _actionNames = width >= S(1530);
        int actionWidth = _actionNames ? Services.Lang.Korean ? 102 : 106 : _showKeys ? 48 : tight ? 36 : 44;
        int actions = width - S(8) - 7 * S(actionWidth) - gap * 6;
        int side = _showKeys ? 45 : 32;
        int views = 4*S(side) + S(58) + S(10) + 4*gap;
        int leftEnd = compact ? actions : actions - S(12) - views;
        int insertWidth = _showKeys ? 46 : 40;
        int pinWidth = _showKeys ? 46 : 34;
        // 첫 줄에는 도구, 그림 삽입, 사진 처리 두 개와 고정을 항상 남긴다.
        int free = leftEnd - x - S(8) - S(insertWidth) - S(pinWidth) - (Tools.Length + 4)*gap - S(8);
        int photoWidth = Math.Clamp(button, 30, 40);
        free -= 2*S(photoWidth);
        while (button > 18 && S(button)*Tools.Length > free) button--;
        foreach (var tool in Tools)
        {
            if (tool.Tool == Tool.Rect) x += S(8);
            Add(ItemKind.Tool, (int)tool.Tool, button, tool.Tip, tool.Key);
        }
        Add(ItemKind.InsertImage, 0, insertWidth, T("현재 이미지 위에 그림 추가하기", "Add a picture on top of this image"), "Ctrl+I");
        Add(ItemKind.Photo, (int)PhotoTool.Cutout, photoWidth, T("배경 제거", "Remove background"));
        Add(ItemKind.Photo, (int)PhotoTool.Enhance, photoWidth, T("화질 개선", "Enhance quality"));
        Add(ItemKind.Pin, 0, pinWidth, T("사진을 다른 창 위에 고정하기", "Pin the picture above other windows"), "Ctrl+P");
        x = actions;
        Add(ItemKind.OpenImage, 0, actionWidth, T("다른 이미지로 새 편집 시작하기", "Open another image in a new edit"), "Ctrl+O");
        Add(ItemKind.History, 0, actionWidth, T("캡처 기록 패널 열기/닫기", "Show or hide the history panel"));
        Add(ItemKind.Copy, 0, actionWidth, T("복사하기", "Copy"), "Ctrl+C");
        Add(ItemKind.SaveAs, 0, actionWidth, T("다른 이름으로 저장하기", "Save as"), "Ctrl+S");
        Add(ItemKind.OpenFolder, 0, actionWidth, T("캡처 사진 저장 폴더 열기", "Open the folder with saved captures"));
        Add(ItemKind.Settings, 0, actionWidth, T("설정 열기", "Open settings"));
        Add(ItemKind.Done, 0, actionWidth, T("편집 창 닫기", "Close editor"), "Enter");

        // 폭이 좁아지면 되돌리기와 확대 도구만 속성 줄 오른쪽으로 옮긴다.
        if (compact)
        {
            top = MainHeight + S(1);
            bottom = Height - S(1);
        }
        x = (compact ? width - S(8) : actions - S(12)) - views;
        int viewLeft = x;
        Add(ItemKind.Undo, 0, side, T("되돌리기", "Undo"), "Ctrl+Z");
        Add(ItemKind.Redo, 0, side, T("다시 실행", "Redo"), "Ctrl+Y");
        x += S(10);
        Add(ItemKind.Zoom, -1, side, T("축소", "Zoom out"), "Ctrl+−");
        Add(ItemKind.Zoom, 0, 58, T("화면에 맞추기", "Fit to window"), "Ctrl+0");
        Add(ItemKind.Zoom, 1, side, T("확대", "Zoom in"), "Ctrl++");
        top = MainHeight + S(6);
        bottom = Height - S(6);
        x = S(8);
        bool narrow = tight && showKeys && selectionCount == 1;
        if (context is Tool.Rect or Tool.Number or Tool.Sticker or Tool.Mosaic or Tool.Arrow)
        {
            string options = context switch
            {
                Tool.Rect => T("도형과 말풍선", "Shape and bubble"), Tool.Number => T("번호", "Number"), Tool.Sticker => T("스티커", "Sticker"),
                Tool.Arrow => T("선", "Line"), _ => T("가리기", "Hide")
            };
            Add(ItemKind.Options, 0, context == Tool.Rect ? 50 : context == Tool.Arrow ? 46 : Services.Lang.Korean ? 68 : 76, T(options + " 설정 열기", options + " settings"));
            x += S(5);
        }
        if (shapes)
        {
            Add(ItemKind.ShapeColor, 0, narrow ? 36 : 40, T("채우기 색상과 불투명도", "Fill color and opacity"));
            Add(ItemKind.ShapeColor, 1, narrow ? 36 : 40, T("테두리 색상과 불투명도", "Outline color and opacity"));
            x += S(8);
        }
        if (!shapes && context is not (Tool.Sticker or Tool.Select or Tool.Objects))
            Add(ItemKind.Color, 0, 38, T("색상 고르기", "Choose a color"));
        if (context is not (Tool.Text or Tool.Select or Tool.Objects))
        {
            for (int i = 0; i < 3; i++)
                Add(ItemKind.Thickness, i, narrow ? 28 : 32, i == 0 ? T("얇게", "Thin") : i == 1 ? T("보통", "Medium") : T("굵게", "Thick"), (i + 1).ToString());
            x += S(6);
        }
        if (context == Tool.Mosaic) Add(ItemKind.MaskView, 0, 148, T("영역 추가와 결과 보기 전환", "Switch between adding areas and viewing the result"), "Space");
        if (context is Tool.Text or Tool.Rect or Tool.Number)
        {
            Add(ItemKind.FontSize, -1, 26, T("글자 크기 줄이기 (최소 8)", "Smaller text (minimum 8)"));
            Add(ItemKind.FontSize, 0, 58, T("글자 크기 입력 (8~144)", "Type a text size (8 to 144)"));
            Add(ItemKind.FontSize, 1, 26, T("글자 크기 키우기 (최대 144)", "Larger text (maximum 144)"));
        }
        if (context == Tool.Arrow)
        {
            for (int i = 0; i < 12; i++)
            {
                if (i == 3) continue;
                if (i == 4 || i == 8) x += S(compact ? 6 : 58);
                Add(ItemKind.Line, i, narrow ? 18 : tight ? 21 : compact ? 25 : 42, EditorWindow.LineOptionTip(i));
            }
        }
        if (context == Tool.Objects && selectionCount > 1)
        {
            Add(ItemKind.Duplicate, 0, showKeys ? 84 : 36, T("선택한 객체 복제하기", "Duplicate selected objects"), "Ctrl+D");
            for (int i = 0; i < (selectionCount >= 3 ? 8 : 6); i++)
            {
                if (i % 3 == 0) x += S(10);
                Add(ItemKind.Arrange, i, 34, EditorWindow.ArrangeNames[i]);
            }
        }
        int canvasWidth = tight ? 60 : 78;
        int limit = (compact ? viewLeft : width) - S(canvasWidth) - S(16);
        bool showStyles = shapes || (context == Tool.Objects && selectionCount > 1 && MixedShapes);
        bool painter = selectionCount == 1 && (shapes || context is Tool.Arrow or Tool.Pen or Tool.Highlighter or Tool.Text or Tool.Number);
        if (showStyles)
        {
            x += S(4);
            Add(ItemKind.Styles, 0, tight && showKeys ? 62 : 76, T("도형 스타일 적용하거나 저장하기", "Apply or save a shape style"));
        }
        if (painter)
        {
            x += S(4);
            Add(ItemKind.Painter, 0, 34, T("서식 복사 후 다른 대상 클릭하기 (Ctrl+Alt+C로 복사, Ctrl+Alt+V로 적용)", "Copy this style, then click another object (Ctrl+Alt+C to copy, Ctrl+Alt+V to apply)"));
        }
        if (showStyles)
        {
            var saved = Services.AppSettings.Current.ShapePresets;
            for (int i = 0; i < Math.Min(3, saved.Count) && x + S(34) <= limit; i++)
                Add(ItemKind.Favorite, i, 32, T($"저장한 스타일 {i+1} 적용", $"Apply saved style {i+1}"));
        }
        _statusLeft = x + S(8);
        x = (compact ? viewLeft : width) - S(canvasWidth) - S(10);
        _statusRight = x - S(6);
        Add(ItemKind.Canvas, 0, canvasWidth, T("크기 변경 (Ctrl+R), 여백 늘리기, 새 캔버스, 이어 붙이기", "Resize (Ctrl+R), add margins, new canvas, join images"));
    }

    public int HitTest(int x, int y)
    {
        for (int i = 0; i < Items.Count; i++)
        {
            var b = Items[i].Bounds;
            if (!ShowMaskView && Items[i].Kind == ItemKind.MaskView) continue;
            if (x >= b.Left && x < b.Right && y >= b.Top && y < b.Bottom) return i;
        }
        return -1;
    }

    internal static void TestLayout()
    {
        using var toolbar = new Toolbar();
        foreach (var (target, copy, save) in new[]
        {
            (OutputTarget.Objects, T("객체 복사", "Copy item"), T("저장", "Save")),
            (OutputTarget.Region, T("영역 복사", "Copy area"), T("영역 저장", "Save area")),
            (OutputTarget.Whole, T("복사", "Copy"), T("저장", "Save"))
        })
        {
            toolbar.CopyTarget = target;
            toolbar.SaveRegion = target == OutputTarget.Region;
            if (toolbar.CopyLabel != copy || toolbar.SaveLabel != save)
                throw new Exception($"선택 상태별 복사와 저장 버튼 이름 오류 {target}");
        }
        using var surface = new LunaCapture.Graphics.GdiSurface(1, 1);
        using var measure = new Gfx(surface.Dc);
        foreach (float scale in new[] { 1f, 1.25f, 1.5f, 1.75f, 2f })
        {
            toolbar.SetScale(scale);
            toolbar.MixedShapes = true;
            foreach (bool showKeys in new[] { false, true })
            foreach (Tool context in Enum.GetValues<Tool>())
            foreach (int count in context == Tool.Objects ? new[] { 0, 2, 3 } : new[] { 0, 1 })
            foreach (int width in new[] { 640, 768, 819, 820, 919, 920, 960, 989, 990, 1024, 1099, 1100, 1179, 1180, 1200, 1249, 1250, 1280, 1319, 1320, 1339, 1340, 1449, 1450, 1529, 1530, 1600, 1920 })
            {
                int pixels = (int)MathF.Round(width * scale);
                bool shapes = context == Tool.Rect;
                toolbar.ShowMaskView = context == Tool.Mosaic;
                toolbar.Layout(pixels, context, shapes, showKeys, count);
                if (toolbar.Items.Count(i => i.Kind == ItemKind.Arrange) != (count <= 1 ? 0 : count == 2 ? 6 : 8))
                    throw new Exception("선택 개수에 따른 정렬 버튼 오류");
                if (!toolbar.Hint(toolbar.Items.First(t => t.Kind == ItemKind.Tool)).Contains("(V)"))
                    throw new Exception("객체 선택 단축키 도움말 누락");
                if (shapes) toolbar.TestShapeControls();
                if (toolbar.Items.Any(i => i.Kind == ItemKind.Styles) != (shapes || count > 1))
                    throw new Exception("스타일 버튼 표시 오류");
                if (toolbar.Items.Count(t => t.Kind == ItemKind.Tool) != Enum.GetValues<Tool>().Length)
                    throw new Exception("툴바 도구 누락");
                toolbar.Typing = true;
                if (toolbar.AvailableKey(toolbar.Items.First(t => t.Kind == ItemKind.Tool)) != null ||
                    toolbar.AvailableKey(toolbar.Items.Single(t => t.Kind == ItemKind.Done)) != null ||
                    toolbar.AvailableKey(toolbar.Items.Single(t => t.Kind == ItemKind.Copy)) != "Ctrl+C")
                    throw new Exception("글자 입력 중 툴바 단축키 표시 오류");
                toolbar.Typing = false;
                if (toolbar.Height != toolbar.S(showKeys ? 62 : 46) + toolbar.S(44))
                    throw new Exception($"툴바 기본 폭 줄바꿈 {width} / {scale}");
                var actionItems = toolbar.Items.Where(x => IsAction(x.Kind)).ToArray();
                if (actionItems.Length != 7 || actionItems.Any(x => x.Bounds.Width != actionItems[0].Bounds.Width || x.Bounds.Height != actionItems[0].Bounds.Height))
                    throw new Exception($"오른쪽 위 버튼 크기 불일치 {width} / {scale} / {showKeys}");
                foreach (var item in actionItems)
                {
                    if (!toolbar._actionNames)
                    {
                        toolbar.HoverIndex = toolbar.Items.IndexOf(item);
                        if (!toolbar.FileTipVisible || !toolbar.FileTip(item).StartsWith(item.Kind switch
                            {
                                ItemKind.OpenImage => T("파일 열기", "Open file"), ItemKind.History => T("기록", "History"),
                                ItemKind.Copy => toolbar.CopyLabel, ItemKind.SaveAs => toolbar.SaveLabel,
                                ItemKind.OpenFolder => T("저장 폴더", "Folder"), ItemKind.Settings => T("설정", "Settings"), _ => T("완료", "Done")
                            }))
                            throw new Exception($"아이콘 버튼 이름 안내 누락 {item.Kind} {width} / {scale}");
                        toolbar.HoverIndex = -1;
                        continue;
                    }
                    int space = item.Bounds.Width - toolbar.S(16) - toolbar.S(8);
                    foreach (string label in new[] { T("파일 열기", "Open file"), T("객체 복사", "Copy item"), T("영역 복사", "Copy area"), T("영역 저장", "Save area"), T("저장 폴더", "Folder") })
                        if (measure.MeasureWidth(label, toolbar._action!) > space)
                            throw new Exception($"오른쪽 위 버튼 글자 잘림 {label} {width} / {scale}");
                }
                var open = toolbar.Items.Single(x => x.Kind == ItemKind.OpenImage);
                var insert = toolbar.Items.Single(x => x.Kind == ItemKind.InsertImage);
                var pin = toolbar.Items.Single(x => x.Kind == ItemKind.Pin);
                int previous = insert.Bounds.Right;
                foreach (var tool in new[] { PhotoTool.Cutout, PhotoTool.Enhance })
                {
                    var photo = toolbar.Items.Single(t => t.Kind == ItemKind.Photo && t.Value == (int)tool);
                    var b = photo.Bounds;
                    if (b.Left < previous || b.Right > pin.Bounds.Left || b.Bottom > toolbar.MainHeight ||
                        b.Width < toolbar.S(30) || b.Width > toolbar.S(40) ||
                        photo.Tip != (tool == PhotoTool.Cutout ? T("배경 제거", "Remove background") : T("화질 개선", "Enhance quality")))
                        throw new Exception($"사진 도구 배치 오류 {tool} {width} / {scale} / {showKeys}");
                    previous = b.Right;
                }
                if (pin.Key != "Ctrl+P" || pin.Bounds.Left < insert.Bounds.Right || pin.Bounds.Right > open.Bounds.Left)
                    throw new Exception($"화면 고정 버튼 위치 오류 {width} / {scale}");
                if (insert.Bounds.Width < toolbar.S(40) ||
                    (insert.Bounds.Bottom > open.Bounds.Top && insert.Bounds.Right >= open.Bounds.Left) ||
                    open.Key != "Ctrl+O" || insert.Key != "Ctrl+I")
                    throw new Exception($"파일 열기와 그림 삽입 버튼 확인 필요 {width} / {scale}");
                for (int i = 0; i < toolbar.Items.Count; i++)
                {
                    var item = toolbar.Items[i];
                    var b = item.Bounds;
                    if (showKeys && item.Key is { } key &&
                        measure.MeasureWidth(key, toolbar._preset!) + toolbar.S(7) > b.Width)
                        throw new Exception($"단축키 잘림 {key} {width} / {scale}");
                    if (item.Kind == ItemKind.Tool && (item.Key?.Length != 1 || Tools.Count(t => t.Key == item.Key) != 1))
                        throw new Exception("도구 단축키 중복 또는 누락");
                    if (b.Left < 0 || b.Right > pixels || b.Top < 0 || b.Bottom > toolbar.Height ||
                        toolbar.HitTest(b.Left, b.Top) != i || toolbar.HitTest(b.Right - 1, b.Bottom - 1) != i)
                        throw new Exception($"툴바 배치 오류 {width} / {scale} / {toolbar.Items[i].Kind} / {context} / {count} / {showKeys}");
                }
            }
        }
    }

    public void Draw(Gfx g, int width)
    {
        g.FillRect(Bg, 0, 0, width, Height);
        g.FillRect(Separator, 0, Height - 1, width, 1);
        g.FillRect(0xFF2C2C36, 0, MainHeight, width, Height - MainHeight - 1);
        g.FillRect(Separator, 0, MainHeight, width, 1);
        foreach (var item in Items)
            if (item.Kind == ItemKind.Tool && item.Value == (int)Tool.Rect || item.Kind is ItemKind.Undo or ItemKind.OpenImage)
            {
                var b = item.Bounds;
                g.FillRect(Separator, b.Left - S(6), (b.Top + b.Bottom) / 2 - S(11), S(1), S(22));
            }

        for (int i = 0; i < Items.Count; i++)
        {
            var it = Items[i];
            var b = it.Bounds;
            if (it.Kind == ItemKind.ShapeColor)
            {
                DrawShapeControl(g, it, i == HoverIndex);
                continue;
            }
            if (it.Kind == ItemKind.MaskView && !ShowMaskView) continue;
            if (it.Kind == ItemKind.Line && it.Value is 4 or 8 && b.Width >= S(42))
                g.CenterText(it.Value == 4 ? T("시작점", "Start") : T("끝점", "End"), _label!, 0xFFD2D2E0,
                    b.Left - S(58), b.Top, S(58), b.Height);
            bool selected = it.Kind switch
            {
                ItemKind.Tool => it.Value == (int)CurrentTool,
                ItemKind.Thickness => (!MaskThickness || MaskThicknessEnabled) && it.Value == ThicknessIndex,
                ItemKind.Painter => PaintingStyle,
                ItemKind.Styles => StylesOpen,
                ItemKind.History => PanelVisible,
                ItemKind.Line => it.Value == (int)LineStyle.Route || it.Value == 4 + (int)LineStyle.Start || it.Value == 8 + (int)LineStyle.End,
                _ => false,
            };
            bool enabled = it.Kind switch
            {
                ItemKind.Undo => CanUndo,
                ItemKind.Redo => CanRedo,
                ItemKind.Thickness => !MaskThickness || MaskThicknessEnabled,
                _ => true,
            };

            if (it.Kind == ItemKind.Done)
                g.FillRoundRect(i == HoverIndex ? 0xFF8876EF : 0xFF705EDC, b.Left, b.Top, b.Width, b.Height, S(9));
            else if (it.Kind == ItemKind.MaskView)
                g.FillRoundRect(i == HoverIndex ? 0xFF62577F : 0xFF443B5D, b.Left, b.Top, b.Width, b.Height, S(6));
            else if (selected)
                g.FillRoundRect(it.Kind == ItemKind.Thickness ? Hover : 0xFF494065, b.Left, b.Top, b.Width, b.Height, S(8));
            else if (i == HoverIndex && enabled && it.Kind != ItemKind.Color)
                g.FillRoundRect(Hover, b.Left, b.Top, b.Width, b.Height, S(8));

            uint fg = !enabled ? Dim : selected ? 0xFFDBD4FF : IconColor;
            if (_showKeys && AvailableKey(it) is { } key)
            {
                bool inline = it.Kind is ItemKind.Thickness or ItemKind.MaskView or ItemKind.Duplicate;
                int w = Math.Max(S(inline ? 15 : 19), (int)Math.Ceiling(g.MeasureWidth(key, _preset!)) + S(inline ? 4 : 7));
                int h = S(18);
                int x = inline ? b.Right - w - S(2) : b.Left + (b.Width - w) / 2;
                int y = inline ? b.Top + (b.Height - h) / 2 : b.Bottom - h - S(b.Top < MainHeight ? 4 : 1);
                g.FillRoundRect(selected ? 0xFFBEB2FF : 0xA5111119, x, y, w, h, S(5));
                g.CenterText(key, _preset!, !enabled ? Dim : selected ? 0xFF201937 : 0xFFE1DDF6, x, y, w, h);
                if (inline) it.Bounds.Right = x;
                else it.Bounds.Bottom = y;
            }
            DrawItem(g, it, fg, i == HoverIndex);
        }

        _statusBelow = false;
        _hoverTip = null;
        string text = Status;
        if (SizeDraft != null) return;
        if ((uint)HoverIndex < Items.Count)
        {
            var hovered = Items[HoverIndex];
            text = hovered switch
            {
                { Kind: ItemKind.Pin } when SaveRegion => T("선택 영역만 화면에 고정하기 (Ctrl+P)", "Pin only the selected area to the screen (Ctrl+P)"),
                { Kind: ItemKind.Thickness } when MaskThicknessEnabled => T($"강조선 두께 ({hovered.Value + 1})", $"Outline thickness ({hovered.Value + 1})"),
                { Kind: ItemKind.Thickness } when MaskThickness => T("바깥쪽을 가릴 때 강조선 두께를 바꿀 수 있어요.", "You can change the outline thickness when hiding the outside."),
                _ => Hint(hovered),
            };
        }
        if (FileTipVisible) return;
        if (text.Length == 0 && Context is Tool.Objects or Tool.Select)
            text = SelectionCount > 1 ? T($"{SelectionCount}개 선택", $"{SelectionCount} selected") :
                Context == Tool.Objects ? T("Ctrl을 누르고 클릭하거나 드래그로 감싸세요.", "Ctrl+click objects or drag around them.") : T("복사하거나 자를 곳을 드래그하세요.", "Drag over what you want to copy or crop.");
        if (_showKeys && text.Length == 0 && _statusRight - _statusLeft >= S(166) && RepeatKey?.Invoke() is { } shortcut)
            text = T($"직전 영역 다시 캡처 ({shortcut})", $"Capture last area again ({shortcut})");
        if (text.Length == 0) return;
        if (g.MeasureWidth(text, _label!) <= _statusRight - _statusLeft)
            g.Text(text, _label!, 0xFFCFCFDE, _statusLeft, MainHeight + S(22) - g.LineHeight(_label!) / 2);
        else if ((uint)HoverIndex < Items.Count) _hoverTip = text;
        else _statusBelow = OutputStatus || !Services.Lang.Korean && Status.Length > 0; // 영어 안내는 길어서 자리가 모자라면 아래에 띄운다.
    }

    string? AvailableKey(ToolbarItem item) => EditingNumber || SizeDraft != null ||
        Typing && item.Kind is ItemKind.Tool or ItemKind.InsertImage or ItemKind.Thickness or ItemKind.Done ||
        item.Kind == ItemKind.Thickness && MaskThickness && !MaskThicknessEnabled ? null : item.Key;

    string Hint(ToolbarItem item) => AvailableKey(item) is { } key ? $"{item.Tip} ({key})" : item.Tip;

    static bool IsAction(ItemKind kind) => kind is ItemKind.OpenImage or ItemKind.History or ItemKind.Copy or ItemKind.SaveAs or
        ItemKind.OpenFolder or ItemKind.Settings or ItemKind.Done;
    bool IconOnly(ItemKind kind) => !_actionNames && IsAction(kind);
    /// <summary>이름 없이 아이콘만 보이는 버튼 위에 있다. 도구 메뉴가 열려 있어도 이름을 안내한다.</summary>
    public bool HoveringIcon => (uint)HoverIndex < Items.Count &&
        (Items[HoverIndex].Kind == ItemKind.Photo || IconOnly(Items[HoverIndex].Kind));
    bool FileTipVisible => HoverIndex >= 0 && HoverIndex < Items.Count &&
        (Items[HoverIndex].Kind is ItemKind.OpenImage or ItemKind.InsertImage or ItemKind.Photo or ItemKind.Copy or ItemKind.SaveAs or ItemKind.Done ||
         IconOnly(Items[HoverIndex].Kind));

    string FileTip(ToolbarItem item)
    {
        string tip = item.Kind switch
        {
            ItemKind.Photo when ImageSelected => T("선택한 그림에만 " + item.Tip + " 적용하기", item.Tip + " for the selected picture only"),
            ItemKind.Photo when SaveRegion => T(item.Tip + " 후 선택한 영역만 남기기", item.Tip + " and keep only the selected area"),
            ItemKind.Photo when item.Value == (int)PhotoTool.Cutout => T("배경 제거\n사진의 배경을 투명하게 만들어요.", "Remove background\nMakes the background of the picture transparent."),
            ItemKind.Photo => T("화질 개선\n화면에 보이는 크기를 유지하면서 사진을 더 선명하게 만들어요.", "Enhance quality\nMakes the picture sharper while keeping its size on screen."),
            ItemKind.Copy or ItemKind.SaveAs or ItemKind.Done when AvailableKey(item) == null => item.Tip,
            ItemKind.Copy => CopyTarget switch
            {
                OutputTarget.Region => T("선택한 영역만 복사하기 (Ctrl+C)\n전체 이미지를 복사하려면 Ctrl+Shift+C를 누르세요.", "Copy only the selected area (Ctrl+C)\nPress Ctrl+Shift+C to copy the whole image."),
                OutputTarget.Objects => T("선택한 객체만 복사하기 (Ctrl+C)\n전체 이미지를 복사하려면 Ctrl+Shift+C를 누르세요.", "Copy only the selected objects (Ctrl+C)\nPress Ctrl+Shift+C to copy the whole image."),
                _ => T("전체 이미지 복사하기 (Ctrl+C)", "Copy the whole image (Ctrl+C)")
            },
            ItemKind.SaveAs => SaveRegion
                ? T("선택한 영역만 PNG나 JPG로 저장하기 (Ctrl+S)\n전체 이미지를 저장하려면 Ctrl+Shift+S를 누르세요.", "Save only the selected area as PNG or JPG (Ctrl+S)\nPress Ctrl+Shift+S to save the whole image.")
                : T("전체 이미지를 PNG나 JPG로 저장하기 (Ctrl+S)", "Save the whole image as PNG or JPG (Ctrl+S)"),
            ItemKind.Done when DoneTip.Length > 0 => DoneTip,
            _ => Hint(item)
        };
        if (!IconOnly(item.Kind)) return tip;
        // 아이콘만 보일 때는 첫 줄에 버튼 이름을 쓴다.
        string name = ActionName(item.Kind);
        if (item.Kind != ItemKind.Done && AvailableKey(item) is { } key)
        {
            name += $" ({key})";
            tip = tip.Replace($" ({key})", "");
        }
        return item.Kind == ItemKind.Settings ? name : name + "\n" + tip;
    }

    string ActionName(ItemKind kind) => kind switch
    {
        ItemKind.OpenImage => T("파일 열기", "Open file"),
        ItemKind.History => T("기록", "History"),
        ItemKind.Copy => CopyLabel,
        ItemKind.SaveAs => SaveLabel,
        ItemKind.OpenFolder => T("저장 폴더", "Folder"),
        ItemKind.Settings => T("설정", "Settings"),
        ItemKind.Done => T("완료", "Done"),
        _ => throw new ArgumentOutOfRangeException(nameof(kind))
    };

    // 폭에 따라 상태 문구가 생략돼도 열기와 삽입의 차이를 같은 위치에 안내한다.
    public void DrawFileTip(Gfx g, int width)
    {
        if (!FileTipVisible && !_statusBelow && _hoverTip == null) return;
        var item = _statusBelow ? default : Items[HoverIndex];
        string tip = _statusBelow ? Status : _hoverTip ?? FileTip(item);
        var lines = tip.Split('\n');
        float w = lines.Max(line => g.MeasureWidth(line, _label!)) + S(24);
        float x = _statusBelow ? (width - w) / 2 :
            Math.Clamp((item.Bounds.Left + item.Bounds.Right - w) / 2, S(6), MathF.Max(S(6), width - w - S(6)));
        float y = Height + S(5);
        float lineHeight = MathF.Ceiling(g.LineHeight(_label!));
        float step = lineHeight + S(4);
        float h = S(16) + lineHeight + step * (lines.Length - 1);
        g.FillRoundRect(0xF633333C, x, y, w, h, S(7));
        for (int i = 0; i < lines.Length; i++)
            g.Text(lines[i], _label!, i == 0 ? IconColor : 0xFFDBDBE5, x + S(12), y + S(8) + i * step);
    }

    void DrawArrange(Gfx g, Arrangement action, uint color, float x, float y)
    {
        bool vertical = action is Arrangement.Top or Arrangement.CenterY or Arrangement.Bottom or Arrangement.SpaceY;
        void Bar(float a, float b, float w, float h, uint fill) =>
            g.FillRect(fill, x + S(vertical ? b : a), y + S(vertical ? a : b), S(vertical ? h : w), S(vertical ? w : h));
        if (action is Arrangement.SpaceX or Arrangement.SpaceY)
        {
            Bar(-10, -8, 4, 16, color);
            Bar(-2, -6, 4, 12, color);
            Bar(6, -8, 4, 16, color);
            return;
        }
        int side = (int)action % 3;
        Bar(side == 0 ? -10 : side == 1 ? -0.5f : 9, -10, 1.5f, 20, 0xFFBEAEFF);
        Bar(side == 0 ? -7 : side == 1 ? -8 : -9, -6, 16, 5, color);
        Bar(side == 0 ? -7 : side == 1 ? -5 : -3, 2, 10, 5, color);
    }

    void DrawItem(Gfx g, ToolbarItem it, uint fg, bool hover)
    {
        var b = it.Bounds;
        float cx = (b.Left + b.Right) / 2f, cy = (b.Top + b.Bottom) / 2f;
        float r = S(8); // 아이콘 반경

        switch (it.Kind)
        {
            case ItemKind.Favorite:
                if (Services.AppSettings.Current.ShapePresets.ElementAtOrDefault(it.Value) is { } preset)
                    StyleSample(g, preset, cx, cy, _s);
                break;
            case ItemKind.Painter:
                g.FillRoundRect(fg, cx-S(10), cy-S(10), S(17), S(8), S(2));
                g.Line(fg, 1.7f*_s, cx+S(6),cy-S(6),cx+S(10),cy-S(6));
                g.Line(fg, 1.7f*_s, cx+S(10),cy-S(6),cx+S(10),cy+S(1));
                g.Line(fg, 1.7f*_s, cx+S(10),cy+S(1),cx,cy+S(3));
                g.Line(fg, 3.6f*_s, cx,cy+S(3),cx,cy+S(10));
                break;
            case ItemKind.Styles:
                if (!StylesOpen) g.FillRoundRect(hover ? 0xFF555569 : 0xFF41414F, b.Left, b.Top, b.Width, b.Height, S(6));
                g.CenterText(T("스타일", "Styles"), _label!, fg, b.Left, b.Top, b.Width-S(13), b.Height);
                g.FillPolygon(fg, [new(cx+S(20),cy-S(2)),new(cx+S(28),cy-S(2)),new(cx+S(24),cy+S(3))]);
                break;
            case ItemKind.Pin:
                Icons.Draw(g,IconKind.Pin,cx,cy,S(18),fg);
                break;
            case ItemKind.Photo:
            {
                var photoIcon = it.Value == (int)PhotoTool.Cutout ? IconKind.Cutout : IconKind.Enhance;
                Icons.Draw(g, photoIcon, cx, _showKeys ? b.Top + S(16) : cy, S(19), fg);
                break;
            }
            case ItemKind.Canvas:
                g.FillRoundRect(hover ? 0xFF555569 : 0xFF41414F, b.Left, b.Top, b.Width, b.Height, S(6));
                CenterText(g, T("캔버스", "Canvas"), _label!, fg, b);
                break;
            case ItemKind.Duplicate:
                g.RoundRect(fg, 1.5f*_s, cx-S(9), cy-S(9), S(13), S(13), S(2));
                g.FillRoundRect(0xFF2C2C36, cx-S(4), cy-S(4), S(13), S(13), S(2));
                g.RoundRect(fg, 1.5f*_s, cx-S(4), cy-S(4), S(13), S(13), S(2));
                break;
            case ItemKind.Arrange:
                DrawArrange(g, (Arrangement)it.Value, fg, cx, cy);
                break;
            case ItemKind.Tool:
                DrawToolIcon(g, (Tool)it.Value, fg, cx, cy, r);
                break;

            case ItemKind.Options:
                string title = Context switch
                {
                    Tool.Arrow => T("선", "Line"), Tool.Number => T("번호", "Number"),
                    Tool.Sticker => T("스티커", "Sticker"), _ => T("가리기", "Hide")
                };
                g.FillRoundRect(hover ? 0xFF555569 : 0xFF41414F, b.Left, b.Top, b.Width, b.Height, S(6));
                if (Context == Tool.Rect)
                {
                    DrawShapeIcon(g, ShapeIndex, cx - S(6), cy, _s, fg);
                    g.FillPolygon(fg, [new(cx+S(9),cy-S(2)), new(cx+S(17),cy-S(2)), new(cx+S(13),cy+S(2))]);
                }
                else CenterText(g, title + " ▾", _label!, fg, b);
                break;
            case ItemKind.Line:
                bool route = it.Value < 3;
                int extent = Math.Min(S(9), b.Width / 2 - S(2));
                var line = new ArrowAnnotation
                {
                    Color = fg, Width = S(2), DetailScale = _s,
                    Route = route ? (LineRoute)it.Value : LineRoute.Straight,
                    Start = it.Value is >= 4 and < 8 ? (LineEnd)(it.Value % 4) : LineEnd.Plain,
                    End = it.Value >= 8 ? (LineEnd)(it.Value % 4) : LineEnd.Plain,
                    From = new(cx - extent, cy + (route ? S(6) : 0)), To = new(cx + extent, cy - (route ? S(6) : 0))
                };
                line.Draw(null!, g);
                break;
            case ItemKind.InsertImage:
                Icons.Draw(g, IconKind.Picture, cx - S(2), cy - S(1), S(19), fg);
                g.FillEllipse(0xFF353142, cx + S(2), cy, S(13), S(13));
                g.Line(0xFFC8BDFF, S(2), cx + S(4), cy + S(6), cx + S(13), cy + S(6));
                g.Line(0xFFC8BDFF, S(2), cx + S(8.5f), cy + S(1.5f), cx + S(8.5f), cy + S(10.5f));
                break;
            case ItemKind.Color:
            {
                float d = S(hover ? 18 : 16);
                float ring = S(22);
                g.Ellipse(0xFFFFFFFF, S(2), cx - ring / 2, cy - ring / 2, ring, ring);
                g.FillEllipse(0xFFBBBBBB, cx - d / 2, cy - d / 2, d, d);
                g.FillEllipse(CurrentColor, cx - d / 2, cy - d / 2, d, d);
                if (CurrentColor == 0xFF1C1C1C) g.Ellipse(0xFF5A5A64, 1, cx - d / 2, cy - d / 2, d, d);
                break;
            }

            case ItemKind.Thickness:
            {
                float d = S(4 + it.Value * 4);
                g.FillEllipse(fg, cx - d / 2, cy - d / 2, d, d);
                break;
            }

            case ItemKind.MaskView:
                CenterText(g, MaskResultVisible ? T("영역 추가", "Add area") : T("결과 보기", "View result"), _label!, fg, b);
                break;
            case ItemKind.FontSize:
                if (it.Value != 0) CenterText(g, it.Value < 0 ? "A−" : "A+", _label!, fg, b);
                else
                {
                    g.FillRoundRect(SizeDraft != null && ReplaceSize ? 0xFF554889 : 0xFF1D1D26,
                        b.Left, b.Top + S(3), b.Width, b.Height - S(6), S(5));
                    g.RoundRect(SizeDraft != null || hover ? Accent : 0xFF51515E, _s,
                        b.Left, b.Top + S(3), b.Width, b.Height - S(6), S(5));
                    CenterText(g, SizeDraft ?? $"{TextSize:0.#}", _label!, fg, b);
                    if (SizeDraft != null && !ReplaceSize)
                    {
                        float caret = cx + g.MeasureWidth(SizeDraft, _label!) / 2 + S(1);
                        g.Line(fg, _s, caret, cy - S(8), caret, cy + S(8));
                    }
                }
                break;

            case ItemKind.Zoom:
                CenterText(g, it.Value < 0 ? "−" : it.Value > 0 ? "+" : $"{ZoomPercent}%",
                    it.Value == 0 ? _label! : _iconT!, fg, b);
                break;
            case ItemKind.Undo:
            case ItemKind.Redo:
                Icons.Draw(g, it.Kind == ItemKind.Undo ? IconKind.Undo : IconKind.Redo, cx, cy, S(16), fg);
                break;

            default:
                var icon = it.Kind switch
                {
                    ItemKind.OpenImage => IconKind.OpenFile,
                    ItemKind.History => IconKind.Clock,
                    ItemKind.Copy => IconKind.Copy,
                    ItemKind.SaveAs => IconKind.Save,
                    ItemKind.OpenFolder => IconKind.Folder,
                    ItemKind.Settings => IconKind.Sliders,
                    ItemKind.Done => IconKind.Check,
                    _ => throw new ArgumentOutOfRangeException()
                };
                if (!_actionNames)
                {
                    Icons.Draw(g, icon, cx, _showKeys ? b.Top + S(16) : cy, S(18), it.Kind == ItemKind.Done ? 0xFFFFFFFF : fg);
                    break;
                }
                string text = ActionName(it.Kind);
                if (_showKeys && it.Kind is (ItemKind.History or ItemKind.OpenFolder or ItemKind.Settings))
                {
                    Icons.Draw(g, icon, cx, b.Top + S(16), S(16), fg);
                    g.CenterText(text, _preset!, fg, b.Left, b.Bottom - S(22), b.Width, S(18));
                    break;
                }
                if (it.Kind == ItemKind.Done) fg = 0xFFFFFFFF;
                Icons.Label(g, b, icon, S(16), S(8), text, _action!, fg);
                break;
        }
    }

    void DrawToolIcon(Gfx g, Tool tool, uint fg, float cx, float cy, float r)
    {
        switch (tool)
        {
            case Tool.Objects:
                g.FillPolygon(fg, [new(cx - r * 0.65f, cy - r), new(cx - r * 0.65f, cy + r),
                    new(cx - r * 0.05f, cy + r * 0.4f), new(cx + r * 0.45f, cy + r * 1.1f),
                    new(cx + r * 0.85f, cy + r * 0.8f), new(cx + r * 0.35f, cy + r * 0.1f),
                    new(cx + r, cy - r * 0.05f)]);
                break;
            case Tool.Select:
            {
                // 점선 사각형 (영역 선택)
                float x0 = cx - r, y0 = cy - r * 0.8f, x1 = cx + r, y1 = cy + r * 0.8f, w = S(1.6f);
                float dash = (x1 - x0) / 5;
                for (int i = 0; i < 5; i += 2)
                {
                    g.Line(fg, w, x0 + dash * i, y0, x0 + dash * (i + 1), y0);
                    g.Line(fg, w, x0 + dash * i, y1, x0 + dash * (i + 1), y1);
                }
                float vd = (y1 - y0) / 3;
                for (int i = 0; i < 3; i += 2)
                {
                    g.Line(fg, w, x0, y0 + vd * i, x0, y0 + vd * (i + 1));
                    g.Line(fg, w, x1, y0 + vd * i, x1, y0 + vd * (i + 1));
                }
                break;
            }
            case Tool.Arrow:
                new ArrowAnnotation { Color = fg, Width = S(2), From = new(cx - r, cy + r), To = new(cx + r, cy - r) }.Draw(null!, g);
                g.FillPolygon(fg, [new(cx + S(4), cy + S(6)), new(cx + S(10), cy + S(6)), new(cx + S(7), cy + S(9))]);
                break;
            case Tool.Rect:
                g.Rect(fg, S(2), cx - r, cy - r * 0.75f, r * 2, r * 1.5f);
                break;
            case Tool.Pen:
                Pencil(g, fg, cx, cy, r);
                break;
            case Tool.Highlighter:
                Marker(g, fg, cx, cy, r);
                break;
            case Tool.Number:
            {
                g.Ellipse(fg, S(1.6f), cx - r, cy - r, r * 2, r * 2);
                CenterText(g, "1", _iconT!, fg, new RECT((int)(cx - r), (int)(cy - r), (int)(cx + r), (int)(cy + r)));
                break;
            }
            case Tool.Sticker:
                Stickers.Draw(g, StickerKind.Smile, cx, cy, r * 2.3f);
                break;
            case Tool.Text:
                CenterText(g, "T", _iconT!, fg, new RECT((int)(cx - r * 2), (int)(cy - r * 2), (int)(cx + r * 2), (int)(cy + r * 2)));
                break;
            case Tool.Mosaic:
            {
                float c = r * 2 / 3;
                for (int y = 0; y < 3; y++)
                    for (int x = 0; x < 3; x++)
                        g.FillRect(((x + y) & 1) == 0 ? fg : (fg & 0x00FFFFFF) | 0x66000000,
                            cx - r + x * c, cy - r + y * c, c, c);
                break;
            }
        }
    }

    /// <summary>45° 기울어진 점을 계산 (아이콘을 대각선으로 눕히기 위해). x = 길이 방향, y = 폭 방향.</summary>
    static PointF Diag(float cx, float cy, float x, float y)
    {
        const float k = 0.70710678f; // cos 45°
        return new PointF(cx + (x + y) * k, cy + (y - x) * k);
    }

    /// <summary>연필: 왼쪽 아래를 향한 뾰족한 심 + 몸통 + 지우개.</summary>
    void Pencil(Gfx g, uint fg, float cx, float cy, float r)
    {
        float L = r * 2.5f, W = r * 0.62f, tip = r * 0.7f, cap = r * 0.45f;
        float x0 = -L / 2, x1 = x0 + tip, x2 = L / 2 - cap, x3 = L / 2, h = W / 2;
        g.FillPolygon(fg, [Diag(cx, cy, x0, 0), Diag(cx, cy, x1, -h), Diag(cx, cy, x1, h)]);
        g.FillPolygon((fg & 0x00FFFFFF) | 0x55000000, [Diag(cx, cy, x1, -h), Diag(cx, cy, x2, -h), Diag(cx, cy, x2, h), Diag(cx, cy, x1, h)]);
        g.FillPolygon(fg, [Diag(cx, cy, x2 + S(1), -h), Diag(cx, cy, x3, -h), Diag(cx, cy, x3, h), Diag(cx, cy, x2 + S(1), h)]);
        var outline = Gfx.NewPath();
        Gfx.AddPolygon(outline, [Diag(cx, cy, x0, 0), Diag(cx, cy, x1, -h), Diag(cx, cy, x3, -h), Diag(cx, cy, x3, h), Diag(cx, cy, x1, h)]);
        g.DrawPath(outline, fg, S(1.4f));
        Gfx.DeletePath(outline);
    }

    /// <summary>형광펜: 굵은 몸통 + 비스듬한 납작 심(현재 색) + 아래에 반투명 칠한 자국.</summary>
    void Marker(Gfx g, uint fg, float cx, float cy, float r)
    {
        uint ink = CurrentColor == 0xFF1C1C1C ? 0xFFFFC53D : CurrentColor;
        g.Line((ink & 0x00FFFFFF) | 0x99000000, S(5), cx - r * 1.05f, cy + r * 0.95f, cx + r * 0.2f, cy + r * 0.95f);
        float L = r * 2.0f, W = r * 0.95f, tip = r * 0.55f;
        float x0 = -L / 2 - r * 0.15f, x1 = x0 + tip, x3 = L / 2, h = W / 2;
        float ox = cx + r * 0.12f, oy = cy - r * 0.12f;
        g.FillPolygon(ink, [Diag(ox, oy, x0, -h * 0.15f), Diag(ox, oy, x0 + tip * 0.35f, -h * 0.55f), Diag(ox, oy, x1, -h * 0.55f), Diag(ox, oy, x1, h * 0.55f), Diag(ox, oy, x0, h * 0.35f)]);
        var body = Gfx.NewPath();
        Gfx.AddPolygon(body, [Diag(ox, oy, x1, -h), Diag(ox, oy, x3, -h), Diag(ox, oy, x3, h), Diag(ox, oy, x1, h)]);
        g.FillPath(body, (fg & 0x00FFFFFF) | 0x40000000);
        g.DrawPath(body, fg, S(1.4f));
        Gfx.DeletePath(body);
        g.Line(fg, S(1.4f), Diag(ox, oy, x1 + r * 0.5f, -h).X, Diag(ox, oy, x1 + r * 0.5f, -h).Y, Diag(ox, oy, x1 + r * 0.5f, h).X, Diag(ox, oy, x1 + r * 0.5f, h).Y);
    }

    static void CenterText(Gfx g, string text, GdiFont font, uint color, RECT b)
    {
        float w = g.MeasureWidth(text, font), h = g.LineHeight(font);
        g.Text(text, font, color, (b.Left + b.Right - w) / 2, (b.Top + b.Bottom - h) / 2);
    }

    public void Dispose()
    {
        _label?.Dispose(); _iconT?.Dispose(); _action?.Dispose(); _preset?.Dispose();
        _label = _iconT = _action = _preset = null;
    }
}

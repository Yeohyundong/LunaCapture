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
    static readonly string[] PaletteNames = ["빨강", "주황", "노랑", "초록", "파랑", "보라", "검정", "흰색"];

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
        OutputTarget.Objects => "객체 복사",
        OutputTarget.Region => "영역 복사",
        _ => "복사"
    };
    string SaveLabel => SaveRegion ? "영역 저장" : "저장";
    public bool ShowMaskView, MaskResultVisible;
    public bool MaskThickness, MaskThicknessEnabled;

    float _s = 1f, _dpi = 1f;
    GdiFont? _label, _iconT, _action, _preset;
    bool _actionIcons, _showKeys;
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

    internal static readonly (Tool Tool, string Key, string Tip)[] Tools =
    [
        (Tool.Objects, "V", "Ctrl+클릭이나 드래그로 여러 객체 선택하기"),
        (Tool.Select, "E", "복사하거나 자를 영역 선택하기"),
        (Tool.Rect, "R", "도형과 말풍선 그리기"),
        (Tool.Arrow, "A", "선 그리기 — 직선은 Shift를 누르고 끌면 15°씩 맞춰져요."),
        (Tool.Pen, "P", "펜 — Shift를 누르고 끌면 가로선이나 세로선을 그려요."),
        (Tool.Highlighter, "H", "형광펜 — Shift를 누르고 끌면 가로선이나 세로선을 그려요."),
        (Tool.Text, "T", "텍스트"),
        (Tool.Number, "N", "번호 넣기"),
        (Tool.Sticker, "S", "이모지와 스티커 넣기"),
        (Tool.Mosaic, "M", "모자이크, 블러, 딤드로 가리기")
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
        _actionIcons = width >= S(1530);
        bool shortActions = width < S(1100);
        int regular = _actionIcons ? 76 : shortActions ? 40 : 54;
        int wide = _actionIcons ? 108 : shortActions ? 74 : 82;
        int folderWidth = width < S(920) ? 34 : wide;
        int actions = width - S(8) - 3 * S(regular) - 3 * S(wide) - S(folderWidth) - gap * 6;
        int side = _showKeys ? 45 : 32;
        int views = 4*S(side) + S(58) + S(10) + 4*gap;
        int leftEnd = compact ? actions : actions - S(12) - views;
        int insertWidth = _showKeys ? 46 : 40;
        int pinWidth = _showKeys ? 46 : 34;
        // 첫 줄에는 도구, 그림 삽입, 사진 처리 두 개와 고정을 항상 남긴다.
        int free = leftEnd - x - S(8) - S(insertWidth) - S(pinWidth) - (Tools.Length + 4)*gap - S(8);
        int room = free - Tools.Length*S(26);
        int labeled = showKeys ? 62 : 70;
        int photoWidth = !showKeys && room >= 2*S(96) ? 96 : room >= 2*S(labeled) ? labeled : 30;
        free -= 2*S(photoWidth);
        while (button > 18 && S(button)*Tools.Length > free) button--;
        foreach (var tool in Tools)
        {
            if (tool.Tool == Tool.Rect) x += S(8);
            Add(ItemKind.Tool, (int)tool.Tool, button, tool.Tip, tool.Key);
        }
        Add(ItemKind.InsertImage, 0, insertWidth, "현재 이미지 위에 그림 추가하기", "Ctrl+I");
        Add(ItemKind.Photo, (int)PhotoTool.Cutout, photoWidth, "배경 제거");
        Add(ItemKind.Photo, (int)PhotoTool.Enhance, photoWidth, "화질 개선");
        Add(ItemKind.Pin, 0, pinWidth, "사진을 다른 창 위에 고정하기", "Ctrl+P");
        x = actions;
        Add(ItemKind.OpenImage, 0, wide, "다른 이미지로 새 편집 시작하기", "Ctrl+O");
        Add(ItemKind.History, 0, regular, "캡처 기록 패널 열기/닫기");
        Add(ItemKind.Copy, 0, wide, "복사하기", "Ctrl+C");
        Add(ItemKind.SaveAs, 0, wide, "다른 이름으로 저장하기", "Ctrl+S");
        Add(ItemKind.OpenFolder, 0, folderWidth, "캡처 사진 저장 폴더 열기");
        Add(ItemKind.Settings, 0, regular, "설정 열기");
        Add(ItemKind.Done, 0, regular, "편집 창 닫기", "Enter");

        // 폭이 좁아지면 되돌리기와 확대 도구만 속성 줄 오른쪽으로 옮긴다.
        if (compact)
        {
            top = MainHeight + S(1);
            bottom = Height - S(1);
        }
        x = (compact ? width - S(8) : actions - S(12)) - views;
        int viewLeft = x;
        Add(ItemKind.Undo, 0, side, "되돌리기", "Ctrl+Z");
        Add(ItemKind.Redo, 0, side, "다시 실행", "Ctrl+Y");
        x += S(10);
        Add(ItemKind.Zoom, -1, side, "축소", "Ctrl+−");
        Add(ItemKind.Zoom, 0, 58, "화면에 맞추기", "Ctrl+0");
        Add(ItemKind.Zoom, 1, side, "확대", "Ctrl++");
        top = MainHeight + S(6);
        bottom = Height - S(6);
        x = S(8);
        bool narrow = tight && showKeys && selectionCount == 1;
        if (context is Tool.Rect or Tool.Number or Tool.Sticker or Tool.Mosaic or Tool.Arrow)
        {
            string options = context switch
            {
                Tool.Rect => "도형과 말풍선", Tool.Number => "번호", Tool.Sticker => "스티커",
                Tool.Arrow => "선", _ => "가리기"
            };
            Add(ItemKind.Options, 0, context == Tool.Rect ? 50 : context == Tool.Arrow ? 46 : 68, options + " 설정 열기");
            x += S(5);
        }
        if (shapes)
        {
            Add(ItemKind.ShapeColor, 0, narrow ? 36 : 40, "채우기 색상과 불투명도");
            Add(ItemKind.ShapeColor, 1, narrow ? 36 : 40, "테두리 색상과 불투명도");
            x += S(8);
        }
        if (!shapes && context is not (Tool.Sticker or Tool.Select or Tool.Objects))
            Add(ItemKind.Color, 0, 38, "색상 고르기");
        if (context is not (Tool.Text or Tool.Select or Tool.Objects))
        {
            for (int i = 0; i < 3; i++)
                Add(ItemKind.Thickness, i, narrow ? 28 : 32, i == 0 ? "얇게" : i == 1 ? "보통" : "굵게", (i + 1).ToString());
            x += S(6);
        }
        if (context == Tool.Mosaic) Add(ItemKind.MaskView, 0, 148, "영역 추가와 결과 보기 전환", "Space");
        if (context is Tool.Text or Tool.Rect or Tool.Number)
        {
            Add(ItemKind.FontSize, -1, 26, "글자 크기 줄이기 (최소 8)");
            Add(ItemKind.FontSize, 0, 58, "글자 크기 입력 (8~144)");
            Add(ItemKind.FontSize, 1, 26, "글자 크기 키우기 (최대 144)");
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
            Add(ItemKind.Duplicate, 0, showKeys ? 84 : 36, "선택한 객체 복제하기", "Ctrl+D");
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
            Add(ItemKind.Styles, 0, tight && showKeys ? 62 : 76, "도형 스타일 적용하거나 저장하기");
        }
        if (painter)
        {
            x += S(4);
            Add(ItemKind.Painter, 0, 34, "서식 복사 후 다른 대상 클릭하기 (Ctrl+Alt+C로 복사, Ctrl+Alt+V로 적용)");
        }
        if (showStyles)
        {
            var saved = Services.AppSettings.Current.ShapePresets;
            for (int i = 0; i < Math.Min(3, saved.Count) && x + S(34) <= limit; i++)
                Add(ItemKind.Favorite, i, 32, $"저장한 스타일 {i+1} 적용");
        }
        _statusLeft = x + S(8);
        x = (compact ? viewLeft : width) - S(canvasWidth) - S(10);
        _statusRight = x - S(6);
        Add(ItemKind.Canvas, 0, canvasWidth, "크기 변경 (Ctrl+R), 여백 늘리기, 새 캔버스, 이어 붙이기");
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
            (OutputTarget.Objects, "객체 복사", "저장"),
            (OutputTarget.Region, "영역 복사", "영역 저장"),
            (OutputTarget.Whole, "복사", "저장")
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
                foreach (var item in toolbar.Items.Where(x => x.Kind is ItemKind.Copy or ItemKind.SaveAs))
                {
                    int space = item.Bounds.Width - (toolbar._actionIcons ? toolbar.S(16) + toolbar.S(8) : 0);
                    foreach (string label in new[] { "객체 복사", "영역 복사", "복사", "영역 저장", "저장" })
                        if (measure.MeasureWidth(label, toolbar._action!) > space)
                            throw new Exception($"출력 버튼 글자 잘림 {label} {width} / {scale}");
                }
                var open = toolbar.Items.Single(x => x.Kind == ItemKind.OpenImage);
                var insert = toolbar.Items.Single(x => x.Kind == ItemKind.InsertImage);
                var pin = toolbar.Items.Single(x => x.Kind == ItemKind.Pin);
                int previous = insert.Bounds.Right;
                foreach (var tool in new[] { PhotoTool.Cutout, PhotoTool.Enhance })
                {
                    var photo = toolbar.Items.Single(t => t.Kind == ItemKind.Photo && t.Value == (int)tool);
                    var b = photo.Bounds;
                    var label = showKeys ? toolbar._preset! : toolbar._label!;
                    if (b.Left < previous || b.Right > pin.Bounds.Left || b.Bottom > toolbar.MainHeight ||
                        b.Width < toolbar.S(30) || width >= 1000 && b.Width == toolbar.S(30) ||
                        b.Width > toolbar.S(30) && measure.MeasureWidth(photo.Tip, label) +
                            (b.Width >= toolbar.S(96) ? toolbar.S(18) + toolbar.S(6) : 0) > b.Width)
                        throw new Exception($"사진 도구 배치 오류 {tool} {width} / {scale} / {showKeys}");
                    previous = b.Right;
                }
                if (pin.Key != "Ctrl+P" || pin.Bounds.Left < insert.Bounds.Right || pin.Bounds.Right > open.Bounds.Left)
                    throw new Exception($"화면 고정 버튼 위치 오류 {width} / {scale}");
                if (open.Bounds.Width < toolbar.S(74) || insert.Bounds.Width < toolbar.S(40) ||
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
                g.CenterText(it.Value == 4 ? "시작점" : "끝점", _label!, 0xFFD2D2E0,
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
                { Kind: ItemKind.Pin } when SaveRegion => "선택 영역만 화면에 고정하기 (Ctrl+P)",
                { Kind: ItemKind.Thickness } when MaskThicknessEnabled => $"강조선 두께 ({hovered.Value + 1})",
                { Kind: ItemKind.Thickness } when MaskThickness => "바깥쪽을 가릴 때 강조선 두께를 바꿀 수 있어요.",
                _ => Hint(hovered),
            };
        }
        if (FileTipVisible) return;
        if (text.Length == 0 && Context is Tool.Objects or Tool.Select)
            text = SelectionCount > 1 ? $"{SelectionCount}개 선택" :
                Context == Tool.Objects ? "Ctrl을 누르고 클릭하거나 드래그로 감싸세요." : "복사하거나 자를 곳을 드래그하세요.";
        if (_showKeys && text.Length == 0 && _statusRight - _statusLeft >= S(166) && RepeatKey?.Invoke() is { } shortcut)
            text = $"직전 영역 다시 캡처 ({shortcut})";
        if (text.Length == 0) return;
        if (g.MeasureWidth(text, _label!) <= _statusRight - _statusLeft)
            g.Text(text, _label!, 0xFFCFCFDE, _statusLeft, MainHeight + S(22) - g.LineHeight(_label!) / 2);
        else if ((uint)HoverIndex < Items.Count) _hoverTip = text;
        else _statusBelow = OutputStatus;
    }

    string? AvailableKey(ToolbarItem item) => EditingNumber || SizeDraft != null ||
        Typing && item.Kind is ItemKind.Tool or ItemKind.InsertImage or ItemKind.Thickness or ItemKind.Done ||
        item.Kind == ItemKind.Thickness && MaskThickness && !MaskThicknessEnabled ? null : item.Key;

    string Hint(ToolbarItem item) => AvailableKey(item) is { } key ? $"{item.Tip} ({key})" : item.Tip;

    bool FileTipVisible => HoverIndex >= 0 && HoverIndex < Items.Count &&
        Items[HoverIndex].Kind is ItemKind.OpenImage or ItemKind.InsertImage or ItemKind.Photo or ItemKind.Copy or ItemKind.SaveAs or ItemKind.Done;

    // 폭에 따라 상태 문구가 생략돼도 열기와 삽입의 차이를 같은 위치에 안내한다.
    public void DrawFileTip(Gfx g, int width)
    {
        if (!FileTipVisible && !_statusBelow && _hoverTip == null) return;
        var item = _statusBelow ? default : Items[HoverIndex];
        string tip = _statusBelow ? Status : _hoverTip ?? item.Kind switch
        {
            ItemKind.Photo when ImageSelected => "선택한 그림에만 " + item.Tip + " 적용하기",
            ItemKind.Photo when SaveRegion => item.Tip + " 후 선택한 영역만 남기기",
            ItemKind.Photo when item.Value == (int)PhotoTool.Cutout => "배경 제거\n사진의 배경을 투명하게 만들어요.",
            ItemKind.Photo => "화질 개선\n사진을 2배 또는 4배로 확대해요.",
            ItemKind.Copy or ItemKind.SaveAs or ItemKind.Done when AvailableKey(item) == null => item.Tip,
            ItemKind.Copy => CopyTarget switch
            {
                OutputTarget.Region => "선택한 영역만 복사하기 (Ctrl+C)\n전체 이미지를 복사하려면 Ctrl+Shift+C를 누르세요.",
                OutputTarget.Objects => "선택한 객체만 복사하기 (Ctrl+C)\n전체 이미지를 복사하려면 Ctrl+Shift+C를 누르세요.",
                _ => "전체 이미지 복사하기 (Ctrl+C)"
            },
            ItemKind.SaveAs => SaveRegion
                ? "선택한 영역만 저장하기 (Ctrl+S)\n전체 이미지를 저장하려면 Ctrl+Shift+S를 누르세요."
                : "전체 이미지 저장하기 (Ctrl+S)",
            ItemKind.Done when DoneTip.Length > 0 => DoneTip,
            _ => Hint(item)
        };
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
                g.CenterText("스타일", _label!, fg, b.Left, b.Top, b.Width-S(13), b.Height);
                g.FillPolygon(fg, [new(cx+S(20),cy-S(2)),new(cx+S(28),cy-S(2)),new(cx+S(24),cy+S(3))]);
                break;
            case ItemKind.Pin:
                Icons.Draw(g,IconKind.Pin,cx,cy,S(18),fg);
                break;
            case ItemKind.Photo:
            {
                var photoIcon = it.Value == (int)PhotoTool.Cutout ? IconKind.Cutout : IconKind.Enhance;
                if (b.Width == S(30)) Icons.Draw(g, photoIcon, cx, cy, S(19), fg);
                else if (_showKeys)
                {
                    Icons.Draw(g, photoIcon, cx, b.Top + S(16), S(18), fg);
                    g.CenterText(it.Tip, _preset!, fg, b.Left, b.Bottom - S(22), b.Width, S(18));
                }
                else Icons.Label(g, b, b.Width >= S(96) ? photoIcon : IconKind.None, S(18), S(6), it.Tip, _label!, fg);
                break;
            }
            case ItemKind.Canvas:
                g.FillRoundRect(hover ? 0xFF555569 : 0xFF41414F, b.Left, b.Top, b.Width, b.Height, S(6));
                CenterText(g, "캔버스", _label!, fg, b);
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
                    Tool.Arrow => "선", Tool.Number => "번호",
                    Tool.Sticker => "스티커", _ => "가리기"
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
                CenterText(g, MaskResultVisible ? "영역 추가" : "결과 보기", _label!, fg, b);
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
            case ItemKind.OpenFolder when b.Width < S(60):
                Icons.Draw(g, IconKind.Folder, cx, cy, S(17), fg);
                break;

            default:
                var (text, icon) = it.Kind switch
                {
                    ItemKind.OpenImage => ("파일 열기", IconKind.OpenFile),
                    ItemKind.History => ("기록", IconKind.Clock),
                    ItemKind.Copy => (CopyLabel, IconKind.Copy),
                    ItemKind.SaveAs => (SaveLabel, IconKind.Save),
                    ItemKind.OpenFolder => ("저장 폴더", IconKind.Folder),
                    ItemKind.Settings => ("설정", IconKind.Sliders),
                    ItemKind.Done => ("완료", IconKind.Check),
                    _ => throw new ArgumentOutOfRangeException()
                };
                if (_showKeys && it.Kind is (ItemKind.History or ItemKind.OpenFolder or ItemKind.Settings))
                {
                    Icons.Draw(g, icon, cx, b.Top + S(16), S(16), fg);
                    g.CenterText(text, _preset!, fg, b.Left, b.Bottom - S(22), b.Width, S(18));
                    break;
                }
                if (it.Kind == ItemKind.Done) fg = 0xFFFFFFFF;
                Icons.Label(g, b, _actionIcons ? icon : IconKind.None, S(16), S(8), text, _action!, fg);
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

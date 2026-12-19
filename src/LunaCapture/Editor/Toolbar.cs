using LunaCapture.Interop;

namespace LunaCapture.Editor;

internal enum ItemKind { Tool, InsertImage, Color, ShapeColor, ShapeOpacity, ShapePreset, Thickness, FontSize, Undo, Redo, Zoom, OpenImage, History, Copy, SaveAs, OpenFolder, Settings, Done }

internal struct ToolbarItem
{
    public ItemKind Kind;
    public int Value;
    public bool Inside;
    public RECT Bounds;
    public string Tip;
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
    public bool PanelVisible;
    public OutputTarget CopyTarget;
    public bool SaveRegion;
    public string DoneTip = "";
    string CopyLabel => CopyTarget switch
    {
        OutputTarget.Objects => "객체 복사",
        OutputTarget.Region => "영역 복사",
        _ => "전체 복사"
    };
    string SaveLabel => SaveRegion ? "영역 저장" : "전체 저장";
    public bool ShowMaskView, MaskResultVisible;
    public bool MaskThickness, MaskThicknessEnabled;

    float _s = 1f;
    GdiFont? _label, _iconT, _action, _preset;
    bool _actionIcons;
    public int ZoomPercent = 100;

    public void SetScale(float scale)
    {
        _s = scale;
        Dispose();
        _preset = new GdiFont(UiFonts.Medium, 12 * scale, bold: false);
        _label = new GdiFont(UiFonts.Medium, 14 * scale, bold: false);
        _action = new GdiFont(UiFonts.Medium, 16 * scale, bold: false);
        _iconT = new GdiFont(UiFonts.Family, 17 * scale, bold: true);
        Height = S(52);
    }

    int S(float v) => (int)MathF.Round(v * _s);

    public void Layout(int width, bool shapes = false)
    {
        if (ShapeControls != shapes) HoverIndex = -1;
        ShapeControls = shapes;
        Items.Clear();
        // 기본 폭(1180)에서는 파일 작업도 첫 줄에 두고, 좁은 창은 두 줄을 사용한다.
        bool compact = width < S(1490);
        bool slim = width >= S(1180) && width < S(1360);
        bool narrowRow = slim && width < S(1250);
        int btn = S(narrowRow ? 26 : width < S(860) || slim ? 28 : compact ? 30 : 36);
        int gap = S(compact ? 1 : 2), sep = S(narrowRow ? 4 : slim ? 6 : compact ? 8 : 14);
        int step = S(narrowRow ? 24 : slim ? 26 : 30);
        int top = (S(52) - btn) / 2;
        int x = S(8);

        void Add(ItemKind kind, int value, int w, string tip)
        {
            Items.Add(new ToolbarItem { Kind = kind, Value = value, Bounds = new RECT(x, top, x + w, top + btn), Tip = tip });
            x += w + gap;
        }

        Add(ItemKind.Tool, (int)Tool.Objects, btn, "드래그해서 여러 객체 선택하기 (V)");
        Add(ItemKind.Tool, (int)Tool.Rect, btn, "도형과 말풍선 그리기 (R)");
        Add(ItemKind.Tool, (int)Tool.Select, btn, "복사하거나 자를 영역 선택하기 (E)");
        Add(ItemKind.Tool, (int)Tool.Arrow, btn, "직선, 꺾인선, 곡선 그리기 (A)");
        Add(ItemKind.Tool, (int)Tool.Pen, btn, "펜 (P)");
        Add(ItemKind.Tool, (int)Tool.Highlighter, btn, "형광펜 (H)");
        Add(ItemKind.Tool, (int)Tool.Text, btn, "텍스트 (T)");
        Add(ItemKind.Tool, (int)Tool.Number, btn, "번호 넣기 (N)");
        Add(ItemKind.Tool, (int)Tool.Sticker, btn, "이모지와 스티커 넣기 (S)");
        Add(ItemKind.InsertImage, 0, S(width < S(900) || narrowRow ? 40 : slim ? 64 : 92), "현재 이미지 위에 그림 추가하기 (Ctrl+I)");
        Add(ItemKind.Tool, (int)Tool.Mosaic, btn, "모자이크, 블러, 딤드로 가리기 (M)");
        x += sep;
        if (!shapes)
        {
            Add(ItemKind.Color, 0, S(slim ? 30 : 36), "색상 고르기");
            x += sep;
        }
        Add(ItemKind.Thickness, 0, step, "얇게 (1)");
        Add(ItemKind.Thickness, 1, step, "보통 (2)");
        Add(ItemKind.Thickness, 2, step, "굵게 (3)");
        x += sep;
        Add(ItemKind.FontSize, -1, step, "글자 크기 줄이기 (최소 8)");
        Add(ItemKind.FontSize, 0, S(slim ? 56 : 64), "선택하거나 입력 중인 글자의 크기");
        Add(ItemKind.FontSize, 1, step, "글자 크기 키우기 (최대 144)");
        x += sep;
        Add(ItemKind.Undo, 0, btn, "되돌리기 (Ctrl+Z)");
        Add(ItemKind.Redo, 0, btn, "다시 실행 (Ctrl+Y)");
        x += sep;
        Add(ItemKind.Zoom, -1, S(slim ? 24 : 27), "축소 (Ctrl+−)");
        Add(ItemKind.Zoom, 0, S(slim ? 52 : 57), "화면에 맞추기 (Ctrl+0)");
        Add(ItemKind.Zoom, 1, S(slim ? 24 : 27), "확대 (Ctrl++)");
        int leftEnd = x;

        // 너비가 충분하면 아이콘을 함께 표시한다. 작은 화면에서도 설정·완료를 창 밖으로 밀지 않는다.
        int ActionsWidth(int regular, int folder) => regular * 3 + folder * 4 + gap * 6 + S(10);
        int iconButton = S(compact ? 70 : 76), iconFolder = S(compact ? 102 : 108);
        _actionIcons = width >= leftEnd + S(12) + ActionsWidth(iconButton, iconFolder);
        bool tight = width < leftEnd + S(8) + ActionsWidth(S(56), S(84));
        int tw = _actionIcons ? iconButton : S(tight ? 44 : 56);
        int folder = _actionIcons ? iconFolder : S(tight ? 74 : 84);
        int rightWidth = ActionsWidth(tw, folder);
        bool wrap = width < leftEnd + S(8) + rightWidth;
        if (wrap)
        {
            tw = S(58);
            folder = S(90);
            rightWidth = ActionsWidth(tw, folder);
        }
        // 좁은 창에서는 버튼 너비를 유지하고, 여유가 있으면 버튼 사이를 먼저 띄운다.
        int spare = wrap ? width - rightWidth : width - leftEnd - rightWidth - S(12);
        gap += Math.Clamp(spare / 6, 0, S(6) - gap);
        rightWidth = ActionsWidth(tw, folder);
        Height = S(wrap ? 94 : 52);
        btn = S(36);
        top = Height - S(8) - btn;
        x = width - rightWidth;
        Add(ItemKind.OpenImage, 0, folder, "다른 이미지로 새 편집 시작하기 (Ctrl+O)");
        Add(ItemKind.History, 0, tw, "캡처 기록 패널 열기/닫기");
        Add(ItemKind.Copy, 0, folder, "복사하기 (Ctrl+C)");
        Add(ItemKind.SaveAs, 0, folder, "다른 이름으로 저장하기 (Ctrl+S)");
        Add(ItemKind.OpenFolder, 0, folder, "캡처 사진 저장 폴더 열기");
        Add(ItemKind.Settings, 0, tw, "설정 열기");
        Add(ItemKind.Done, 0, tw, "편집 창 닫기 (Enter)");

        MinWidth = S(820);
        MainHeight = Height;
        if (shapes) LayoutShapeControls(width);
    }

    public int HitTest(int x, int y)
    {
        for (int i = 0; i < Items.Count; i++)
        {
            var b = Items[i].Bounds;
            if (ShowMaskView && Items[i] is { Kind: ItemKind.FontSize, Value: -1 })
                b.Right = Items[i + 2].Bounds.Right;
            if (x >= b.Left && x < b.Right && y >= b.Top && y < b.Bottom) return i;
        }
        return -1;
    }

    internal static void TestLayout()
    {
        using var toolbar = new Toolbar();
        using var surface = new LunaCapture.Graphics.GdiSurface(1, 1);
        using var measure = new Gfx(surface.Dc);
        foreach (float scale in new[] { 1f, 1.25f, 1.5f, 1.75f, 2f })
        {
            toolbar.SetScale(scale);
            foreach (bool shapes in new[] { false, true })
            foreach (int width in new[] { 820, 859, 860, 899, 900, 960, 1024, 1179, 1180, 1200, 1249, 1250, 1280, 1299, 1300, 1350, 1360, 1440, 1490, 1600, 1920 })
            {
                int pixels = toolbar.S(width);
                toolbar.Layout(pixels, shapes);
                if (shapes) toolbar.TestShapeControls();
                if (width >= 1180 && toolbar.MainHeight != toolbar.S(52))
                    throw new Exception($"툴바 기본 폭 줄바꿈 {width} / {scale}");
                foreach (var item in toolbar.Items.Where(x => x.Kind is ItemKind.Copy or ItemKind.SaveAs))
                {
                    int space = item.Bounds.Width - (toolbar._actionIcons ? toolbar.S(16) + toolbar.S(8) : 0);
                    foreach (string label in new[] { "객체 복사", "영역 복사", "전체 복사", "영역 저장", "전체 저장" })
                        if (measure.MeasureWidth(label, toolbar._action!) > space)
                            throw new Exception($"출력 버튼 글자 잘림 {label} {width} / {scale}");
                }
                var open = toolbar.Items.Single(x => x.Kind == ItemKind.OpenImage);
                var insert = toolbar.Items.Single(x => x.Kind == ItemKind.InsertImage);
                if (open.Bounds.Width < toolbar.S(74) || insert.Bounds.Width < toolbar.S(40) ||
                    (insert.Bounds.Bottom > open.Bounds.Top && insert.Bounds.Right >= open.Bounds.Left) ||
                    !open.Tip.Contains("Ctrl+O") || !insert.Tip.Contains("Ctrl+I"))
                    throw new Exception($"파일 열기와 그림 삽입 버튼 확인 필요 {width} / {scale}");
                for (int i = 0; i < toolbar.Items.Count; i++)
                {
                    var b = toolbar.Items[i].Bounds;
                    if (b.Left < 0 || b.Right > pixels || b.Top < 0 || b.Bottom > toolbar.Height ||
                        toolbar.HitTest(b.Left, b.Top) != i || toolbar.HitTest(b.Right - 1, b.Bottom - 1) != i)
                        throw new Exception($"툴바 버튼 배치 오류 {width} / {scale} / {toolbar.Items[i].Kind}");
                }
            }
        }
    }

    public void Draw(Gfx g, int width)
    {
        g.FillRect(Bg, 0, 0, width, Height);
        g.FillRect(Separator, 0, Height - 1, width, 1);
        if (ShapeControls) DrawShapeDivider(g, width);
        foreach (var item in Items)
            if (item.Kind is ItemKind.Color or ItemKind.Undo || item.Kind == ItemKind.FontSize && item.Value == -1)
                g.FillRect(Separator, item.Bounds.Left - S(item.Bounds.Height < S(36) ? 4 : 8), S(15), S(1), S(22));

        for (int i = 0; i < Items.Count; i++)
        {
            var it = Items[i];
            var b = it.Bounds;
            if (it.Kind is ItemKind.ShapeColor or ItemKind.ShapeOpacity or ItemKind.ShapePreset)
            {
                DrawShapeControl(g, it, i == HoverIndex);
                continue;
            }
            // 가림 영역을 배치하는 동안 글자 크기 자리를 화면 전환에 사용한다.
            if (ShowMaskView && it.Kind == ItemKind.FontSize)
            {
                if (it.Value == -1)
                {
                    int right = Items[i + 2].Bounds.Right;
                    bool hover = HoverIndex >= i && HoverIndex <= i + 2;
                    g.FillRoundRect(hover ? 0xFF62577F : 0xFF443B5D, b.Left, b.Top, right - b.Left, b.Height, S(5));
                    g.CenterText(MaskResultVisible ? "영역 추가 (Space)" : "결과 보기 (Space)", _label!, IconColor,
                        b.Left, b.Top, right - b.Left, b.Height);
                }
                continue;
            }
            bool selected = it.Kind switch
            {
                ItemKind.Tool => it.Value == (int)CurrentTool,
                ItemKind.Thickness => (!MaskThickness || MaskThicknessEnabled) && it.Value == ThicknessIndex,
                ItemKind.History => PanelVisible,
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
            else if (selected)
                g.FillRoundRect(it.Kind == ItemKind.Thickness ? Hover : 0xFF494065, b.Left, b.Top, b.Width, b.Height, S(8));
            else if (i == HoverIndex && enabled && it.Kind != ItemKind.Color)
                g.FillRoundRect(Hover, b.Left, b.Top, b.Width, b.Height, S(8));

            uint fg = !enabled ? Dim : selected ? 0xFFDBD4FF : IconColor;
            DrawItem(g, it, fg, i == HoverIndex);
        }

        // 상태 메시지: 왼쪽 그룹과 오른쪽 버튼 사이 빈 공간에.
        _statusBelow = false;
        string text = Status;
        if (HoverIndex >= 0 && HoverIndex < Items.Count)
        {
            var hovered = Items[HoverIndex];
            text = hovered switch
            {
                { Kind: ItemKind.FontSize } when ShowMaskView => "영역 지정 ↔ 결과 보기 (Space)",
                { Kind: ItemKind.Thickness } when MaskThicknessEnabled => $"강조선 두께 ({hovered.Value + 1})",
                { Kind: ItemKind.Thickness } when MaskThickness => "바깥쪽을 가릴 때 강조선 두께를 바꿀 수 있어요.",
                _ => hovered.Tip,
            };
        }
        if (text.Length > 0 && _label != null && !FileTipVisible)
        {
            int left = MainHeight > S(52) ? S(14) : Items.Last(x => x.Kind == ItemKind.Zoom).Bounds.Right + S(16);
            int right = Items.First(x => x.Kind == ItemKind.OpenImage).Bounds.Left - S(12);
            float w = g.MeasureWidth(text, _label);
            if (w <= right - left)
                g.Text(text, _label, 0xFFC1C1CE, left, MainHeight - S(26) - g.LineHeight(_label) / 2);
            else _statusBelow = OutputStatus && HoverIndex < 0;
        }
    }

    bool FileTipVisible => HoverIndex >= 0 && HoverIndex < Items.Count &&
        Items[HoverIndex].Kind is ItemKind.OpenImage or ItemKind.InsertImage or ItemKind.Copy or ItemKind.SaveAs or ItemKind.Done;

    // 폭에 따라 상태 문구가 생략돼도 열기와 삽입의 차이를 같은 위치에 안내한다.
    public void DrawFileTip(Gfx g, int width)
    {
        if (!FileTipVisible && !_statusBelow) return;
        var item = _statusBelow ? default : Items[HoverIndex];
        string tip = _statusBelow ? Status : item.Kind switch
        {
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
            _ => item.Tip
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

    void DrawItem(Gfx g, ToolbarItem it, uint fg, bool hover)
    {
        var b = it.Bounds;
        float cx = (b.Left + b.Right) / 2f, cy = (b.Top + b.Bottom) / 2f;
        float r = S(8); // 아이콘 반경

        switch (it.Kind)
        {
            case ItemKind.Tool:
                DrawToolIcon(g, (Tool)it.Value, fg, cx, cy, r);
                break;

            case ItemKind.InsertImage:
                if (b.Width <= S(40)) CenterText(g, "삽입", _label!, fg, b);
                else if (b.Width <= S(64)) CenterText(g, "그림 삽입", _label!, fg, b);
                else Icons.Label(g, b, IconKind.Picture, S(18), S(6), "그림 삽입", _label!, fg);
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

            case ItemKind.FontSize:
                CenterText(g, it.Value < 0 ? "A−" : it.Value > 0 ? "A+" : $"{TextSize:0.#} px", _label!, fg, b);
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

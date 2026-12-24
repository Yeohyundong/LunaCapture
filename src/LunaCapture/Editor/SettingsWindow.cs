using LunaCapture.Capture;
using LunaCapture.Interop;
using LunaCapture.Services;

namespace LunaCapture.Editor;

internal enum SettingAction { Hotkeys, ToolbarChanged, Takeover, AutoUpdate, HistoryChanged, CheckUpdates, Notes, Feedback, Uninstall }

internal sealed class SettingsWindow : ValuePanel
{
    const int PanelWidth = 560, PanelHeight = 464;
    const int Margin = 24, ContentWidth = PanelWidth - 2 * Margin;
    const int ListTop = 120, RowHeight = 68, TextLeft = 40, IconTextLeft = 76;
    const uint Surface = 0xFF2A2B35, Subtle = 0xFF393A47, Lilac = 0xFFC3B8FF;
    static readonly string[] Tabs = ["캡처와 녹화", "저장과 기록", "폴더와 파일명", "시스템"];
    static readonly string[] Names = ["앱 이름 먼저", "날짜와 시간 먼저", "Luna 고정"];
    static readonly string[] Limits = HistoryStore.MaxOptions.Select(n => $"{n}개").ToArray();
    static AppSettings Settings => AppSettings.Current;
    readonly Action<SettingAction> _action;
    readonly Func<string> _updateText;
    readonly DateTime _example = DateTime.Now;
    string _update;
    int _page, _focus = -1;
    bool _startup;
    readonly bool _startupUnavailable;

    public SettingsWindow(nint owner, POINT center, Func<string> updateText, Action<SettingAction> action, Action closed)
        : base(owner, PanelWidth, PanelHeight, closed, center, fit: true)
    {
        _action = action;
        _updateText = updateText;
        _update = updateText();
        try { _startup = StartupRegistration.IsEnabled; }
        catch (Exception ex) when (ex is UnauthorizedAccessException or System.Security.SecurityException
            or InvalidOperationException or TimeoutException)
        {
            // 시작 프로그램 조회가 제한된 환경에서도 캡처 설정은 사용할 수 있다.
            _startupUnavailable = true;
        }
        User32.SetTimer(Handle, 1, 750, 0);
        Show();
    }

    // 별도 창으로 이어지는 작업은 먼저 소유 창을 다시 활성화한다.
    void Open(SettingAction action)
    {
        Destroy();
        _action(action);
    }

    void ChangePage(int page)
    {
        _page = page;
        if (_focus >= 0) _focus = page + 1;
        HoverId = null;
        Invalidate();
    }

    protected override nint WndProc(uint msg, nint wParam, nint lParam)
    {
        if (msg == Win.WM_TIMER && wParam == 1)
        {
            var current = _updateText();
            if (current != _update) { _update = current; Invalidate(); }
            return 0;
        }
        if (msg == Win.WM_LBUTTONDOWN) _focus = -1;
        if (msg == Win.WM_KEYDOWN && Items.Count > 0)
        {
            int key = (int)wParam;
            if (key is 0x25 or 0x27)
            {
                ChangePage((_page + (key == 0x25 ? -1 : 1) + Tabs.Length) % Tabs.Length);
                return 0;
            }
            if (key is 9 or 0x26 or 0x28)
            {
                bool back = key == 0x26 || (key == 9 && Win.IsKeyDown(Win.VK_SHIFT));
                _focus = ((_focus < 0 && back ? 0 : _focus) + (back ? -1 : 1) + Items.Count) % Items.Count;
                Invalidate();
                return 0;
            }
            if (key is Win.VK_RETURN or 32 && _focus >= 0 && _focus < Items.Count)
            {
                if ((lParam & (1 << 30)) == 0) Items[_focus].OnClick?.Invoke();
                Invalidate();
                return 0;
            }
        }
        return base.WndProc(msg, wParam, lParam);
    }

    RECT Box(int x, int y, int w, int h) => new(Px(x), Px(y), Px(x + w), Px(y + h));

    protected override void Render(Gfx g)
    {
        using var heading = new GdiFont(UiFonts.Family, 22 * S, true);
        using var body = new GdiFont(UiFonts.Medium, 16 * S, false);
        using var detail = new GdiFont(UiFonts.Medium, 14 * S, false);
        using var caption = new GdiFont(UiFonts.Medium, 13 * S, false);
        using var button = new GdiFont(UiFonts.Medium, 15 * S, false);
        void Label(string text, GdiFont font, uint color, int x, int centerY) =>
            g.Text(text, font, color, Px(x), Px(centerY) - g.LineHeight(font) / 2);

        Label("설정", heading, TextMain, Margin, 32);
        string version = "LunaCapture " + Installer.Version;
        float versionX = Px(Margin + 12) + g.MeasureWidth("설정", heading);
        float versionWidth = g.MeasureWidth(version, caption) + Px(18);
        g.FillRoundRect(Surface, versionX, Px(20), versionWidth, Px(24), Px(8));
        g.CenterText(version, caption, TextSub, versionX, Px(20), versionWidth, Px(24));
        AddItem("close", Box(504, 15, 34, 34), Destroy);
        if (IsHover("close")) g.FillRoundRect(ItemHover, Px(504), Px(15), Px(34), Px(34), Px(9));
        Icons.Draw(g, IconKind.Close, Px(521), Px(32), Px(18), IsHover("close") ? TextMain : TextSub);

        for (int i = 0; i < Tabs.Length; i++)
        {
            int tab = i, x = Margin + i * ContentWidth / Tabs.Length;
            int w = Margin + (i + 1) * ContentWidth / Tabs.Length - x;
            string id = "tab" + i;
            AddItem(id, Box(x, 60, w, 44), () => ChangePage(tab));
            if (IsHover(id)) g.FillRoundRect(ItemBg, Px(x + 3), Px(61), Px(w - 6), Px(38), Px(8));
            g.CenterText(Tabs[i], body, _page == i ? Lilac : TextSub, Px(x), Px(60), Px(w), Px(40));
        }
        g.FillRect(Subtle, Px(Margin), Px(103), Px(ContentWidth), Px(1));
        float tabCenter = Px(Margin + (_page + 0.5f) * ContentWidth / Tabs.Length);
        float underline = g.MeasureWidth(Tabs[_page], body) + Px(24);
        g.FillRoundRect(Accent, tabCenter - underline / 2, Px(101), underline, Px(3), Px(1.5f));
        int rows = _page == 0 ? 6 : 4;
        int height = 4 * RowHeight / rows;
        g.FillRoundRect(Surface, Px(Margin), Px(ListTop), Px(ContentWidth), Px(rows * height), Px(14));
        for (int i = 1; i < rows; i++)
            g.FillRect(Subtle, Px(TextLeft), Px(ListTop + i * height), Px(PanelWidth - 2 * TextLeft), Px(1));

        void Row(int row, string id, string title, string? detailText, Action click, bool? on = null,
            IconKind icon = IconKind.None)
        {
            int y = ListTop + row * height;
            int cy = y + height / 2;
            AddItem(id, Box(Margin, y + 2, ContentWidth, height - 4), click);
            if (IsHover(id)) g.FillRoundRect(ItemHover, Px(Margin + 4), Px(y + 4), Px(ContentWidth - 8), Px(height - 8), Px(10));
            int x = TextLeft;
            if (icon != IconKind.None)
            {
                Icons.Draw(g, icon, Px(50), Px(cy), Px(20), Lilac);
                x = IconTextLeft;
            }
            if (detailText == null)
                Shortcuts(g, title, body, caption, cy);
            else
            {
                Label(title, body, TextMain, x, cy - (height < 50 ? 10 : 11));
                Label(Fit(g, detailText, detail, Px(458 - x)), detail, TextSub, x, cy + (height < 50 ? 10 : 12));
            }
            if (on.HasValue)
            {
                g.FillRoundRect(on.Value ? 0xFF8874FA : 0xFF5B5D6E, Px(476), Px(cy - 12), Px(44), Px(24), Px(12));
                g.FillEllipse(0xFFFFFFFF, Px(on.Value ? 499 : 479), Px(cy - 9), Px(18), Px(18));
            }
            else Icons.Draw(g, IconKind.Chevron, Px(510), Px(cy), Px(17), TextSub);
        }

        if (_page == 0)
        {
            Row(0, "editor", "캡처 후 편집 창 열기", Settings.ManualOnly
                ? "저장, 복사, 기록이 모두 꺼져 있어 항상 열려요." : "이미지에 바로 글자나 도형을 추가해요.",
                ToggleEditor, Settings.ShouldOpenEditor, IconKind.Camera);
            Row(1, "adjust", "캡처 전에 항상 영역 조정", "드래그한 뒤 위치와 크기를 맞추고 Enter로 확정해요.",
                () => Save(Settings.AdjustCaptureArea, v => Settings.AdjustCaptureArea = v, !Settings.AdjustCaptureArea), Settings.AdjustCaptureArea, IconKind.Sliders);
            Row(2, "trim", "GIF 녹화 후 자르기 창 열기", "남길 구간과 화면 영역을 선택해요.",
                () => Save(Settings.OpenGifTrim, v => Settings.OpenGifTrim = v, !Settings.OpenGifTrim), Settings.OpenGifTrim, IconKind.Crop);
            Row(3, "cursor", "녹화할 때 커서 표시", "GIF와 동영상에 마우스 포인터를 함께 담아요.",
                () => Save(Settings.ShowCursor, v => Settings.ShowCursor = v, !Settings.ShowCursor), Settings.ShowCursor, IconKind.Cursor);
            Row(4, "shortcutLabels", "툴바에 단축키 표시", "캡처 화면과 편집 창의 버튼에 단축키를 함께 보여줘요.",
                ToggleToolbarShortcuts, Settings.ShowToolbarShortcuts, IconKind.Keyboard);
            Row(5, "keys", "캡처 단축키 설정하기", null, () => Open(SettingAction.Hotkeys), icon: IconKind.Keyboard);
        }
        else if (_page == 1)
        {
            Row(0, "saveImage", "이미지 자동 저장", Settings.AutoSaveImage
                ? "캡처와 편집 결과를 저장 폴더에 PNG로 저장해요." : "저장 폴더에 이미지를 남기려면 Ctrl+S를 누르세요.",
                () => Save(Settings.AutoSaveImage, v => Settings.AutoSaveImage = v, !Settings.AutoSaveImage), Settings.AutoSaveImage);
            Row(1, "copyImage", "클립보드 자동 복사", Settings.AutoCopyImage
                ? "캡처 직후와 편집 완료 시 이미지를 복사해요." : "이미지는 Ctrl+C로 직접 복사할 수 있어요.",
                () => Save(Settings.AutoCopyImage, v => Settings.AutoCopyImage = v, !Settings.AutoCopyImage), Settings.AutoCopyImage);
            Row(2, "history", "캡처 기록 보관", Settings.KeepHistory
                ? (HistoryStore.RetentionDays > 0 ? $"최근 {HistoryStore.RetentionDays}간 보관해요. 기록 창에서 기간을 바꿀 수 있어요."
                    : "이미지 원본과 편집 정보, 녹화 목록을 PC에 보관해요.")
                : "기존 기록은 유지돼요. 다시 켜면 볼 수 있어요.",
                ToggleHistory, Settings.KeepHistory);
            int y = ListTop + 3 * RowHeight;
            if (Settings.KeepHistory)
            {
                Label("기록 보관 개수", body, TextMain, TextLeft, y + RowHeight / 2);
                Choices(g, "limit", y + 16, Limits, Array.IndexOf(HistoryStore.MaxOptions, Settings.HistoryMax), detail, ChangeLimit);
            }
            else Label(Settings.ManualOnly ? "편집 창이 항상 열려요. Ctrl+S로 저장하거나 Ctrl+C로 복사하세요."
                : "기록 보관을 켜면 보관 개수를 선택할 수 있어요.", detail, TextSub, TextLeft, y + RowHeight / 2);
        }
        else if (_page == 2)
        {
            Row(0, "image", "이미지와 GIF 저장 폴더", Settings.ImageFolderOrDefault, () => Folder(false), icon: IconKind.Folder);
            Row(1, "video", "동영상 저장 폴더", Settings.VideoFolderOrDefault, () => Folder(true), icon: IconKind.Folder);
            int y = ListTop + 2 * RowHeight;
            Label("저장 파일 이름", body, TextMain, TextLeft, y + RowHeight / 2);
            var style = Settings.FileNameStyle;
            Choices(g, "name", y + 16, Names, (int)style, detail, i => Save(style, v => Settings.FileNameStyle = v, (CaptureNameStyle)i));
            Label("파일 이름 예시", body, TextMain, TextLeft, y + RowHeight + 22);
            Label(CaptureFileName.Create("Chrome", _example, "png", style), detail, TextSub, TextLeft, y + RowHeight + 46);
        }
        else
        {
            if (StorePackage.IsPackaged) Row(0, "store", "업데이트", "Microsoft Store가 새 버전을 설치해요. 눌러서 확인할 수 있어요.",
                () => Open(SettingAction.CheckUpdates));
            else Row(0, "auto", "자동 업데이트", "열린 편집 창과 녹화 작업을 마친 뒤 적용해요.",
                () => _action(SettingAction.AutoUpdate), Settings.AutoUpdate);
            if (_startupUnavailable)
            {
                Label("Windows 시작 시 자동 실행", body, TextSub, TextLeft, ListTop + RowHeight + 23);
                Label("이 PC에서는 시작 프로그램 설정을 확인할 수 없어요.", detail, TextSub, TextLeft, ListTop + RowHeight + 46);
            }
            else Row(1, "startup", "Windows 시작 시 자동 실행", "로그인하면 트레이에서 캡처를 준비해요.", ToggleStartup, _startup);
            Row(2, "takeover", "PrtSc 키 우선 사용", "다른 앱과 단축키가 겹칠 때 LunaCapture가 먼저 사용해요.",
                () => _action(SettingAction.Takeover), Settings.PrintScreenTakeover == true);
            if (Installer.IsRunningInstalled)
            {
                Label("업데이트 내역", body, IsHover("notes") ? Lilac : TextMain, TextLeft, 358);
                AddItem("notes", Box(26, 325, 300, 59), () => Open(SettingAction.Notes));
                Icons.Draw(g, IconKind.Chevron, Px(155), Px(358), Px(16), IsHover("notes") ? Lilac : TextSub);
                AddItem("uninstall", Box(353, 333, 170, 50), () => Open(SettingAction.Uninstall));
                g.CenterText("LunaCapture 제거", button, IsHover("uninstall") ? 0xFFFF8996 : 0xFFF3ACB9, Px(353), Px(333), Px(170), Px(50));
            }
            else Row(3, "notes", "업데이트 내역", "버전별로 추가된 기능과 변경 사항을 확인해요.", () => Open(SettingAction.Notes));
        }

        Footer(g, "feedback", Box(Margin, 408, 164, 40), "이거 고쳐주세요!", IconKind.Message, button, SettingAction.Feedback);
        int updateWidth = Math.Clamp((int)MathF.Ceiling(g.MeasureWidth(_update, button) / S) + 59, 156, 340);
        Footer(g, "check", Box(PanelWidth - Margin - updateWidth, 408, updateWidth, 40), _update, IconKind.Refresh, button, SettingAction.CheckUpdates);

        if (_focus >= 0 && _focus < Items.Count)
        {
            RECT r = Items[_focus].Rect;
            g.RoundRect(Lilac, 1.5f*S, r.Left, r.Top, r.Width, r.Height, Px(9));
        }
    }

    void Shortcuts(Gfx g, string title, GdiFont body, GdiFont font, int centerY)
    {
        string capture = Settings.CaptureShortcut.ToString(), history = Settings.HistoryShortcut.ToString();
        float Key(float x, float y, string label, string chord)
        {
            g.Text(label, font, TextSub, x, y - g.LineHeight(font) / 2);
            x += g.MeasureWidth(label, font) + Px(6);
            float width = g.MeasureWidth(chord, font) + Px(12);
            g.FillRoundRect(Subtle, x, y - Px(10), width, Px(20), Px(5));
            g.CenterText(chord, font, TextMain, x, y - Px(10), width, Px(20));
            return x + width;
        }

        float left = Px(IconTextLeft), top = Px(centerY - 10), bottom = Px(centerY + 10);
        string repeat = CaptureHotkey.NormalizeRepeat(Settings.RepeatShortcut, Settings.CaptureShortcut, Settings.HistoryShortcut).ToString();
        float WidthOf(string label, string chord) => g.MeasureWidth(label, font) + g.MeasureWidth(chord, font) + Px(18);
        float width = WidthOf("캡처", capture) + WidthOf("기록", history) + WidthOf("직전 영역", repeat) + Px(30);
        g.Text(title, body, TextMain, left, top - g.LineHeight(body) / 2);
        if (left + width > Px(484))
        {
            g.Text("화면 캡처, 기록 열기, 직전 영역 다시 캡처", font, TextSub, left, bottom - g.LineHeight(font) / 2);
            return;
        }
        float end = Key(left, bottom, "캡처", capture);
        end = Key(end + Px(15), bottom, "기록", history);
        Key(end + Px(15), bottom, "직전 영역", repeat);
    }

    void Choices(Gfx g, string id, int y, string[] values, int selected, GdiFont font, Action<int> select)
    {
        int w = 336 / values.Length;
        g.FillRoundRect(0xFF1D1D26, Px(184), Px(y), Px(336), Px(36), Px(9));
        for (int i = 0; i < values.Length; i++)
        {
            int index = i, x = 184 + i*w;
            AddItem(id + i, Box(x, y, w, 36), () => select(index));
            if (i == selected || IsHover(id + i))
                g.FillRoundRect(i == selected ? 0xFF524776 : Subtle, Px(x+3), Px(y+3), Px(w-6), Px(30), Px(7));
            g.CenterText(values[i], font, i == selected ? TextMain : TextSub, Px(x), Px(y), Px(w), Px(36));
        }
    }

    void Footer(Gfx g, string id, RECT r, string text, IconKind icon, GdiFont font, SettingAction action)
    {
        AddItem(id, r, () => Open(action));
        bool feedback = action == SettingAction.Feedback;
        g.FillRoundRect(IsHover(id) ? ItemHover : feedback ? Surface : 0xFF41385F, r.Left, r.Top, r.Width, r.Height, Px(9));
        uint ink = feedback ? TextMain : 0xFFDED7FF;
        string label = Fit(g, text, font, r.Width - Px(40));
        Icons.Label(g, r, icon, Px(16), Px(8), label, font, ink);
    }

    static string Fit(Gfx g, string text, GdiFont font, float width)
    {
        if (g.MeasureWidth(text, font) <= width) return text;
        int lo = 0, hi = text.Length;
        while (hi - lo > 1)
        {
            int mid = (lo + hi) / 2;
            if (g.MeasureWidth("…" + text[mid..], font) <= width) hi = mid;
            else lo = mid;
        }
        if (hi < text.Length && char.IsLowSurrogate(text[hi])) hi++;
        return "…" + text[hi..];
    }

    bool Save<T>(T previous, Action<T> write, T next)
    {
        write(next);
        if (AppSettings.TrySave()) return true;
        write(previous);
        LunaPopup.Alert(Handle, "설정을 저장하지 못했어요. 폴더 권한과 남은 공간을 확인해 주세요.", "LunaCapture", warning: true);
        return false;
    }

    void Folder(bool video)
    {
        string? path;
        try
        {
            path = FolderPicker.Pick(Handle, video ? "동영상 저장 폴더" : "이미지와 GIF 저장 폴더",
                video ? Settings.VideoFolderOrDefault : Settings.ImageFolderOrDefault);
        }
        catch (Exception ex)
        {
            Log.Error(ex);
            if (Handle != 0) LunaPopup.Alert(Handle, "폴더를 선택하지 못했어요. 기존 저장 위치를 유지합니다.", "LunaCapture", warning: true);
            return;
        }
        if (Handle == 0 || string.IsNullOrWhiteSpace(path)) return;
        if (video) Save(Settings.VideoFolder, v => Settings.VideoFolder = v, path);
        else Save(Settings.ImageFolder, v => Settings.ImageFolder = v, path);
    }

    void ToggleToolbarShortcuts()
    {
        if (Save(Settings.ShowToolbarShortcuts, v => Settings.ShowToolbarShortcuts = v, !Settings.ShowToolbarShortcuts))
            _action(SettingAction.ToolbarChanged);
    }

    void ToggleEditor()
    {
        if (Settings.ManualOnly)
        {
            LunaPopup.Alert(Handle, "편집 창을 끄려면 저장과 기록에서 자동 저장, 자동 복사, 기록 보관 중 하나를 먼저 켜 주세요.", "캡처 후 편집 창 열기");
            return;
        }
        Save(Settings.OpenEditor, v => Settings.OpenEditor = v, !Settings.OpenEditor);
    }

    void ToggleHistory()
    {
        int days = HistoryStore.RetentionDays;
        if (!Settings.KeepHistory && days > 0 && !LunaPopup.Confirm(Handle,
            $"기록 보관과 최근 {days}일 자동 정리를 다시 켤까요?\n다음 정리 때 기간이 지난 기록 원본과 편집 정보가 삭제돼요.\n별도로 저장한 파일은 유지돼요.", "기록 보관 재개", "보관 재개")) return;
        var previous = (Settings.HistoryMax, Settings.PausedHistoryMax);
        int restore = HistoryStore.MaxOptions.Contains(Settings.PausedHistoryMax) ? Settings.PausedHistoryMax : 100;
        var next = Settings.KeepHistory ? (0, Settings.HistoryMax) : (restore, restore);
        if (Save(previous, v => (Settings.HistoryMax, Settings.PausedHistoryMax) = v, next))
            _action(SettingAction.HistoryChanged);
    }

    void ChangeLimit(int index)
    {
        int limit = HistoryStore.MaxOptions[index];
        if (Settings.HistoryMax == limit) return;
        bool reduce = limit < Settings.HistoryMax;
        if (reduce && !HistoryDeleteButton.Confirm(Handle, $"최근 {limit}개를 남기고 이전 기록을 지울까요?",
                HistoryStore.Summarize(HistoryStore.Overflow(HistoryStore.LoadAll(), limit)))) return;
        if (!Save(Settings.HistoryMax, v => Settings.HistoryMax = v, limit)) return;
        if (reduce) HistoryStore.TrimToMax();
        _action(SettingAction.HistoryChanged);
    }

    void ToggleStartup()
    {
        bool wanted = !_startup;
        try { StartupRegistration.Set(wanted); _startup = StartupRegistration.IsEnabled; }
        catch (Exception ex) { Log.Error(ex); LunaPopup.Alert(Handle, "자동 실행 설정을 변경하지 못했어요.", "LunaCapture", warning: true); return; }
        // Windows 설정에서 끈 항목은 앱이 다시 켤 수 없다.
        if (StorePackage.IsPackaged && wanted && !_startup && LunaPopup.Confirm(Handle,
                "Windows 설정에서 꺼져 있어 앱에서 켤 수 없어요.\n시작 프로그램에서 LunaCapture를 켜 주세요.", "Windows 시작 시 자동 실행", "설정 열기"))
            StorePackage.OpenStartupApps();
    }
}

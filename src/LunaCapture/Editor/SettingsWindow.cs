using LunaCapture.Capture;
using LunaCapture.Interop;
using LunaCapture.Services;

namespace LunaCapture.Editor;

internal enum SettingAction { Hotkeys, ToolbarChanged, Takeover, AutoUpdate, HistoryChanged, CheckUpdates, Notes, Feedback, Uninstall, LanguageChanged }

internal sealed class SettingsWindow : ValuePanel
{
    const int PanelWidth = 560, PanelHeight = 464;
    const int Margin = 24, ContentWidth = PanelWidth - 2 * Margin;
    const int ListTop = 120, RowHeight = 68, TextLeft = 40, IconTextLeft = 76;
    const uint Surface = 0xFF2A2B35, Subtle = 0xFF393A47, Lilac = 0xFFC3B8FF;
    static string[] Tabs => [T("캡처와 녹화", "Capture"), T("저장과 기록", "Saving"), T("폴더와 파일명", "Folders"), T("시스템", "System")];
    static string[] Names => [T("앱 이름 먼저", "App name first"), T("날짜와 시간 먼저", "Date first"), T("Luna 고정", "Always Luna")];
    static string[] Languages => [T("자동", "Automatic"), "한국어", "English"];
    static string[] Limits => HistoryStore.MaxOptions.Select(n => T($"{n}개", $"{n}")).ToArray();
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

        Label(T("설정", "Settings"), heading, TextMain, Margin, 32);
        string version = "LunaCapture " + Installer.Version;
        float versionX = Px(Margin + 12) + g.MeasureWidth(T("설정", "Settings"), heading);
        float versionWidth = g.MeasureWidth(version, caption) + Px(18);
        g.FillRoundRect(Surface, versionX, Px(20), versionWidth, Px(24), Px(8));
        g.CenterText(version, caption, TextSub, versionX, Px(20), versionWidth, Px(24));
        CloseButton(g, PanelWidth);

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
        int rows = _page == 0 ? 6 : _page == 3 ? 5 : 4;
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
            Row(0, "editor", T("캡처 후 편집 창 열기", "Open the editor after capturing"), Settings.ManualOnly
                ? T("저장, 복사, 기록이 모두 꺼져 있어 항상 열려요.", "Always opens because saving, copying and history are all off.") : T("이미지에 바로 글자나 도형을 추가해요.", "Add text and shapes to your image right away."),
                ToggleEditor, Settings.ShouldOpenEditor, IconKind.Camera);
            Row(1, "adjust", T("캡처 전에 항상 영역 조정", "Always adjust the area before capturing"), T("드래그한 뒤 위치와 크기를 맞추고 Enter로 확정해요.", "After dragging, set the position and size, then press Enter."),
                () => Save(Settings.AdjustCaptureArea, v => Settings.AdjustCaptureArea = v, !Settings.AdjustCaptureArea), Settings.AdjustCaptureArea, IconKind.Sliders);
            Row(2, "trim", T("GIF 녹화 후 자르기 창 열기", "Open the trim window after recording a GIF"), T("남길 구간과 화면 영역을 선택해요.", "Choose the time range and the part of the screen to keep."),
                () => Save(Settings.OpenGifTrim, v => Settings.OpenGifTrim = v, !Settings.OpenGifTrim), Settings.OpenGifTrim, IconKind.Crop);
            Row(3, "cursor", T("녹화할 때 커서 표시", "Show the cursor in recordings"), T("GIF와 동영상에 마우스 포인터를 함께 담아요.", "Includes the mouse pointer in GIFs and videos."),
                () => Save(Settings.ShowCursor, v => Settings.ShowCursor = v, !Settings.ShowCursor), Settings.ShowCursor, IconKind.Cursor);
            Row(4, "shortcutLabels", T("툴바에 단축키 표시", "Show shortcuts on the toolbar"), T("캡처 화면과 편집 창의 버튼에 단축키를 함께 보여줘요.", "Shows shortcuts on capture and editor buttons."),
                ToggleToolbarShortcuts, Settings.ShowToolbarShortcuts, IconKind.Keyboard);
            Row(5, "keys", T("캡처 단축키 설정하기", "Set capture shortcuts"), null, () => Open(SettingAction.Hotkeys), icon: IconKind.Keyboard);
        }
        else if (_page == 1)
        {
            Row(0, "saveImage", T("이미지 자동 저장", "Save images automatically"), Settings.AutoSaveImage
                ? T("캡처와 편집 결과를 저장 폴더에 PNG로 저장해요.", "Saves captures and edits to your folder as PNG.") : T("저장 폴더에 이미지를 남기려면 Ctrl+S를 누르세요.", "Press Ctrl+S to save an image to your folder."),
                () => Save(Settings.AutoSaveImage, v => Settings.AutoSaveImage = v, !Settings.AutoSaveImage), Settings.AutoSaveImage);
            Row(1, "copyImage", T("클립보드 자동 복사", "Copy to the clipboard automatically"), Settings.AutoCopyImage
                ? T("캡처 직후와 편집 완료 시 이미지를 복사해요.", "Copies the image after a capture and when you finish editing.") : T("이미지는 Ctrl+C로 직접 복사할 수 있어요.", "Press Ctrl+C to copy an image yourself."),
                () => Save(Settings.AutoCopyImage, v => Settings.AutoCopyImage = v, !Settings.AutoCopyImage), Settings.AutoCopyImage);
            Row(2, "history", T("캡처 기록 보관", "Keep capture history"), Settings.KeepHistory
                ? (HistoryStore.RetentionDays > 0 ? T($"최근 {HistoryStore.RetentionDays}일간 보관해요. 기록 창에서 기간을 바꿀 수 있어요.", $"Keeps the last {HistoryStore.RetentionDays} days. Change this in the History window.")
                    : T("이미지 원본과 편집 정보, 녹화 목록을 PC에 보관해요.", "Keeps originals, edits and a list of recordings on this PC."))
                : T("기존 기록은 유지돼요. 다시 켜면 볼 수 있어요.", "Existing history is kept. Turn this on to see it again."),
                ToggleHistory, Settings.KeepHistory);
            int y = ListTop + 3 * RowHeight;
            if (Settings.KeepHistory)
            {
                Label(T("기록 보관 개수", "Captures to keep"), body, TextMain, TextLeft, y + RowHeight / 2);
                Choices(g, "limit", y + 16, Limits, Array.IndexOf(HistoryStore.MaxOptions, Settings.HistoryMax), detail, ChangeLimit);
            }
            else Label(Settings.ManualOnly ? T("편집 창이 항상 열려요. Ctrl+S로 저장하거나 Ctrl+C로 복사하세요.", "The editor always opens. Press Ctrl+S to save or Ctrl+C to copy.")
                : T("기록 보관을 켜면 보관 개수를 선택할 수 있어요.", "Turn on history to choose how many captures to keep."), detail, TextSub, TextLeft, y + RowHeight / 2);
        }
        else if (_page == 2)
        {
            Row(0, "image", T("이미지와 GIF 저장 폴더", "Image and GIF folder"), Settings.ImageFolderOrDefault, () => Folder(false), icon: IconKind.Folder);
            Row(1, "video", T("동영상 저장 폴더", "Video folder"), Settings.VideoFolderOrDefault, () => Folder(true), icon: IconKind.Folder);
            int y = ListTop + 2 * RowHeight;
            Label(T("저장 파일 이름", "File names"), body, TextMain, TextLeft, y + RowHeight / 2);
            var style = Settings.FileNameStyle;
            Choices(g, "name", y + 16, Names, (int)style, detail, i => Save(style, v => Settings.FileNameStyle = v, (CaptureNameStyle)i));
            Label(T("파일 이름 예시", "Example file name"), body, TextMain, TextLeft, y + RowHeight + 22);
            Label(CaptureFileName.Create("Chrome", _example, "png", style), detail, TextSub, TextLeft, y + RowHeight + 46);
        }
        else
        {
            if (StorePackage.IsPackaged) Row(0, "store", T("업데이트", "Updates"), T("Microsoft Store가 새 버전을 설치해요. 눌러서 확인할 수 있어요.", "Microsoft Store installs new versions. Click to check for one."),
                () => Open(SettingAction.CheckUpdates));
            else Row(0, "auto", T("자동 업데이트", "Update automatically"), T("열린 편집 창과 녹화 작업을 마친 뒤 적용해요.", "Updates once open editors and recordings are finished."),
                () => _action(SettingAction.AutoUpdate), Settings.AutoUpdate);
            if (_startupUnavailable)
            {
                Label(T("Windows 시작 시 자동 실행", "Start with Windows"), body, TextSub, TextLeft, ListTop + height + height / 2 - 11);
                Label(T("이 PC에서는 시작 프로그램 설정을 확인할 수 없어요.", "Startup settings can't be checked on this PC."), detail, TextSub, TextLeft, ListTop + height + height / 2 + 12);
            }
            else Row(1, "startup", T("Windows 시작 시 자동 실행", "Start with Windows"), T("로그인하면 트레이에서 캡처를 준비해요.", "Gets ready to capture in the tray when you sign in."), ToggleStartup, _startup);
            Row(2, "takeover", T("PrtSc 키 우선 사용", "Use the PrtSc key first"), T("다른 앱과 단축키가 겹칠 때 LunaCapture가 먼저 사용해요.", "LunaCapture gets the key when another app wants it too."),
                () => _action(SettingAction.Takeover), Settings.PrintScreenTakeover == true);
            int languageY = ListTop + 3 * height;
            // 다른 언어로 잘못 바꿔도 찾을 수 있게 두 언어로 적는다.
            Label("언어 / Language", body, TextMain, TextLeft, languageY + height / 2);
            Choices(g, "language", languageY + (height - 36) / 2, Languages, Math.Max(0, Array.IndexOf(Lang.Options, Settings.Language)), detail, ChangeLanguage);
            int last = ListTop + 4 * height + height / 2;
            if (Installer.IsRunningInstalled)
            {
                string notes = T("업데이트 내역", "Release notes");
                Label(notes, body, IsHover("notes") ? Lilac : TextMain, TextLeft, last);
                AddItem("notes", Box(26, last - height / 2 + 2, 300, height - 4), () => Open(SettingAction.Notes));
                Icons.Draw(g, IconKind.Chevron, Px(TextLeft + 14) + g.MeasureWidth(notes, body), Px(last), Px(16), IsHover("notes") ? Lilac : TextSub);
                AddItem("uninstall", Box(353, last - 23, 170, 46), () => Open(SettingAction.Uninstall));
                g.CenterText(T("LunaCapture 제거", "Uninstall"), button, IsHover("uninstall") ? 0xFFFF8996 : 0xFFF3ACB9, Px(353), Px(last - 23), Px(170), Px(46));
            }
            else Row(4, "notes", T("업데이트 내역", "Release notes"), T("버전별로 추가된 기능과 변경 사항을 확인해요.", "See what was added and changed in each version."), () => Open(SettingAction.Notes));
        }

        Footer(g, "feedback", Box(Margin, 408, 164, 40), T("이거 고쳐주세요!", "Please fix this!"), IconKind.Message, button, SettingAction.Feedback);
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
        float width = WidthOf(T("캡처", "Capture"), capture) + WidthOf(T("기록", "History"), history) + WidthOf(T("직전 영역", "Last area"), repeat) + Px(30);
        g.Text(title, body, TextMain, left, top - g.LineHeight(body) / 2);
        if (left + width > Px(484))
        {
            g.Text(T("화면 캡처, 기록 열기, 직전 영역 다시 캡처", "Capture, open history, capture last area again"), font, TextSub, left, bottom - g.LineHeight(font) / 2);
            return;
        }
        float end = Key(left, bottom, T("캡처", "Capture"), capture);
        end = Key(end + Px(15), bottom, T("기록", "History"), history);
        Key(end + Px(15), bottom, T("직전 영역", "Last area"), repeat);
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

    bool Save<TValue>(TValue previous, Action<TValue> write, TValue next)
    {
        write(next);
        if (AppSettings.TrySave()) return true;
        write(previous);
        LunaPopup.Alert(Handle, T("설정을 저장하지 못했어요. 폴더 권한과 남은 공간을 확인해 주세요.", "Couldn't save your settings. Check folder permissions and free space."), "LunaCapture", warning: true);
        return false;
    }

    void Folder(bool video)
    {
        string? path;
        try
        {
            path = FolderPicker.Pick(Handle, video ? T("동영상 저장 폴더", "Video folder") : T("이미지와 GIF 저장 폴더", "Image and GIF folder"),
                video ? Settings.VideoFolderOrDefault : Settings.ImageFolderOrDefault);
        }
        catch (Exception ex)
        {
            Log.Error(ex);
            if (Handle != 0) LunaPopup.Alert(Handle, T("폴더를 선택하지 못했어요. 기존 저장 위치를 유지합니다.", "Couldn't choose the folder. The current folder is kept."), "LunaCapture", warning: true);
            return;
        }
        if (Handle == 0 || string.IsNullOrWhiteSpace(path)) return;
        if (video) Save(Settings.VideoFolder, v => Settings.VideoFolder = v, path);
        else Save(Settings.ImageFolder, v => Settings.ImageFolder = v, path);
    }

    void ChangeLanguage(int index)
    {
        if (!Save(Settings.Language, v => Settings.Language = v, Lang.Options[index])) return;
        Lang.Use(Settings.Language);
        _update = _updateText();
        _action(SettingAction.LanguageChanged);
        Invalidate();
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
            LunaPopup.Alert(Handle, T("편집 창을 끄려면 저장과 기록에서 자동 저장, 자동 복사, 기록 보관 중 하나를 먼저 켜 주세요.", "To turn off the editor, first turn on automatic saving, copying or history under Saving."), T("캡처 후 편집 창 열기", "Open the editor after capturing"));
            return;
        }
        Save(Settings.OpenEditor, v => Settings.OpenEditor = v, !Settings.OpenEditor);
    }

    void ToggleHistory()
    {
        int days = HistoryStore.RetentionDays;
        if (!Settings.KeepHistory && days > 0 && !LunaPopup.Confirm(Handle,
            T($"기록 보관과 최근 {days}일 자동 정리를 다시 켤까요?\n다음 정리 때 기간이 지난 기록 원본과 편집 정보가 삭제돼요.\n별도로 저장한 파일은 유지돼요.", $"Turn on history and auto cleanup after {days} days again?\nOriginals and edits older than that are deleted at the next cleanup.\nFiles you saved separately are kept."), T("기록 보관 재개", "Turn history back on"), T("보관 재개", "Turn on"))) return;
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
        if (reduce && !HistoryDeleteButton.Confirm(Handle, T($"최근 {limit}개를 남기고 이전 기록을 지울까요?", $"Keep the latest {limit} and delete older captures?"),
                HistoryStore.Summarize(HistoryStore.Overflow(HistoryStore.LoadAll(), limit)))) return;
        if (!Save(Settings.HistoryMax, v => Settings.HistoryMax = v, limit)) return;
        if (reduce) HistoryStore.TrimToMax();
        _action(SettingAction.HistoryChanged);
    }

    void ToggleStartup()
    {
        bool wanted = !_startup;
        try { StartupRegistration.Set(wanted); _startup = StartupRegistration.IsEnabled; }
        catch (Exception ex) { Log.Error(ex); LunaPopup.Alert(Handle, T("자동 실행 설정을 변경하지 못했어요.", "Couldn't change the startup setting."), "LunaCapture", warning: true); return; }
        // Windows 설정에서 끈 항목은 앱이 다시 켤 수 없다.
        if (StorePackage.IsPackaged && wanted && !_startup && LunaPopup.Confirm(Handle,
                T("Windows 설정에서 꺼져 있어 앱에서 켤 수 없어요.\n시작 프로그램에서 LunaCapture를 켜 주세요.", "Startup is turned off in Windows Settings, so the app can't turn it on.\nPlease turn on LunaCapture under Startup apps."), T("Windows 시작 시 자동 실행", "Start with Windows"), T("설정 열기", "Open Settings")))
            StorePackage.OpenStartupApps();
    }
}

using LunaCapture.Interop;
using LunaCapture.Services;

namespace LunaCapture.Editor;

internal sealed class TextViewerWindow : ValuePanel
{
    readonly string _title, _subtitle;

    public TextViewerWindow(nint owner, string title, string subtitle, string notes, Action closed)
        : base(owner, 680, 560, closed, fit: true)
    {
        _title = title;
        _subtitle = subtitle;
        MultilineEdit(notes, 20, 94, 640, 406, 301, readOnly: true);
    }

    public static TextViewerWindow EmojiLicense(nint owner, Action closed)
    {
        var viewer = new TextViewerWindow(owner, T("이모지 라이선스", "Emoji license"), "Google Noto Emoji  ·  Apache License 2.0", EmojiCatalog.License(), closed);
        viewer.Show();
        return viewer;
    }

    protected override void Render(Gfx g)
    {
        Label(g, _title, 20, 20, 20);
        CloseButton(g, 680);
        Label(g, _subtitle, 20, 62, 14);
        Button(g, "done", T("확인", "OK"), 550, 516, 110, Destroy);
    }
}

internal sealed class UpdateNotesWindow : ValuePanel
{
    const int PanelWidth = 680, PanelHeight = 560, Margin = 24;
    readonly Action<PendingUpdate>? _apply;
    readonly ReleaseNotesView _notes;
    public PendingUpdate? Update { get; }

    public UpdateNotesWindow(nint owner, PendingUpdate? update, Action closed, Action<PendingUpdate>? apply = null)
        : base(owner, PanelWidth, PanelHeight, closed, fit: true)
    {
        Update = update;
        _apply = apply;
        var current = Version.Parse(Installer.Version);
        var area = new RECT(Px(Margin), Px(64), Px(PanelWidth - 6), Px(update != null ? 472 : 502));
        _notes = new ReleaseNotesView(update?.Notes ?? ReleaseNotes.History(current), area, S, Invalidate, current);
        Show();
    }

    protected override void Render(Gfx g)
    {
        _notes.Draw(g, IsHover("scroll"));
        if (_notes.ScrollTrack is { } track) AddItem("scroll", track, () => { });

        using var heading = new GdiFont(UiFonts.Family, 22 * S, true);
        using var caption = new GdiFont(UiFonts.Medium, 13 * S, false);
        string title = Update != null ? T("업데이트 준비 완료", "Update ready") : T("업데이트 내역", "Release notes");
        g.Text(title, heading, TextMain, Px(Margin), Px(32) - g.LineHeight(heading) / 2);
        if (Update != null)
        {
            string versions = Installer.Version + " → " + Update.Version;
            float x = Px(Margin + 12) + g.MeasureWidth(title, heading), width = g.MeasureWidth(versions, caption) + Px(18);
            g.FillRoundRect(ItemBg, x, Px(20), width, Px(24), Px(8));
            g.CenterText(versions, caption, TextSub, x, Px(20), width, Px(24));
        }
        CloseButton(g, PanelWidth);

        if (Update != null && _apply != null)
        {
            string hint = Installer.IsRunningInstalled
                ? T("편집·녹화 작업이 열려 있으면 작업을 마친 뒤 자동으로 다시 시작해요.", "If you are editing or recording, the app restarts by itself after you finish.")
                : T("열린 작업을 마치면 설치본을 업데이트하고 자동으로 다시 시작해요.", "When your open work is finished, the app updates and restarts by itself.");
            Label(g, hint, Margin, 486, 13, TextSub);
            Button(g, "later", T("나중에", "Not now"), 360, 516, 94, Destroy);
            Button(g, "apply", T("업데이트하고 다시 시작", "Update and restart"), 464, 516, 192, ApplyAndClose, primary: true);
        }
        else Button(g, "done", T("확인", "OK"), 546, 516, 110, Destroy);
    }

    protected override nint WndProc(uint msg, nint wParam, nint lParam) =>
        _notes?.HandleMessage(Handle, msg, wParam, lParam) == true ? 0 : base.WndProc(msg, wParam, lParam);

    void ApplyAndClose()
    {
        if (Update is not { } update || _apply == null) return;
        Destroy();
        _apply(update);
    }
}

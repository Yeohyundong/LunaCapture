using LunaCapture.Interop;
using LunaCapture.Services;

namespace LunaCapture.Editor;

/// <summary>의견을 받는 설문을 브라우저로 연다. 앱에서는 아무 내용도 보내지 않는다.</summary>
internal sealed class FeedbackWindow : ValuePanel
{
    string _status = "";

    public FeedbackWindow(nint owner, Action closed) : base(owner, 530, 236, closed) => Show();

    protected override void Render(Gfx g)
    {
        Label(g, T("이거 고쳐주세요!", "Please fix this!"), 20, 20, 20);
        CloseButton(g, 530);
        Label(g, T("불편했던 점이나 아이디어를 편하게 적어주세요.", "Tell us what bothered you or share an idea."), 20, 62, 13);
        Label(g, T("버튼을 누르면 브라우저에서 구글 설문이 열려요. 로그인하지 않아도 돼요.", "The button opens a Google Form in your browser. No sign-in needed."), 20, 86, 13);
        Label(g, T("설문에 앱 버전만 미리 채워요. 사진과 오류 기록은 자동으로 보내지 않아요.", "Only the app version is filled in. No pictures or error logs are sent for you."), 20, 116, 11);
        Label(g, _status, 20, 150, 12, 0xFFD6D0ED);
        Button(g, "privacy", T("개인정보 처리방침", "Privacy policy"), 20, 188, 150, () => Open(ReleaseChannel.PrivacyUrl));
        Button(g, "log", T("오류 기록 복사", "Copy error log"), 178, 188, 124, CopyLog);
        Button(g, "cancel", T("닫기", "Close"), 310, 188, 82, Destroy);
        Button(g, "send", T("의견 쓰기", "Write"), 400, 188, 110, () => { if (Open(ReleaseChannel.FeedbackUrl(Installer.Version))) Destroy(); }, primary: true);
    }

    bool Open(string url)
    {
        bool opened = Shell32.ShellExecuteW(0, "open", url, null, null, Win.SW_SHOW) > 32;
        _status = opened ? "" : T("브라우저를 열지 못했어요. 잠시 뒤 다시 눌러주세요.", "Couldn't open the browser. Please click again in a moment.");
        Invalidate();
        return opened;
    }

    // 자동으로 보내지 않는다. 사용자가 내용을 확인하고 직접 붙여 넣는다.
    void CopyLog()
    {
        _status = ErrorReport.Read() is not { } report ? T("남아 있는 오류 기록이 없어요.", "There is no error log on this PC.")
            : ClipboardService.SetText(Handle, report) ? T("복사했어요. 설문의 내용 칸에 Ctrl+V로 붙여 넣으세요.", "Copied. Press Ctrl+V in the form's message box to include it.")
            : T("클립보드에 복사하지 못했어요. 잠시 뒤 다시 눌러주세요.", "Couldn't copy to the clipboard. Please click again in a moment.");
        Invalidate();
    }
}

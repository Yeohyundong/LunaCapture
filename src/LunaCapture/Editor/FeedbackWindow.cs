using System.Runtime.InteropServices;
using LunaCapture.Interop;
using LunaCapture.Services;

namespace LunaCapture.Editor;

internal sealed unsafe class FeedbackWindow : ValuePanel
{
    const nuint SendTimer = 81;
    readonly nint _content, _email;
    Task<FeedbackResult>? _sending;
    string _status = "";
    bool _sent;
    [DllImport("user32.dll")] static extern nint SendMessageW(nint hwnd, uint message, nint wParam, nint lParam);
    [DllImport("user32.dll")] static extern int EnableWindow(nint hwnd, int enable);

    public FeedbackWindow(nint owner, Action closed) : base(owner, 530, 500, closed)
    {
        _content = MultilineEdit(FeedbackClient.DraftContent, 20, 104, 490, 222, 201);
        _email = Edit(FeedbackClient.DraftEmail, 20, 364, 490, 202);
        SendMessageW(_content, 0xC5 /* EM_SETLIMITTEXT */, FeedbackClient.MaxContent, 0);
        SendMessageW(_email, 0xC5, 254, 0);
        Show();
    }

    void RememberDraft()
    {
        string content = Read(_content), email = Read(_email);
        if (content != FeedbackClient.DraftContent || email != FeedbackClient.DraftEmail)
            FeedbackClient.DraftRequestId = Guid.NewGuid().ToString("N");
        FeedbackClient.DraftContent = content; FeedbackClient.DraftEmail = email;
    }

    void Send()
    {
        if (_sending != null) return;
        if (_sent) { Destroy(); return; }
        RememberDraft();
        string content = FeedbackClient.DraftContent.Trim(), email = FeedbackClient.DraftEmail.Trim();
        if (FeedbackClient.Validate(content, email) is { } error) { _status = error; Invalidate(); return; }
        EnableWindow(_content, 0); EnableWindow(_email, 0);
        _status = T("보내는 중이에요…", "Sending…");
        var payload = new FeedbackPayload(content, email.Length == 0 ? null : email, Installer.Version, FeedbackClient.DraftRequestId);
        _sending = Task.Run(() => FeedbackClient.SendAsync(payload));
        User32.SetTimer(Handle, SendTimer, 200, 0);
        Invalidate();
    }

    protected override void Render(Gfx g)
    {
        Label(g, T("이거 고쳐주세요!", "Please fix this!"), 20, 20, 20);
        CloseButton(g, 530, CloseForm);
        Label(g, T("불편했던 점이나 아이디어를 편하게 적어주세요.", "Tell us what bothered you or share an idea."), 20, 60, 13);
        Label(g, T("내용 (최대 4,000자)", "Message (up to 4,000 characters)"), 20, 82, 12);
        Label(g, T("답장받을 이메일 (선택)", "Email for a reply (optional)"), 20, 340, 13);
        Label(g, T("작성 내용·선택 이메일·앱 버전만 전달돼요. 사진과 오류 기록은 자동으로 보내지 않아요.", "Only your message, email and app version are sent, no pictures or error logs."), 20, 406, 11);
        Label(g, _status, 20, 430, 12, _sent ? 0xFF8DE0B2 : 0xFFD6D0ED);
        Button(g, "privacy", T("개인정보 처리방침", "Privacy policy"), 20, 460, 150, OpenPrivacy);
        Button(g, "log", T("오류 기록 복사", "Copy error log"), 178, 460, 124, CopyLog);
        Button(g, "cancel", T("닫기", "Close"), 310, 460, 82, CloseForm);
        Button(g, "send", _sent ? T("확인", "OK") : _sending != null ? T("전송 중…", "Sending…") : T("보내기", "Send"), 400, 460, 110, Send, primary: true);
    }

    void OpenPrivacy()
    {
        if (Shell32.ShellExecuteW(0, "open", ReleaseChannel.PrivacyUrl, null, null, Win.SW_SHOW) > 32) return;
        _status = T("브라우저를 열지 못했어요. 잠시 뒤 다시 눌러주세요.", "Couldn't open the browser. Please click again in a moment.");
        Invalidate();
    }

    // 자동으로 보내지 않는다. 사용자가 내용을 확인하고 직접 붙여 넣는다.
    void CopyLog()
    {
        _status = ErrorReport.Read() is not { } report ? T("남아 있는 오류 기록이 없어요.", "There is no error log on this PC.")
            : ClipboardService.SetText(Handle, report) ? T("복사했어요. 내용 칸에 Ctrl+V로 붙여 넣으면 함께 보낼 수 있어요.", "Copied. Press Ctrl+V in the message box to include it.")
            : T("클립보드에 복사하지 못했어요. 잠시 뒤 다시 눌러주세요.", "Couldn't copy to the clipboard. Please click again in a moment.");
        Invalidate();
    }

    void CloseForm()
    {
        if (_sending != null) { _status = T("전송 결과를 기다리는 중이에요. 잠시만 기다려주세요.", "Still waiting for the result. Please hold on a moment."); Invalidate(); return; }
        Destroy();
    }
    protected override nint WndProc(uint msg, nint wParam, nint lParam)
    {
        if (msg == 0x10 || (msg == Win.WM_KEYDOWN && wParam == Win.VK_ESCAPE)) { CloseForm(); return 0; }
        if (msg == Win.WM_TIMER && wParam == (nint)SendTimer && _sending is { IsCompleted: true } task)
        {
            User32.KillTimer(Handle, SendTimer); _sending = null;
            var result = task.GetAwaiter().GetResult();
            _status = result.Message; _sent = result.Success;
            if (_sent) { FeedbackClient.DraftContent = ""; FeedbackClient.DraftEmail = ""; FeedbackClient.DraftRequestId = Guid.NewGuid().ToString("N"); }
            else { EnableWindow(_content, 1); EnableWindow(_email, 1); }
            Invalidate(); return 0;
        }
        return base.WndProc(msg, wParam, lParam);
    }
    protected override void OnDestroyed()
    {
        User32.KillTimer(Handle, SendTimer);
        if (!_sent) RememberDraft();
        base.OnDestroyed();
    }
}

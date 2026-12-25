using LunaCapture.Interop;
using LunaCapture.Services;

namespace LunaCapture.Editor;

internal sealed class UpdateFailureWindow : ValuePanel
{
    readonly string _reason, _version, _hint;
    readonly Action _retry, _repair;

    public UpdateFailureWindow(nint owner, string reason, string? target, Action closed, Action retry, Action repair)
        : base(owner, 500, 214, closed)
    {
        _reason = reason;
        _version = target == null ? T("현재 버전  " + Installer.Version, "Current version  " + Installer.Version) : Installer.Version + "  →  " + target;
        _hint = target == null ? T("복구를 누르면 최신 설치 파일을 브라우저로 내려받아요.", "Repair downloads the latest installer in your browser.") :
            T("복구를 누르면 내려받은 설치 파일을 열어요. 작업을 마친 뒤 진행하세요.", "Finish your work first. Repair opens the downloaded installer.");
        _retry = retry;
        _repair = repair;
        Show();
    }

    protected override void Render(Gfx g)
    {
        Label(g, T("업데이트를 완료하지 못했어요", "The update couldn't be completed"), 20, 20, 19);
        CloseButton(g, 500);
        Label(g, _version, 20, 57, 14);
        Label(g, _reason, 20, 88, 14);
        Label(g, _hint, 20, 120);
        Button(g, "later", T("나중에", "Not now"), 132, 164, 78, Destroy);
        Button(g, "retry", T("다시 시도", "Try again"), 220, 164, 96, () => { Destroy(); _retry(); });
        Button(g, "repair", T("최신 버전으로 복구", "Repair"), 326, 164, 154, () => { Destroy(); _repair(); }, primary: true);
    }
}

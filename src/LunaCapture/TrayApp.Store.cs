using LunaCapture.Editor;
using LunaCapture.Services;

namespace LunaCapture;

internal sealed partial class TrayApp
{
    /// <summary>
    /// GitHub판을 쓰다가 Store판으로 옮긴 사용자에게 한 번 안내한다. 두 판은 같은 설정과 기록을 읽는다.
    /// Store판이 띄운 프로세스는 레지스트리 변경이 격리되므로 직접 제거하지 않고 Windows 설정을 연다.
    /// </summary>
    internal void SuggestRemovingOldInstall()
    {
        if (!StorePackage.IsPackaged || !Installer.IsInstalled || Settings.OldInstallNoticeShown) return;
        Settings.OldInstallNoticeShown = true;
        AppSettings.Save();
        if (LunaPopup.Confirm(Handle, T("예전에 설치한 LunaCapture가 남아 있어요. 하나만 쓰도록 제거해 주세요.\n" +
                "제거할 때 설정과 캡처 기록을 남기면 스토어 버전에서 이어서 쓸 수 있어요.\n" +
                "목록에 둘이 보이면 게시자가 LunaCapture인 쪽이 예전 설치본이에요.", "An older installed copy of LunaCapture is still here. Please remove it so only one is left.\n" + "Keep your settings and history when removing it to continue with them in the Store version.\n" + "If the list shows two, the older one has LunaCapture as its publisher."), T("예전 설치본 정리", "Remove the older copy"), T("목록 열기", "Open the list"), T("나중에", "Not now")))
            StorePackage.OpenInstalledApps();
    }
}

using LunaCapture.Services;

namespace LunaCapture.Editor;

internal static class UninstallFlow
{
    public static bool Active { get; private set; }

    // 설정 창과 Windows '설치된 앱' 모두 같은 선택과 확인을 거친다.
    public static bool Run(nint owner, Func<bool>? closeEditor = null)
    {
        if (Active || !Installer.IsRunningInstalled) return false;
        Active = true;
        try
        {
            using var gate = new Mutex(true, "LunaCapture.UpdateInstaller", out bool acquired);
            if (!acquired) throw new InvalidOperationException("설치나 업데이트가 끝난 뒤 다시 시도해 주세요.");
            if (!UninstallPlan.PlainDirectory(Installer.InstallDir))
                throw new IOException("설치 폴더가 연결된 경로여서 안전하게 제거할 수 없어요.");

            var plan = UninstallPlan.Inspect();
            if (LunaPopup.ChooseRemoval(owner, plan) is not { } selected) return false;
            if (selected.HasFlag(RemoveData.History) && plan.Records > 0 && !LunaPopup.Confirm(owner,
                $"캡처 기록 {plan.Records}개와 편집 정보를 함께 삭제할까요?\n\n기록에만 남은 이미지와 편집 내용은 복구할 수 없어요.\n별도로 저장한 이미지·GIF·동영상은 유지돼요.",
                "캡처 기록 삭제", "기록까지 삭제", danger: true)) return false;

            if (closeEditor != null)
            {
                if (!closeEditor()) return false;
                owner = 0;
            }
            else Installer.CloseIdleInstance("제거");

            // Windows에서 요청한 경우 트레이 앱 종료 후 다른 인스턴스가 뜨지 않도록 한다.
            using var single = closeEditor == null ? new Mutex(false, "LunaCapture.SingleInstance") : null;
            if (single != null)
            {
                try
                {
                    if (!single.WaitOne(0)) throw new InvalidOperationException("실행 중인 앱을 종료한 뒤 다시 시도해 주세요.");
                }
                catch (AbandonedMutexException) { /* 트레이 앱이 소유한 채로 종료됨 */ }
            }
            try
            {
                // 편집 종료로 설정과 기록이 갱신될 수 있다. 추가 기록은 재확인한다.
                var final = UninstallPlan.Inspect();
                if (selected.HasFlag(RemoveData.History) && !final.SameHistory(plan) &&
                    !LunaPopup.Confirm(0, $"기록이 변경됐어요. 현재 기록 {final.Records}개({HistoryStore.SizeText(final.Size(RemoveData.History))})를 삭제할까요?\n기록에만 남은 이미지는 복구할 수 없어요.",
                        "캡처 기록 변경", "기록까지 삭제", danger: true)) return false;

                Installer.RetireExecutable();
                int failed = final.Clean(selected);
                failed += Installer.Unregister();
                bool partial = failed > 0 || final.Skipped;
                LunaPopup.Alert(0, partial
                    ? "프로그램을 제거했지만 사용 중이거나 확인할 수 없는 일부 항목은 남겨 두었어요."
                    : "LunaCapture를 제거했어요.\n별도로 저장한 이미지·GIF·동영상은 유지했어요.",
                    "LunaCapture 제거", warning: partial);
                return true;
            }
            finally { single?.ReleaseMutex(); }
        }
        catch (Exception ex)
        {
            LunaPopup.Alert(owner, "제거를 마치지 못했어요.\n" + ex.Message, "LunaCapture 제거", warning: true);
            return false;
        }
        finally { Active = false; }
    }
}

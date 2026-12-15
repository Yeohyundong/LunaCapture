using System.Diagnostics;
using LunaCapture.Services;
using static LunaCapture.Services.UpdateInstaller;

namespace LunaCapture;

internal static class Maintenance
{
    // Only the production entry point supplies the fixed install path. Hold the lock through restart.
    internal static int Apply(string dir, string target, string[] args, string mutexName,
        Func<string, string, Process> launch)
    {
        string source = Path.Combine(dir, "LunaCapture.exe");
        string hash = args[2], versionText = args[3];
        var version = Version.Parse(versionText);
        if (FileVersion(source) != version || Digest(source) != hash)
            throw new InvalidDataException("업데이트 실행 파일 검증 실패");
        using var singleHelper = new Mutex(true, mutexName, out bool acquired);
        if (!acquired) return 3;
        using var parent = Process.GetProcessById(int.Parse(args[0]));
        string? parentPath = parent.MainModule?.FileName;
        if (parent.StartTime.ToUniversalTime().Ticks != long.Parse(args[1]) ||
            !IsUpdateParent(parentPath, target, args[4]) || FileVersion(parentPath!) >= version)
            throw new InvalidDataException("업데이트 대상 프로세스 오류");
        if (!CanReplaceInstalled(FileVersion(target), version)) return 4;
        File.WriteAllText(Path.Combine(dir, "version"), versionText);
        File.WriteAllText(Path.Combine(dir, "ready"), "ready");
        var wait = Stopwatch.StartNew();
        string cancel = Path.Combine(dir, "cancel");
        while (!parent.WaitForExit(500))
            if (File.Exists(cancel) || wait.Elapsed > TimeSpan.FromDays(1)) return 0;
        if (File.Exists(cancel)) return 0;

        string install = Path.GetDirectoryName(target)!;
        string next = target + ".next", backup = target + ".previous";
        bool replaced = false;
        try
        {
            if (!CanReplaceInstalled(FileVersion(target), version))
                throw new InvalidDataException("설치본 버전이 변경되었습니다.");
            File.Copy(source, next, true);
            if (Digest(next) != hash) throw new InvalidDataException("복사된 실행 파일 검증 실패");
            ReplaceExecutable(next, target, backup);
            replaced = true;
            foreach (string name in new[] { "Pretendard-LICENSE.txt", "LunaSans-NOTICE.txt" })
                File.Copy(Path.Combine(dir, name), Path.Combine(install, name), true);
            using var restarted = launch("--update-health", dir);
            var timeout = Stopwatch.StartNew();
            while (timeout.Elapsed < TimeSpan.FromSeconds(30))
            {
                if (File.Exists(Path.Combine(dir, "healthy")))
                {
                    Log.Info("자동 업데이트 완료 " + versionText);
                    return 0;
                }
                if (restarted.HasExited) throw new IOException("새 버전이 시작 중 종료됐습니다");
                Thread.Sleep(250);
            }
            // No acknowledgement does not imply a crash. Never kill a running application.
            Log.Info("업데이트 시작 확인 지연. 이전 실행 파일을 .previous에 보관합니다");
            return 0;
        }
        catch (Exception ex)
        {
            Log.Error(ex);
            if (replaced)
            {
                File.Copy(backup, next, true);
                File.Replace(next, target, null, true);
            }
            using var restored = launch("--skip-update-once", "--update-failed");
            return 6;
        }
    }
}

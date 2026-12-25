using System.Diagnostics;
using System.Runtime.InteropServices;
using LunaCapture.Interop;
using Microsoft.Win32;

namespace LunaCapture.Services;

/// <summary>
/// 설치 · 업데이트 · 제거. 별도 설치 프로그램 없이 exe 자신이 처리한다 (관리자 권한 불필요, 현재 사용자에게만).
/// - 설치 위치: %LOCALAPPDATA%\Programs\LunaCapture (윈도우가 개인용 프로그램에 권장하는 곳)
/// - 시작 메뉴 바로가기, "설치된 앱" 목록 등록(여기서 제거 가능), 원하면 Windows 시작 시 자동 실행
/// </summary>
internal static unsafe partial class Installer
{
    public const string AppName = "LunaCapture";
    const string UninstallKey = @"Software\Microsoft\Windows\CurrentVersion\Uninstall\LunaCapture";

    public static string InstallDir => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs", AppName);

    public static string InstalledExe => UpdateInstaller.InstalledExe;

    static string ShortcutPath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.Programs), "LunaCapture.lnk");

    static string CurrentExe => Environment.ProcessPath ?? "";

    /// <summary>이 exe의 버전 (예: "1.0.0").</summary>
    public static string Version
    {
        get
        {
            var v = typeof(Installer).Assembly.GetName().Version ?? new Version(1, 0, 0);
            return $"{v.Major}.{v.Minor}.{v.Build}";
        }
    }

    public static bool IsRunningInstalled =>
        string.Equals(Path.GetFullPath(CurrentExe), Path.GetFullPath(InstalledExe), StringComparison.OrdinalIgnoreCase);

    public static bool IsInstalled => File.Exists(InstalledExe);

    /// <summary>설치된 exe의 버전 (설치 안 됐으면 null).</summary>
    public static Version? InstalledVersion
    {
        get
        {
            if (!IsInstalled) return null;
            try
            {
                var info = FileVersionInfo.GetVersionInfo(InstalledExe);
                return new Version(info.FileMajorPart, info.FileMinorPart, info.FileBuildPart);
            }
            catch { return null; }
        }
    }

    static System.Version CurrentVersion => System.Version.Parse(Version);

    /// <summary>개발 중 빌드 폴더에서 실행할 때는 설치를 권하지 않는다.</summary>
    static bool IsDevBuild
    {
        get
        {
            string p = CurrentExe.Replace('/', '\\');
            return p.Contains(@"\bin\", StringComparison.OrdinalIgnoreCase)
                || p.Contains(@"\build\publish\", StringComparison.OrdinalIgnoreCase)
                || p.Contains(@"\LunaCapture\dist\", StringComparison.OrdinalIgnoreCase);
        }
    }

    public enum Offer { None, Install, Update }

    /// <summary>지금 설치(또는 업데이트)를 권할지.</summary>
    public static Offer ShouldOffer()
    {
        if (StorePackage.IsPackaged || IsRunningInstalled || IsDevBuild) return Offer.None;
        var installed = InstalledVersion;
        if (installed == null)
            return AppSettings.Current.InstallDeclinedVersion == Version ? Offer.None : Offer.Install;
        return installed < CurrentVersion ? Offer.Update : Offer.None;
    }

    /// <summary>설치(또는 업데이트). 실행 중인 다른 LunaCapture가 있으면 먼저 종료시킨다.</summary>
    public static void Install(bool autoStart)
    {
        using var updateLock = new Mutex(false, "LunaCapture.UpdateInstaller");
        bool locked;
        try { locked = updateLock.WaitOne(0); } catch (AbandonedMutexException) { locked = true; }
        if (!locked) throw new InvalidOperationException(T("자동 업데이트를 준비 중입니다. 기존 앱의 작업을 마무리하고 종료한 뒤 다시 시도해 주세요.", "An automatic update is being prepared. Finish your work in the running app, quit it and try again."));
        try { InstallCore(autoStart); } finally { updateLock.ReleaseMutex(); }
    }

    static void InstallCore(bool autoStart)
    {
        if (InstalledVersion is { } installed && installed >= CurrentVersion)
            throw new InvalidOperationException(T("이미 같은 버전 이상이 설치돼 있어요.", "This version or a newer one is already installed."));
        CloseIdleInstance(T("설치", "install"));
        Directory.CreateDirectory(InstallDir);
        string next = InstalledExe + ".next";
        File.Copy(CurrentExe, next, overwrite: true);
        if (File.Exists(InstalledExe)) UpdateInstaller.ReplaceExecutable(next, InstalledExe, InstalledExe + ".previous");
        else File.Move(next, InstalledExe);

        // 같은 폴더의 글꼴 라이선스 안내도 함께 (OFL)
        string srcDir = Path.GetDirectoryName(CurrentExe)!;
        foreach (var txt in new[] { "Pretendard-LICENSE.txt", "LunaSans-NOTICE.txt" })
        {
            string src = Path.Combine(srcDir, txt);
            if (File.Exists(src)) File.Copy(src, Path.Combine(InstallDir, txt), overwrite: true);
        }

        CreateShortcut(ShortcutPath, InstalledExe, T("가벼운 화면 캡처 · GIF · 동영상 녹화", "Lightweight screen, GIF and video capture"));
        RegisterUninstall();
        if (autoStart) StartupRegistration.Set(true, InstalledExe);
        else if (StartupRegistration.IsRegistered) StartupRegistration.Set(true, InstalledExe); // 이미 켜져 있었으면 새 위치로
        Log.Info($"설치 완료 {Version} → {InstallDir}");
    }

    /// <summary>설치된 exe를 실행한다 (설치 직후).</summary>
    public static void LaunchInstalled() =>
        Process.Start(new ProcessStartInfo(InstalledExe) { UseShellExecute = true, WorkingDirectory = InstallDir });

    // 실행 중인 파일은 종료 후에만 삭제할 수 있다. 고유한 이름으로 바꿔 재설치본과 분리한다.
    public static void RetireExecutable()
    {
        if (!IsRunningInstalled) throw new InvalidOperationException(T("설치된 앱에서 제거해 주세요.", "Please uninstall it from the installed app."));
        RetireExecutable(InstalledExe, Environment.ProcessId);
    }

    internal static void RetireExecutable(string exe, int pid)
    {
        string dir = Path.GetDirectoryName(exe)!;
        if (!UninstallPlan.PlainDirectory(dir) || Path.GetFileName(exe) != "LunaCapture.exe" ||
            (File.GetAttributes(exe) & FileAttributes.ReparsePoint) != 0)
            throw new IOException(T("설치된 실행 파일을 확인할 수 없어요.", "Couldn't verify the installed app file."));
        string id = Guid.NewGuid().ToString("N");
        string retired = Path.Combine(dir, $"LunaCapture-{id}.tmp");
        using var ready = new EventWaitHandle(false, EventResetMode.ManualReset, "LunaCapture.Removal." + id);
        var psi = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, @"WindowsPowerShell\v1.0\powershell.exe"))
        {
            UseShellExecute = false, CreateNoWindow = true, WindowStyle = ProcessWindowStyle.Hidden,
            WorkingDirectory = Environment.SystemDirectory
        };
        psi.Environment["LUNA_REMOVAL_ID"] = id;
        psi.Environment["LUNA_REMOVAL_PID"] = pid.ToString();
        psi.Environment["LUNA_REMOVAL_DIR"] = dir;
        // 경로를 명령문에 넣지 않는다. 부모가 종료된 뒤 단일 임시 파일과 비어 있는 폴더만 정리한다.
        psi.ArgumentList.Add("-NoProfile");
        psi.ArgumentList.Add("-NonInteractive");
        psi.ArgumentList.Add("-Command");
        psi.ArgumentList.Add("""
            $ErrorActionPreference = 'Stop'
            $id = [guid]::ParseExact($env:LUNA_REMOVAL_ID, 'N').ToString('N')
            $dir = [IO.Path]::GetFullPath($env:LUNA_REMOVAL_DIR)
            $file = [IO.Path]::Combine($dir, "LunaCapture-$id.tmp")
            $parent = [Diagnostics.Process]::GetProcessById([int]$env:LUNA_REMOVAL_PID)
            $ready = [Threading.EventWaitHandle]::OpenExisting("LunaCapture.Removal.$id")
            [void]$ready.Set()
            $parent.WaitForExit()
            for ($n = 0; $n -lt 10; $n++) {
                if ([IO.File]::GetAttributes($dir) -band [IO.FileAttributes]::ReparsePoint) { exit }
                if (![IO.File]::Exists($file)) { exit }
                try { Remove-Item -LiteralPath $file -ErrorAction Stop; break }
                catch { Start-Sleep -Milliseconds 300 }
            }
            try { [IO.Directory]::Delete($dir, $false) } catch { }
            """);
        using var helper = Process.Start(psi) ?? throw new IOException(T("제거 도우미를 실행할 수 없어요.", "Couldn't run the uninstall helper."));
        if (!ready.WaitOne(5000) || helper.HasExited) throw new IOException(T("제거 도우미를 시작할 수 없어요.", "Couldn't start the uninstall helper."));
        File.Move(exe, retired);
    }

    public static int Unregister()
    {
        int failed = 0;
        try { StartupRegistration.Set(false); } catch { failed++; }
        try { File.Delete(ShortcutPath); } catch { failed++; }
        try { Registry.CurrentUser.DeleteSubKeyTree(UninstallKey, throwOnMissingSubKey: false); } catch { failed++; }
        return failed;
    }

    public const uint SafeUpdateClose = Win.WM_APP + 73;

    internal static void CloseIdleInstance(string action)
    {
        nint window = FindWindowW("LunaCaptureWnd", "LunaCapture");
        if (window == 0) return;
        uint pid;
        User32.GetWindowThreadProcessId(window, &pid);
        if (SendMessageTimeoutW(window, SafeUpdateClose, 0, 0, 2, 1000, out nuint allowed) == 0 || allowed != 1)
            throw new InvalidOperationException(T($"열린 작업을 마무리하고 트레이에서 앱을 종료한 뒤 다시 {action}해 주세요.", $"Finish your open work, quit the app from the tray, then {action} again."));
        try
        {
            using var process = Process.GetProcessById((int)pid);
            if (!process.WaitForExit(5000)) throw new InvalidOperationException(T("기존 앱이 아직 종료 중입니다. 잠시 후 다시 시도해 주세요.", "The running app is still closing. Please try again in a moment."));
        }
        catch (ArgumentException) { /* The app already exited after acknowledging SafeUpdateClose. */ }
    }

    [LibraryImport("user32.dll")]
    private static partial nint SendMessageTimeoutW(nint hwnd, uint msg, nuint wParam, nint lParam, uint flags, uint timeout, out nuint result);

    static void RegisterUninstall()
    {
        using var key = Registry.CurrentUser.CreateSubKey(UninstallKey);
        key.SetValue("DisplayName", AppName);
        key.SetValue("DisplayVersion", Version);
        key.SetValue("Publisher", AppName);
        key.SetValue("DisplayIcon", InstalledExe);
        key.SetValue("InstallLocation", InstallDir);
        key.SetValue("UninstallString", $"\"{InstalledExe}\" --uninstall");
        key.SetValue("NoModify", 1, RegistryValueKind.DWord);
        key.SetValue("NoRepair", 1, RegistryValueKind.DWord);
        key.SetValue("EstimatedSize", (int)(new FileInfo(InstalledExe).Length / 1024), RegistryValueKind.DWord);
    }

    public static void RefreshInstalledVersion()
    {
        if (!IsRunningInstalled) return;
        try { RegisterUninstall(); } catch (Exception ex) { Log.Error(ex); }
    }

    /// <summary>개발용: 바로가기 만들기만 임시 위치에서 시험한다 (`--test-shortcut 경로.lnk`).</summary>
    public static void TestShortcut(string lnkPath) => CreateShortcut(lnkPath, CurrentExe, "LunaCapture 바로가기 시험");

    // ── 시작 메뉴 바로가기 (.lnk): IShellLink + IPersistFile, vtable 슬롯으로 직접 호출 ──

    static void CreateShortcut(string lnkPath, string target, string description)
    {
        Guid clsid = new("00021401-0000-0000-c000-000000000046");   // CLSID_ShellLink
        Guid iidLink = new("000214f9-0000-0000-c000-000000000046"); // IID_IShellLinkW
        Guid iidFile = new("0000010b-0000-0000-c000-000000000046"); // IID_IPersistFile

        CoInitializeEx(0, 2);
        nint link = 0, file = 0;
        try
        {
            if (CoCreateInstance(&clsid, 0, 1, &iidLink, &link) < 0) return;
            fixed (char* t = target)
            fixed (char* d = description)
            fixed (char* wd = Path.GetDirectoryName(target))
            {
                ((delegate* unmanaged<nint, char*, int>)Slot(link, 20))(link, t);   // SetPath
                ((delegate* unmanaged<nint, char*, int>)Slot(link, 7))(link, d);    // SetDescription
                ((delegate* unmanaged<nint, char*, int>)Slot(link, 9))(link, wd);   // SetWorkingDirectory
                ((delegate* unmanaged<nint, char*, int, int>)Slot(link, 17))(link, t, 0); // SetIconLocation
            }
            if (((delegate* unmanaged<nint, Guid*, nint*, int>)Slot(link, 0))(link, &iidFile, &file) < 0) return;
            Directory.CreateDirectory(Path.GetDirectoryName(lnkPath)!);
            fixed (char* path = lnkPath)
                ((delegate* unmanaged<nint, char*, int, int>)Slot(file, 6))(file, path, 1); // IPersistFile.Save
        }
        finally
        {
            if (file != 0) ((delegate* unmanaged<nint, uint>)Slot(file, 2))(file);
            if (link != 0) ((delegate* unmanaged<nint, uint>)Slot(link, 2))(link);
        }
    }

    static void* Slot(nint obj, int i) => (*(void***)obj)[i];

    [LibraryImport("ole32.dll")] private static partial int CoInitializeEx(nint reserved, uint coinit);
    [LibraryImport("ole32.dll")] private static partial int CoCreateInstance(Guid* clsid, nint outer, uint ctx, Guid* iid, nint* obj);
    [LibraryImport("user32.dll", StringMarshalling = StringMarshalling.Utf16)]
    private static partial nint FindWindowW(string className, string windowName);
}

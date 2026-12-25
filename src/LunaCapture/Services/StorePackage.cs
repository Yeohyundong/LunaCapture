using System.Runtime.InteropServices;
using LunaCapture.Interop;

namespace LunaCapture.Services;

/// <summary>
/// Microsoft Store판(MSIX)으로 실행 중인지와 Store판에서만 달라지는 동작.
/// 실행 파일은 GitHub판과 같다. 설치, 업데이트, 제거는 Windows와 Store가 맡는다.
/// </summary>
internal static unsafe partial class StorePackage
{
    /// <summary>store/AppxManifest.xml의 TaskId와 같아야 한다.</summary>
    const string StartupTaskId = "LunaCaptureStartup";

    public static bool IsPackaged { get; } = HasIdentity();

    static bool HasIdentity()
    {
        const int noPackage = 15700; // APPMODEL_ERROR_NO_PACKAGE
        uint length = 0;
        return GetCurrentPackageFullName(&length, null) != noPackage;
    }

    /// <summary>패키지에 함께 넣은 파일. GitHub판이거나 파일이 없으면 null.</summary>
    public static string? Bundled(string name)
    {
        if (!IsPackaged) return null;
        string path = Path.Combine(AppContext.BaseDirectory, name);
        return File.Exists(path) ? path : null;
    }

    public static bool OpenUpdates() => Open("ms-windows-store://downloadsandupdates");
    public static bool OpenInstalledApps() => Open("ms-settings:appsfeatures");
    public static bool OpenStartupApps() => Open("ms-settings:startupapps");
    static bool Open(string uri) => Shell32.ShellExecuteW(0, "open", uri, null, null, Win.SW_SHOW) > 32;

    // ── Windows 시작 시 자동 실행: Windows.ApplicationModel.StartupTask를 vtable 슬롯으로 직접 호출 ──

    public static bool StartupEnabled => Startup(null);

    /// <returns>바꾼 뒤 자동 실행이 켜져 있는지. 사용자가 Windows 설정에서 껐다면 앱이 다시 켤 수 없다.</returns>
    public static bool SetStartup(bool enabled) => Startup(enabled);

    static bool Startup(bool? enable)
    {
        bool result = false;
        Exception? error = null;
        // UI 스레드는 STA라서 비동기 결과를 기다리면 멈출 수 있다.
        var worker = new Thread(() =>
        {
            try { result = StartupCore(enable); }
            catch (Exception ex) { error = ex; }
        }) { IsBackground = true };
        worker.SetApartmentState(ApartmentState.MTA);
        worker.Start();
        if (!worker.Join(5000)) throw new TimeoutException(T("자동 실행 상태를 확인하지 못했어요.", "Couldn't check the startup setting."));
        if (error != null) throw new InvalidOperationException(T("자동 실행 상태를 확인하지 못했어요.", "Couldn't check the startup setting."), error);
        return result;
    }

    static bool StartupCore(bool? enable)
    {
        const int enabledState = 2, enabledByPolicy = 4;
        Guid iidStatics = new("ee5b60bd-a148-41a7-b26e-e8b88a1e62f8"); // IStartupTaskStatics
        nint className = 0, taskId = 0, statics = 0, pending = 0, task = 0;
        Check(RoInitialize(1 /* MTA */));
        try
        {
            const string name = "Windows.ApplicationModel.StartupTask";
            Check(WindowsCreateString(name, name.Length, &className));
            Check(WindowsCreateString(StartupTaskId, StartupTaskId.Length, &taskId));
            Check(RoGetActivationFactory(className, &iidStatics, &statics));
            Check(((delegate* unmanaged<nint, nint, nint*, int>)Slot(statics, 7))(statics, taskId, &pending)); // GetAsync
            Wait(pending);
            Check(((delegate* unmanaged<nint, nint*, int>)Slot(pending, 8))(pending, &task)); // GetResults
            if (enable == true)
            {
                Release(ref pending);
                Check(((delegate* unmanaged<nint, nint*, int>)Slot(task, 6))(task, &pending)); // RequestEnableAsync
                Wait(pending);
            }
            else if (enable == false) Check(((delegate* unmanaged<nint, int>)Slot(task, 7))(task)); // Disable
            int state;
            Check(((delegate* unmanaged<nint, int*, int>)Slot(task, 8))(task, &state)); // State
            return state is enabledState or enabledByPolicy;
        }
        finally
        {
            Release(ref task);
            Release(ref pending);
            Release(ref statics);
            if (taskId != 0) WindowsDeleteString(taskId);
            if (className != 0) WindowsDeleteString(className);
            RoUninitialize();
        }
    }

    static void Wait(nint operation)
    {
        Guid iidInfo = new("00000036-0000-0000-c000-000000000046"); // IAsyncInfo
        nint info = 0;
        Check(((delegate* unmanaged<nint, Guid*, nint*, int>)Slot(operation, 0))(operation, &iidInfo, &info));
        try
        {
            int status = 0;
            for (int i = 0; i < 400; i++)
            {
                Check(((delegate* unmanaged<nint, int*, int>)Slot(info, 7))(info, &status)); // Status
                if (status != 0) break;
                Thread.Sleep(10);
            }
            if (status != 1) throw new InvalidOperationException($"StartupTask 응답 {status}");
        }
        finally { Release(ref info); }
    }

    static void Release(ref nint obj)
    {
        if (obj != 0) ((delegate* unmanaged<nint, uint>)Slot(obj, 2))(obj);
        obj = 0;
    }

    static void Check(int hr) => Marshal.ThrowExceptionForHR(hr);
    static void* Slot(nint obj, int i) => (*(void***)obj)[i];

    [LibraryImport("kernel32.dll")] private static partial int GetCurrentPackageFullName(uint* length, char* name);
    [LibraryImport("combase.dll")] private static partial int RoInitialize(int type);
    [LibraryImport("combase.dll")] private static partial void RoUninitialize();
    [LibraryImport("combase.dll")] private static partial int RoGetActivationFactory(nint name, Guid* iid, nint* factory);
    [LibraryImport("combase.dll", StringMarshalling = StringMarshalling.Utf16)]
    private static partial int WindowsCreateString(string text, int length, nint* result);
    [LibraryImport("combase.dll")] private static partial int WindowsDeleteString(nint text);
}

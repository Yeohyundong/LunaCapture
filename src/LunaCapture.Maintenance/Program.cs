using System.Diagnostics;
using LunaCapture;
using LunaCapture.Services;

try
{
    string dir = AppContext.BaseDirectory;
    if (args.Length != 5 || !UpdateInstaller.IsStageDirectory(dir) ||
        !string.Equals(Path.GetFileName(Environment.ProcessPath), UpdateInstaller.HelperName, StringComparison.OrdinalIgnoreCase))
        return 2;
    string target = UpdateInstaller.InstalledExe;
    return Maintenance.Apply(dir, target, args, "LunaCapture.UpdateInstaller", (flag, value) =>
    {
        var start = new ProcessStartInfo(target) { UseShellExecute = false, WorkingDirectory = Path.GetDirectoryName(target)! };
        start.ArgumentList.Add(flag);
        start.ArgumentList.Add(value);
        return Process.Start(start) ?? throw new IOException("앱 실행 실패");
    });
}
catch (Exception ex)
{
    Log.Error(ex);
    return ex is UnauthorizedAccessException ? 5 : 2;
}

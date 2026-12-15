using System.Diagnostics;
using System.Security.Cryptography;

namespace LunaCapture.Services;

// 앱과 독립 도우미가 공유하는 교체 규약. 이전 도우미의 version/healthy 신호도 유지한다.
internal static class UpdateInstaller
{
    internal const string HelperName = "LunaCapture.Maintenance.exe";
    internal static string CacheRoot => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "LunaCapture", "Updates");
    internal static string InstalledExe => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs", "LunaCapture", "LunaCapture.exe");

    internal static bool IsStageDirectory(string directory) => IsStageDirectory(directory, CacheRoot);

    internal static bool IsStageDirectory(string directory, string root)
    {
        string full = Path.TrimEndingDirectorySeparator(Path.GetFullPath(directory));
        string name = Path.GetFileName(full);
        int dash = name.IndexOf('-');
        return dash > 0 && Version.TryParse(name[..dash], out var version) && version.Build >= 0 &&
            Guid.TryParseExact(name[(dash + 1)..], "N", out _) &&
            string.Equals(Path.GetDirectoryName(full), Path.GetFullPath(root), StringComparison.OrdinalIgnoreCase)
            && Directory.Exists(full) && (File.GetAttributes(full) & FileAttributes.ReparsePoint) == 0
            && (File.GetAttributes(root) & FileAttributes.ReparsePoint) == 0;
    }

    internal static string Digest(string path)
    {
        using var file = File.OpenRead(path);
        return Convert.ToHexString(SHA256.HashData(file));
    }

    internal static Version FileVersion(string path)
    {
        var info = FileVersionInfo.GetVersionInfo(path);
        return new Version(info.FileMajorPart, info.FileMinorPart, info.FileBuildPart);
    }

    internal static void ReplaceExecutable(string next, string target, string backup) => File.Replace(next, target, backup, true);

    internal static bool CanReplaceInstalled(Version? installed, Version offered) => installed != null && installed < offered;

    internal static bool IsUpdateParent(string? parent, string installed, string parentDigest) =>
        parent != null && (string.Equals(parent, installed, StringComparison.OrdinalIgnoreCase) ||
            (parentDigest.Length == 64 && Digest(parent) == parentDigest));

    public static void SignalHealthy(string[] args, string version)
    {
        if (args.Length != 2 || args[0] != "--update-health") return;
        try
        {
            if (IsStageDirectory(args[1]) && File.ReadAllText(Path.Combine(args[1], "version")) == version)
                File.WriteAllText(Path.Combine(args[1], "healthy"), version);
        }
        catch (Exception ex) { Log.Error(ex); }
    }
}

namespace LunaCapture;

/// <summary>최소한의 파일 로그 (%LOCALAPPDATA%\LunaCapture\log.txt).</summary>
internal static class Log
{
    internal static readonly string Path = System.IO.Path.Combine(
        Environment.GetEnvironmentVariable("LUNA_SETTINGS_DIR") is { Length: > 0 } test &&
        Environment.GetEnvironmentVariable("LUNA_HISTORY_DIR") is { Length: > 0 }
            ? test : System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "LunaCapture"),
        "log.txt");

    public static void Error(Exception ex) => Write("ERROR " + ex);

    public static void Info(string message) => Write("INFO  " + message);

    internal const int ReportLength = 3000;

    /// <summary>의견에 붙여 넣을 최근 기록. 피드백 글자 수 안에 들어가며 사용자 폴더와 계정 이름은 가린다.</summary>
    public static string? Report()
    {
        try
        {
            using var file = new FileStream(Path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            file.Seek(-Math.Min(file.Length, 64 * 1024), SeekOrigin.End);
            using var reader = new StreamReader(file);
            return Report(reader.ReadToEnd(), Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), Environment.UserName);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return null; }
    }

    internal static string? Report(string log, string profile, string user)
    {
        log = log.Trim();
        if (log.Length == 0) return null;
        if (profile.Length > 3) log = log.Replace(profile, "%USERPROFILE%", StringComparison.OrdinalIgnoreCase);
        if (user.Length > 0) log = log.Replace(@"\" + user, @"\사용자", StringComparison.OrdinalIgnoreCase);
        if (log.Length > ReportLength)
        {
            log = log[^ReportLength..];
            // 잘린 첫 줄은 버린다. 한 줄이 아주 길면 그대로 둔다.
            int line = log.IndexOf('\n');
            if (line >= 0 && line < log.Length - 1) log = log[(line + 1)..];
        }
        return $"[LunaCapture {Services.Installer.Version}, Windows {Environment.OSVersion.Version}]{Environment.NewLine}{log}";
    }

    static void Write(string line)
    {
        try
        {
            Directory.CreateDirectory(System.IO.Path.GetDirectoryName(Path)!);
            File.AppendAllText(Path, $"{DateTime.Now:yyyy-MM-dd HH:mm:ss} {line}{Environment.NewLine}");
        }
        catch { /* 로그 실패는 무시 */ }
    }
}

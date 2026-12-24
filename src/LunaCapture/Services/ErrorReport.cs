namespace LunaCapture.Services;

internal static class ErrorReport
{
    internal const int MaxLength = 3000;

    /// <summary>의견에 붙여 넣을 최근 기록. 피드백 글자 수 안에 들어가며 사용자 폴더와 계정 이름은 가린다.</summary>
    public static string? Read()
    {
        try
        {
            using var file = new FileStream(Log.Path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            file.Seek(-Math.Min(file.Length, 64 * 1024), SeekOrigin.End);
            using var reader = new StreamReader(file);
            return Read(reader.ReadToEnd(), Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), Environment.UserName);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return null; }
    }

    internal static string? Read(string log, string profile, string user)
    {
        log = log.Trim();
        if (log.Length == 0) return null;
        if (profile.Length > 3) log = log.Replace(profile, "%USERPROFILE%", StringComparison.OrdinalIgnoreCase);
        if (user.Length > 0) log = log.Replace(@"\" + user, @"\사용자", StringComparison.OrdinalIgnoreCase);
        if (log.Length > MaxLength)
        {
            log = log[^MaxLength..];
            // 잘린 첫 줄은 버린다. 한 줄이 아주 길면 그대로 둔다.
            int line = log.IndexOf('\n');
            if (line >= 0 && line < log.Length - 1) log = log[(line + 1)..];
        }
        return $"[LunaCapture {Installer.Version}, Windows {Environment.OSVersion.Version}]{Environment.NewLine}{log}";
    }
}

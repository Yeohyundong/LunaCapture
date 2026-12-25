namespace LunaCapture.Services;

internal static class FeedbackSelfTest
{
    public static void Run(string output)
    {
        void Check(bool condition, string name) { if (!condition) throw new Exception(name); }
        var url = new Uri(ReleaseChannel.FeedbackUrl("1.4.17+a&b"));
        Check(url is { Scheme: "https", Host: "docs.google.com" } && url.AbsolutePath.StartsWith("/forms/d/e/") && url.AbsolutePath.EndsWith("/viewform"), "feedback form address");
        Check(url.Query.StartsWith("?usp=pp_url&entry.") && url.Query.EndsWith("=1.4.17%2Ba%26b"), "app version prefilled and escaped");
        Check(ErrorReport.Read("  \n", @"C:\Users\hong", "hong") == null, "empty error report");
        string path = @"C:\Users\hong\Pictures\a.png";
        string report = ErrorReport.Read(string.Concat(Enumerable.Repeat($"ERROR {path} D:\\home\\hong\\b\n", 200)), @"C:\Users\hong", "hong")!;
        Check(!report.Contains("hong") && report.Contains(@"%USERPROFILE%\Pictures\a.png"), "error report hides the account");
        Check(report.Length < ErrorReport.MaxLength + 200 && report.Split('\n').Skip(1).All(l => l.StartsWith("ERROR")), "error report length and whole lines");
        File.WriteAllText(output, "의견 검증 통과: 설문 주소·앱 버전 미리 채우기·오류 기록 가림과 길이\n");
    }
}

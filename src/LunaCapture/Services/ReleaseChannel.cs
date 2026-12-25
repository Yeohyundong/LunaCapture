namespace LunaCapture.Services;

internal static class ReleaseChannel
{
    public const string Repository = "Yeohyundong/LunaCapture";
    public const string WebUrl = "https://github.com/" + Repository;
    public static string PrivacyUrl => WebUrl + "/blob/main/" + T("PRIVACY.md", "PRIVACY.en.md");
    /// <summary>사진 도구가 처음 쓰일 때 받는 AI 모델. 앱 Release와 섞이지 않게 시험판으로 표시해 둔 Release다.</summary>
    public const string ModelUrl = WebUrl + "/releases/download/models-1/";
    public const string LatestApi = "https://api.github.com/repos/" + Repository + "/releases/latest";
    /// <summary>의견을 받는 구글 설문. 앱 버전 칸만 미리 채워서 연다.</summary>
    const string FeedbackForm = "https://docs.google.com/forms/d/e/1FAIpQLSfPsi6tbruiCJpPOz_6JAo6W-H6M_pSLTiCj4kdklP1uC_urQ/viewform";
    const string FeedbackVersionField = "entry.563012769";
    public static string FeedbackUrl(string version) => $"{FeedbackForm}?usp=pp_url&{FeedbackVersionField}={Uri.EscapeDataString(version)}";
}

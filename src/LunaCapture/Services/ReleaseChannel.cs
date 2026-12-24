namespace LunaCapture.Services;

internal static class ReleaseChannel
{
    public const string Repository = "Yeohyundong/LunaCapture";
    public const string WebUrl = "https://github.com/" + Repository;
    public const string PrivacyUrl = WebUrl + "/blob/main/PRIVACY.md";
    public const string LatestApi = "https://api.github.com/repos/" + Repository + "/releases/latest";
    public const string FeedbackEndpoint = "https://lunacapture-feedback-hyundong.undong.chatgpt.site/api/feedback";
}

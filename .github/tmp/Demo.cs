namespace LunaCapture;
internal sealed unsafe partial class TrayApp
{
    public void Demo()
    {
        switch (Environment.GetEnvironmentVariable("DEMO"))
        {
            case "history": OpenHistory(); break;
            case "capture": StartCapture(Capture.CaptureMode.Image); break;
            case "record": StartCapture(Capture.CaptureMode.Record); break;
            case "welcome": OpenWelcome(); break;
            case "settings": OpenSettings(false); break;
            case "feedback": OpenFeedback(); break;
            case "editor": OpenEditorFromTray(); break;
            case "models":
                foreach (int scale in new[] { 1, 4 })
                {
                    Imaging.PhotoModels.Prepare(scale, _ => { }, default).GetAwaiter().GetResult();
                    using var file = Imaging.PhotoModels.For(scale).OpenVerified();
                    Log.Info($"model ok {file.Length} {Imaging.PhotoModels.For(scale).Url}");
                }
                Destroy(); break;
        }
    }
}

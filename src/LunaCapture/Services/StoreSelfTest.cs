using LunaCapture.Graphics;
using LunaCapture.Imaging;

namespace LunaCapture.Services;

/// <summary>설치한 Store판 안에서만 실행한다 (`--store-selftest 결과파일`). 화질 개선 모델(약 5MB)을 내려받는다.</summary>
internal static class StoreSelfTest
{
    public static void Run(string output)
    {
        void Check(bool condition, string name) { if (!condition) throw new Exception(name); }
        Interop.GdiPlus.Startup();
        try
        {
            Check(StorePackage.IsPackaged, "package identity");
            Check(Installer.ShouldOffer() == Installer.Offer.None && !Installer.IsRunningInstalled, "self install disabled");
            Check(!StartupRegistration.IsEnabled, "startup is off by default");
            StartupRegistration.Set(true);
            Check(StartupRegistration.IsEnabled, "startup on");
            StartupRegistration.Set(false);
            Check(!StartupRegistration.IsEnabled, "startup off");

            AppSettings.Load();
            int limit = AppSettings.Current.HistoryMax;
            AppSettings.Current.HistoryMax = limit == 50 ? 200 : 50;
            Check(AppSettings.TrySave(), "settings save");
            AppSettings.Load();
            Check(AppSettings.Current.HistoryMax == (limit == 50 ? 200 : 50), "settings reload");
            AppSettings.Current.HistoryMax = limit;
            Check(AppSettings.TrySave(), "settings overwrite");

            var image = new PixelImage(32, 24);
            Array.Fill(image.Bgra, (byte)255);
            int before = HistoryStore.LoadAll().Count;
            string? id = HistoryStore.AddImage(image, null);
            Check(id != null && HistoryStore.LoadAll().Count == before + 1 && HistoryStore.LoadOriginal(id) != null, "history");

            Check(PhotoModels.Engine.FilePath.StartsWith(AppContext.BaseDirectory, StringComparison.OrdinalIgnoreCase) &&
                PhotoModels.Engine.Present, "bundled engine");
            PhotoModels.Prepare(2, _ => { }, default).GetAwaiter().GetResult();
            var larger = PhotoWorker.Run(image, 2, _ => { }, default).GetAwaiter().GetResult();
            Check(larger.Width == 64 && larger.Height == 48, "photo worker");
            File.WriteAllText(output, $"Store판 검증 통과: 자체 설치 끔, 자동 실행 켜고 끄기, 설정과 기록 저장, 포함된 실행 엔진으로 화질 개선 (기존 기록 {before}개)\n");
        }
        catch (Exception ex)
        {
            File.WriteAllText(output, "FAIL " + ex);
            Environment.ExitCode = 1;
        }
    }
}

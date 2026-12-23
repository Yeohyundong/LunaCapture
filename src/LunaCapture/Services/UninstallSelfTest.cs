using System.Text.Json;

namespace LunaCapture.Services;

internal static class UninstallSelfTest
{
    public static void Run(string root)
    {
        if (string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("LUNA_SETTINGS_DIR")) ||
            string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("LUNA_HISTORY_DIR")))
            throw new InvalidOperationException("격리된 설정·기록 경로가 필요합니다.");
        static void Check(bool ok)
        {
            if (!ok) throw new InvalidOperationException("제거 대상 또는 저장 파일 보존 검사 실패");
        }

        for (int mask = 0; mask < 8; mask++)
        {
            var selected = (RemoveData)mask;
            string dir = Directory.CreateDirectory(Path.Combine(root, "제거 검사-" + Guid.NewGuid().ToString("N"))).FullName;
            string Save(string name, string content = "test")
            {
                var file = Path.Combine(dir, name);
                File.WriteAllText(file, content);
                return file;
            }
            // 설치·설정·기록·로그·사용자 저장 폴더가 모두 겹치는 경우.
            string exe = Save("LunaCapture.exe"), previous = Save("LunaCapture.exe.previous");
            string settings = Save("settings.json"), log = Save("log.txt");
            string png = Save("사용자 이미지.png"), gif = Save("저장.gif"), mp4 = Save("저장.mp4");
            string orphan = Save("20261219_123456_006.orig.png"), bad = Save("20261219_123456_007.json", "{}");
            Directory.CreateDirectory(Path.Combine(dir, "하위"));
            string nested = Save(Path.Combine("하위", "log.txt"));
            string Record(string id, string? file = null) => Save(id + ".json", JsonSerializer.Serialize(
                new HistoryEntry { Id = id, Created = DateTime.Now, FilePath = file }, HistoryJson.Default.HistoryEntry));
            const string id = "20261219_123456_001";
            string original = Save(id + ".orig.png"), thumb = Save(id + ".thumb.png"), metadata = Record(id, png);
            string collision = Save("20261219_123456_002.orig.png");
            string other = Record("20261219_123456_002", collision);
            var plan = UninstallPlan.Inspect(dir, settings, dir, log);
            Check(plan.Skipped && plan.Records == 2 && plan.Size(RemoveData.Settings) == 4 && plan.Size(RemoveData.Log) == 4);
            long history = new FileInfo(metadata).Length + new FileInfo(other).Length + 8;
            Check(plan.Total(selected) == 8 + ((mask & 1) != 0 ? 4 : 0) +
                ((mask & 2) != 0 ? history : 0) + ((mask & 4) != 0 ? 4 : 0));
            Check(plan.Clean(selected) == 0 && !File.Exists(previous));
            Check(File.Exists(settings) == ((mask & 1) == 0) && File.Exists(log) == ((mask & 4) == 0));
            foreach (var file in new[] { original, thumb, metadata, other }) Check(File.Exists(file) == ((mask & 2) == 0));
            foreach (var file in new[] { exe, png, gif, mp4, orphan, nested, collision }) Check(File.ReadAllText(file) == "test");
            Check(File.ReadAllText(bad) == "{}");
            if (mask != 0) continue;

            string cache = Path.Combine(dir, "Updates");
            string stage = Directory.CreateDirectory(Path.Combine(cache, "1.3.2-" + Guid.NewGuid().ToString("N"))).FullName;
            string update = Save(Path.Combine(stage, "LunaCapture.exe")), user = Save(Path.Combine(stage, "캡처.png"));
            string unknown = Save(Path.Combine(Directory.CreateDirectory(Path.Combine(cache, "개인")).FullName, "LunaCapture.exe"));
            Check(UninstallPlan.Inspect(dir, settings, dir, log, cache).Clean(RemoveData.None) == 0);
            Check(!File.Exists(update) && File.Exists(unknown) && File.Exists(user) && File.Exists(exe));

            string models = Directory.CreateDirectory(Path.Combine(dir, "Models")).FullName;
            string custom = Save(Path.Combine(models, "birefnet-lite-1024.onnx"));
            string note = Path.Combine(models, "BiRefNet-LICENSE.txt");
            using (var stream = Imaging.PhotoModels.Notice(Path.GetFileName(note)))
            using (var output = File.Create(note)) stream.CopyTo(output);
            Check(UninstallPlan.Inspect(dir, settings, dir, log, models: models).Clean(RemoveData.None) == 0);
            Check(!File.Exists(note) && File.ReadAllText(custom) == "test");

            // 확인 뒤 추가·변경되거나 사용 중인 파일은 지우지 않는다.
            string recent = Record("20261219_123456_003");
            Check(!plan.SameHistory(UninstallPlan.Inspect(dir, settings, dir, log)));
            File.AppendAllText(log, "new");
            using var locked = File.OpenRead(original);
            Check(plan.Clean(RemoveData.History) == 1 && File.Exists(metadata) && File.Exists(original) && File.Exists(recent));
            using var held = File.Open(settings, FileMode.Open, FileAccess.Read, FileShare.Read);
            Check(plan.Clean(RemoveData.Settings | RemoveData.Log) == 2 && File.Exists(settings) && File.Exists(recent)
                && File.ReadAllText(log) == "testnew");
        }
    }
}

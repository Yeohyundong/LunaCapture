using System.Text.Json;
using LunaCapture.Graphics;

namespace LunaCapture.Services;

internal static class HistoryManagementSelfTest
{
    public static void Run(string root)
    {
        static void Check(bool ok, string message)
        {
            if (!ok) throw new InvalidOperationException("기록 관리 검사 실패 · " + message);
        }
        string? oldDir = Environment.GetEnvironmentVariable("LUNA_HISTORY_DIR");
        var settings = AppSettings.Current;
        Check(!string.IsNullOrEmpty(oldDir) && !string.IsNullOrEmpty(Environment.GetEnvironmentVariable("LUNA_SETTINGS_DIR")), "격리 필요");
        int oldLimit = settings.HistoryMax, oldDays = settings.HistoryRetentionDays;
        string dir = Path.Combine(root, "history-management-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        Environment.SetEnvironmentVariable("LUNA_HISTORY_DIR", dir);
        try
        {
            settings.HistoryMax = 100;
            var today = new DateTime(2026, 12, 19);
            var fresh = JsonSerializer.Deserialize("""{"HistoryMax":100}""", SettingsJson.Default.AppSettings)!;
            Check(fresh.HistoryRetentionDays == 0, "이전 설정 기본 꺼짐");
            foreach (int days in HistoryStore.RetentionOptions)
            {
                settings.HistoryRetentionDays = days;
                var roundtrip = JsonSerializer.Deserialize(JsonSerializer.Serialize(settings, SettingsJson.Default.AppSettings),
                    SettingsJson.Default.AppSettings)!;
                Check(roundtrip.HistoryRetentionDays == days, "기간 설정 복원");
            }

            // 최신 순: 수정본, 다른 캡처, 원본
            HistoryEntry[] pair = [new() { Id = "c", EditedFrom = "a", Created = today }, new() { Id = "b", Created = today.AddDays(-20) },
                new() { Id = "a", Created = today.AddDays(-30) }];
            Check(HistoryStore.Overflow(pair, 2).Count == 0 && HistoryStore.Overflow(pair, 1).Single().Id == "b" &&
                HistoryStore.Overflow(pair[1..], 1).Single().Id == "a", "보관 개수에서 수정본의 원본 유지");
            Check(HistoryStore.Expired(pair, 7, today, null).Single().Id == "b", "자동 정리에서 수정본의 원본 유지");
            Check(HistoryStore.Expired(pair, 7, today.AddDays(60), null).Count == 3, "수정본과 원본 함께 정리");

            var image = new PixelImage(32, 24);
            Array.Fill(image.Bgra, (byte)255);
            string png = Path.Combine(dir, "별도 저장.png"), gif = Path.Combine(dir, "별도 저장.gif"), mp4 = Path.Combine(dir, "별도 저장.mp4");
            PngEncoder.Save(image, png);
            File.WriteAllText(gif, "gif"); File.WriteAllText(mp4, "mp4");
            var original = File.ReadAllBytes(png);
            string linked = HistoryStore.AddImage(image, png)!;
            string only = HistoryStore.AddImage(image, null)!;
            string missing = HistoryStore.AddImage(image, png + ".missing")!;
            HistoryStore.AddRecording("gif", gif, image, 32, 24);
            HistoryStore.AddRecording("mp4", mp4, null, 32, 24);
            var all = HistoryStore.LoadAll();
            var summary = HistoryStore.Summarize(all);
            long expected = Directory.GetFiles(dir).Where(f => f != png && f != gif && f != mp4).Sum(f => new FileInfo(f).Length);
            Check(summary == new HistorySummary(5, expected, 1, 2), "개수·용량·누락된 파일");
            Check(!HistoryStore.Delete("../outside") && !HistoryStore.Delete("별도 저장"), "ID 범위");

            foreach (var e in all)
            {
                var age = e.Id == linked ? 6 : e.Id == only ? 7 : e.Id == missing ? 0 : e.Kind == "gif" ? 30 : 90;
                e.Created = today.AddDays(-age).AddHours(23).AddMinutes(59);
            }
            foreach (var e in all)
                File.WriteAllText(Path.Combine(dir, e.Id + ".json"), JsonSerializer.Serialize(e, HistoryJson.Default.HistoryEntry));
            var recent = HistoryPeriod.Recent(today, 7);
            Check(HistoryStore.Filter(all, "image", recent).Count == 2 && HistoryStore.Filter(all, "gif", recent).Count == 0, "종류와 기간 교집합");
            var custom = new HistoryPeriod(today.AddDays(-30), today.AddDays(-7));
            Check(HistoryStore.Filter(all, "", custom).Count == 2 && !new HistoryPeriod(today, today.AddDays(-1)).Valid, "양 끝 날짜 포함");
            Check(HistoryStore.Expired(all, 0, today, null).Count == 0 && HistoryStore.Expired(all, -1, today, null).Count == 0, "끄기·잘못된 설정");
            Check(HistoryStore.Expired(all, 7, today, only).Count == 2, "편집 중 보호");
            settings.HistoryMax = 0;
            Check(HistoryStore.Expired(all, 7, today, null).Count == 0, "보관 일시 중단");
            settings.HistoryMax = 100;
            var expired = HistoryStore.Expired(HistoryStore.LoadDates(), 7, today, null);
            Check(expired.All(e => e.Id != linked && e.Id != missing), "자동 정리용 날짜 읽기");
            Check(HistoryStore.Remove(expired) == new HistoryRemoval(3, 0), "기간 정리");
            var left = HistoryStore.LoadAll();
            Check(left.Count == 2 && left.All(e => e.Id == linked || e.Id == missing), "범위 밖 유지");
            Check(HistoryStore.Remove(left) == new HistoryRemoval(2, 0) && HistoryStore.LoadAll().Count == 0, "전체 정리");
            Check(Directory.GetFiles(dir).Length == 3 && File.ReadAllBytes(png).SequenceEqual(original) &&
                File.ReadAllText(gif) == "gif" && File.ReadAllText(mp4) == "mp4", "별도 저장 파일 보존");
        }
        finally
        {
            settings.HistoryMax = oldLimit;
            settings.HistoryRetentionDays = oldDays;
            Environment.SetEnvironmentVariable("LUNA_HISTORY_DIR", oldDir);
        }
    }
}

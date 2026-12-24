using System.Text.Json;
using LunaCapture.Editor;
using LunaCapture.Graphics;
using LunaCapture.Interop;

namespace LunaCapture.Services;

internal static class PhotoOutputSelfTest
{
    public static void Run(string root)
    {
        if (string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("LUNA_SETTINGS_DIR")) ||
            string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("LUNA_HISTORY_DIR")))
            throw new InvalidOperationException("사진 출력 검사는 임시 설정·기록 폴더가 필요합니다.");

        static void Check(bool ok, string message)
        {
            if (!ok) throw new InvalidOperationException("사진 출력 검사 실패 · " + message);
        }

        var old = JsonSerializer.Deserialize("""{"HistoryMax":0,"OpenEditor":false}""", SettingsJson.Default.AppSettings)!;
        Check(old.AutoSaveImage && old.AutoCopyImage && !old.KeepHistory && !old.ShouldOpenEditor, "이전 설정 호환");
        var s = AppSettings.Current;
        var previous = (s.AutoSaveImage, s.AutoCopyImage, s.HistoryMax, s.OpenEditor, s.ImageFolder);
        var original = new PixelImage(64, 48);
        Array.Fill(original.Bgra, (byte)255);
        List<Annotation> items = [new RectAnnotation { A = new(5, 5), B = new(38, 32), Color = 0xFFFF0000, Width = 4 }];
        var edited = Composer.Compose(original, items);
        var outputs = Path.Combine(root, "photo-output");
        try
        {
            s.OpenEditor = false;
            for (int i = 0; i < 8; i++)
            {
                s.AutoSaveImage = (i & 1) != 0;
                s.AutoCopyImage = (i & 2) != 0;
                s.HistoryMax = (i & 4) != 0 ? 100 : 0;
                s.ImageFolder = Path.Combine(outputs, i.ToString());
                var restored = JsonSerializer.Deserialize(JsonSerializer.Serialize(s, SettingsJson.Default.AppSettings),
                    SettingsJson.Default.AppSettings)!;
                Check(restored.ShouldOpenEditor == (i == 0) && restored.AutoSaveImage == s.AutoSaveImage &&
                    restored.AutoCopyImage == s.AutoCopyImage && restored.KeepHistory == s.KeepHistory, $"설정 {i}");
                var before = HistoryStore.LoadAll().Select(e => e.Id).ToArray();
                List<PixelImage> copies = [];
                bool Copy(PixelImage image) { copies.Add(image); return true; }
                var output = new PhotoOutput("photo.png");
                var captured = output.Write(original, original, [], Copy);
                Check(captured.Error == null && captured.Recorded == s.KeepHistory && captured.Copied == s.AutoCopyImage &&
                    File.Exists(captured.Path) == s.AutoSaveImage && captured.HasOutput == (i != 0), $"캡처 {i}");
                var result = output.Write(edited, original, items, Copy);
                Check(result.Error == null && result.Recorded == s.KeepHistory && result.Copied == s.AutoCopyImage &&
                    result.Path == captured.Path && result.HasOutput == (i != 0), $"완료 {i}");
                Check(s.AutoCopyImage ? copies.SequenceEqual([original, edited]) : copies.Count == 0, $"복사 {i}");
                if (s.AutoSaveImage)
                    Check(GdiPlus.LoadImage(result.Path!)!.Bgra.SequenceEqual(edited.Bgra), $"PNG 편집 반영 {i}");
                else Check(!Directory.Exists(s.ImageFolder), $"저장 폴더 생성 {i}");

                var all = HistoryStore.LoadAll();
                if (s.KeepHistory)
                {
                    var e = all.Single(x => x.Id == output.HistoryId);
                    Check(e.FilePath == result.Path && all.Count == before.Length + 1 &&
                        Composer.Compose(HistoryStore.LoadOriginal(e.Id)!, HistoryStore.LoadItems(e)).Bgra.SequenceEqual(edited.Bgra),
                        $"기록 복원 {i}");
                    if (s.AutoSaveImage)
                    {
                        s.AutoSaveImage = false;
                        var edit = new PhotoOutput(savedPath: e.FilePath, historyId: e.Id);
                        var updated = edit.Write(original, original, [], Copy);
                        var fresh = HistoryStore.LoadAll().Single(x => x.Id == e.Id);
                        Check(updated.Recorded && fresh.FilePath == null && fresh.Items.Count == 0 &&
                            GdiPlus.LoadImage(result.Path!)!.Bgra.SequenceEqual(edited.Bgra), "기존 파일 보존 및 기록 분리");
                        s.AutoSaveImage = true;
                    }
                }
                else Check(before.SequenceEqual(all.Select(e => e.Id)), $"기록 꺼짐 {i}");

                var opened = new PhotoOutput(openedFileName: "example.jpg");
                var saved = opened.Write(edited, original, items, Copy);
                Check(saved.Error == null && saved.Recorded == s.KeepHistory && saved.Copied == s.AutoCopyImage &&
                    (s.AutoSaveImage ? Path.GetFileName(saved.Path) == "example_편집본.png" : saved.Path == null),
                    $"파일 열기 후 편집 {i}");
                if (s.KeepHistory)
                    Check(HistoryStore.LoadAll().Single(e => e.Id == opened.HistoryId).Items.Count == 1, "새 문서 주석");
            }

            foreach (bool autoSave in new[] { true, false })
            {
                s.AutoSaveImage = autoSave; s.AutoCopyImage = false; s.HistoryMax = 100;
                s.ImageFolder = Path.Combine(outputs, "separate-" + autoSave);
                HistoryEntry Entry(string? id) => HistoryStore.LoadAll().Single(e => e.Id == id);
                bool Same(string? id, PixelImage image) => HistoryStore.LoadOriginal(id!)!.Bgra.SequenceEqual(image.Bgra);
                var output = new PhotoOutput("separate.png");
                output.Write(original, original, [], _ => true);
                output.Write(edited, original, items, _ => true);
                string id = output.HistoryId!;
                string? path = output.SavedPath;
                int count = HistoryStore.LoadAll().Count;
                var cropped = Composer.Crop(original, new RECT(0, 0, 20, 16));
                var result = output.Write(cropped, cropped, [], _ => true, originalChanged: true, first: original);
                Check(result.Recorded && result.Error == null && output.HistoryId != id && HistoryStore.LoadAll().Count == count + 1,
                    "수정본을 새 기록으로 추가");
                Check(Same(id, original) && Entry(id) is { EditedFrom: null, Items.Count: 1 } kept && kept.FilePath == path &&
                    Same(output.HistoryId, cropped) && Entry(output.HistoryId).EditedFrom == id, "원본 기록과 수정본 분리");
                Check(autoSave ? output.SavedPath != path && GdiPlus.LoadImage(path!)!.Bgra.SequenceEqual(edited.Bgra) &&
                    Path.GetFileName(output.SavedPath) == "separate_편집본.png" : output.SavedPath == null, "원본 파일과 수정본 파일 분리");

                // 수정본을 다시 열어 또 잘라도 같은 수정본에 저장한다.
                var again = new PhotoOutput(savedPath: output.SavedPath, historyId: output.HistoryId, editedVersion: true);
                var smaller = Composer.Crop(cropped, new RECT(0, 0, 10, 8));
                Check(again.Write(smaller, smaller, [], _ => true, originalChanged: true).Recorded && again.HistoryId == output.HistoryId &&
                    again.SavedPath == output.SavedPath && HistoryStore.LoadAll().Count == count + 1 &&
                    Same(again.HistoryId, smaller) && Same(id, original), "수정본 반복 수정");

                var file = new PhotoOutput(openedFileName: "separate-file.png");
                file.Write(cropped, cropped, [], _ => true, originalChanged: true, first: original);
                Check(HistoryStore.LoadAll().Count == count + 3 && Entry(file.HistoryId).EditedFrom is { } source && Same(source, original),
                    "기록이 없던 이미지의 원본 추가");

                var removed = new PhotoOutput(historyId: id);
                HistoryStore.Delete(id);
                Check(Same(output.HistoryId, smaller) && !removed.Write(cropped, cropped, [], _ => true, originalChanged: true).Recorded &&
                    HistoryStore.LoadAll().Count == count + 2, "원본을 지워도 수정본 유지");
            }
            s.AutoSaveImage = true; s.AutoCopyImage = true;

            var partial = new PhotoOutput("copy-failed.png").Write(original, original, [], _ => false);
            Check(!partial.Copied && partial.Recorded && File.Exists(partial.Path) && partial.Error != null, "복사 실패 시 파일과 기록");
            var ids = HistoryStore.LoadAll().Select(e => e.Id).ToArray();
            s.HistoryMax = 0;
            HistoryStore.TrimToMax();
            Check(ids.Length > 0 && ids.SequenceEqual(HistoryStore.LoadAll().Select(e => e.Id)), "보관 중단 시 기존 기록 유지");
        }
        finally
        {
            (s.AutoSaveImage, s.AutoCopyImage, s.HistoryMax, s.OpenEditor, s.ImageFolder) = previous;
        }
    }
}

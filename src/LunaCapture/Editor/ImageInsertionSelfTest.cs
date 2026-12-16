using LunaCapture.Graphics;
using LunaCapture.Interop;
using LunaCapture.Services;

namespace LunaCapture.Editor;

internal static class ImageInsertionSelfTest
{
    public static void Run(string directory)
    {
        static void Check(bool ok, string reason)
        {
            if (!ok) throw new Exception("이미지 삽입 오류 · " + reason);
        }

        var wide = new PixelImage(800, 200);
        var tall = new PixelImage(20, 40);
        var canvas = new RECT(0, 0, 400, 300);
        var fit = ImagePlacement.Fit(wide, canvas, false);
        Check(fit.A.X == 0 && fit.A.Y == 100 && fit.B.X == 400 && fit.B.Y == 200 &&
            ReferenceEquals(wide, fit.Image), "큰 그림 축소와 원본 보존");
        var edge = ImagePlacement.Fit(tall, canvas, false, new(398, 299));
        Check(edge.A.X == 380 && edge.A.Y == 260 && edge.B.X == 400 && edge.B.Y == 300, "드롭 위치 제한");
        var region = new RECT(300, 158, 400, 298);
        var fill = ImagePlacement.Fit(tall, region, true);
        Check(fill.A.X == 315 && fill.A.Y == 158 && fill.B.X == 385 && fill.B.Y == 298, "영역에 맞춤");
        var group = ImagePlacement.Arrange([wide, tall, wide], canvas, false, null);
        Check(group.Count == 3 && group.All(i => i.A.X >= 0 && i.B.X <= 400 && i.A.Y >= 0 && i.B.Y <= 300)
            && group[0].B.X <= group[1].A.X && group[0].B.Y <= group[2].A.Y, "여러 그림 배치");
        var bounds = ObjectTransfer.Bounds(group, null!);
        Check(!ImagePlacement.FitGroup(group, bounds, new(0, 0, 2, 2), true), "그림이 사라지는 축소 방지");
        Check(ImagePlacement.FitGroup(group, bounds, region, true), "그림 묶음 맞춤");
        Check(group.All(i => i.A.X >= 300 && i.B.X <= 400 && i.A.Y >= 158 && i.B.Y <= 298), "그림 묶음 영역 맞춤");

        var sample = new PixelImage(2, 1);
        sample.Bgra[2] = sample.Bgra[3] = 255;
        string name = $"투명 테스트 {Guid.NewGuid():N}.PNG";
        string path = Path.Combine(directory, name);
        using (var file = File.Create(path)) PngEncoder.Write(sample, file, keepAlpha: true);
        Check(FileDialog.ParseImagePaths(path + "\0\0").SequenceEqual([path]), "파일 한 개");
        var files = FileDialog.ParseImagePaths(directory + "\0" + name + "\0누락.jpg\0\0");
        Check(files.Length == 2 && files[0] == path, "여러 파일 선택");
        var images = EditorWindow.ReadImages(files);
        Check(images.Count == 1 && images[0].Bgra.SequenceEqual(sample.Bgra), "투명 PNG와 누락 파일");
        Check(GdiPlus.LoadImage(path, 1) == null, "픽셀 수 제한");
        var before = File.ReadAllBytes(path);
        var opened = EditableImageFile.Load(path)!;
        Check(opened.Width == 2 && opened.Height == 1 && opened.Bgra.AsSpan(4).SequenceEqual(new byte[] { 255, 255, 255, 255 })
            && opened.Bgra[2] == 255 && images[0].Bgra[7] == 0, "파일 열기와 그림 삽입 투명도 구분");
        string first = EditableImageFile.SaveCopy(opened, directory, name);
        string second = EditableImageFile.SaveCopy(tall, directory, name);
        Check(first != second && first.EndsWith("_편집본.png") && second.EndsWith("_편집본 (2).png") &&
            GdiPlus.LoadImage(first)?.Width == opened.Width && GdiPlus.LoadImage(second)?.Width == tall.Width &&
            before.SequenceEqual(File.ReadAllBytes(path)), "원본과 기존 편집본 보존");
        File.Delete(first);
        File.Delete(second);
        File.Delete(path);
        Check(EditableImageFile.Load(path) == null, "없는 파일 열기");
        var scaled = ImagePlacement.Fit(images[0], new(0, 0, 6, 3), true);
        var white = new PixelImage(6, 3);
        Array.Fill(white.Bgra, (byte)255);
        var result = Composer.Compose(white, [scaled]);
        Check(result.Bgra[0] == 0 && result.Bgra[8] is > 0 and < 255 && result.Bgra[10] == 255 &&
            result.Bgra[20] == 255, "투명 경계 합성");
        var restored = ObjectTransfer.Decode(ObjectTransfer.Encode([scaled]));
        Check(Composer.Compose(white, restored).Bgra.SequenceEqual(result.Bgra), "파일 삭제 후 그림 객체 복원");
    }
}

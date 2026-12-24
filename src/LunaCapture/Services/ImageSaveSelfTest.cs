using LunaCapture.Graphics;
using LunaCapture.Interop;

namespace LunaCapture.Services;

/// <summary>JPG 저장 결과를 Windows의 디코더로 다시 읽어 확인한다.</summary>
internal static class ImageSaveSelfTest
{
    public static void Run(string directory, PixelImage sample)
    {
        static void Check(bool ok, string name) { if (!ok) throw new Exception("JPG 저장: " + name); }

        Check(ImageSaveFormat.Resolve("a.png", false) == "a.png" && ImageSaveFormat.Resolve("a.png", true) == "a.jpg" &&
            ImageSaveFormat.Resolve("a.JPEG", false) == "a.JPEG" && ImageSaveFormat.Resolve("v1.2", true) == "v1.2.jpg" &&
            ImageSaveFormat.Resolve("v1.2", false) == "v1.2.png", "형식에 맞는 파일 이름");

        // 8의 배수가 아닌 크기와 한 픽셀, 색 경계, 투명도
        foreach (var (w, h) in new[] { (1, 1), (7, 17), (131, 77) })
        {
            var image = new PixelImage(w, h);
            for (int y = 0; y < h; y++)
                for (int x = 0; x < w; x++)
                {
                    int o = y * image.Stride + x * 4;
                    image.Bgra[o] = (byte)(x * 255 / w);
                    image.Bgra[o + 1] = (byte)(y * 255 / h);
                    image.Bgra[o + 2] = (byte)(x / 16 % 2 * 200);
                    image.Bgra[o + 3] = (byte)(y < h / 2 ? 255 : x * 255 / w);
                }
            Compare(image, $"{w}×{h}");
        }
        Compare(sample, "편집 결과");

        void Compare(PixelImage image, string name)
        {
            string path = Path.Combine(directory, "jpg-test.jpg");
            ImageSaveFormat.Save(image, path);
            var loaded = GdiPlus.LoadImage(path);
            Check(loaded != null && loaded.Width == image.Width && loaded.Height == image.Height, name + " 크기");
            long error = 0;
            for (int i = 0; i < image.Bgra.Length; i++)
            {
                int a = image.Bgra[i | 3];
                int expected = (i & 3) == 3 ? 255 : (image.Bgra[i] * a + 255 * (255 - a) + 127) / 255;
                error += Math.Abs(expected - loaded!.Bgra[i]);
            }
            Check(error < image.Bgra.Length * 4L, $"{name} 색 차이 {error / (double)image.Bgra.Length:0.00}");
            File.Delete(path);
        }
    }
}

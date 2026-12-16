using LunaCapture.Graphics;
using LunaCapture.Interop;

namespace LunaCapture.Services;

/// <summary>파일을 캔버스로 열 때만 사용한다. 삽입하는 그림은 투명도를 그대로 유지한다.</summary>
internal static class EditableImageFile
{
    public static PixelImage? Load(string path)
    {
        var image = GdiPlus.LoadImage(path, Editor.ObjectTransfer.MaxImagePixels);
        if (image == null) return null;

        // 편집 캔버스와 결과 PNG는 불투명하다. 투명한 부분의 숨은 RGB가 드러나지 않게 합성한다.
        var pixels = image.Bgra;
        for (int i = 0; i < pixels.Length; i += 4)
        {
            int alpha = pixels[i + 3];
            if (alpha == 255) continue;
            for (int j = i; j < i + 3; j++)
                pixels[j] = (byte)((pixels[j] * alpha + 255 * (255 - alpha) + 127) / 255);
            pixels[i + 3] = 255;
        }
        return image;
    }

    public static string CopyName(string sourceName)
    {
        string stem = Path.GetFileNameWithoutExtension(sourceName);
        if (stem.Length > 220) stem = stem[..(char.IsHighSurrogate(stem[219]) ? 219 : 220)];
        return stem + "_편집본.png";
    }

    // 같은 이름의 작업물이나 원본이 저장 폴더에 있어도 덮어쓰지 않는다.
    public static string SaveCopy(PixelImage image, string folder, string sourceName)
    {
        Directory.CreateDirectory(folder);
        string name = CopyName(sourceName);
        for (int i = 1; ; i++)
        {
            string path = Path.Combine(folder, i == 1 ? name : $"{Path.GetFileNameWithoutExtension(name)} ({i}).png");
            FileStream file;
            try { file = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None); }
            catch (IOException) when (File.Exists(path)) { continue; }
            try
            {
                using (file) PngEncoder.Write(image, file);
                return path;
            }
            catch
            {
                try { File.Delete(path); } catch (IOException) { }
                throw;
            }
        }
    }
}

using LunaCapture.Graphics;

namespace LunaCapture.Services;

/// <summary>직접 저장할 때의 파일 형식. 확장자로 PNG와 JPG를 구분하고 자동 저장은 항상 PNG를 쓴다.</summary>
internal static class ImageSaveFormat
{
    public static bool IsJpg(string path) => Path.GetExtension(path).ToLowerInvariant() is ".jpg" or ".jpeg";

    public static void Save(PixelImage image, string path)
    {
        if (!IsJpg(path)) { PngEncoder.Save(image, path); return; }
        using var batch = new FileWriteBatch();
        batch.Stage(path, stream => JpegEncoder.Write(image, stream));
        batch.Commit();
    }

    /// <summary>저장 창에서 고른 형식에 맞는 경로. 직접 입력한 .jpg는 그대로 따르고 다른 점은 이름의 일부로 본다.</summary>
    public static string Resolve(string path, bool jpg)
    {
        if (IsJpg(path)) return path;
        bool png = Path.GetExtension(path).Equals(".png", StringComparison.OrdinalIgnoreCase);
        if (!jpg) return png ? path : path + ".png";
        return png ? Path.ChangeExtension(path, ".jpg") : path + ".jpg";
    }
}

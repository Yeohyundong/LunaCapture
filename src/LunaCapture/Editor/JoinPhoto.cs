using LunaCapture.Graphics;
using LunaCapture.Interop;
using LunaCapture.Services;

namespace LunaCapture.Editor;

// 파일 또는 기록 ID만 유지한다. 원본은 미리보기 생성 시와 출력 시 각각 한 장씩 읽는다.
internal sealed class JoinPhoto(string key, bool history) : IDisposable
{
    public string? HistoryId => history ? key : null;
    public bool IsGif => !history && Path.GetExtension(key).Equals(".gif",StringComparison.OrdinalIgnoreCase);
    public JoinSize Size { get; private set; }
    public GdiSurface? Preview { get; private set; }
    (DateTime, DateTime) _version;

    (DateTime, DateTime) Stamp() => history ? HistoryStore.JoinVersion(key)
        : File.Exists(key) ? (File.GetLastWriteTimeUtc(key), default) : throw new FileNotFoundException();

    public bool Unchanged()
    {
        try { return Preview != null && Stamp() == _version; }
        catch (IOException) { return false; }
        catch (UnauthorizedAccessException) { return false; }
    }

    public PixelImage Read()
    {
        PixelImage? photo = history ? HistoryStore.LoadForJoin(key)
            : GdiPlus.LoadImage(key, ObjectTransfer.MaxImagePixels);
        if (photo == null || !CanvasSpec.Fits(photo.Width,photo.Height) || _version != Stamp())
            throw new InvalidDataException(T("사진을 다시 선택해 주세요.", "Please choose the picture again."));
        return photo;
    }

    public unsafe void Refresh()
    {
        Dispose();
        try
        {
            _version = Stamp();
            var image = Read();
            Size = new(image.Width,image.Height);
            double factor = Math.Min(1,360d / Math.Max(image.Width,image.Height));
            int w = Math.Max(1,(int)Math.Round(image.Width*factor)), h = Math.Max(1,(int)Math.Round(image.Height*factor));
            var preview = new PixelImage(w,h);
            ImageJoin.Draw(preview,image,new(0,0,w,h),false);
            Preview = new GdiSurface(w,h) { PreserveAlpha = true };
            fixed (byte* data = preview.Bgra)
                Buffer.MemoryCopy(data,Preview.Bits,preview.Bgra.Length,preview.Bgra.Length);
        }
        catch (Exception ex) { Log.Error(ex); Dispose(); }
    }

    public void Dispose()
    {
        Preview?.Dispose();
        Preview = null;
        Size = default;
    }
}

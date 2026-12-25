using LunaCapture.Graphics;
using LunaCapture.Imaging;
using LunaCapture.Interop;

namespace LunaCapture.Editor;

// 작업 스레드는 입력 픽셀만 읽고, 편집 상태에는 UI 스레드가 완료 시 한 번만 반영한다.
internal sealed class PhotoJob : IDisposable
{
    readonly CancellationTokenSource _cancel = new();
    internal readonly ImageAnnotation? Layer;
    internal readonly RECT? Area;
    internal readonly int Scale;
    internal readonly bool Flatten;
    internal readonly Task<PixelImage> Result;
    internal volatile string Status;

    internal PhotoJob(PixelImage input, int scale, ImageAnnotation? layer, RECT? area, bool flatten, bool download,
        bool precise = false)
    {
        Layer = layer;
        Area = area;
        Scale = scale;
        Flatten = flatten;
        string working = scale == 1 ? T("지우는 중", "Removing background") :
            precise ? T("정밀 개선 중", "Enhancing in detail") : T("화질 개선 중", "Enhancing");
        Status = download ? T("다운로드 준비 중", "Preparing download") : working;
        var token = _cancel.Token;
        Result = Task.Run(async () =>
        {
            if (download)
            {
                using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
                timeout.CancelAfter(TimeSpan.FromMinutes(10));
                await PhotoModels.Prepare(scale, text => Status = text, timeout.Token, precise);
            }
            token.ThrowIfCancellationRequested();
            Status = working;
            return await PhotoWorker.Run(input, scale, text =>
            {
                if (scale != 1) Status = text;
            }, token, precise);
        }, token);
    }

    public void Dispose()
    {
        if (Result.IsCompleted)
        {
            _ = Result.Exception;
            _cancel.Dispose();
            return;
        }
        _cancel.Cancel();
        _ = Result.ContinueWith(done =>
        {
            _ = done.Exception;
            _cancel.Dispose();
        }, TaskScheduler.Default);
    }
}

internal sealed unsafe partial class EditorWindow
{
    RECT _photoCancel, _spinnerRect;
    string? _photoMessage;

    bool HitPhotoCancel(int x, int y) => x >= _photoCancel.Left && x < _photoCancel.Right &&
        y >= _photoCancel.Top && y < _photoCancel.Bottom;

    void DrawPhotoProgress(Gfx g, PhotoJob job)
    {
        int Px(int n) => (int)MathF.Round(n * _scale);
        var box = job.Layer?.Box ?? (job.Area is { } r ? new RectF(r.Left, r.Top, r.Width, r.Height) :
            new RectF(0, 0, _base.Width, _base.Height));
        // 확대하거나 이동했을 때도 작업 대상 중 화면에 보이는 부분을 기준으로 삼는다.
        static float Center(float start, float length, int min, int max, int size)
        {
            float left = Math.Max(start, min), right = Math.Min(start + length, max);
            if (left >= right || max - min <= size) return (min + max) * .5f;
            return Math.Clamp((left + right) * .5f, min + size * .5f, max - size * .5f);
        }
        string message = _photoMessage = job.Status;
        var font = _barFont!;
        int cancel = Px(Services.Lang.Korean ? 68 : 82), frame = cancel + Px(68);
        int w = (int)MathF.Ceiling(g.MeasureWidth(message, font)) + frame, h = Px(46);
        int x = (int)MathF.Round(Center(_imgX + box.X * _zoom, box.Width * _zoom, 0, _clientW - PanelWidth, w) - w * .5f);
        int y = (int)MathF.Round(Center(_imgY + box.Y * _zoom, box.Height * _zoom, _toolbar.Height, _clientH, h) - h * .5f);
        g.FillRoundRect(0x44000000, x, y + Px(3), w, h, Px(13));
        g.FillRoundRect(0xFF24242E, x, y, w, h, Px(13));
        g.RoundRect(0xFF524D68, _scale, x, y, w, h, Px(13));
        _spinnerRect = new RECT(x + Px(12), y + Px(10), x + Px(38), y + Px(36));
        DrawPhotoSpinner(g);
        g.CenterText(message, font, 0xFFFFFFFF, x + Px(45), y, w - frame, h);
        _photoCancel = new RECT(x + w - Px(8) - cancel, y + Px(8), x + w - Px(8), y + h - Px(8));
        g.FillRoundRect(0xFF41404F, _photoCancel.Left, _photoCancel.Top, _photoCancel.Width, _photoCancel.Height, Px(7));
        g.CenterText(T("취소 Esc", "Cancel Esc"), font, 0xFFE8E5FF, _photoCancel.Left, _photoCancel.Top, _photoCancel.Width, _photoCancel.Height);
    }

    void DrawPhotoSpinner(Gfx g)
    {
        var r = _spinnerRect;
        g.FillRect(0xFF24242E, r.Left, r.Top, r.Width, r.Height);
        float x = r.Left + 4 * _scale, y = r.Top + 4 * _scale, d = 18 * _scale;
        g.Ellipse(0xFF49455E, 2.5f * _scale, x, y, d, d);
        g.Arc(0xFFB8A8FF, 2.5f * _scale, x, y, d, d, Environment.TickCount64 % 900 * .4f, 255);
    }
}

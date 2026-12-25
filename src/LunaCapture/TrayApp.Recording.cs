using LunaCapture.Capture;
using LunaCapture.Editor;
using LunaCapture.Graphics;
using LunaCapture.Interop;
using LunaCapture.Recording;
using LunaCapture.Services;

namespace LunaCapture;

/// <summary>
/// 녹화 흐름 (GIF / 동영상 공통): 영역 선택 → 설정 창(형식 선택 + 목표 용량 추천) → 녹화 → 저장·클립보드.
/// </summary>
internal sealed partial class TrayApp
{
    const uint FrameSetupColor = 0x00F67C8B;  // BGR(0x8B7CF6) 보라
    const uint FrameRecordColor = 0x004D48E5; // BGR(0xE5484D) 빨강

    RegionFrame? _recFrame;
    PanelWindow? _recSetup;
    RecordingBar? _recBar;
    ScreenRecorder? _recorder;
    RECT _recRect;
    string? _recAppName;
    PixelImage? _recThumb; // 기록용 미리보기 (녹화 시작 순간의 영역)
    RecordKind _recKind;

    bool IsRecording => _recorder != null;

    /// <summary>캡처 화면의 녹화 모드에서 영역을 고르면 → 녹화 설정 창 (여기서 GIF/동영상을 고른다).</summary>
    void OpenRecordSetup(RECT r, string? appName, AudioApp[] audioApps)
    {
        if (r.Width < 16 || r.Height < 16)
        {
            _busy = false;
            MemoryTrimmer.Trim();
            return;
        }

        try
        {
            _recRect = r;
            _recAppName = appName;
            var estimator = GifEstimator.Measure(r); // GIF 용량 추정용: 테두리·설정창이 뜨기 전에 화면을 측정
            _recFrame = new RegionFrame(r, FrameSetupColor);
            _recSetup = new RecordSetupWindow(estimator, audioApps, BeginRecording, CancelRecordSetup);
        }
        catch (Exception ex)
        {
            Log.Error(ex);
            Notify(T("녹화 실패", "Recording failed"), ex.Message, Win.NIIF_WARNING);
            CleanupRecordUi();
        }
    }

    void CancelRecordSetup()
    {
        _recSetup = null;
        CleanupRecordUi();
        MemoryTrimmer.Trim();
    }

    void BeginRecording(RecordKind kind, RecordOptions options)
    {
        _recSetup = null;
        _recKind = kind;
        try
        {
            string folder = _recKind == RecordKind.Gif ? SaveFolder : VideoFolder;
            Directory.CreateDirectory(folder);
            string ext = _recKind == RecordKind.Gif ? "gif" : "mp4";
            string path = Path.Combine(folder, CaptureFileName.Create(_recAppName, DateTime.Now, ext));

            Func<int, int, AudioTimeline?, IFrameSink> sink = _recKind == RecordKind.Gif
                ? (w, h, _) => new GifSink(path, w, h, options.LimitBytes)
                : (w, h, timeline) => new Mp4Sink(path, w, h, options, timeline);

            try
            {
                using var shot = GdiSurface.CaptureScreen(_recRect.Left, _recRect.Top, _recRect.Width, _recRect.Height);
                _recThumb = Composer.Thumbnail(shot.Crop(new RECT(0, 0, shot.Width, shot.Height)), HistoryStore.ThumbSide);
            }
            catch (Exception ex) { Log.Error(ex); _recThumb = null; }
            _recorder = new ScreenRecorder(_recRect, options, path, sink);
            _recFrame?.SetColor(FrameRecordColor);
            _recorder.Start();
            _recBar = new RecordingBar(_recRect, _recorder, StopRecording, CancelRecording);
        }
        catch (Exception ex)
        {
            Log.Error(ex);
            Notify(T("녹화 실패", "Recording failed"), ex.Message, Win.NIIF_WARNING);
            try { _recorder?.Cancel(); } catch { }
            _recorder = null;
            CleanupRecordUi();
        }
    }

    void StopRecording()
    {
        _finishingRecording = true;
        try { StopRecordingCore(); } finally { _finishingRecording = false; }
    }

    void StopRecordingCore()
    {
        var rec = _recorder;
        _recorder = null;
        _recBar = null;
        CleanupRecordUi();
        if (rec == null) return;

        string kindName = _recKind == RecordKind.Gif ? "GIF" : T("동영상", "Video");
        try
        {
            var result = rec.Stop();
            HistoryStore.AddRecording(_recKind == RecordKind.Gif ? "gif" : "mp4", result.Path, _recThumb, _recRect.Width, _recRect.Height);
            _recThumb = null;
            _history?.Reload();
            _editor?.ReloadHistory();
            bool copied = ClipboardService.SetFile(Handle, result.Path, preserveObjects: true);

            string title = result.HitLimit ? T("목표 용량에 도달해 녹화를 멈췄어요", "Recording stopped at the target size") : T($"{kindName} 저장 완료", $"{kindName} saved");
            string info = T($"{FormatSize(result.Bytes)} · {result.DurationMs / 1000.0:0.0}초 · {result.Frames}프레임", $"{FormatSize(result.Bytes)} · {result.DurationMs / 1000.0:0.0} s · {result.Frames} frames");
            if (copied) info += T("\n클립보드에 파일 복사됨 (Ctrl+V로 붙여넣기)", "\nFile copied to the clipboard (Ctrl+V to paste)");
            Notify(title, info, Win.NIIF_INFO, () => OpenInExplorer(result.Path), T("폴더 열기", "Open folder"));
            Log.Info($"{kindName} {result.Path} {result.Bytes}B {result.DurationMs}ms frames={result.Frames} dropped={result.Dropped} limit={result.HitLimit}");

            if (_recKind == RecordKind.Gif && Settings.OpenGifTrim && result.Frames > 1)
                OpenGifTrim(result.Path);
        }
        catch (Exception ex)
        {
            Log.Error(ex);
            Notify(T($"{kindName} 저장 실패", $"{kindName} not saved"), ex.Message, Win.NIIF_WARNING);
        }
        MemoryTrimmer.Trim();
    }

    /// <summary>녹화 직후 구간과 화면 영역을 자른다. 저장할 때마다 같은 파일을 갱신한다.</summary>
    void OpenGifTrim(string path)
    {
        try
        {
            _ = new Editor.GifTrimWindow(path, () =>
            {
                Notify(T("잘라낸 GIF 저장 완료", "Trimmed GIF saved"), FormatSize(new FileInfo(path).Length), Win.NIIF_INFO, () => OpenInExplorer(path), T("폴더 열기", "Open folder"));
                MemoryTrimmer.Trim();
            }, () =>
            {
                try { OpenFolder(Path.GetDirectoryName(path)!); }
                catch (Exception ex) { Notify(T("저장 폴더를 열지 못했어요", "Couldn't open the save folder"), ex.Message, Win.NIIF_WARNING); }
            });
        }
        catch (Exception ex)
        {
            Log.Error(ex);
            Notify(T("GIF 자르기 창을 열지 못했어요", "Couldn't open the GIF trim window"), ex.Message, Win.NIIF_WARNING);
        }
    }

    void CancelRecording()
    {
        var rec = _recorder;
        _recorder = null;
        _recBar = null;
        CleanupRecordUi();
        try { rec?.Cancel(); } catch (Exception ex) { Log.Error(ex); }
        MemoryTrimmer.Trim();
    }

    void CleanupRecordUi()
    {
        _recSetup?.Destroy();
        _recSetup = null;
        _recBar?.Destroy();
        _recBar = null;
        _recFrame?.Destroy();
        _recFrame = null;
        _busy = false;
    }

    /// <summary>앱 종료 시 녹화 중이면 지금까지 녹화한 것은 저장한다.</summary>
    void ShutdownRecording()
    {
        if (_recorder == null) return;
        try { _recorder.Stop(); } catch (Exception ex) { Log.Error(ex); }
        _recorder = null;
    }

    static string FormatSize(long bytes) =>
        bytes >= 1024 * 1024 ? $"{bytes / 1048576.0:0.0}MB" : $"{bytes / 1024}KB";
}

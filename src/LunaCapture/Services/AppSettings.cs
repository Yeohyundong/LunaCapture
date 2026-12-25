using System.Text.Json;
using System.Text.Json.Serialization;
using LunaCapture.Capture;

namespace LunaCapture.Services;

/// <summary>
/// 앱 설정. %APPDATA%\LunaCapture\settings.json 에 저장한다.
/// (Native AOT에서도 동작하도록 JSON 소스 생성기를 사용)
/// </summary>
internal sealed class AppSettings
{
    /// <summary>화면 언어(Lang.Options). null = 이 항목이 생기기 전부터 쓰던 사용자이므로 한국어를 유지한다.</summary>
    public string? Language { get; set; }
    public bool AdjustCaptureArea { get; set; }
    public bool ShowToolbarShortcuts { get; set; }
    public CaptureHotkey RepeatShortcut { get; set; } = CaptureHotkey.DefaultRepeat;
    public bool OpenEditor { get; set; } = true;
    /// <summary>처음 실행 안내를 보였는지. false = 새 사용자, null = 이 항목이 생기기 전부터 쓰던 사용자(안내하지 않음).</summary>
    public bool? WelcomeShown { get; set; }
    /// <summary>다른 이름으로 저장할 때 마지막으로 고른 형식이 JPG인지. 자동 저장은 항상 PNG다.</summary>
    public bool SaveAsJpg { get; set; }
    public bool AutoSaveImage { get; set; } = true;
    public bool AutoCopyImage { get; set; } = true;
    [JsonIgnore] public bool KeepHistory => HistoryMax > 0;
    [JsonIgnore] public bool ManualOnly => !AutoSaveImage && !AutoCopyImage && !KeepHistory;
    [JsonIgnore] public bool ShouldOpenEditor => OpenEditor || ManualOnly;
    public bool AutoUpdate { get; set; } = true;
    public bool OpenGifTrim { get; set; } = true;
    public bool ShowCursor { get; set; } = true;
    /// <summary>다른 프로그램이 PrtSc를 쓰고 있을 때 LunaCapture가 우선 사용할지. null = 아직 안 물어봄.</summary>
    public bool? PrintScreenTakeover { get; set; }
    public CaptureHotkey CaptureShortcut { get; set; } = CaptureHotkey.DefaultCapture;
    public CaptureHotkey HistoryShortcut { get; set; } = CaptureHotkey.DefaultHistory;
    public string? ImageFolder { get; set; }
    public string? VideoFolder { get; set; }
    public CaptureNameStyle FileNameStyle { get; set; } = CaptureNameStyle.AppFirst;
    public List<SavedRegion> SavedRegions { get; set; } = [];

    /// <summary>캡처 기록 보관 개수 (0 = 기록 안 함)</summary>
    public int HistoryMax { get; set; } = 100;
    /// <summary>오늘을 포함해 보관할 날짜 수. 0은 기간 자동 정리 안 함.</summary>
    public int HistoryRetentionDays { get; set; }
    // 구버전에서도 0은 끔으로 읽힌다. 보관을 다시 켤 때만 이전 개수를 복원한다.
    public int PausedHistoryMax { get; set; } = 100;

    /// <summary>Store판에서 예전 설치본을 제거하라고 안내했는지.</summary>
    public bool OldInstallNoticeShown { get; set; }

    /// <summary>"설치 없이 실행"을 고른 버전 (그 버전에서는 다시 묻지 않음).</summary>
    public string? InstallDeclinedVersion { get; set; }

    // 편집기: 마지막으로 고른 스티커 / 말풍선 꼬리 방향
    public int Sticker { get; set; }
    public List<int> RecentStickers { get; set; } = [];
    const int RecentLimit = 16;

    public bool RememberSticker(int id)
    {
        if (!Editor.EmojiCatalog.IsKnown(id) || (Sticker == id && RecentStickers.Count > 0 && RecentStickers[0] == id)) return false;
        Sticker = id;
        RecentStickers.Remove(id);
        RecentStickers.Insert(0, id);
        if (RecentStickers.Count > RecentLimit) RecentStickers.RemoveAt(RecentLimit);
        return true;
    }

    public int BubbleTail { get; set; }
    public int LineRoute { get; set; }
    public int LineStart { get; set; }
    public int LineEnd { get; set; } = 2;
    public List<Editor.ShapePreset> ShapePresets { get; set; } = [];
    public int ShapeStyle { get; set; }
    public uint SelectedColor { get; set; } = 0xFFE5484D;
    public List<uint> CustomColors { get; set; } = [];
    public int RecommendedPalette { get; set; }
    public int MosaicMode { get; set; }
    public bool MaskHighlight { get; set; }
    public int DimStrength { get; set; } = 50;
    public int MaskStrength { get; set; } = 12;
    public int MaskGlowStrength { get; set; } = Editor.MosaicAnnotation.DefaultGlowStrength;
    public int MaskStrokeIndex { get; set; }
    public bool NumberSquare { get; set; }
    public bool NumberGlow { get; set; }
    public bool NumberOutside { get; set; }
    public int NumberSize { get; set; } = 1;
    public int NumberCorner { get; set; }
    public int NumberQuadrant { get; set; } = 2;
    public float NumberFontSize { get; set; } = 16;
    /// <summary>편집 창 오른쪽 캡처 기록 패널을 보일지</summary>
    public bool EditorHistoryPanel { get; set; } = true;
    public int? EditorLeft { get; set; }
    public int? EditorTop { get; set; }
    public int EditorWidth { get; set; }
    public int EditorHeight { get; set; }
    public bool EditorMaximized { get; set; }

    /// <summary>마지막으로 고른 녹화 형식: 0 = GIF, 1 = 동영상(MP4)</summary>
    public int RecordFormat { get; set; }

    // GIF 녹화 설정 창 (선택지 인덱스)
    public int GifTarget { get; set; }
    public int GifLength { get; set; } = 3;
    public int GifMotion { get; set; }
    public int GifFps { get; set; } = 1;
    public int GifScale { get; set; }

    // 동영상 녹화 설정 창 (선택지 인덱스)
    public int VideoTarget { get; set; }
    public int VideoLength { get; set; } = 4;
    public int VideoQuality { get; set; } = 1;
    public int VideoFps { get; set; } = 1;
    public int VideoScale { get; set; }

    [JsonIgnore]
    public string ImageFolderOrDefault => string.IsNullOrWhiteSpace(ImageFolder)
        ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyPictures), "LunaCapture")
        : ImageFolder;

    [JsonIgnore]
    public string VideoFolderOrDefault => string.IsNullOrWhiteSpace(VideoFolder)
        ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyVideos), "LunaCapture")
        : VideoFolder;

    internal static readonly string FilePath = Path.Combine(
        Environment.GetEnvironmentVariable("LUNA_SETTINGS_DIR") ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "LunaCapture"), "settings.json");

    public static AppSettings Current { get; private set; } = new();

    public static void Load()
    {
        try
        {
            if (File.Exists(FilePath))
                Current = JsonSerializer.Deserialize(File.ReadAllText(FilePath), SettingsJson.Default.AppSettings) ?? new();
            else Current = new() { WelcomeShown = false, Language = "auto" };
            Current.Language ??= "ko";
            Current.SavedRegions ??= [];
            Current.ShapePresets = (Current.ShapePresets ?? []).Where(s => s is { Valid: true })
                .Distinct().Take(Editor.ShapePreset.Limit).ToList();
            Current.RecentStickers = (Current.RecentStickers ?? []).Where(Editor.EmojiCatalog.IsKnown).Distinct().Take(RecentLimit).ToList();
            Current.SavedRegions.RemoveAll(region => region == null || !region.IsValid);
        }
        catch (Exception ex)
        {
            Log.Error(ex); // 깨진 설정 파일이면 기본값으로
            Current = new() { Language = "auto" };
        }
        Lang.Use(Current.Language);
    }

    public static void Save() => TrySave();

    public static bool TrySave()
    {
        string temporary = FilePath + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
            File.WriteAllText(temporary, JsonSerializer.Serialize(Current, SettingsJson.Default.AppSettings));
            // 직전 설정 파일을 다른 프로세스가 잠깐 열어 둔 경우에만 짧게 재시도한다.
            for (int retry = 0; ; retry++)
            {
                try
                {
                    File.Move(temporary, FilePath, overwrite: true);
                    break;
                }
                catch (Exception ex) when (retry < 3 && (ex is UnauthorizedAccessException ||
                    ex is IOException && (ex.HResult & 0xFFFF) is 32 or 33))
                {
                    Thread.Sleep(10 << retry);
                }
            }
            return true;
        }
        catch (Exception ex)
        {
            Log.Error(ex);
            try { File.Delete(temporary); } catch (IOException) { } catch (UnauthorizedAccessException) { }
            return false;
        }
    }

    /// <summary>배열 인덱스로 쓰는 값이 범위를 벗어나지 않게 (설정 파일을 손으로 고친 경우 대비).</summary>
    public static int Clamp(int value, int count) => Math.Clamp(value, 0, count - 1);
}

[JsonSerializable(typeof(AppSettings))]
[JsonSourceGenerationOptions(WriteIndented = true)]
internal sealed partial class SettingsJson : JsonSerializerContext;

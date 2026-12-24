using System.Text.Json;
using System.Text.Json.Serialization;
using LunaCapture.Editor;
using LunaCapture.Graphics;

namespace LunaCapture.Services;

/// <summary>기록 한 건 (파일에 저장되는 모양).</summary>
internal sealed class HistoryEntry
{
    public string Id { get; set; } = "";
    /// <summary>"image" / "gif" / "mp4"</summary>
    public string Kind { get; set; } = "image";
    /// <summary>저장된 결과 파일 (사진은 편집본 PNG, 녹화는 GIF/MP4)</summary>
    public string? FilePath { get; set; }
    public int Width { get; set; }
    public int Height { get; set; }
    public DateTime Created { get; set; }
    /// <summary>자르기처럼 이미지 자체를 바꾼 수정본이면 원본 기록의 ID. 이전 기록과 원본은 null.</summary>
    public string? EditedFrom { get; set; }
    /// <summary>사진: 원본 위에 그린 주석들 (다시 편집할 때 되살린다)</summary>
    public List<AnnotationDto> Items { get; set; } = [];
}

// 자동 정리는 원본 이미지와 큰 주석 목록을 메모리에 올릴 필요가 없다.
internal sealed class HistoryStamp
{
    public string Id { get; set; } = "";
    public DateTime Created { get; set; }
    public string? Kind { get; set; }
    public string? FilePath { get; set; }
    public string? EditedFrom { get; set; }
}

[JsonSerializable(typeof(HistoryStamp))]
[JsonSerializable(typeof(HistoryEntry))]
internal sealed partial class HistoryJson : JsonSerializerContext;

/// <summary>
/// 캡처 기록. 메모리에 들고 있지 않고 디스크(%LOCALAPPDATA%\LunaCapture\History)에만 둔다.
/// 기록 하나 = {id}.json (정보 + 주석) + {id}.thumb.png (미리보기) + 사진이면 {id}.orig.png (편집 전 원본).
/// 최대 개수를 넘으면 가장 오래된 것부터 지운다(밀어내기).
/// </summary>
internal static partial class HistoryStore
{
    public const int ThumbSide = 240;
    public static readonly int[] MaxOptions = [50, 100, 200];

    public static string Dir =>
        Environment.GetEnvironmentVariable("LUNA_HISTORY_DIR") is { Length: > 0 } test // 개발용 시험: 임시 폴더
            ? test
            : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "LunaCapture", "History");

    static int Max => AppSettings.Current.HistoryMax;
    static string Json(string id) => Path.Combine(Dir, id + ".json");
    static string Orig(string id) => Path.Combine(Dir, id + ".orig.png");
    public static string Thumb(string id) => Path.Combine(Dir, id + ".thumb.png");

    static string NewId()
    {
        // 같은 순간에 이전 편집본과 새 캡처를 함께 기록해도 덮어쓰지 않는다.
        string stamp = DateTime.Now.ToString("yyyyMMdd_HHmmss_fff");
        string id = stamp;
        for (int i = 1; File.Exists(Json(id)) || File.Exists(Orig(id)) || File.Exists(Thumb(id)); i++) id = $"{stamp}_{i:D3}";
        return id;
    }

    /// <summary>사진 캡처 직후: 원본·미리보기 저장. 기록이 꺼져 있으면 null.</summary>
    public static string? AddImage(PixelImage original, string? savedPath, PixelImage? composite = null, List<Annotation>? items = null,
        string? editedFrom = null)
    {
        if (Max <= 0) return null;
        try
        {
            Directory.CreateDirectory(Dir);
            string id = NewId();
            Write(new HistoryEntry
            {
                Id = id, Kind = "image", FilePath = savedPath, Width = original.Width, Height = original.Height,
                Created = DateTime.Now, EditedFrom = editedFrom, Items = items?.Select(AnnotationJson.ToDto).ToList() ?? []
            }, composite ?? original, original, create: true);
            TrimToMax();
            return id;
        }
        catch (Exception ex) { Log.Error(ex); return null; }
    }

    /// <summary>편집이 끝나면: 주석 목록과 미리보기(편집본)를 갱신. 수정본을 다시 잘라 이미지가 바뀌었으면 newOriginal도 저장.</summary>
    public static bool UpdateImage(string id, PixelImage composite, IEnumerable<Annotation> items, string? savedPath, PixelImage? newOriginal = null)
    {
        try
        {
            if (Max <= 0) return false;
            var e = Read(id);
            if (e == null) return false;
            if (newOriginal != null)
            {
                e.Width = newOriginal.Width;
                e.Height = newOriginal.Height;
            }
            e.Items = items.Select(AnnotationJson.ToDto).ToList();
            // 기록만 갱신했다면 예전 PNG와 연결을 끊어 복사할 때 최신 주석을 합성한다.
            e.FilePath = savedPath;
            Write(e, composite, newOriginal, create: false);
            return true;
        }
        catch (Exception ex) { Log.Error(ex); return false; }
    }

    /// <summary>GIF·동영상: 파일 위치와 미리보기만 기록 (영상 자체는 복사하지 않음).</summary>
    public static void AddRecording(string kind, string filePath, PixelImage? thumbSource, int width, int height)
    {
        if (Max <= 0) return;
        try
        {
            Directory.CreateDirectory(Dir);
            string id = NewId();
            Write(new HistoryEntry { Id = id, Kind = kind, FilePath = filePath, Width = width, Height = height, Created = DateTime.Now }, thumbSource, null, create: true);
            TrimToMax();
        }
        catch (Exception ex) { Log.Error(ex); }
    }

    /// <summary>모든 기록 (최신 순).</summary>
    public static List<HistoryEntry> LoadAll()
    {
        var list = new List<HistoryEntry>();
        if (!Directory.Exists(Dir)) return list;
        foreach (var f in Directory.GetFiles(Dir, "*.json").OrderByDescending(f => f, StringComparer.Ordinal))
        {
            var e = Read(Path.GetFileNameWithoutExtension(f));
            if (e != null) list.Add(e);
        }
        return list;
    }

    internal static IEnumerable<HistoryEntry> LoadDates()
    {
        if (!Directory.Exists(Dir)) yield break;
        foreach (string file in Directory.EnumerateFiles(Dir, "*.json"))
        {
            string id = Path.GetFileNameWithoutExtension(file);
            if (!ValidId(id)) continue;
            HistoryStamp? stamp;
            try
            {
                using var stream = File.OpenRead(file);
                stamp = JsonSerializer.Deserialize(stream, HistoryJson.Default.HistoryStamp);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException) { continue; }
            if (stamp?.Id == id) yield return new HistoryEntry { Id = id, Created = stamp.Created, EditedFrom = stamp.EditedFrom };
        }
    }

    public static PixelImage? LoadOriginal(string id) => Interop.GdiPlus.LoadImage(Orig(id));

    public static List<Annotation> LoadItems(HistoryEntry e) =>
        e.Items.Select(AnnotationJson.FromDto).Where(a => a != null).Select(a => a!).ToList();

    /// <summary>기록에서만 지운다 (사진·GIF·동영상 저장 파일은 그대로).</summary>
    public static bool Delete(string id)
    {
        if (!ValidId(id)) return false;
        // 잠긴 파일이 있으면 목록 정보는 남겨 다음에 다시 정리할 수 있게 한다.
        try
        {
            File.Delete(Thumb(id));
            File.Delete(Orig(id));
            File.Delete(Json(id));
            return true;
        }
        catch (Exception ex) { Log.Error(ex); return false; }
    }

    /// <summary>최대 개수를 넘는 오래된 기록을 지운다. (설정에서 개수를 줄였을 때도 호출)</summary>
    public static void TrimToMax()
    {
        if (Max <= 0 || !Directory.Exists(Dir)) return;
        var ids = Directory.GetFiles(Dir, "*.json").Select(f => Path.GetFileNameWithoutExtension(f)).Where(ValidId)
            .OrderByDescending(x => x, StringComparer.Ordinal).ToList();
        if (ids.Count <= Max) return;
        var sources = LoadDates().ToDictionary(e => e.Id, e => e.EditedFrom);
        foreach (var e in Overflow(ids.Select(id => new HistoryEntry { Id = id, EditedFrom = sources.GetValueOrDefault(id) }), Max))
            Delete(e.Id);
    }

    /// <summary>최신 순 목록에서 보관 개수를 넘는 기록. 남는 수정본의 원본은 개수에 넣지 않고 함께 남긴다.</summary>
    public static List<HistoryEntry> Overflow(IEnumerable<HistoryEntry> newestFirst, int max)
    {
        var overflow = new List<HistoryEntry>();
        var originals = new HashSet<string>();
        int kept = 0;
        foreach (var e in newestFirst)
        {
            if (originals.Contains(e.Id)) continue;
            if (kept == max) { overflow.Add(e); continue; }
            kept++;
            if (e.EditedFrom != null) originals.Add(e.EditedFrom);
        }
        return overflow;
    }

    public static bool Exists(string id) => ValidId(id) && File.Exists(Json(id));

    // 기록 ID는 이 앱이 만드는 시각 및 중복 방지 번호만 허용한다.
    internal static bool ValidId(string id) => id.Length >= 19 && id[8] == '_' && id[15] == '_' &&
        id.All(c => char.IsAsciiDigit(c) || c == '_');

    internal static (DateTime Metadata, DateTime Original) JoinVersion(string id)
    {
        if (!ValidId(id) || !File.Exists(Json(id)) || !File.Exists(Orig(id))) throw new FileNotFoundException();
        return (File.GetLastWriteTimeUtc(Json(id)), File.GetLastWriteTimeUtc(Orig(id)));
    }

    // 파일로 저장한 사본은 다른 버전일 수 있다. 주석 하나라도 복원하지 못하면 원본을 노출하지 않는다.
    internal static PixelImage? LoadForJoin(string id)
    {
        if (Read(id) is not { Kind: "image" } entry || !CanvasSpec.Fits(entry.Width, entry.Height)) return null;
        if (entry.Items.Any(i => i.Type is "mosaic" or "patch" or "spotlight" &&
            (i.Pts.Length < 4 || i.Pts.Any(p => !float.IsFinite(p))))) return null;
        var items = LoadItems(entry);
        if (items.Count != entry.Items.Count) return null;
        var image = Interop.GdiPlus.LoadImage(Orig(id), ObjectTransfer.MaxImagePixels);
        if (image == null || image.Width != entry.Width || image.Height != entry.Height) return null;
        return items.Count == 0 ? image : Composer.Compose(image, items);
    }

    static HistoryEntry? Read(string id)
    {
        if (!ValidId(id)) return null;
        try
        {
            var entry = JsonSerializer.Deserialize(File.ReadAllText(Json(id)), HistoryJson.Default.HistoryEntry);
            return entry?.Id == id ? entry : null;
        }
        catch { return null; }
    }

    static void Write(HistoryEntry e, PixelImage? composite, PixelImage? original, bool create)
    {
        using var batch = new FileWriteBatch();
        if (original != null) batch.Stage(Orig(e.Id), stream => PngEncoder.Write(original, stream));
        if (composite != null) batch.Stage(Thumb(e.Id), stream => PngEncoder.Write(Composer.Thumbnail(composite, ThumbSide), stream));
        batch.Stage(Json(e.Id), stream => JsonSerializer.Serialize(stream, e, HistoryJson.Default.HistoryEntry));
        batch.Commit(overwrite: !create);
    }
}

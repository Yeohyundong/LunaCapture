namespace LunaCapture.Services;

/// <summary>시작일과 종료일을 모두 포함하는 로컬 날짜 범위.</summary>
internal readonly record struct HistoryPeriod(DateTime? Start = null, DateTime? End = null)
{
    public bool Contains(DateTime date) => (!Start.HasValue || date.Date >= Start.Value.Date)
        && (!End.HasValue || date.Date <= End.Value.Date);

    public static HistoryPeriod Recent(DateTime today, int days) => new(today.Date.AddDays(1 - days), today.Date);
    public static HistoryPeriod Older(DateTime today, int days) => new(null, today.Date.AddDays(-days));

    public bool Valid => !Start.HasValue || !End.HasValue || Start.Value.Date <= End.Value.Date;
}

internal readonly record struct HistorySummary(int Count, long Bytes, int LinkedImages, int UnlinkedImages)
{
    public string Description =>
        T($"기록 {Count}개  ·  예상 정리 용량 {HistoryStore.SizeText(Bytes)}" +
        (LinkedImages + UnlinkedImages > 0 ? $"\n저장 파일이 확인된 이미지 {LinkedImages}개" : "") +
        (UnlinkedImages > 0 ? $"\n\n별도 파일을 확인할 수 없는 이미지가 {UnlinkedImages}개 있어요.\n기록에만 남아 있다면 삭제 후 복구할 수 없어요." : ""), $"{Qty(Count, "capture")}  ·  about {HistoryStore.SizeText(Bytes)} to be freed" + (LinkedImages > 0 ? $"\n{Qty(LinkedImages, "image")} with a saved file" : "") + (UnlinkedImages > 0 ? $"\n\n{Qty(UnlinkedImages, "image")} with no separate file found.\nIf an image exists only in your history, it can't be recovered." : ""));
}

internal readonly record struct HistoryRemoval(int Deleted, int Failed)
{
    public string Status => T($"기록 {Deleted}개 삭제" + (Failed == 0 ? " · 별도 저장 파일 유지" : $" · {Failed}개 실패, 파일 사용 여부를 확인하세요"), $"Deleted {Qty(Deleted, "capture")}" + (Failed == 0 ? " · Saved files are kept" : $" · {Failed} failed, check whether the files are in use"));
}

internal static partial class HistoryStore
{
    public static readonly int[] RetentionOptions = [0, 7, 30, 90, 180];
    public static int RetentionDays => RetentionOptions.Contains(AppSettings.Current.HistoryRetentionDays)
        ? AppSettings.Current.HistoryRetentionDays : 0;

    public static string SizeText(long bytes) => bytes switch
    {
        >= 1L << 30 => $"{bytes / 1073741824d:0.##} GB",
        >= 1L << 20 => $"{bytes / 1048576d:0.#} MB",
        >= 1024 => $"{bytes / 1024d:0.#} KB",
        _ => $"{bytes} B"
    };

    static long Length(string file)
    {
        try { var info = new FileInfo(file); return info.Exists ? info.Length : 0; }
        catch (IOException) { return 0; }
        catch (UnauthorizedAccessException) { return 0; }
    }

    public static long SizeOf(HistoryEntry entry) => ValidId(entry.Id)
        ? Length(Json(entry.Id)) + Length(Thumb(entry.Id)) + Length(Orig(entry.Id)) : 0;

    public static HistorySummary Summarize(IEnumerable<HistoryEntry> entries)
    {
        long bytes = 0;
        int count = 0, linked = 0, unlinked = 0;
        foreach (var entry in entries)
        {
            count++;
            bytes += SizeOf(entry);
            if (entry.Kind != "image") continue;
            if (File.Exists(entry.FilePath)) linked++;
            else unlinked++;
        }
        return new(count, bytes, linked, unlinked);
    }

    public static List<HistoryEntry> Filter(IEnumerable<HistoryEntry> entries, string kind, HistoryPeriod period) =>
        entries.Where(e => (kind.Length == 0 || e.Kind == kind) && period.Contains(e.Created)).ToList();

    public static List<HistoryEntry> Expired(IEnumerable<HistoryEntry> entries, int days, DateTime today, string? editing)
    {
        if (Max <= 0 || days <= 0 || !RetentionOptions.Contains(days)) return [];
        var period = HistoryPeriod.Older(today, days);
        var all = entries.ToList();
        var expired = all.Where(e => e.Created != default && e.Id != editing && period.Contains(e.Created)).ToList();
        // 수정본이 남아 있는 동안에는 그 원본도 남긴다.
        var originals = all.Except(expired).Select(e => e.EditedFrom).ToHashSet();
        expired.RemoveAll(e => originals.Contains(e.Id));
        return expired;
    }

    public static HistoryRemoval Remove(IEnumerable<HistoryEntry> entries)
    {
        int done = 0, failed = 0;
        foreach (var entry in entries)
        {
            if (Delete(entry.Id)) done++;
            else failed++;
        }
        return new(done, failed);
    }
}

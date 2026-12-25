using System.Reflection;
using System.Text;
using System.Text.Json;

namespace LunaCapture.Services;

internal sealed record ReleaseNote(Version Version, string Date, string[] Changes);

internal static class ReleaseNotes
{
    internal const int MaxBytes = 2 * 1024 * 1024;
    static ReleaseNote[] Bundled => TryReadBundled(); // 언어를 바꾸면 그 언어로 다시 읽는다.

    static ReleaseNote[] TryReadBundled()
    {
        try { return ReadBundled(); }
        catch (Exception ex) { Log.Error(ex); return []; }
    }

    static ReleaseNote[] ReadBundled()
    {
        using var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("CHANGELOG.json")
            ?? throw new InvalidDataException("변경 이력이 없습니다.");
        using var reader = new StreamReader(stream);
        return Parse(reader.ReadToEnd());
    }

    internal static ReleaseNote[] Parse(string json)
    {
        if (Encoding.UTF8.GetByteCount(json) > MaxBytes) throw new InvalidDataException("변경 이력이 너무 큽니다.");
        using var doc = JsonDocument.Parse(json);
        var entries = new List<ReleaseNote>();
        var versions = new HashSet<Version>();
        foreach (var item in doc.RootElement.EnumerateArray())
        {
            if (entries.Count >= 1000 ||
                !Version.TryParse(item.GetProperty("version").GetString(), out var version) ||
                version.Build < 0 || version.Revision > 0 || !versions.Add(version))
                throw new InvalidDataException("변경 이력 버전이 잘못되었습니다.");
            string date = item.GetProperty("date").GetString() ?? "";
            string[] changes = item.GetProperty("changes").EnumerateArray().Select(x => x.GetString() ?? "").ToArray();
            if (changes.Length == 0 || changes.Length > 100 || changes.Any(x => string.IsNullOrWhiteSpace(x) || x.Length > 4000))
                throw new InvalidDataException("변경 이력 내용이 잘못되었습니다.");
            // 영어 설명이 없는 예전 버전은 영어 화면에서 목록에 넣지 않는다.
            if (!Lang.Korean)
                changes = item.TryGetProperty("changesEn", out var english) && english.ValueKind == JsonValueKind.Array
                    ? english.EnumerateArray().Select(x => x.GetString() ?? "").Where(x => x.Length > 0).ToArray() : [];
            entries.Add(new(version, date, changes));
        }
        return entries.ToArray();
    }

    internal static ReleaseNote[] Select(IEnumerable<ReleaseNote> entries, Version? current, Version target) =>
        entries.Where(x => x.Changes.Length > 0 && (current == null || x.Version > current) && x.Version <= target)
            .OrderByDescending(x => x.Version).ToArray();

    internal static string Format(IEnumerable<ReleaseNote> entries)
    {
        var text = new StringBuilder();
        foreach (var entry in entries)
        {
            text.Append(entry.Version.ToString(3));
            if (entry.Date != "") text.Append("  ·  ").Append(entry.Date);
            text.AppendLine();
            foreach (string change in entry.Changes) text.Append("• ").AppendLine(change);
            text.AppendLine();
        }
        return text.ToString().Replace("\r\n", "\n").Replace("\n", "\r\n");
    }

    public static ReleaseNote[] History(Version current) => Select(Bundled, null, current);
    public static ReleaseNote[] Between(Version current, Version target) => Select(Bundled, current, target);

    internal static ReleaseNote Unavailable(Version version) => new(version, "", [T("변경 내역을 불러오지 못했어요.", "The release notes couldn't be loaded.")]);

    internal static string ForUpdate(Version current, Version target, string directory) =>
        Format(EntriesForUpdate(current, target, directory));

    internal static ReleaseNote[] EntriesForUpdate(Version current, Version target, string directory)
    {
        IEnumerable<ReleaseNote> entries = Bundled;
        string path = Path.Combine(directory, "CHANGELOG.json");
        if (File.Exists(path))
        {
            try
            {
                if (new FileInfo(path).Length > MaxBytes) throw new InvalidDataException("변경 이력이 너무 큽니다.");
                var downloaded = Parse(File.ReadAllText(path));
                entries = downloaded.Concat(Bundled).GroupBy(x => x.Version).Select(x => x.First()).ToArray();
            }
            catch (Exception ex) when (ex is IOException or JsonException or InvalidDataException or InvalidOperationException or KeyNotFoundException)
            {
                Log.Error(ex);
            }
        }
        var selected = Select(entries, current, target);
        return selected.Any(x => x.Version == target) ? selected : [Unavailable(target), .. selected];
    }
}

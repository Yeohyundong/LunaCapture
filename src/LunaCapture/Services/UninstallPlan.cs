using System.Text.Json;
using LunaCapture.Imaging;

namespace LunaCapture.Services;

[Flags]
internal enum RemoveData { None = 0, Settings = 1, History = 2, Log = 4 }

/// <summary>확인창과 삭제 경로가 같은 파일 목록을 사용한다. 저장 결과 경로는 보호 목적으로만 읽는다.</summary>
internal sealed class UninstallPlan
{
    sealed record Target(string Path, RemoveData Group, long Bytes, DateTime Modified);
    readonly List<Target> _files = [];
    readonly List<string> _stages = [];
    string _executable = "";
    public int Records { get; private set; }
    public bool Skipped { get; private set; }

    public long Size(RemoveData group) => _files.Where(f => f.Group == group).Sum(f => f.Bytes);
    public long Total(RemoveData selected) => _files.Where(f => (selected & f.Group) == f.Group).Sum(f => f.Bytes);

    public bool SameHistory(UninstallPlan other) =>
        _files.Where(f => f.Group == RemoveData.History).ToHashSet()
            .SetEquals(other._files.Where(f => f.Group == RemoveData.History));

    public static UninstallPlan Inspect() => Inspect(Installer.InstallDir, AppSettings.FilePath, HistoryStore.Dir, Log.Path, UpdateInstaller.CacheRoot, PhotoModels.Folder);

    internal static bool PlainDirectory(string directory)
    {
        for (DirectoryInfo? d = new(directory); d != null; d = d.Parent)
            if (!d.Exists || (d.Attributes & FileAttributes.ReparsePoint) != 0) return false;
        return true;
    }

    internal static UninstallPlan Inspect(string install, string settings, string history, string log, string? cache = null, string? models = null)
    {
        var plan = new UninstallPlan { _executable = Path.GetFullPath(Path.Combine(install, "LunaCapture.exe")) };
        HashSet<string> exports = new(StringComparer.OrdinalIgnoreCase);
        void Add(string path, RemoveData group)
        {
            var file = new FileInfo(path);
            if (!file.Exists) return;
            if (!PlainDirectory(file.DirectoryName!) || (file.Attributes & FileAttributes.ReparsePoint) != 0)
            {
                plan.Skipped = true;
                return;
            }
            plan._files.Add(new(file.FullName, group, file.Length, file.LastWriteTimeUtc));
        }

        // 앱이 직접 설치하는 파일만 포함한다. 같은 폴더의 다른 파일과 하위 폴더는 건드리지 않는다.
        foreach (string name in new[] { "LunaCapture.exe", "LunaCapture.exe.next", "LunaCapture.exe.previous",
            "LunaSans-NOTICE.txt", "Pretendard-LICENSE.txt" })
            Add(Path.Combine(install, name), RemoveData.None);
        if (cache != null && PlainDirectory(cache))
        {
            foreach (string dir in Directory.EnumerateDirectories(cache))
            {
                if (!UpdateInstaller.IsStageDirectory(dir, cache)) continue;
                plan._stages.Add(dir);
                foreach (string file in Directory.EnumerateFiles(dir))
                    if (UpdateService.IsCacheFile(Path.GetFileName(file))) Add(file, RemoveData.None);
            }
        }
        if (models != null && PlainDirectory(models))
        {
            try
            {
                foreach (string file in PhotoModels.InstalledFiles(models))
                    Add(Path.Combine(models, file), RemoveData.None);
                plan._stages.Add(models);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { plan.Skipped = true; }
        }
        Add(settings, RemoveData.Settings);
        Add(log, RemoveData.Log);
        if (!Directory.Exists(history)) return plan;
        if (!PlainDirectory(history)) { plan.Skipped = true; return plan; }

        foreach (string path in Directory.EnumerateFiles(history, "*.json"))
        {
            string id = Path.GetFileNameWithoutExtension(path);
            if (!HistoryStore.ValidId(id)) continue;
            try
            {
                if ((File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0) { plan.Skipped = true; continue; }
                using var stream = File.OpenRead(path);
                var stamp = JsonSerializer.Deserialize(stream, HistoryJson.Default.HistoryStamp);
                if (stamp?.Id != id || stamp.Created == default || stamp.Kind is not ("image" or "gif" or "mp4"))
                {
                    plan.Skipped = true;
                    continue;
                }
                if (!string.IsNullOrWhiteSpace(stamp.FilePath)) exports.Add(Path.GetFullPath(stamp.FilePath));
                Add(Path.Combine(history, id + ".thumb.png"), RemoveData.History);
                if (stamp.Kind == "image") Add(Path.Combine(history, id + ".orig.png"), RemoveData.History);
                Add(path, RemoveData.History);
                plan.Records++;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or ArgumentException)
            {
                plan.Skipped = true;
            }
        }
        if (plan._files.RemoveAll(f => exports.Contains(f.Path)) > 0) plan.Skipped = true;
        return plan;
    }

    // 실행 중인 EXE는 별도로 처리한다. 확인 이후 바뀌거나 잠긴 파일은 남기고 결과에 반영한다.
    public int Clean(RemoveData selected)
    {
        int failed = 0;
        HashSet<string> blockedRecords = new(StringComparer.OrdinalIgnoreCase);
        foreach (var target in _files)
        {
            if ((selected & target.Group) != target.Group || target.Path.Equals(_executable, StringComparison.OrdinalIgnoreCase)) continue;
            string? id = target.Group == RemoveData.History ? Path.GetFileName(target.Path).Split('.')[0] : null;
            if (id != null && blockedRecords.Contains(id)) continue;
            try
            {
                var file = new FileInfo(target.Path);
                if (!file.Exists) continue;
                if (!PlainDirectory(file.DirectoryName!) || (file.Attributes & FileAttributes.ReparsePoint) != 0 ||
                    file.Length != target.Bytes || file.LastWriteTimeUtc != target.Modified)
                {
                    failed++;
                    if (id != null) blockedRecords.Add(id);
                    continue;
                }
                file.Delete();
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                failed++;
                if (id != null) blockedRecords.Add(id);
            }
        }
        foreach (string stage in _stages)
        {
            try { if (PlainDirectory(stage) && !Directory.EnumerateFileSystemEntries(stage).Any()) Directory.Delete(stage, false); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { failed++; }
        }
        return failed;
    }
}

namespace LunaCapture.Graphics;

/// <summary>모두 완성한 뒤 같은 폴더에서 교체한다. 기록 여러 파일은 마지막 메타데이터까지 성공해야 확정한다.</summary>
internal sealed class FileWriteBatch : IDisposable
{
    sealed record Entry(string Path, string Temp)
    {
        public string? Backup;
        public bool Published;
    }

    readonly List<Entry> _entries = [];

    public void Stage(string path, Action<Stream> write)
    {
        path = Path.GetFullPath(path);
        string temp = Path.Combine(Path.GetDirectoryName(path)!, $".luna-{Guid.NewGuid():N}.tmp");
        using var stream = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None, 1 << 16);
        _entries.Add(new(path, temp));
        write(stream);
        stream.Flush(flushToDisk: true);
    }

    public void Commit(bool overwrite = true)
    {
        try
        {
            foreach (var entry in _entries)
            {
                if (overwrite && _entries.Count > 1 && File.Exists(entry.Path))
                {
                    entry.Backup = entry.Temp + ".bak";
                    File.Replace(entry.Temp, entry.Path, entry.Backup);
                }
                else File.Move(entry.Temp, entry.Path, overwrite && _entries.Count == 1);
                entry.Published = true;
            }
        }
        catch
        {
            // 복구 자체가 차단되면 마지막 정상 백업은 남겨 둔다.
            for (int i = _entries.Count - 1; i >= 0; i--)
            {
                var entry = _entries[i];
                if (!entry.Published) continue;
                try
                {
                    if (entry.Backup != null) File.Move(entry.Backup, entry.Path, overwrite: true);
                    else File.Delete(entry.Path);
                }
                catch (Exception ex) { Log.Error(ex); }
            }
            throw;
        }
        foreach (var entry in _entries)
            if (entry.Backup != null) Cleanup(entry.Backup);
    }

    static void Cleanup(string file)
    {
        try { File.Delete(file); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Log.Error(ex); }
    }

    public void Dispose()
    {
        foreach (var entry in _entries)
            if (!entry.Published) Cleanup(entry.Temp);
    }
}

using System.Diagnostics;
using System.IO.Compression;
using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text.Json;

namespace LunaCapture.Services;

internal sealed record PendingUpdate(string Directory, string Exe, string Version, string Sha256, string HelperSha256, ReleaseNote[] Notes);
internal sealed record UpdateResult(PendingUpdate? Update, string Message, bool Failed = false);
internal enum UpdateChoice { Automatic, Reviewing, Apply }

/// <summary>Only downloads/stages files. UI thread separately decides when it is safe to restart.</summary>
internal static class UpdateService
{
    internal const long MaxDownload = 128 * 1024 * 1024;
    static readonly HttpClient Http = new() { Timeout = TimeSpan.FromMinutes(5) };
    internal static readonly TimeSpan CheckInterval = TimeSpan.FromHours(4);
    internal static TimeSpan RetryDelay(int failures) => TimeSpan.FromMinutes(failures switch { <= 1 => 5, 2 => 30, _ => 60 });

    internal static string Explain(Exception ex) => ex switch
    {
        System.ComponentModel.Win32Exception { NativeErrorCode: 740 } => T("Windows가 업데이트 도우미에 관리자 권한을 요청했어요. (740)", "The update helper needs administrator rights. (740)"),
        System.ComponentModel.Win32Exception win => T($"업데이트 도우미를 시작하지 못했어요. (Windows {win.NativeErrorCode})", $"Couldn't start the update helper. (Windows {win.NativeErrorCode})"),
        UnauthorizedAccessException => T("업데이트 파일에 접근할 권한이 없어요.", "No permission to access the update files."),
        HttpRequestException { StatusCode: HttpStatusCode.Forbidden or HttpStatusCode.TooManyRequests } =>
            T("GitHub 요청이 제한됐어요. 잠시 후 다시 시도하세요.", "GitHub is limiting requests. Please try again in a moment."),
        HttpRequestException { StatusCode: { } status } => T($"GitHub에서 파일을 받지 못했어요. (HTTP {(int)status})", $"Couldn't download the file from GitHub. (HTTP {(int)status})"),
        HttpRequestException => T("GitHub에 연결할 수 없어요. 네트워크 연결을 확인하세요.", "Couldn't connect to GitHub. Check your network connection."),
        OperationCanceledException or TimeoutException => T("업데이트 응답 시간이 초과됐어요.", "The update took too long to respond."),
        InvalidDataException or JsonException => T("배포 파일이나 버전 정보를 검증하지 못했어요.", "Couldn't verify the release file or version."),
        IOException => T("업데이트 파일을 읽거나 쓸 수 없어요. 저장 공간과 파일 사용 여부를 확인하세요.", "Couldn't read or write the update files. Check your disk space."),
        _ => T("업데이트를 완료하지 못했어요. 기존 버전을 계속 사용할 수 있어요.", "The update couldn't be completed. You can keep using the current version.")
    };

    internal static Version CheckBaseline(Version running, Version? installed) =>
        installed != null && installed > running ? installed : running;

    internal static async Task<UpdateResult> CheckAsync(Version current, string? testCache = null)
    {
        try
        {
            using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(5));
            var token = timeout.Token;
            using var request = new HttpRequestMessage(HttpMethod.Get, ReleaseChannel.LatestApi);
            request.Headers.UserAgent.ParseAdd("LunaCapture/" + Installer.Version);
            request.Headers.Accept.ParseAdd("application/vnd.github+json");
            using var response = await Http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, token).ConfigureAwait(false);
            response.EnsureSuccessStatusCode();
            byte[] json = await ReadLimitedAsync(await response.Content.ReadAsStreamAsync().ConfigureAwait(false), 2 * 1024 * 1024, token).ConfigureAwait(false);
            using var doc = JsonDocument.Parse(json);
            var release = ParseRelease(doc.RootElement, current);
            if (release == null) return new(null, T("최신 버전이에요", "You have the latest version"));

            using var assetRequest = new HttpRequestMessage(HttpMethod.Get, release.Value.Url);
            assetRequest.Headers.UserAgent.ParseAdd("LunaCapture/" + Installer.Version);
            using var asset = await Http.SendAsync(assetRequest, HttpCompletionOption.ResponseHeadersRead, token).ConfigureAwait(false);
            asset.EnsureSuccessStatusCode();
            if (asset.Content.Headers.ContentLength > MaxDownload) throw new InvalidDataException("업데이트 파일이 너무 큽니다");
            byte[] zip = await ReadLimitedAsync(await asset.Content.ReadAsStreamAsync().ConfigureAwait(false), MaxDownload, token).ConfigureAwait(false);
            if (!HashMatches(zip, release.Value.Hash)) throw new InvalidDataException("업데이트 SHA-256 검증 실패");
            string dir = Path.Combine(testCache ?? UpdateInstaller.CacheRoot, release.Value.Version + "-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            var pending = Prepare(zip, dir, current, release.Value.Version);
            return new(pending, T("새 버전을 준비했어요. 열린 작업을 마치면 자동으로 적용돼요.", "A new version is ready. It is applied when your open work is finished."));
        }
        catch (Exception ex) { Log.Error(ex); return new(null, Explain(ex), true); }
    }

    internal static PendingUpdate Prepare(byte[] zip, string dir, Version current, string version)
    {
        var files = StageArchive(zip, dir);
        var offered = Version.Parse(version);
        if (offered <= current || UpdateInstaller.FileVersion(files.Exe) != offered ||
            UpdateInstaller.FileVersion(Path.Combine(dir, UpdateInstaller.HelperName)) != offered)
            throw new InvalidDataException("업데이트 파일 버전이 Release 버전과 다릅니다");
        ReleaseNote[] notes;
        try { notes = ReleaseNotes.EntriesForUpdate(current, offered, dir); }
        catch (Exception ex) { Log.Error(ex); notes = [ReleaseNotes.Unavailable(offered)]; }
        return new(dir, files.Exe, version, files.Hash, files.HelperHash, notes);
    }

    internal static (string Version, string Url, string Hash)? ParseRelease(JsonElement root, Version current)
    {
        if (root.GetProperty("draft").GetBoolean() || root.GetProperty("prerelease").GetBoolean()) return null;
        string tag = root.GetProperty("tag_name").GetString() ?? "";
        if (!Version.TryParse(tag.TrimStart('v'), out var latest) || latest.Build < 0 || latest.Revision > 0 || latest <= current) return null;
        string version = latest.ToString(3), expectedName = $"LunaCapture-{version}.zip";
        foreach (var asset in root.GetProperty("assets").EnumerateArray())
        {
            if (asset.GetProperty("name").GetString() != expectedName) continue;
            long size = asset.GetProperty("size").GetInt64();
            string url = asset.GetProperty("browser_download_url").GetString() ?? "";
            if (size <= 0 || size > MaxDownload || !Uri.TryCreate(url, UriKind.Absolute, out var uri) || uri.Scheme != "https" || uri.Host != "github.com"
                || !uri.AbsolutePath.StartsWith("/" + ReleaseChannel.Repository + "/releases/download/", StringComparison.Ordinal)) throw new InvalidDataException("허용되지 않은 Release 파일");
            string digest = asset.GetProperty("digest").GetString() ?? "";
            if (!digest.StartsWith("sha256:", StringComparison.Ordinal) || digest.Length != 71 || !digest[7..].All(Uri.IsHexDigit)) throw new InvalidDataException("SHA-256 정보가 없습니다");
            return (version, url, digest[7..]);
        }
        throw new InvalidDataException("업데이트 ZIP을 찾지 못했습니다");
    }

    internal static bool HashMatches(byte[] data, string expected) => string.Equals(Convert.ToHexString(SHA256.HashData(data)), expected, StringComparison.OrdinalIgnoreCase);

    internal static (string Exe, string Hash, string HelperHash) StageArchive(byte[] data, string dir)
    {
        using var zip = new ZipArchive(new MemoryStream(data), ZipArchiveMode.Read);
        string hash = "", helperHash = "";
        foreach (string name in new[] { "LunaCapture.exe", UpdateInstaller.HelperName, "Pretendard-LICENSE.txt", "LunaSans-NOTICE.txt" })
        {
            var entries = zip.Entries.Where(e => e.FullName == name).ToArray();
            if (entries.Length != 1 || entries[0].Length <= 0 || entries[0].Length > (name.EndsWith(".exe") ? MaxDownload : 1024 * 1024))
                throw new InvalidDataException("업데이트 구성 파일이 잘못되었습니다: " + name);
            using var input = entries[0].Open();
            using var output = new FileStream(Path.Combine(dir, name), FileMode.CreateNew, FileAccess.Write);
            using var digest = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            CopyLimited(input, output, name.EndsWith(".exe") ? MaxDownload : 1024 * 1024, digest);
            if (name == "LunaCapture.exe") hash = Convert.ToHexString(digest.GetHashAndReset());
            if (name == UpdateInstaller.HelperName) helperHash = Convert.ToHexString(digest.GetHashAndReset());
        }
        var changelogs = zip.Entries.Where(e => e.FullName == "CHANGELOG.json").ToArray();
        if (changelogs.Length > 1 || (changelogs.Length == 1 && changelogs[0].Length > ReleaseNotes.MaxBytes))
            throw new InvalidDataException("변경 이력 파일이 잘못되었습니다.");
        if (changelogs.Length == 1)
        {
            using var input = changelogs[0].Open();
            using var output = new FileStream(Path.Combine(dir, "CHANGELOG.json"), FileMode.CreateNew, FileAccess.Write);
            CopyLimited(input, output, ReleaseNotes.MaxBytes);
        }
        return (Path.Combine(dir, "LunaCapture.exe"), hash, helperHash);
    }

    static void CopyLimited(Stream input, Stream output, long limit, IncrementalHash? digest = null)
    {
        byte[] buffer = new byte[65536]; long total = 0; int read;
        while ((read = input.Read(buffer)) != 0)
        {
            total += read;
            if (total > limit) throw new InvalidDataException("파일 크기 제한 초과");
            digest?.AppendData(buffer, 0, read);
            output.Write(buffer, 0, read);
        }
    }
    static async Task<byte[]> ReadLimitedAsync(Stream stream, long limit, CancellationToken token)
    {
        using (stream)
        using (var result = new MemoryStream())
        {
            byte[] buffer = new byte[65536]; int read;
            while ((read = await stream.ReadAsync(buffer, token).ConfigureAwait(false)) != 0)
            {
                if (result.Length + read > limit) throw new InvalidDataException("다운로드 크기 제한 초과");
                result.Write(buffer, 0, read);
            }
            return result.ToArray();
        }
    }

    public static bool CanApply(bool capturing, bool recording, bool setupOpen, bool otherWindow, bool menuOpen) =>
        !capturing && !recording && !setupOpen && !otherWindow && !menuOpen;

    internal static bool HasApplyConsent(UpdateChoice choice, bool automaticEnabled) =>
        choice == UpdateChoice.Apply || (choice == UpdateChoice.Automatic && automaticEnabled);

    public static (Process Helper, string Ready) StartHelper(PendingUpdate update)
    {
        if (!UpdateInstaller.IsStageDirectory(update.Directory)) throw new InvalidDataException("도우미 경로 오류");
        string helper = Path.Combine(update.Directory, UpdateInstaller.HelperName);
        // Keep a read-only handle open through CreateProcess so the checked helper cannot be replaced.
        using var file = File.OpenRead(helper);
        if (Convert.ToHexString(SHA256.HashData(file)) != update.HelperSha256)
            throw new InvalidDataException("도우미 검증 실패");
        var psi = new ProcessStartInfo(helper) { UseShellExecute = false, CreateNoWindow = true,
            WindowStyle = ProcessWindowStyle.Hidden, WorkingDirectory = update.Directory };
        using var parent = Process.GetCurrentProcess();
        psi.ArgumentList.Add(Environment.ProcessId.ToString());
        psi.ArgumentList.Add(parent.StartTime.ToUniversalTime().Ticks.ToString());
        psi.ArgumentList.Add(update.Sha256);
        psi.ArgumentList.Add(update.Version);
        psi.ArgumentList.Add(Installer.IsRunningInstalled ? "-" : UpdateInstaller.Digest(Environment.ProcessPath!));
        return (Process.Start(psi) ?? throw new IOException("업데이트 도우미 실행 실패"), Path.Combine(update.Directory, "ready"));
    }

    internal static bool IsCacheFile(string name) => name is "LunaCapture.exe" or UpdateInstaller.HelperName or "UpdateHelper.exe"
        or "Pretendard-LICENSE.txt" or "LunaSans-NOTICE.txt" or "CHANGELOG.json" or "ready" or "version" or "cancel" or "healthy";

    // Run once at startup. Never recurse or remove unknown files, active stages, links or the installed backup.
    internal static void CleanCache(string root)
    {
        try
        {
            if (!Directory.Exists(root)) return;
            if (Mutex.TryOpenExisting("LunaCapture.UpdateInstaller", out var active)) { active.Dispose(); return; }
            foreach (string dir in Directory.EnumerateDirectories(root))
            {
                try
                {
                    if (!UpdateInstaller.IsStageDirectory(dir, root) || Directory.GetLastWriteTimeUtc(dir) > DateTime.UtcNow.AddDays(-7))
                        continue;
                    string[] files = Directory.GetFileSystemEntries(dir);
                    if (files.Any(f => !IsCacheFile(Path.GetFileName(f)) ||
                        (File.GetAttributes(f) & (FileAttributes.Directory | FileAttributes.ReparsePoint)) != 0)) continue;
                    foreach (string file in files) File.Delete(file);
                    Directory.Delete(dir, false);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Log.Error(ex); }
            }
        }
        catch (Exception ex) { Log.Error(ex); }
    }
}

using System.Diagnostics;
using System.Security.Cryptography;
using System.Text.Json;
using LunaCapture;
using LunaCapture.Services;

if (args is ["parent", var ready])
{
    for (int n = 0; n < 300 && !File.Exists(ready); n++) Thread.Sleep(50);
    return;
}
if (args is ["restored"]) return;
if (args.Length != 3 || string.IsNullOrEmpty(Environment.GetEnvironmentVariable("LUNA_SETTINGS_DIR")) ||
    string.IsNullOrEmpty(Environment.GetEnvironmentVariable("LUNA_HISTORY_DIR"))) throw new InvalidOperationException();

Lang.Fixed = "ko";
byte[] zip = File.ReadAllBytes(args[0]);
string version = args[1], root = args[2], digest = Convert.ToHexString(SHA256.HashData(zip));
string name = Path.GetFileName(args[0]);
using var doc = JsonDocument.Parse(JsonSerializer.Serialize(new
{
    tag_name = "v" + version, draft = false, prerelease = false,
    assets = new[] { new { name, size = zip.Length, digest = "sha256:" + digest,
        browser_download_url = $"{ReleaseChannel.WebUrl}/releases/download/v{version}/{name}" } }
}));
var metadata = doc.RootElement;
var old = LunaCapture.Legacy2.UpdateService.ParseRelease(metadata, new Version(1, 2, 2));
var recent = LunaCapture.Legacy21.UpdateService.ParseRelease(metadata, new Version(1, 2, 21));
Require(old?.Version == version && recent?.Version == version &&
    LunaCapture.Legacy2.UpdateService.HashMatches(zip, old.Value.Hash) &&
    LunaCapture.Legacy21.UpdateService.HashMatches(zip, recent.Value.Hash), "legacy release metadata");
string Stage() => Directory.CreateDirectory(Path.Combine(root, version + "-" + Guid.NewGuid().ToString("N"))).FullName;
var stage2 = Stage();
var stage21 = Stage();
string exe2 = LunaCapture.Legacy2.UpdateService.StageArchive(zip, stage2);
string exe21 = LunaCapture.Legacy21.UpdateService.StageArchive(zip, stage21);
Require(UpdateInstaller.FileVersion(exe2) == Version.Parse(version) &&
    UpdateInstaller.Digest(exe2) == UpdateInstaller.Digest(exe21) &&
    ReleaseNotes.ForUpdate(new Version(1, 2, 21), Version.Parse(version), stage21).Contains(version), "legacy archive");
Console.WriteLine($"PASS 1.2.2 + 1.2.21 release metadata, SHA-256 and candidate ZIP extraction -> {version}");

var stage = Stage();
var update = UpdateService.Prepare(zip, stage, new Version(1, 2, 21), version);
string helper = Path.Combine(stage, UpdateInstaller.HelperName);
Require(UpdateInstaller.Digest(helper) == update.HelperSha256, "helper digest");
foreach (string file in new[] { helper, update.Exe })
    Require(System.Text.Encoding.UTF8.GetString(File.ReadAllBytes(file)).Contains("asInvoker"), "missing asInvoker");
using (var test = Start(helper))
    Require(test.WaitForExit(10000) && test.ExitCode == 2, "helper must reject an invalid invocation");

// Real handoff and replacement in the fixture. Restart the packaged EXE in self-test mode only.
foreach (string mode in new[] { "cancel", "rollback", "success" })
{
    string install = Directory.CreateDirectory(Path.Combine(root, mode)).FullName;
    string target = Path.Combine(install, "LunaCapture.exe");
    File.Copy(Environment.ProcessPath!, target);
    string before = UpdateInstaller.Digest(target);
    string marker = Path.Combine(stage, "ready");
    File.Delete(marker);
    string cancel = Path.Combine(stage, "cancel");
    if (mode == "cancel") File.WriteAllText(cancel, "cancel"); else File.Delete(cancel);
    using var parent = Start(Environment.ProcessPath!, "parent", marker);
    // 막 시작한 프로세스는 실행 파일 정보가 아직 비어 있을 수 있다. 실제 업데이트의 부모는 오래 실행 중인 앱이다.
    WaitForModule(parent);
    string[] handoff = [parent.Id.ToString(), parent.StartTime.ToUniversalTime().Ticks.ToString(),
        update.Sha256, version, before];
    bool restored = false;
    int exit = Maintenance.Apply(stage, target, handoff, "LunaSmoke-" + Guid.NewGuid().ToString("N"), (flag, value) =>
    {
        if (flag == "--skip-update-once")
        {
            restored = true;
            return Start(Environment.ProcessPath!, "restored");
        }
        Require(flag == "--update-health" && value == stage && parent.HasExited, "restart handoff");
        if (mode == "rollback") throw new IOException("simulated start failure");
        return Start(target, "--update-selftest", Path.Combine(stage, "healthy"));
    });
    Require(exit == (mode == "rollback" ? 6 : 0) && restored == (mode == "rollback"), mode + " exit");
    Require(UpdateInstaller.Digest(target) == (mode == "success" ? update.Sha256 : before), mode + " target");
    if (mode != "cancel") Require(UpdateInstaller.Digest(target + ".previous") == before, mode + " backup");
    Console.WriteLine("PASS isolated handoff: " + mode);
}

static Process Start(string path, params string[] arguments)
{
    var psi = new ProcessStartInfo(path) { UseShellExecute = false, CreateNoWindow = true, WindowStyle = ProcessWindowStyle.Hidden };
    foreach (string arg in arguments) psi.ArgumentList.Add(arg);
    return Process.Start(psi) ?? throw new IOException("Could not launch test process.");
}
static void WaitForModule(Process process)
{
    var wait = Stopwatch.StartNew();
    while (true)
    {
        try { if (process.MainModule != null) return; }
        catch (System.ComponentModel.Win32Exception) { }
        if (wait.Elapsed > TimeSpan.FromSeconds(10)) throw new TimeoutException("test parent did not start");
        Thread.Sleep(20);
        process.Refresh();
    }
}
static void Require(bool ok, string what) { if (!ok) throw new InvalidDataException(what); }

namespace LunaCapture
{
    internal static class Log
    {
        public static void Info(string message) => Console.WriteLine(message);
        public static void Error(Exception ex) => Console.WriteLine(ex.Message);
    }
}

namespace LunaCapture.Services
{
    internal static class Installer
    {
        public const string Version = "1.0.0";
        public const bool IsRunningInstalled = false;
    }
}

Add-Type -AssemblyName System.Drawing, System.Windows.Forms
Add-Type @'
using System; using System.Text; using System.Collections.Generic; using System.Runtime.InteropServices;
public static class W {
  delegate bool P(IntPtr h, IntPtr l);
  [DllImport("user32.dll")] static extern bool EnumWindows(P p, IntPtr l);
  [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr h);
  [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
  [DllImport("user32.dll", CharSet=CharSet.Unicode)] static extern int GetWindowText(IntPtr h, StringBuilder s, int n);
  [DllImport("user32.dll")] static extern void mouse_event(uint f, int x, int y, uint d, IntPtr e);
  [DllImport("user32.dll")] static extern bool SetCursorPos(int x, int y);
  public static string List(int want) { var r = new List<string>(); EnumWindows((h,l)=>{ uint pid; GetWindowThreadProcessId(h, out pid); if (pid==want && IsWindowVisible(h)) { var s=new StringBuilder(200); GetWindowText(h,s,200); r.Add(s.ToString()); } return true; }, IntPtr.Zero); return string.Join(" | ", r); }
  public static void Drag(int a,int b,int c,int d) { SetCursorPos(a,b); System.Threading.Thread.Sleep(200); mouse_event(2,0,0,0,IntPtr.Zero); for(int i=1;i<=10;i++){ SetCursorPos(a+(c-a)*i/10,b+(d-b)*i/10); System.Threading.Thread.Sleep(30);} mouse_event(4,0,0,0,IntPtr.Zero); }
}
'@
$env:LUNA_SETTINGS_DIR = "$env:RUNNER_TEMP\s"; $env:LUNA_HISTORY_DIR = "$env:RUNNER_TEMP\h"; $env:LUNA_DEBUG_SHOW_PANELS = '1'
$out = "$env:RUNNER_TEMP\saved"; mkdir $env:LUNA_SETTINGS_DIR, $out, shots | Out-Null
$json = "$env:LUNA_SETTINGS_DIR\settings.json"
function Shot($n) { Start-Sleep 2; "[$n] " + [W]::List($app.Id); $s=[Windows.Forms.Screen]::PrimaryScreen.Bounds; $b=[Drawing.Bitmap]::new($s.Width,$s.Height); $g=[Drawing.Graphics]::FromImage($b); $g.CopyFromScreen(0,0,0,0,$b.Size); $b.Save("$PWD/shots/$n.png") }
function Key($k) { [Windows.Forms.SendKeys]::SendWait($k); Start-Sleep 2 }
$app = Start-Process ./out/LunaCapture.exe -PassThru; Shot '1-install'
Key '{ESC}'; Shot '2-after-decline'
Key '{ENTER}'; Shot '3-after-prtsc'
Get-Content $json | Select-String 'WelcomeShown|SaveAsJpg|InstallDeclined|Takeover'
Key '{ENTER}'; Shot '4-overlay'
[W]::Drag(200,200,700,500); Shot '5-editor'
Key '^+s'; Shot '6-dialog'
# file type combo -> JPG
Key '%t'; Key '{DOWN}'; Key '{ENTER}'; Shot '7-jpg-type'
Key '%n'; Key "$out\one"; Key '{ENTER}'; Shot '8-saved'
Key '^+s'; Shot '9-second-dialog'
Key '%n'; Key "$out\two.png"; Key '{ENTER}'; Shot '10-png-name-jpg-type'
Key '^+s'; Key '%n'; Key "$out\two.png"; Key '{ENTER}'; Shot '11-overwrite'
Key '{ESC}'; Key '{ESC}'; Shot '12-cancelled'
Get-ChildItem $out | ForEach-Object { $h=[IO.File]::ReadAllBytes($_.FullName)[0..2] -join ','; "$($_.Name) $($_.Length) $h" }
Get-Content $json | Select-String 'WelcomeShown|SaveAsJpg'
"exited: $($app.HasExited)"
if (!$app.HasExited) { Stop-Process -Id $app.Id }
# second start: no guide
Start-Sleep 1; $app = Start-Process ./out/LunaCapture.exe -PassThru; Shot '13-second-start'; Stop-Process -Id $app.Id
# existing user file without the new field
Set-Content $json "{`"InstallDeclinedVersion`":`"1.4.13`",`"PrintScreenTakeover`":true}"
Start-Sleep 1; $app = Start-Process ./out/LunaCapture.exe -PassThru; Shot '14-existing-user'; Stop-Process -Id $app.Id
# shortcut declined
Set-Content $json "{`"InstallDeclinedVersion`":`"1.4.13`",`"PrintScreenTakeover`":false,`"WelcomeShown`":false}"
Start-Sleep 1; $app = Start-Process ./out/LunaCapture.exe -PassThru; Shot '15-no-shortcut'; Stop-Process -Id $app.Id

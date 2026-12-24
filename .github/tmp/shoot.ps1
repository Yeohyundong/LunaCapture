$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Windows.Forms, System.Drawing
Add-Type @'
using System; using System.Runtime.InteropServices;
public static class M { [DllImport("user32.dll")] public static extern bool SetCursorPos(int x,int y); [DllImport("user32.dll")] public static extern void mouse_event(uint f,int x,int y,uint d,IntPtr e); [DllImport("user32.dll")] public static extern bool SetProcessDPIAware(); }
'@
[M]::SetProcessDPIAware() | Out-Null
try { Set-DisplayResolution -Width 1920 -Height 1080 -Force } catch { "resolution: $_" }
Start-Sleep 2
[Windows.Forms.Screen]::PrimaryScreen.Bounds
$out = New-Item -ItemType Directory -Force shots
$env:LUNA_SETTINGS_DIR = Join-Path $env:RUNNER_TEMP 's'; $env:LUNA_HISTORY_DIR = Join-Path $env:RUNNER_TEMP 'h'
New-Item -ItemType Directory -Force $env:LUNA_SETTINGS_DIR | Out-Null
Copy-Item .github/tmp/history $env:LUNA_HISTORY_DIR -Recurse
function Shot($name) {
  $b = [Windows.Forms.Screen]::PrimaryScreen.Bounds
  $i = [Drawing.Bitmap]::new($b.Width, $b.Height); $g = [Drawing.Graphics]::FromImage($i)
  $g.CopyFromScreen(0, 0, 0, 0, $i.Size); $i.Save("$out/$name.png"); $g.Dispose(); $i.Dispose()
}
(New-Object -ComObject Shell.Application).MinimizeAll()
function Wall($file) {
  Start-Process powershell -PassThru -WindowStyle Hidden -ArgumentList '-NoProfile','-Command',"Add-Type -AssemblyName System.Windows.Forms,System.Drawing; `$f=New-Object Windows.Forms.Form; `$f.FormBorderStyle='None'; `$f.WindowState='Maximized'; `$f.ShowInTaskbar=`$false; `$f.BackgroundImage=[Drawing.Image]::FromFile('$PWD\.github\tmp\$file'); `$f.BackgroundImageLayout='Stretch'; [Windows.Forms.Application]::Run(`$f)"
  Start-Sleep 4
}
function Click($x, $y) { [M]::SetCursorPos($x, $y) | Out-Null; Start-Sleep -Milliseconds 300; [M]::mouse_event(2,0,0,0,[IntPtr]::Zero); [M]::mouse_event(4,0,0,0,[IntPtr]::Zero); Start-Sleep -Milliseconds 700 }
$wall = Wall 'calm.png'
foreach ($demo in 'models','welcome','editor','history','settings','feedback','capture','record') {
  Copy-Item .github/tmp/settings.json $env:LUNA_SETTINGS_DIR -Force
  $env:DEMO = $demo
  if ($demo -eq 'capture') { Stop-Process -Id $wall.Id; $wall = Wall 'wide.png' }
  [M]::SetCursorPos(1900, 1060) | Out-Null
  $app = Start-Process ./bin/demo/LunaCapture.exe -PassThru
  if ($demo -eq 'models') { if (!$app.WaitForExit(240000)) { Get-Content $env:LUNA_SETTINGS_DIR/log.txt; throw 'model download' }; continue }
  Start-Sleep $(if ($demo -in "capture","record") { 5 } else { 13 })
  if ($demo -in 'capture','record') {
    [M]::SetCursorPos(44, 278) | Out-Null; Start-Sleep -Milliseconds 400
    [M]::mouse_event(2,0,0,0,[IntPtr]::Zero); Start-Sleep -Milliseconds 200
    foreach ($s in 1..20) { [M]::SetCursorPos(44 + 59*$s, 278 + 16*$s) | Out-Null; Start-Sleep -Milliseconds 30 }
    Start-Sleep -Milliseconds 500
  }
  if ($demo -eq 'feedback') { Shot 'feedback0'; Click 270 535; Shot 'feedback1'; Click 230 260; [Windows.Forms.SendKeys]::SendWait('^v'); Start-Sleep 1 }
  Shot $demo
  if ($app.HasExited) { "exited: $demo" } else { Stop-Process -Id $app.Id }
  if ($demo -in 'capture','record') { [M]::mouse_event(4,0,0,0,[IntPtr]::Zero) }
  Start-Sleep 1
}
Stop-Process -Id $wall.Id
Get-Content (Join-Path $env:LUNA_SETTINGS_DIR log.txt) -ErrorAction SilentlyContinue

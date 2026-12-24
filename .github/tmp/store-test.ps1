$ErrorActionPreference = 'Stop'
$msix = (Get-ChildItem build/store/*.msix).FullName
Import-Certificate build/store/LunaCapture-test.cer -CertStoreLocation Cert:\LocalMachine\TrustedPeople | Out-Null
# 예전 설치본 사용자의 PC를 흉내 낸다 (버려지는 가상 PC)
$set = "$env:APPDATA\LunaCapture"; $loc = "$env:LOCALAPPDATA\LunaCapture"; $prog = "$env:LOCALAPPDATA\Programs\LunaCapture"
New-Item -ItemType Directory -Force $set, $loc, $prog | Out-Null
'{"HistoryMax":100,"PrintScreenTakeover":true,"AutoUpdate":true}' | Set-Content "$set\settings.json" -Encoding ascii
Copy-Item .github/tmp/history "$loc\History" -Recurse
Copy-Item build/publish/LunaCapture.exe $prog
function State($when) { "--- $when"; "settings: " + ((Get-Content "$set\settings.json" -Raw | ConvertFrom-Json) | Select-Object HistoryMax, OldInstallNoticeShown | ConvertTo-Json -Compress); "history json: " + (Get-ChildItem "$loc\History\*.json").Count; "models real: " + (Test-Path "$loc\Models"); $c = "$env:LOCALAPPDATA\Packages\$($script:p.PackageFamilyName)\LocalCache"; if ($script:p -and (Test-Path $c)) { Get-ChildItem $c -Recurse -File | ForEach-Object { "  private " + $_.FullName.Substring($c.Length) } } }
$p = $null; State 'before'
Add-AppxPackage $msix
$p = Get-AppxPackage LunaCapture.Test; $p | Format-List Name, Version, PackageFamilyName, InstallLocation
$exe = Join-Path $p.InstallLocation LunaCapture.exe
$r = "$env:PUBLIC\store.txt"
Invoke-CommandInDesktopPackage -PackageFamilyName $p.PackageFamilyName -AppId LunaCapture -Command $exe -Args "--store-selftest $r"
foreach ($i in 1..60) { if (Test-Path $r) { break }; Start-Sleep 2 }
Start-Sleep 1; Get-Content $r
$log = Get-ChildItem "$loc\log.txt", "$env:LOCALAPPDATA\Packages\$($p.PackageFamilyName)\LocalCache\Local\LunaCapture\log.txt" -ErrorAction SilentlyContinue; $log | Get-Content
State 'after selftest'
if ((Get-Content $r -Raw) -match '^FAIL') { $bad = $true }
Add-Type @'
using System; using System.Text; using System.Collections.Generic; using System.Runtime.InteropServices;
public static class W { delegate bool P(IntPtr h, IntPtr l); [DllImport("user32.dll")] static extern bool EnumWindows(P p, IntPtr l); [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr h, out uint p); [DllImport("user32.dll", CharSet=CharSet.Unicode)] static extern int GetWindowText(IntPtr h, StringBuilder s, int n); [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr h); [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr h, out R r); struct R { public int a,b,c,d; }
 public static string[] Of(uint pid) { var o = new List<string>(); EnumWindows((h,l)=>{ uint q; GetWindowThreadProcessId(h, out q); if (q==pid && IsWindowVisible(h)) { var s=new StringBuilder(200); GetWindowText(h,s,200); R r; GetWindowRect(h,out r); o.Add(s+" "+(r.c-r.a)+"x"+(r.d-r.b)); } return true; }, IntPtr.Zero); return o.ToArray(); } }
'@
Start-Process "shell:AppsFolder\$($p.PackageFamilyName)!LunaCapture"
Start-Sleep 8
$run = Get-Process LunaCapture; $run | ForEach-Object { $_.Path; [W]::Of($_.Id) }
if (@($run | Where-Object { $_.Path -eq $exe }).Count -ne 1) { throw 'store app not running' }
State 'after start'
# 예전 설치본을 켜면 중복 실행 안내만 나와야 한다
$old = Start-Process "$prog\LunaCapture.exe" -PassThru; Start-Sleep 4; "old copy: exited=$($old.HasExited)"; if (!$old.HasExited) { [W]::Of($old.Id); Stop-Process -Id $old.Id }
$run | Stop-Process; Start-Sleep 2
Remove-AppxPackage $p.PackageFullName
Start-Sleep 2
State 'after store app removed'
# 처음 쓰는 사람
Remove-Item $set, $loc, $prog -Recurse -Force; Remove-Item $r
function State($when) { "--- $when"; "real settings=$(Test-Path $set) local=$(Test-Path $loc)"; $c = "$env:LOCALAPPDATA\Packages\$($p.PackageFamilyName)\LocalCache"; if (Test-Path $c) { Get-ChildItem $c -Recurse -File | ForEach-Object { "  private " + $_.FullName.Substring($c.Length) } } else { 'no private folder' } }
Add-AppxPackage $msix; State 'fresh install'
Start-Process "shell:AppsFolder\$($p.PackageFamilyName)!LunaCapture"; Start-Sleep 8
Get-Process LunaCapture | ForEach-Object { $_.Path; [W]::Of($_.Id); Stop-Process -Id $_.Id }
Start-Sleep 1
Invoke-CommandInDesktopPackage -PackageFamilyName $p.PackageFamilyName -AppId LunaCapture -Command $exe -Args "--store-selftest $r"
foreach ($i in 1..60) { if (Test-Path $r) { break }; Start-Sleep 2 }
Start-Sleep 1; Get-Content $r; if ((Get-Content $r -Raw) -match '^FAIL') { $bad = $true }
State 'fresh after selftest'
Remove-AppxPackage $p.PackageFullName; Start-Sleep 2; State 'fresh after removal'
if ($bad) { throw 'store selftest failed' }

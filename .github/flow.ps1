Add-Type -AssemblyName System.Drawing, System.Windows.Forms, UIAutomationClient, UIAutomationTypes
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

$A=[Windows.Automation.AutomationElement]; $T=[Windows.Automation.TreeScope]
function Find($id) { for($i=0;$i -lt 10;$i++){ foreach($w in $A::RootElement.FindAll($T::Children,[Windows.Automation.PropertyCondition]::new($A::ProcessIdProperty,$app.Id))) { $e=$w.FindFirst($T::Subtree,[Windows.Automation.PropertyCondition]::new($A::AutomationIdProperty,$id)); if($e){return $e} }; Start-Sleep -m 500 } ; Write-Host "not found $id" }
function Name { $h=Find 'FileNameControlHost'; $e=$h.FindFirst($T::Subtree,[Windows.Automation.PropertyCondition]::new($A::ControlTypeProperty,[Windows.Automation.ControlType]::Edit)); $e.GetCurrentPattern([Windows.Automation.ValuePattern]::Pattern) }
function Type($n) { $c=Find 'FileTypeControlHost'; $c.GetCurrentPattern([Windows.Automation.ExpandCollapsePattern]::Pattern).Expand(); Start-Sleep 1
  $it=$c.FindAll($T::Subtree,[Windows.Automation.PropertyCondition]::new($A::ControlTypeProperty,[Windows.Automation.ControlType]::ListItem)); $it[$n].GetCurrentPattern([Windows.Automation.SelectionItemPattern]::Pattern).Select(); $c.GetCurrentPattern([Windows.Automation.ExpandCollapsePattern]::Pattern).Collapse(); Start-Sleep 1; "type: " + $it[$n].Current.Name }
function Files { Get-ChildItem $out | ForEach-Object { $h=[IO.File]::ReadAllBytes($_.FullName)[0..2] -join ','; "   $($_.Name) $($_.Length) $h" }; Get-Content $json | Select-String 'SaveAsJpg' -Raw }
Set-Content $json '{"InstallDeclinedVersion":"1.4.13","PrintScreenTakeover":true,"WelcomeShown":false}'
$app = Start-Process ./out/LunaCapture.exe -PassThru; Shot '1-guide'; Key '{ENTER}'
[W]::Drag(200,200,700,500); Shot '2-editor'
Key '^+s'; "default name: " + (Name).Current.Value; Type 1; "name after JPG: " + (Name).Current.Value; Shot '3-jpg'
(Name).SetValue("$out\one"); Key '{ENTER}'; Shot '4-saved'; Files
Key '^+s'; "next default: " + (Name).Current.Value; (Name).SetValue("$out\two.png"); Key '{ENTER}'; Shot '5-png-name-jpg-type'; Files
Key '^+s'; (Name).SetValue("$out\two.png"); Key '{ENTER}'; Shot '6-overwrite-asked'; Key '{ESC}'; Shot '7-back-to-dialog'; "name: " + (Name).Current.Value; Key '{ESC}'; Shot '8-cancelled'
Key '^+s'; Type 0; "name after PNG: " + (Name).Current.Value; (Name).SetValue("$out\three"); Key '{ENTER}'; Shot '9-png'; Files
Key '^+s'; (Name).SetValue("$out\four.jpg"); Key '{ENTER}'; Shot '10-typed-jpg'; Files
"exited: $($app.HasExited)"; Stop-Process -Id $app.Id

$ErrorActionPreference = "Continue"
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
  [DllImport("user32.dll")] static extern bool EnumChildWindows(IntPtr h, P p, IntPtr l);
  [DllImport("user32.dll", CharSet=CharSet.Unicode)] static extern int GetClassName(IntPtr h, StringBuilder s, int n);
  [DllImport("user32.dll")] static extern int GetDlgCtrlID(IntPtr h);
  [DllImport("user32.dll")] static extern IntPtr GetParent(IntPtr h);
  [DllImport("user32.dll", CharSet=CharSet.Unicode, EntryPoint="SendMessageW")] static extern IntPtr SendS(IntPtr h, uint m, IntPtr w, StringBuilder s);
  [DllImport("user32.dll", CharSet=CharSet.Unicode, EntryPoint="SendMessageW")] static extern IntPtr SendT(IntPtr h, uint m, IntPtr w, string s);
  [DllImport("user32.dll", EntryPoint="SendMessageW")] static extern IntPtr Send(IntPtr h, uint m, IntPtr w, IntPtr l);
  static IntPtr Child(int pid, string cls, Func<IntPtr,bool> ok) { IntPtr found=IntPtr.Zero; EnumWindows((h,l)=>{ uint q; GetWindowThreadProcessId(h,out q); if(q==pid&&IsWindowVisible(h)) EnumChildWindows(h,(c,m)=>{ var b=new StringBuilder(99); GetClassName(c,b,99); if(found==IntPtr.Zero&&b.ToString()==cls&&ok(c)) found=c; return true; },IntPtr.Zero); return true; },IntPtr.Zero); return found; }
  static IntPtr NameBox(int pid) { return Child(pid,"Edit",h=>GetDlgCtrlID(h)==1001); }
  public static string Name(int pid) { var b=new StringBuilder(500); SendS(NameBox(pid),0xD,(IntPtr)500,b); return b.ToString(); }
  public static void SetName(int pid,string n) { SendT(NameBox(pid),0xC,IntPtr.Zero,n); }
  [StructLayout(LayoutKind.Sequential)] struct R { public int L,T,Rr,B; }
  [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr h, out R r);
  static IntPtr Combo(int pid) { return Child(pid,"ComboBox",h=>{ if((int)Send(h,0x146,IntPtr.Zero,IntPtr.Zero)!=2) return false; var x=new StringBuilder(200); SendS(h,0x148,IntPtr.Zero,x); return x.ToString().Contains("PNG"); }); }
  public static string Kind(int pid) { var c=Combo(pid); return "kind " + (int)Send(c,0x147,IntPtr.Zero,IntPtr.Zero); }
  public static void ClickCombo(int pid) { R r; GetWindowRect(Combo(pid),out r); SetCursorPos((r.L+r.Rr)/2,(r.T+r.B)/2); System.Threading.Thread.Sleep(200); mouse_event(2,0,0,0,IntPtr.Zero); mouse_event(4,0,0,0,IntPtr.Zero); }
  public static string List(int want) { var r = new List<string>(); EnumWindows((h,l)=>{ uint pid; GetWindowThreadProcessId(h, out pid); if (pid==want && IsWindowVisible(h)) { var s=new StringBuilder(200); GetWindowText(h,s,200); r.Add(s.ToString()); } return true; }, IntPtr.Zero); return string.Join(" | ", r); }
  public static void Drag(int a,int b,int c,int d) { SetCursorPos(a,b); System.Threading.Thread.Sleep(200); mouse_event(2,0,0,0,IntPtr.Zero); for(int i=1;i<=10;i++){ SetCursorPos(a+(c-a)*i/10,b+(d-b)*i/10); System.Threading.Thread.Sleep(30);} mouse_event(4,0,0,0,IntPtr.Zero); }
}
'@
$env:LUNA_SETTINGS_DIR = "$env:RUNNER_TEMP\s"; $env:LUNA_HISTORY_DIR = "$env:RUNNER_TEMP\h"; $env:LUNA_DEBUG_SHOW_PANELS = '1'
$out = "$env:RUNNER_TEMP\saved"; mkdir $env:LUNA_SETTINGS_DIR, $out, shots | Out-Null
$json = "$env:LUNA_SETTINGS_DIR\settings.json"
function Shot($n) { Start-Sleep 2; "[$n] " + [W]::List($app.Id); $s=[Windows.Forms.Screen]::PrimaryScreen.Bounds; $b=[Drawing.Bitmap]::new($s.Width,$s.Height); $g=[Drawing.Graphics]::FromImage($b); $g.CopyFromScreen(0,0,0,0,$b.Size); $b.Save("$PWD/shots/$n.png") }
function Key($k) { [Windows.Forms.SendKeys]::SendWait($k); Start-Sleep 2 }

function Name { [W]::Name($app.Id) }
function SetName($n) { Key "%n"; Key "^a"; Key $n }
function SetKind($n) { [W]::ClickCombo($app.Id); Start-Sleep 1; Key $(if ($n) { "{DOWN}" } else { "{UP}" }); Key "{ENTER}"; [W]::Kind($app.Id) }
function Files { Get-ChildItem $out | ForEach-Object { $h=[IO.File]::ReadAllBytes($_.FullName)[0..2] -join ','; "   $($_.Name) $($_.Length) $h" }; Get-Content $json | Select-String 'SaveAsJpg' -Raw }
Set-Content $json '{"InstallDeclinedVersion":"1.4.13","PrintScreenTakeover":true,"WelcomeShown":false}'
$app = Start-Process ./out/LunaCapture.exe -PassThru; Shot '1-guide'; Key '{ENTER}'
[W]::Drag(200,200,700,500); Shot '2-editor'
Key '^+s'; "default name: " + (Name); SetKind 1; "name after JPG: " + (Name); Shot '3-jpg'
SetName "$out\one"; Key '{ENTER}'; Shot '4-saved'; Files
Key '^+s'; "next default: " + (Name); SetName "$out\two.png"; Key '{ENTER}'; Shot '5-png-name-jpg-type'; Files
Key '^+s'; [W]::Kind($app.Id); SetName "$out\two.png"; Key '{ENTER}'; Shot '6-overwrite-asked'; Key '{ESC}'; Shot '7-back-to-dialog'; "name: " + (Name); Key '{ESC}'; Shot '8-cancelled'
Key '^+s'; SetKind 0; "name after PNG: " + (Name); SetName "$out\three"; Key '{ENTER}'; Shot '9-png'; Files
Key '^+s'; SetName "$out\four.jpg"; Key '{ENTER}'; Shot '10-typed-jpg'; Files
"exited: $($app.HasExited)"; Stop-Process -Id $app.Id

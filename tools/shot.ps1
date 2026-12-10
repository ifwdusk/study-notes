# shot.ps1 -Exe <path> -Data <folder> -Out <png> [-Wait 5] [-Keys "..."] [-W 1280 -H 800]
# Launches the app with a test data folder, captures the main window, then kills it (no save).
param([string]$Exe, [string]$Data, [string]$Out, [int]$Wait = 5, [string]$Keys = '', [int]$W = 1280, [int]$H = 800, [switch]$KeepOpen, [switch]$Foreground, [int]$FgW = 0, [int]$FgH = 0, [string]$Keys2 = '', [switch]$Screen)
Add-Type -AssemblyName System.Drawing, System.Windows.Forms
Add-Type -Name N -Namespace S -MemberDefinition @'
[DllImport("user32.dll")] public static extern bool PrintWindow(IntPtr h, IntPtr dc, uint f);
[DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr h, out RECT r);
[DllImport("user32.dll")] public static extern bool MoveWindow(IntPtr h, int x, int y, int w, int hh, bool rp);
[DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr h);
[DllImport("user32.dll")] public static extern bool SetProcessDPIAware();
[DllImport("user32.dll")] public static extern IntPtr GetForegroundWindow();
[DllImport("user32.dll")] public static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
public struct RECT { public int L, T, R, B; }
'@
[S.N]::SetProcessDPIAware() | Out-Null
$env:STUDYNOTES_DATA = $Data
$p = Start-Process $Exe -PassThru
for ($i = 0; $i -lt 40 -and $p.MainWindowHandle -eq 0; $i++) { Start-Sleep -Milliseconds 250; $p.Refresh() }
$h = $p.MainWindowHandle
[S.N]::MoveWindow($h, 40, 40, $W, $H, $true) | Out-Null
Start-Sleep $Wait
if ($Keys) { [S.N]::SetForegroundWindow($h) | Out-Null; Start-Sleep -Milliseconds 400; $fp = 0; [S.N]::GetWindowThreadProcessId([S.N]::GetForegroundWindow(), [ref]$fp) | Out-Null; if ($fp -ne $p.Id) { Stop-Process -Id $p.Id; throw "foreground is not Study Notes; not sending keys" }; [System.Windows.Forms.SendKeys]::SendWait($Keys); Start-Sleep 2 }
$p.Refresh()
if ($Foreground) { $h = [S.N]::GetForegroundWindow(); if ($FgW -gt 0) { [S.N]::MoveWindow($h, 60, 10, $FgW, $FgH, $true) | Out-Null; Start-Sleep 1 }; if ($Keys2) { [System.Windows.Forms.SendKeys]::SendWait($Keys2); Start-Sleep 2 } }
$r = New-Object S.N+RECT; [S.N]::GetWindowRect($h, [ref]$r) | Out-Null
$bmp = New-Object System.Drawing.Bitmap ($r.R - $r.L), ($r.B - $r.T)
$g = [System.Drawing.Graphics]::FromImage($bmp)
if ($Screen) { $g.CopyFromScreen($r.L, $r.T, 0, 0, $bmp.Size) } else { $dc = $g.GetHdc(); [S.N]::PrintWindow($h, $dc, 2) | Out-Null; $g.ReleaseHdc($dc) }; $g.Dispose(); $bmp.Save($Out); $bmp.Dispose()
if (-not $KeepOpen) { Stop-Process -Id $p.Id }
"saved $Out"



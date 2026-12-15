# Starts Twin (optionally with two start paths), waits, captures its window to a PNG, closes it.
# Usage: powershell -File tools\Shot.ps1 -Exe <path> -Out <png> [-Left <dir>] [-Right <dir>] [-Keys <SendKeys string>]
param([string]$Exe, [string]$Out, [string]$Left = "", [string]$Right = "", [string]$Keys = "", [int]$Wait = 2500)
Add-Type -AssemblyName System.Drawing, System.Windows.Forms
Add-Type @"
using System; using System.Runtime.InteropServices;
public static class W { [DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr h, out RECT r);
 [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr h);
 [StructLayout(LayoutKind.Sequential)] public struct RECT { public int L, T, R, B; } }
"@
$a = @(); if ($Left) { $a += "`"$Left`"" }; if ($Right) { $a += "`"$Right`"" }
$p = if ($a.Count) { Start-Process $Exe -ArgumentList $a -PassThru } else { Start-Process $Exe -PassThru }
Start-Sleep -Milliseconds $Wait
$p.Refresh()
[W]::SetForegroundWindow($p.MainWindowHandle) | Out-Null
if ($Keys) { Start-Sleep -Milliseconds 400; [System.Windows.Forms.SendKeys]::SendWait($Keys); Start-Sleep -Milliseconds 1200 }
$r = New-Object W+RECT; [W]::GetWindowRect($p.MainWindowHandle, [ref]$r) | Out-Null
$bmp = New-Object System.Drawing.Bitmap ($r.R - $r.L), ($r.B - $r.T)
$g = [System.Drawing.Graphics]::FromImage($bmp)
$g.CopyFromScreen($r.L, $r.T, 0, 0, $bmp.Size)
$bmp.Save($Out, [System.Drawing.Imaging.ImageFormat]::Png)
if (-not $p.HasExited) { $p.CloseMainWindow() | Out-Null; Start-Sleep -Milliseconds 500; if (-not $p.HasExited) { $p.Kill() } }
Write-Host "Saved $Out ($($r.R-$r.L)x$($r.B-$r.T))"

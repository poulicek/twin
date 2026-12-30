# Rebuilds Twin.exe, installs it to %LOCALAPPDATA%\Twin and refreshes the Start Menu shortcut.
# Usage:  powershell -ExecutionPolicy Bypass -File Publish.ps1 [-Launch]
param([switch]$Launch)
$ErrorActionPreference = 'Stop'
$root = $PSScriptRoot
$appName = 'Twin'
$dest = Join-Path $env:LOCALAPPDATA $appName
$exe = Join-Path $dest "$appName.exe"
$startLnk = Join-Path $env:APPDATA "Microsoft\Windows\Start Menu\Programs\$appName.lnk"

# MSIX virtualization guard (Claude desktop MSIX AppData redirection): from the Claude tool shell writes to %LOCALAPPDATA% / %APPDATA%
# are redirected into Packages\<pkg>\LocalCache; the admin share bypasses that.
function Physical([string]$path) {
    $share = '\\localhost\' + $path.Substring(0, 1) + '$'
    if (Test-Path -LiteralPath $share) { return $share + $path.Substring(2) }
    return $path
}

& powershell -NoProfile -ExecutionPolicy Bypass -File (Join-Path $root 'tools\Make-Icon.ps1')
& powershell -NoProfile -ExecutionPolicy Bypass -File (Join-Path $root 'tools\Make-Icon.ps1') -Pad
$staging = Join-Path $root 'bin\publish'
dotnet publish (Join-Path $root 'Twin.csproj') -c Release -o $staging
if ($LASTEXITCODE -ne 0) { throw "dotnet publish failed" }

$destP = Physical $dest
New-Item -ItemType Directory -Force -Path $destP | Out-Null
$exeP = Join-Path $destP "$appName.exe"
# An open Twin keeps running: its file is renamed (as Updater.cs does) and deleted by a later start. The new version comes with the next start.
if (Test-Path -LiteralPath $exeP) {
    $old = "$exeP.old"
    if (Test-Path -LiteralPath $old) { try { Remove-Item -LiteralPath $old -Force } catch { throw "Close the Twin windows that were opened before the last install, then run this again." } }
    Move-Item -LiteralPath $exeP -Destination $old
}
Copy-Item -LiteralPath (Join-Path $staging "$appName.exe") -Destination $exeP -Force
if ($old) { try { Remove-Item -LiteralPath $old -Force } catch { Write-Host "Twin is open: close it and start it again to get the new version." } }

$ws = New-Object -ComObject WScript.Shell
$lnkP = Physical $startLnk
$s = $ws.CreateShortcut($lnkP)
$s.TargetPath = $exe
$s.WorkingDirectory = $dest
$s.IconLocation = "$exe,0"
$s.Description = 'Twin - dual-pane file manager'
$s.Save()
Write-Host "Installed: $exe"
if ($Launch) { Start-Process -FilePath "$env:SystemRoot\explorer.exe" -ArgumentList "`"$startLnk`"" }

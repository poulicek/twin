# Builds this checkout alone for trying it out, into bin\test\<name>\Twin.exe; the name is shown in the window title. Installs nothing.
# Usage:  powershell -ExecutionPolicy Bypass -File tools\Test-Build.ps1 [-Name <short name>] [-Launch]
# -Launch first closes the test builds of this checkout that are still open, whatever their name; other checkouts and the installed Twin are left alone.
# Without -Name: the first three words of the branch (or of the folder, when no branch is checked out).
param([string]$Name, [switch]$Launch)
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent

if (-not $Name) {
    $from = & git -C $root branch --show-current
    if (-not $from) { $from = Split-Path $root -Leaf }
    $Name = (((($from -split '/')[-1]) -replace '-[0-9a-f]{6}$', '') -split '-' | Select-Object -First 3) -join '-'
}
$Name = ($Name -replace '[^\w\-]+', '-').Trim('-')
if (-not $Name) { throw "No usable name for the build: give one with -Name." }

$dest = Join-Path $root "bin\test\$Name"
$exe = Join-Path $dest 'Twin.exe'
# A test build that is open keeps running from its renamed file; the next start deletes that.
if (Test-Path -LiteralPath $exe) { Move-Item -LiteralPath $exe -Destination "$exe.old-$(Get-Date -Format yyyyMMddHHmmss)" }

# (a folder of its own for the build too: a Twin started from bin\Release would lock that one)
dotnet publish (Join-Path $root 'Twin.csproj') -c Release "-p:TestName=$Name" "-p:OutDir=$($root -replace '\\', '/')/bin/test/build/" -o $dest
if ($LASTEXITCODE -ne 0) { throw "dotnet publish failed" }
Write-Host "Test build [$Name]: $exe"
if (-not $Launch) { return }

# Closed the way the user would, never killed: Twin saves edited texts and its settings, and may ask about running file work. One that stays open is only reported.
$ours = (Join-Path $root 'bin\test') + '\'
$open = @(Get-Process | Where-Object { $_.Path -and $_.Path.StartsWith($ours, [StringComparison]::OrdinalIgnoreCase) })
foreach ($p in $open) { [void]$p.CloseMainWindow() }
$until = (Get-Date).AddSeconds(25)      # (Twin itself waits up to 20 s for an upload)
foreach ($p in $open) {
    $left = [Math]::Max(0, [int]($until - (Get-Date)).TotalMilliseconds)
    if ($p.WaitForExit($left)) { Write-Host "Closed the previous test build (process $($p.Id))" }
    else { Write-Warning "A previous test build is still open (process $($p.Id)): it may be waiting for an answer. Close it by hand." }
}
Start-Process -FilePath "$env:SystemRoot\explorer.exe" -ArgumentList "`"$exe`""

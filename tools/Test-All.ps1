# Runs every test, in groups side by side, each with a TEMP of its own. Exits with 1 when a test fails, or when a test was in no group.
# Usage:  powershell -NoProfile -ExecutionPolicy Bypass -File tools\Test-All.ps1 [-Groups 4]
# For a release (docs/agents/release.md) or on request; otherwise run only the tests of what changed (dotnet test --filter).
param([int]$Groups = 4)
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent
$work = Join-Path ([IO.Path]::GetTempPath()) "Twin-tests-$PID"
$out = Join-Path $work 'out'
New-Item -ItemType Directory -Force $out | Out-Null

dotnet build (Join-Path $root 'tests\Twin.Tests.csproj') -c Release "-p:OutDir=$($out -replace '\\', '/')/" -v q -nologo -clp:ErrorsOnly
if ($LASTEXITCODE -ne 0) { throw "The tests do not build" }
$dll = Join-Path $out 'Twin.Tests.dll'
$list = Join-Path $work 'list.txt'
$listing = Start-Process dotnet -ArgumentList 'vstest', "`"$dll`"", '--ListTests' -NoNewWindow -PassThru -RedirectStandardOutput $list

# The classes from the largest file down, dealt out in turn, so that the groups take about as long.
$classes = Get-ChildItem (Join-Path $root 'tests') -Filter *.cs | Sort-Object Length -Descending |
    ForEach-Object { [regex]::Matches([IO.File]::ReadAllText($_.FullName), '\[TestClass[^\]]*\][^{]*?\bclass (\w+)') | ForEach-Object { $_.Groups[1].Value } }
$runs = foreach ($g in 0..($Groups - 1)) {
    $mine = @(for ($i = $g; $i -lt $classes.Count; $i += $Groups) { "FullyQualifiedName~.$($classes[$i])." })
    $temp = Join-Path $work "temp$g"; New-Item -ItemType Directory -Force $temp | Out-Null
    $env:TEMP = $env:TMP = $temp
    $p = Start-Process dotnet -ArgumentList 'vstest', "`"$dll`"", "`"--TestCaseFilter:$($mine -join '|')`"", '--logger:trx;LogFileName=run.trx', "`"--ResultsDirectory:$temp`"" `
        -NoNewWindow -PassThru -RedirectStandardOutput (Join-Path $temp 'run.txt') -RedirectStandardError (Join-Path $temp 'err.txt')
    [void]$p.Handle      # (without it the exit code is lost)
    @{ Process = $p; Temp = $temp }
}

$ran = 0; $bad = $false
foreach ($r in $runs) {
    $r.Process.WaitForExit()
    $trx = Join-Path $r.Temp 'run.trx'
    if ($r.Process.ExitCode -ne 0 -or -not (Test-Path $trx)) { $bad = $true; Get-Content (Join-Path $r.Temp 'run.txt'), (Join-Path $r.Temp 'err.txt') | Where-Object { $_ -notmatch '^\s*Passed ' } }
    if (Test-Path $trx) { $ran += [int]([xml](Get-Content $trx -Raw)).TestRun.ResultSummary.Counters.total }
}
$listing.WaitForExit()
$all = @(Get-Content $list | Where-Object { $_ -match '^    \S' }).Count
Write-Host "$ran of $all tests ran"
if ($bad -or $all -eq 0 -or $ran -ne $all) { Write-Host "FAILED (output in $work)"; exit 1 }
Remove-Item $work -Recurse -Force -ErrorAction SilentlyContinue
Write-Host 'All passed'

# Durable model/language checks for cut (owner: model/language).
# Compiles the CURRENT product sources together with FableCheck.cs into a
# per-run directory under tests/cut-model/output/ (gitignored). Never writes
# Trio.exe or any shared output; uses no product mocks. Exit 0 = all checks
# passed, 1 = a check or the compile failed.
#
# Usage, from anywhere:
#   powershell -NoProfile -ExecutionPolicy Bypass -File tests/cut-model/run.ps1
#
# Fixture-dependent checks expect tests/cut/fixtures to exist for full media
# validation to be clean; the checks themselves only require the field files.

$ErrorActionPreference = 'Stop'
$root = (Resolve-Path (Join-Path $PSScriptRoot '..\..')).Path
$csc = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
if (-not (Test-Path $csc)) { Write-Host "FAIL no Framework64 csc.exe at $csc"; exit 1 }

$stamp = Get-Date -Format 'yyyyMMdd-HHmmss'
$run = Join-Path $PSScriptRoot ("output\run-" + $stamp)
New-Item -ItemType Directory -Force $run | Out-Null

$sources = Get-ChildItem (Join-Path $root 'substrate\*.cs') | ForEach-Object { $_.FullName }
$exe = Join-Path $run 'fable-check.exe'
Write-Host ("COMPILE " + $exe + " from " + $sources.Count + " product sources + FableCheck.cs")
& $csc /nologo /codepage:65001 /target:exe /main:Trio.FableCheck "/out:$exe" @sources (Join-Path $PSScriptRoot 'FableCheck.cs')
if ($LASTEXITCODE -ne 0) { Write-Host 'FAIL compile (a compile failure is a failure, not a pass)'; exit 1 }

& $exe $root
exit $LASTEXITCODE

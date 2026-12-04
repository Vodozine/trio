param([switch]$Visible, [switch]$SkipFixtures, [switch]$Round2Only, [switch]$WhereOnly, [string]$OutputDirectory)
$ErrorActionPreference = 'Stop'
$root = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '../..'))
Set-Location -LiteralPath $root
if (-not $OutputDirectory) { $OutputDirectory = Join-Path $PSScriptRoot ('artifacts/run-' + (Get-Date -Format 'yyyyMMdd-HHmmss-fff')) }
$OutputDirectory = [IO.Path]::GetFullPath($OutputDirectory)
New-Item -ItemType Directory -Force -Path $OutputDirectory | Out-Null
if (-not $SkipFixtures) { & python tests/cut/generate_fixtures.py; if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE } }
$sources = @(Get-ChildItem substrate/*.cs | ForEach-Object FullName) + @(Get-ChildItem (Join-Path $PSScriptRoot '*.cs') | ForEach-Object FullName)
$sources | ForEach-Object { Get-FileHash -Algorithm SHA256 -LiteralPath $_ } | Select-Object Path,Hash | ConvertTo-Json | Set-Content (Join-Path $OutputDirectory 'source-hashes.json')
$exe = Join-Path $OutputDirectory 'CutUiTests.exe'
& "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319\csc.exe" /nologo /langversion:5 /r:System.Management.dll /target:exe /main:CutUiTests "/out:$exe" $sources 2>&1 | Tee-Object (Join-Path $OutputDirectory 'compile.log')
if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
$runArgs = @($OutputDirectory)
if ($Visible) { $runArgs += '--visible' }
if ($Round2Only) { $runArgs += '--round2-only' }
if ($WhereOnly) { $runArgs += '--where-only' }
& $exe $runArgs 2>&1 | Tee-Object (Join-Path $OutputDirectory 'tests.log')
$code = $LASTEXITCODE
Write-Output "UI test exit=$code; evidence=$OutputDirectory"
exit $code



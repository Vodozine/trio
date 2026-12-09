$ErrorActionPreference = 'Stop'
$repo = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..'))
Set-Location -LiteralPath $repo
$out = Join-Path $repo 'artifacts\video-editor'
New-Item -ItemType Directory -Force -Path $out | Out-Null
$compiler = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
$sources = @(Get-ChildItem -LiteralPath (Join-Path $repo 'substrate') -Filter '*.cs' | ForEach-Object { $_.FullName })
$sources += Join-Path $repo 'tests\WindowTests.cs'
$exe = Join-Path $out 'WindowTests.exe'
& $compiler /nologo /codepage:65001 /target:exe /main:WindowTests /r:System.Drawing.dll /r:System.Windows.Forms.dll ('/out:' + $exe) @sources
if ($LASTEXITCODE -ne 0) { throw 'Window tests compilation failed' }
& $exe
if ($LASTEXITCODE -ne 0) { throw 'Window tests failed' }

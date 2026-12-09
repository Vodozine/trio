param([Parameter(Mandatory=$true)][string]$ShipUrl,[Parameter(Mandatory=$true)][string]$OutputDir)
$ErrorActionPreference='Stop'
$repo=[IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..'))
Set-Location -LiteralPath $repo
New-Item -ItemType Directory -Force -Path $OutputDir | Out-Null
$compiler=Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
$sources=@(Get-ChildItem -LiteralPath (Join-Path $repo 'substrate') -Filter '*.cs' | ForEach-Object {$_.FullName})
$sources+=Join-Path $repo 'tests\FrameTests.cs'
$exe=Join-Path $OutputDir 'FrameTests.exe'
& $compiler /nologo /codepage:65001 /target:exe /main:FrameTests /r:System.Drawing.dll /r:System.Windows.Forms.dll /r:System.Core.dll ('/out:'+$exe) @sources
if($LASTEXITCODE -ne 0) {throw 'Frame tests compilation failed'}
& $exe $ShipUrl $OutputDir
if($LASTEXITCODE -ne 0) {throw 'Frame tests failed'}

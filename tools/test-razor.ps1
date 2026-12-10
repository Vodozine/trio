# Windows: the razor and the eraser in the lived cut grammar (tests/RazorTests.cs) and the
# razor field's confession. The desktop proof is desktop/razor.py.
$ErrorActionPreference='Stop'
$repo=[IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..'))
Set-Location -LiteralPath $repo
$out=Join-Path $repo 'artifacts\tmp'
New-Item -ItemType Directory -Force -Path $out | Out-Null
$compiler=Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
$sources=@(Get-ChildItem -LiteralPath (Join-Path $repo 'substrate') -Filter '*.cs' | ForEach-Object {$_.FullName})
$exe=Join-Path $out 'RazorTests.exe'
& $compiler /nologo /codepage:65001 /platform:x64 /target:exe /main:RazorTests /nowarn:649 /r:System.Drawing.dll /r:System.Windows.Forms.dll /r:System.Core.dll ('/out:'+$exe) @($sources+(Join-Path $repo 'tests\RazorTests.cs'))
if($LASTEXITCODE -ne 0) {throw 'razor tests compilation failed'}
& $exe
if($LASTEXITCODE -ne 0) {throw 'razor tests failed'}

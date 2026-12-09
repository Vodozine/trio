param([string]$OutputDir='artifacts/harbour')
$ErrorActionPreference='Stop'
$repo=[IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..'))
Set-Location -LiteralPath $repo
New-Item -ItemType Directory -Force -Path $OutputDir | Out-Null
$ships=@(@('crc32-le',@()),@('crc32-be',@('--cfg','big_out')),@('crc32-liar',@('--cfg','liar')))
$kept=@()
foreach($s in $ships) {
  $out=Join-Path $OutputDir ($s[0]+'.trioshp')
  $line=& python harbour-native/build_ship.py harbour-native/crc32/crc32.rs $out @($s[1])
  if($LASTEXITCODE -ne 0) {throw ('Ship build failed: '+$s[0])}
  Write-Host $line
  $kept+=($s[0]+' '+($line -replace '.*sha256 ',''))
}
Set-Content -Encoding ascii -Path (Join-Path $OutputDir 'kept.txt') -Value $kept
$compiler=Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
$sources=@(Get-ChildItem -LiteralPath (Join-Path $repo 'substrate') -Filter '*.cs' | ForEach-Object {$_.FullName})
$sources+=Join-Path $repo 'tests\NativeTests.cs'
$exe=Join-Path $OutputDir 'NativeTests.exe'
& $compiler /nologo /codepage:65001 /platform:x64 /target:exe /main:NativeTests /r:System.Drawing.dll /r:System.Windows.Forms.dll /r:System.Core.dll ('/out:'+$exe) @sources
if($LASTEXITCODE -ne 0) {throw 'Native tests compilation failed'}
& $exe $OutputDir
if($LASTEXITCODE -ne 0) {throw 'Native tests failed'}

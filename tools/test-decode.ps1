param([string]$OutputDir='artifacts/harbour')
# The Motion JPEG decoder ship and the Windows decode proofs. The CRC ships' kept lines
# (tools/test-native.ps1) are kept; the mjpeg line is replaced.
$ErrorActionPreference='Stop'
$repo=[IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..'))
Set-Location -LiteralPath $repo
New-Item -ItemType Directory -Force -Path $OutputDir | Out-Null
$ship=Join-Path $OutputDir 'mjpeg.trioshp'
Push-Location harbour-native
try {
  $line=& python build_ship.py mjpeg/mjpeg.rs (Join-Path $repo $ship) --scratch 65536 --stack 32768 --no-panic --direct-calls
  if($LASTEXITCODE -ne 0) {throw 'mjpeg ship build failed'}
} finally {Pop-Location}
Write-Host $line
$keptPath=Join-Path $OutputDir 'kept.txt'
$kept=@()
if(Test-Path $keptPath) {$kept=@(Get-Content $keptPath | Where-Object {$_.Trim() -ne '' -and -not $_.StartsWith('mjpeg ')})}
$kept+=('mjpeg '+($line -replace '.*sha256 ',''))
Set-Content -Encoding ascii -Path $keptPath -Value $kept

$clip='tests/native/clip/sample.avi'
$planes=Join-Path $OutputDir 'sample-planes.yuv'
& ffmpeg -v error -y -i $clip -f rawvideo -pix_fmt yuvj420p $planes
if($LASTEXITCODE -ne 0) {throw 'ffmpeg could not make the reference planes'}

$compiler=Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
$sources=@(Get-ChildItem -LiteralPath (Join-Path $repo 'substrate') -Filter '*.cs' | ForEach-Object {$_.FullName})
foreach($t in @('MjpegTests','DecodeTests','PlayTests','FilesTests')) {
  $exe=Join-Path $OutputDir ($t+'.exe')
  & $compiler /nologo /codepage:65001 /platform:x64 /target:exe /main:$t /nowarn:649 /r:System.Drawing.dll /r:System.Windows.Forms.dll /r:System.Core.dll ('/out:'+$exe) @($sources+(Join-Path $repo ('tests\'+$t+'.cs')))
  if($LASTEXITCODE -ne 0) {throw ($t+' compilation failed')}
}
& (Join-Path $OutputDir 'MjpegTests.exe') $OutputDir $clip $planes
if($LASTEXITCODE -ne 0) {throw 'Mjpeg tests failed'}
& (Join-Path $OutputDir 'DecodeTests.exe') $OutputDir .
if($LASTEXITCODE -ne 0) {throw 'Decode tests failed'}
& (Join-Path $OutputDir 'PlayTests.exe') $OutputDir .
if($LASTEXITCODE -ne 0) {throw 'Play tests failed'}
& (Join-Path $OutputDir 'FilesTests.exe') $OutputDir .
if($LASTEXITCODE -ne 0) {throw 'Files tests failed'}

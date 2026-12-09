param([string]$OutputDir='artifacts/harbour')
# The Motion JPEG and H.264 decoder ships and the Windows decode proofs. The CRC ships' kept
# lines (tools/test-native.ps1) are kept; the mjpeg and h264 lines are replaced.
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
$h264=Join-Path $OutputDir 'h264.trioshp'
Push-Location harbour-native
try {
  $line264=& python build_ship.py h264/h264.rs (Join-Path $repo $h264) --scratch 262144 --stack 32768 --no-panic --direct-calls
  if($LASTEXITCODE -ne 0) {throw 'h264 ship build failed'}
} finally {Pop-Location}
Write-Host $line264
$keptPath=Join-Path $OutputDir 'kept.txt'
$kept=@()
if(Test-Path $keptPath) {$kept=@(Get-Content $keptPath | Where-Object {$_.Trim() -ne '' -and -not $_.StartsWith('mjpeg ') -and -not $_.StartsWith('h264 ')})}
$kept+=('mjpeg '+($line -replace '.*sha256 ',''))
$kept+=('h264 '+($line264 -replace '.*sha256 ',''))
Set-Content -Encoding ascii -Path $keptPath -Value $kept

# H.264 encodings of screen.avi for the ship proof, each with ffmpeg's own decode beside it.
# screen.mp4 itself is committed (the editor field reads it); the others are made here.
$enc=Join-Path $OutputDir 'h264'
New-Item -ItemType Directory -Force -Path $enc | Out-Null
$src='tests/native/clip/screen.avi'
$base=@('-c:v','libx264','-bf','0','-pix_fmt','yuv420p','-an')
$variants=[ordered]@{
  'slices'=@('-profile:v','baseline','-g','1','-slices','3','-qp','30','-movflags','+faststart')
  'fine'=@('-profile:v','baseline','-g','1','-qp','12','-x264-params','deblock=3,-2','-movflags','+faststart')
  'coarse'=@('-profile:v','baseline','-g','1','-qp','44','-movflags','+faststart')
  'nodeblock'=@('-profile:v','baseline','-g','1','-qp','30','-x264-params','no-deblock=1','-movflags','+faststart')
  'chroma'=@('-profile:v','high','-g','1','-qp','28','-x264-params','cabac=0:8x8dct=0:chroma-qp-offset=4','-movflags','+faststart')
  'pframes'=@('-profile:v','baseline','-g','30','-movflags','+faststart')
  'cabac'=@('-profile:v','main','-g','1','-movflags','+faststart')
  'tailindex'=@('-profile:v','baseline','-g','1')
  'large'=@('-profile:v','baseline','-g','1','-vf','scale=640:360','-movflags','+faststart')
}
foreach($k in $variants.Keys) {
  $mp4=Join-Path $enc ($k+'.mp4')
  & ffmpeg -v error -y -i $src @base @($variants[$k]) $mp4
  if($LASTEXITCODE -ne 0) {throw ('ffmpeg could not make the '+$k+' encoding')}
}
foreach($k in @('screen','slices','fine','coarse','nodeblock','chroma')) {
  $mp4=if($k -eq 'screen') {'tests/native/clip/screen.mp4'} else {Join-Path $enc ($k+'.mp4')}
  & ffmpeg -v error -y -i $mp4 -f rawvideo -pix_fmt yuv420p (Join-Path $enc ($k+'.yuv'))
  if($LASTEXITCODE -ne 0) {throw ('ffmpeg could not decode the '+$k+' encoding')}
}

$clip='tests/native/clip/sample.avi'
$planes=Join-Path $OutputDir 'sample-planes.yuv'
& ffmpeg -v error -y -i $clip -f rawvideo -pix_fmt yuvj420p $planes
if($LASTEXITCODE -ne 0) {throw 'ffmpeg could not make the reference planes'}

$compiler=Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
$sources=@(Get-ChildItem -LiteralPath (Join-Path $repo 'substrate') -Filter '*.cs' | ForEach-Object {$_.FullName})
foreach($t in @('MjpegTests','DecodeTests','PlayTests','FilesTests','H264Tests','H264FieldTests')) {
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
& (Join-Path $OutputDir 'H264Tests.exe') $OutputDir .
if($LASTEXITCODE -ne 0) {throw 'H264 tests failed'}
& (Join-Path $OutputDir 'H264FieldTests.exe') $OutputDir .
if($LASTEXITCODE -ne 0) {throw 'H264 field tests failed'}

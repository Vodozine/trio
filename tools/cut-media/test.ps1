param([string]$OutputDirectory = 'artifacts/cut-media')
$ErrorActionPreference='Stop'
Push-Location (Join-Path $PSScriptRoot '../..')
try {
 New-Item -ItemType Directory -Force $OutputDirectory | Out-Null
 $exe=Join-Path $OutputDirectory 'MediaSmoke.exe'
 & "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319\csc.exe" /nologo /target:exe "/out:$exe" /r:System.Drawing.dll substrate\CutMedia.cs substrate\CutModel.cs tools\cut-media\MediaSmoke.cs
 if($LASTEXITCODE -ne 0){throw 'Compile failed'}
 & $exe
 if($LASTEXITCODE -ne 0){throw 'Media smoke failed'}
 $playback=Get-ChildItem -LiteralPath 'artifacts/cut-media' -Directory -Filter 'playback-*' | Sort-Object LastWriteTime -Descending | Select-Object -First 1
 & python tools/cut-media/verify-playback.py $playback.FullName
 if($LASTEXITCODE -ne 0){throw 'Prepared playback oracle failed'}
 foreach($mode in @('composite','rational','trim')) {
   & python tests/cut/verify_export.py "artifacts/cut-media/$mode.mp4" --mode $mode --json "artifacts/cut-media/$mode.json"
   if($LASTEXITCODE -ne 0){throw "Decoded gate failed: $mode"}
 }
} finally { Pop-Location }

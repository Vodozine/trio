$ErrorActionPreference='Stop'
$repo=[IO.Path]::GetFullPath((Join-Path $PSScriptRoot '../..'))
$out=Join-Path $repo ('artifacts/cut-host/' + [DateTime]::UtcNow.ToString('yyyyMMdd-HHmmss'))
New-Item -ItemType Directory -Force $out | Out-Null
$compiler=Join-Path $env:WINDIR 'Microsoft.NET/Framework64/v4.0.30319/csc.exe'
$sources=@(Get-ChildItem -LiteralPath (Join-Path $repo 'substrate') -Filter '*.cs' | ForEach-Object { $_.FullName })
$snapshot=@(Get-FileHash -LiteralPath $sources -Algorithm SHA256 | Select-Object Path,Hash)
$snapshot | ConvertTo-Json | Set-Content -Encoding UTF8 (Join-Path $out 'source-hashes.json')
Push-Location $repo
Start-Transcript -Path (Join-Path $out 'commands.log') | Out-Null
try {
 foreach($entry in @(@('CutHostSmoke','tools/cut-media/HostSmoke.cs'),@('MatterTests','tests/MatterTests.cs'),@('SpeciesTests','tests/SpeciesTests.cs'))) {
  $exe=Join-Path $out ($entry[0]+'.exe')
  & $compiler /nologo /codepage:65001 /target:exe ('/main:'+$entry[0]) ('/out:'+$exe) @sources (Join-Path $repo $entry[1])
  if($LASTEXITCODE -ne 0){throw ('Compile failed: '+$entry[0])}
  & $exe $repo
  if($LASTEXITCODE -ne 0){throw ('Test failed: '+$entry[0])}
 }
 foreach($source in $snapshot){if((Get-FileHash -LiteralPath $source.Path).Hash -ne $source.Hash){throw ('Sources changed during host regressions: '+$source.Path)}}
 Write-Output 'PASS host, Matter and Species regressions'
} finally { Stop-Transcript | Out-Null; Pop-Location }

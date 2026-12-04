$ErrorActionPreference='Stop'
$repo=[IO.Path]::GetFullPath((Join-Path $PSScriptRoot '../..'))
$out=Join-Path $repo ('artifacts/cut-package/audit-'+[DateTime]::UtcNow.ToString('yyyyMMdd-HHmmss'))
New-Item -ItemType Directory -Force $out | Out-Null
$package=Join-Path $repo 'dist/cut'
$shell=(Get-Process -Id $PID).Path
Push-Location $env:TEMP
Start-Transcript -Path (Join-Path $out 'commands.log') | Out-Null
try {
 $payloads=@()
 for($round=1;$round -le 2;$round++) {
  & $shell -NoProfile -ExecutionPolicy Bypass -File (Join-Path $repo 'tools/package-cut.ps1')
  if($LASTEXITCODE -ne 0){throw "Package build $round failed"}
  $info=Get-Content -LiteralPath (Join-Path $package 'package-info.json') -Raw | ConvertFrom-Json
  foreach($source in $info.sources){if((Get-FileHash -LiteralPath (Join-Path $repo $source.file)).Hash -ne $source.sha256){throw "Source mismatch: $($source.file)"}}
  $rootHash=(Get-FileHash -LiteralPath (Join-Path $repo 'Trio.exe')).Hash
  $packHash=(Get-FileHash -LiteralPath (Join-Path $package 'Trio.exe')).Hash
  if($rootHash -ne $packHash -or $packHash -ne $info.executableSha256){throw 'Root/package executable mismatch'}
  $manifest=Get-Content -LiteralPath (Join-Path $package 'manifest.json') -Raw | ConvertFrom-Json
  foreach($file in $manifest){if((Get-FileHash -LiteralPath (Join-Path $package $file.file)).Hash -ne $file.sha256){throw "Manifest mismatch: $($file.file)"}}
  if((Test-Path -LiteralPath (Join-Path $package 'store')) -or (Test-Path -LiteralPath (Join-Path $package '.vodo'))){throw 'Unexpected personal/scratch folder'}
  if(Get-ChildItem -LiteralPath (Join-Path $package 'tools/cut-media') -Filter '*.exe'){throw 'Unexpected redistributed backend'}
  $stable=@($manifest | Where-Object {$_.file -notin @('Trio.exe','package-info.json')} | Sort-Object file | ForEach-Object {$_.file+' '+$_.sha256})
  $payloads+=,($stable -join "`n")
  Write-Output "PASS round $round`: source/root/package hashes; $($manifest.Count) manifest entries; no private store/backend binaries"
  Write-Output "Executable SHA256 $packHash"
 }
 if($payloads[0] -ne $payloads[1]){throw 'Stable package payload changed between builds'}
 Write-Output 'PASS two builds from unrelated cwd reproduce identical fields/docs/fixtures/scripts; PE and timestamp metadata excluded intentionally'
 & $shell -NoProfile -ExecutionPolicy Bypass -File (Join-Path $package 'check-backend.ps1')
 if($LASTEXITCODE -ne 0){throw 'Packaged backend checker failed'}
} finally { Stop-Transcript | Out-Null; Pop-Location }

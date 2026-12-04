param([string]$CoreEvidence, [string]$UiEvidence)
$ErrorActionPreference='Stop'
$repo=[IO.Path]::GetFullPath((Join-Path $PSScriptRoot '../..'))
$package=Join-Path $repo 'dist/cut'
$info=Get-Content -LiteralPath (Join-Path $package 'package-info.json') -Raw | ConvertFrom-Json
$manifest=Get-Content -LiteralPath (Join-Path $package 'manifest.json') -Raw | ConvertFrom-Json
foreach($source in $info.sources) {
 if((Get-FileHash -LiteralPath (Join-Path $repo $source.file)).Hash -ne $source.sha256){throw "Source changed since build: $($source.file)"}
}
$rootHash=(Get-FileHash -LiteralPath (Join-Path $repo 'Trio.exe')).Hash
if($rootHash -ne $info.executableSha256 -or (Get-FileHash -LiteralPath (Join-Path $package 'Trio.exe')).Hash -ne $rootHash){throw 'Source build/root/package executable chain mismatch'}
$seen=@{}
foreach($entry in $manifest) {
 $target=[IO.Path]::GetFullPath((Join-Path $package $entry.file))
 if(-not $target.StartsWith($package+[IO.Path]::DirectorySeparatorChar,[StringComparison]::OrdinalIgnoreCase)){throw "Unsafe manifest path: $($entry.file)"}
 if($seen.ContainsKey($target)){throw "Duplicate manifest path: $($entry.file)"}
 $seen[$target]=$true
 if((Get-FileHash -LiteralPath $target).Hash -ne $entry.sha256){throw "Package bytes changed: $($entry.file)"}
}
foreach($file in Get-ChildItem -LiteralPath $package -Recurse -File) {
 if($file.FullName -ne (Join-Path $package 'manifest.json') -and -not $seen.ContainsKey($file.FullName)){throw "Unmanifested package file: $($file.FullName)"}
}
foreach($doc in Get-ChildItem -LiteralPath (Join-Path $repo 'docs') -File | Where-Object {$_.Name -like 'CUT-*.md' -or $_.Name -like 'cut-preview.*'}) {
 if((Get-FileHash -LiteralPath $doc.FullName).Hash -ne (Get-FileHash -LiteralPath (Join-Path $package ('docs/'+$doc.Name))).Hash){throw "Stale packaged document: $($doc.Name)"}
}
foreach($evidence in @($CoreEvidence,$UiEvidence)) {
 if(-not $evidence){continue}
 $directory=if([IO.Path]::IsPathRooted($evidence)){$evidence}else{Join-Path $repo $evidence}
 $hashes=Get-Content -LiteralPath (Join-Path $directory 'source-hashes.json') -Raw | ConvertFrom-Json
 foreach($item in $hashes){if((Get-FileHash -LiteralPath $item.Path).Hash -ne $item.Hash){throw "Evidence is stale: $($item.Path) in $evidence"}}
 Write-Output "PASS evidence source hashes: $evidence (test outcomes must be reviewed separately)"
}
Write-Output "PASS source/root/package executable chain: $rootHash"
Write-Output "PASS complete manifest $($manifest.Count) entries and current documentation copies"

$ErrorActionPreference='Stop'
$repo=[IO.Path]::GetFullPath((Join-Path $PSScriptRoot '../..'))
$out=Join-Path $repo ('artifacts/cut-dependencies/'+[DateTime]::UtcNow.ToString('yyyyMMdd-HHmmss'))
$app=Join-Path $out 'app'
$bin=Join-Path $out 'path-only-bin'
$local=Join-Path $app 'tools/cut-media'
$unrelated=Join-Path $out 'unrelated-cwd'
foreach($folder in @($app,$bin,$local,$unrelated)){New-Item -ItemType Directory -Force $folder | Out-Null}
$shell=(Get-Process -Id $PID).Path
$compiler=Join-Path $env:WINDIR 'Microsoft.NET/Framework64/v4.0.30319/csc.exe'
$fixture=Join-Path $repo 'tests/cut/fixtures/a.mp4'
$originalPath=$env:PATH
$borrowed=@()
$backends=@{}
foreach($name in @('ffmpeg','ffprobe')) {
 $source=(Get-Command ($name+'.exe') -CommandType Application).Source
 $item=Get-Item -LiteralPath $source
 while($item.LinkType -eq 'SymbolicLink'){$item=Get-Item -LiteralPath $item.Target[0]}
 $backends[$name]=$item.FullName
}
Copy-Item -LiteralPath (Join-Path $repo 'Trio.exe') -Destination $app
$exe=Join-Path $app 'CutDependencySmoke.exe'
& $compiler /nologo /target:exe ("/out:$exe") ("/r:$app\Trio.exe") /r:System.Drawing.dll (Join-Path $PSScriptRoot 'DependencySmoke.cs')
if($LASTEXITCODE -ne 0){throw 'Dependency harness compile failed; build Trio.exe first'}
function Borrow([string]$Name,[string]$Folder) {
 $link=Join-Path $Folder ($Name+'.exe')
 New-Item -ItemType HardLink -Path $link -Target $backends[$Name] | Out-Null
 $script:borrowed += $link
}
function Engine([string]$Expected){ & $exe $fixture $Expected; if($LASTEXITCODE -ne 0){throw "Engine dependency case failed: $Expected"} }
function Checker([int]$Expected) {
 & $shell -NoProfile -ExecutionPolicy Bypass -File (Join-Path $PSScriptRoot 'check-backend.ps1') -ApplicationDirectory $app
 if($LASTEXITCODE -ne $Expected){throw "Checker exit expected $Expected got $LASTEXITCODE"}
}
Start-Transcript -Path (Join-Path $out 'commands.log') | Out-Null
Push-Location $unrelated
try {
 $env:PATH=$unrelated
 Write-Output 'CASE no backend, isolated PATH and unrelated cwd'
 Engine 'ffprobe'; Checker 1
 foreach($name in @('ffmpeg','ffprobe')){Borrow $name $bin}
 $env:PATH=$bin
 Write-Output 'CASE PATH-only backend, unrelated cwd'
 Engine 'success'; Checker 0
 $env:PATH=$unrelated
 Borrow 'ffprobe' $local
 Write-Output 'CASE local ffprobe only, ffmpeg absent'
 Engine 'ffmpeg'; Checker 1
 Borrow 'ffmpeg' $local
 Write-Output 'CASE app-local backend with isolated PATH'
 Engine 'success'; Checker 0
 # A broken PATH candidate must not override the explicit app-local backend.
 Set-Content -LiteralPath (Join-Path $unrelated 'ffmpeg.exe') -Value 'not an executable'
 Set-Content -LiteralPath (Join-Path $unrelated 'ffprobe.exe') -Value 'not an executable'
 Write-Output 'CASE app-local backend takes precedence over broken PATH candidates'
 Engine 'success'; Checker 0
 Write-Output 'PASS five actual-assembly dependency cases; no system PATH or installation changed'
} finally {
 $env:PATH=$originalPath
 Pop-Location
 # Remove only the links created by this test, never the installed target files.
 foreach($link in $borrowed){if(Test-Path -LiteralPath $link){Remove-Item -LiteralPath $link -Force}}
 Stop-Transcript | Out-Null
}

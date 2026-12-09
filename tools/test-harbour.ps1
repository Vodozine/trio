# Windows: Mother-held environments and values; [harbour.name] ships drive the native grant.
$ErrorActionPreference='Stop'
$repo=[IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..'))
Set-Location -LiteralPath $repo
& (Join-Path $PSScriptRoot 'test-native.ps1') | Select-Object -Last 1
if($LASTEXITCODE -ne 0) {throw 'native slice failed'}
$ships=Join-Path $repo 'artifacts\harbour'
$compiler=Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
$sources=@(Get-ChildItem -LiteralPath (Join-Path $repo 'substrate') -Filter '*.cs' | ForEach-Object {$_.FullName})
$exe=Join-Path $ships 'HarbourTests.exe'
& $compiler /nologo /codepage:65001 /platform:x64 /target:exe /main:HarbourTests /r:System.Drawing.dll /r:System.Windows.Forms.dll /r:System.Core.dll ('/out:'+$exe) @($sources+(Join-Path $repo 'tests\HarbourTests.cs')) | Where-Object {$_ -notmatch 'CS0649'}
if($LASTEXITCODE -ne 0) {throw 'harbour tests compilation failed'}
& $exe $ships
if($LASTEXITCODE -ne 0) {throw 'harbour tests failed'}
$vexe=Join-Path $ships 'BindingsTests.exe'
& $compiler /nologo /codepage:65001 /platform:x64 /target:exe /main:BindingsTests /r:System.Drawing.dll /r:System.Windows.Forms.dll /r:System.Core.dll ('/out:'+$vexe) @($sources+(Join-Path $repo 'tests\BindingsTests.cs')) | Where-Object {$_ -notmatch 'CS0649'}
if($LASTEXITCODE -ne 0) {throw 'values tests compilation failed'}
& $vexe
if($LASTEXITCODE -ne 0) {throw 'values tests failed'}

# End to end with the real command line, in a scratch Trio beside its own scratch store.
$cli=Join-Path $ships 'cli'
if(Test-Path $cli) {Remove-Item -Recurse -Force $cli}
New-Item -ItemType Directory -Force -Path (Join-Path $cli 'store\harbour') | Out-Null
Copy-Item (Join-Path $ships 'crc32-le.trioshp') (Join-Path $cli 'store\harbour')
Get-Content (Join-Path $ships 'kept.txt') | Where-Object {$_ -like 'crc32-le *'} | Set-Content -Encoding ascii (Join-Path $cli 'store\harbour\keep.ships')
$trio=Join-Path $cli 'Trio.exe'
& $compiler /nologo /codepage:65001 /platform:x64 /target:exe /r:System.Drawing.dll /r:System.Windows.Forms.dll ('/out:'+$trio) @sources | Where-Object {$_ -notmatch 'CS0649'}
if($LASTEXITCODE -ne 0) {throw 'scratch Trio compilation failed'}
$hash=(Get-FileHash $trio -Algorithm SHA256).Hash
$child=Join-Path $repo 'tests\native\checksum.trio'
$steps=@(
  @('--check',$child,2,'Mother holds no [crc-room]'),
  @('--define',(Join-Path $repo 'tests\native\mother-room-4096.trio'),0,'generation 1'),
  @('--check',$child,0,'[checksum] = 2639f4cb in 4096 bytes'),
  @('--define',(Join-Path $repo 'tests\native\mother-room-8.trio'),0,'generation 2'),
  @('--check',$child,2,'insufficient scratch grant'),
  @('--define',(Join-Path $repo 'tests\native\mother-with-display.trio'),2,'previous definitions kept (generation 2)')
)
$n=0
foreach($s in $steps) {
  $out=(& $trio $s[0] $s[1]) -join "`n"
  $ok=($LASTEXITCODE -eq $s[2]) -and $out.Contains($s[3])
  if(-not $ok) {Write-Host $out; throw ('FAIL cli '+$s[0]+' expected exit '+$s[2]+' and "'+$s[3]+'"')}
  $n++;Write-Host ('PASS cli '+$s[0]+' '+(Split-Path $s[1] -Leaf)+' -> exit '+$LASTEXITCODE+', "'+$s[3]+'"')
}
if((Get-FileHash $trio -Algorithm SHA256).Hash -ne $hash) {throw 'Trio changed during the run'}
Write-Host ('PASS cli: same Trio.exe throughout (sha256 '+$hash.Substring(0,12)+'...), only Mother''s definitions changed')
Write-Host ('Harbour CLI proof: '+($n+1)+' checks passed.')

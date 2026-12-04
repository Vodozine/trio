$ErrorActionPreference = 'Stop'
$repo = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..'))
$dist = Join-Path $repo 'dist'
$target = [IO.Path]::GetFullPath((Join-Path $dist 'cut'))
$stage = [IO.Path]::GetFullPath((Join-Path $dist ('.cut-stage-' + [Guid]::NewGuid().ToString('N'))))
function Remove-Generated([string]$Path) {
    $resolved = [IO.Path]::GetFullPath($Path)
    $prefix = [IO.Path]::GetFullPath($dist) + [IO.Path]::DirectorySeparatorChar
    if (-not $resolved.StartsWith($prefix, [StringComparison]::OrdinalIgnoreCase)) { throw "Refusing cleanup outside dist: $resolved" }
    if ($resolved -eq $target -and -not (Test-Path -LiteralPath (Join-Path $resolved 'package-info.json'))) { throw 'Existing dist/cut lacks the generated-package marker; move it before packaging.' }
    if (Test-Path -LiteralPath $resolved) { Remove-Item -LiteralPath $resolved -Recurse -Force }
}
Push-Location $repo
try {
    $beforeBuild = @(Get-ChildItem -LiteralPath (Join-Path $repo 'substrate') -Filter '*.cs' | Get-FileHash -Algorithm SHA256 | Select-Object Path,Hash | ConvertTo-Json -Compress)
    & $env:ComSpec /d /c "`"$repo\build.cmd`" --no-icon"
    if ($LASTEXITCODE -ne 0) { throw 'Build failed; existing package is untouched.' }
    $afterBuild = @(Get-ChildItem -LiteralPath (Join-Path $repo 'substrate') -Filter '*.cs' | Get-FileHash -Algorithm SHA256 | Select-Object Path,Hash | ConvertTo-Json -Compress)
    if (($beforeBuild -join '') -ne ($afterBuild -join '')) { throw 'Sources changed during compilation. Re-run packaging once edits settle.' }
    if (-not (Test-Path -LiteralPath (Join-Path $repo 'Trio.exe'))) { throw 'Trio.exe missing. Run build.cmd.' }
    $fixtures = @('a.mp4','b.mp4','dialogue.wav','music.wav')
    foreach ($name in $fixtures) {
        if (-not (Test-Path -LiteralPath (Join-Path $repo ('tests/cut/fixtures/' + $name)))) { throw "Missing fixture $name. Run python tests/cut/generate_fixtures.py." }
    }
    $checkDir=Join-Path $repo 'artifacts/cut-package'
    New-Item -ItemType Directory -Force $checkDir | Out-Null
    $checkExe=Join-Path $checkDir 'CutPackageCheck.exe'
    $compiler=Join-Path $env:WINDIR 'Microsoft.NET/Framework64/v4.0.30319/csc.exe'
    $compileSources=@(Get-ChildItem -LiteralPath (Join-Path $repo 'substrate') -Filter '*.cs' | ForEach-Object { $_.FullName })
    & $compiler /nologo /codepage:65001 /target:exe /main:CutPackageCheck ("/out:$checkExe") @compileSources (Join-Path $repo 'tools/cut-media/PackageCheck.cs')
    if($LASTEXITCODE -ne 0){throw 'Package preflight compile failed'}
    & $checkExe $repo
    if($LASTEXITCODE -ne 0){throw 'Package media paths/source ranges failed. Existing package not replaced.'}
    foreach ($folder in @('fields','docs','tests/cut/fixtures','tools/cut-media')) { New-Item -ItemType Directory -Force (Join-Path $stage $folder) | Out-Null }
    Copy-Item -LiteralPath (Join-Path $repo 'Trio.exe') -Destination $stage
    Get-ChildItem -LiteralPath (Join-Path $repo 'fields') -Filter '*.trio' | Copy-Item -Destination (Join-Path $stage 'fields')
    Get-ChildItem -LiteralPath (Join-Path $repo 'docs') -Filter 'CUT-*.md' | Copy-Item -Destination (Join-Path $stage 'docs')
    Get-ChildItem -LiteralPath (Join-Path $repo 'docs') -Filter 'cut-preview.*' | Copy-Item -Destination (Join-Path $stage 'docs')
    foreach ($name in $fixtures) { Copy-Item -LiteralPath (Join-Path $repo ('tests/cut/fixtures/' + $name)) -Destination (Join-Path $stage 'tests/cut/fixtures') }
    foreach ($name in @('generate_fixtures.py','verify_export.py')) { Copy-Item -LiteralPath (Join-Path $repo ('tests/cut/' + $name)) -Destination (Join-Path $stage 'tests/cut') }
    @'
@echo off
"%~dp0Trio.exe" "%~dp0fields\cut-layers.trio"
'@ | Set-Content -Encoding ASCII (Join-Path $stage 'launch-cut.cmd')
    Copy-Item -LiteralPath (Join-Path $repo 'tools/cut-media/check-backend.ps1') -Destination (Join-Path $stage 'check-backend.ps1')
    @'
cut - local Windows runtime package

Run launch-cut.cmd. Or: Trio.exe fields\cut-first.trio
Windows .NET Framework 4.x and matching FFmpeg/ffprobe are required.
Tested backend: FFmpeg 8.1.2 full build with libx264 and AAC.
Run: powershell -NoProfile -ExecutionPolicy Bypass -File check-backend.ps1

This package deliberately does NOT redistribute FFmpeg or ffprobe binaries.
Install your licensed build on PATH, or supply matching executables under
tools\cut-media. See docs\CUT-MEDIA.md for discovery, license and support bounds.
The four fixture assets are generated synthetic media, not personal files.
No personal store was copied. Existing species remain in Trio.exe; their fields
are included, but any personal content they used is intentionally absent.

Read docs\CUT-STATUS.md first for current results and remaining gates, then
docs\CUT-RUN.md for detailed build/run evidence. A runnable
package is not a claim that the complete desktop interaction gate has passed.
'@ | Set-Content -Encoding UTF8 (Join-Path $stage 'README.txt')
    $backends = @()
    foreach ($name in @('ffmpeg','ffprobe')) {
        $command = Get-Command $name -ErrorAction SilentlyContinue
        if ($command) { $lines = & $command.Source -version; $backends += @{ name=$name; version=$lines[0] } }
        else { $backends += @{ name=$name; version='not found; user prerequisite' } }
    }
    $sources = @(Get-ChildItem -LiteralPath (Join-Path $repo 'substrate') -Filter '*.cs' | ForEach-Object { @{ file=('substrate/' + $_.Name); sha256=(Get-FileHash -LiteralPath $_.FullName -Algorithm SHA256).Hash } })
    $atPublish = @(Get-ChildItem -LiteralPath (Join-Path $repo 'substrate') -Filter '*.cs' | Get-FileHash -Algorithm SHA256 | Select-Object Path,Hash | ConvertTo-Json -Compress)
    if (($afterBuild -join '') -ne ($atPublish -join '')) { throw 'Sources changed during package verification; staged package discarded. Re-run once edits settle.' }
    $info = @{ format=1; builtUtc=[DateTime]::UtcNow.ToString('o'); backendBinariesIncluded=$false; personalStoreIncluded=$false; sources=$sources; discoveredBackend=$backends; executableSha256=(Get-FileHash -LiteralPath (Join-Path $stage 'Trio.exe') -Algorithm SHA256).Hash }
    $info | ConvertTo-Json -Depth 6 | Set-Content -Encoding UTF8 (Join-Path $stage 'package-info.json')
    $manifest = @(Get-ChildItem -LiteralPath $stage -Recurse -File | ForEach-Object { @{ file=$_.FullName.Substring($stage.Length+1).Replace('\','/'); sha256=(Get-FileHash -LiteralPath $_.FullName -Algorithm SHA256).Hash } })
    $manifest | ConvertTo-Json -Depth 4 | Set-Content -Encoding UTF8 (Join-Path $stage 'manifest.json')
    if (Test-Path -LiteralPath $target) { Remove-Generated $target }
    Move-Item -LiteralPath $stage -Destination $target
    Write-Output "PACKAGED $target"
    Write-Output ('Executable SHA256 ' + $info.executableSha256)
    Write-Output 'No FFmpeg binaries or personal store copied. Backend prerequisites remain external.'
} finally {
    if (Test-Path -LiteralPath $stage) { Remove-Generated $stage }
    Pop-Location
}

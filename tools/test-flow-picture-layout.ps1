$ErrorActionPreference = 'Stop'
$repo = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..'))
$outDir = Join-Path $repo 'artifacts\browser\flow'
New-Item -ItemType Directory -Force -Path $outDir | Out-Null

$compiler = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
if (-not (Test-Path -LiteralPath $compiler)) {
    throw "Missing .NET Framework 4 compiler: $compiler"
}

$flow = Join-Path $repo 'substrate\FlowSurface.cs'
$picture = Join-Path $repo 'substrate\FlowPicture.cs'
$layoutTests = Join-Path $repo 'tests\FlowPictureLayoutTests.cs'
$oldTests = Join-Path $repo 'tests\FlowSurfaceTests.cs'

if (-not (Test-Path -LiteralPath $picture)) {
    Write-Host 'WAITING on substrate\FlowPicture.cs'
    exit 2
}

$layoutExe = Join-Path $outDir 'FlowPictureLayoutTests.exe'
& $compiler /nologo /codepage:65001 /target:exe /main:FlowPictureLayoutTests /r:System.Drawing.dll /r:System.Windows.Forms.dll ('/out:' + $layoutExe) $flow $picture $layoutTests
if ($LASTEXITCODE -ne 0) {
    throw "FlowPictureLayoutTests compilation failed (exit $LASTEXITCODE)"
}
& $layoutExe
if ($LASTEXITCODE -ne 0) {
    throw "FlowPictureLayoutTests failed (exit $LASTEXITCODE)"
}

# Existing 23 checks must still pass once FlowSurface calls FlowPicture.
$oldExe = Join-Path $outDir 'FlowSurfaceTests.exe'
& $compiler /nologo /codepage:65001 /target:exe /main:FlowSurfaceTests /r:System.Drawing.dll /r:System.Windows.Forms.dll ('/out:' + $oldExe) $flow $picture $oldTests
if ($LASTEXITCODE -ne 0) {
    throw "FlowSurfaceTests compilation failed (exit $LASTEXITCODE)"
}
& $oldExe
if ($LASTEXITCODE -ne 0) {
    throw "FlowSurfaceTests failed (exit $LASTEXITCODE)"
}

Write-Host 'TEST_FLOW_PICTURE_LAYOUT_EXIT:0'

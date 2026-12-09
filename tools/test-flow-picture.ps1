# Compiles and runs FlowPictureTests. Exit 0 only when every check passes.
$ErrorActionPreference = "Stop"
$root = "C:\Users\canna\Documents\trio-browser"
$csc = Join-Path $env:WINDIR "Microsoft.NET\Framework64\v4.0.30319\csc.exe"
$outDir = Join-Path $root "artifacts\browser\picture"
$out = Join-Path $outDir "FlowPictureTests.exe"

if (-not (Test-Path $csc)) {
    Write-Host "MISSING csc: $csc"
    exit 1
}

New-Item -ItemType Directory -Force -Path $outDir | Out-Null

$sources = @(
    (Join-Path $root "substrate\FlowPicture.cs"),
    (Join-Path $root "substrate\FlowSurface.cs"),
    (Join-Path $root "tests\FlowPictureTests.cs")
)
foreach ($s in $sources) {
    if (-not (Test-Path $s)) {
        Write-Host "MISSING $s"
        exit 1
    }
}

& $csc /nologo /codepage:65001 /warn:4 /main:Trio.FlowPictureTests `
    /reference:System.Drawing.dll `
    /reference:System.Windows.Forms.dll `
    /out:$out `
    $sources
if ($LASTEXITCODE -ne 0) {
    Write-Host "COMPILE_FAIL $LASTEXITCODE"
    exit $LASTEXITCODE
}

& $out
$code = $LASTEXITCODE
if ($code -ne 0) {
    Write-Host "TEST_FLOW_PICTURE_EXIT:$code"
    exit $code
}
Write-Host "TEST_FLOW_PICTURE_EXIT:0"
exit 0

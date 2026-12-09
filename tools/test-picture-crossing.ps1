$ErrorActionPreference = 'Stop'
$repo = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..'))
$out = Join-Path $repo 'artifacts\browser\picture'
New-Item -ItemType Directory -Force $out | Out-Null
$compiler = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
if (-not (Test-Path -LiteralPath $compiler)) {
    throw "Missing .NET Framework 4 compiler: $compiler"
}
$exe = Join-Path $out 'PictureCrossingTests.exe'
$borderCs = Join-Path $repo 'substrate\Border.cs'
$crossingCs = Join-Path $repo 'substrate\PictureCrossing.cs'
$testsCs = Join-Path $repo 'tests\PictureCrossingTests.cs'

Push-Location $repo
try {
    & $compiler /nologo /codepage:65001 /target:exe /main:PictureCrossingTests ('/out:' + $exe) $borderCs $crossingCs $testsCs
    if ($LASTEXITCODE -ne 0) {
        throw "PictureCrossing test compilation failed (exit $LASTEXITCODE)"
    }
    & $exe
    $testExit = $LASTEXITCODE
    if ($testExit -ne 0) {
        throw "PictureCrossing tests failed (exit $testExit)"
    }
} finally {
    Pop-Location
}

$ErrorActionPreference = 'Stop'
$repo = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..'))
$out = Join-Path $repo 'artifacts\browser\border'
New-Item -ItemType Directory -Force $out | Out-Null
$compiler = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
if (-not (Test-Path -LiteralPath $compiler)) {
    throw "Missing .NET Framework 4 compiler: $compiler"
}
$exe = Join-Path $out 'BorderTests.exe'
$borderCs = Join-Path $repo 'substrate\Border.cs'
$testsCs = Join-Path $repo 'tests\BorderTests.cs'

Push-Location $repo
try {
    & $compiler /nologo /codepage:65001 /target:exe /main:BorderTests ('/out:' + $exe) $borderCs $testsCs
    if ($LASTEXITCODE -ne 0) {
        throw "Border test compilation failed (exit $LASTEXITCODE)"
    }
    & $exe
    $testExit = $LASTEXITCODE
    if ($testExit -ne 0) {
        throw "Border tests failed (exit $testExit)"
    }
} finally {
    Pop-Location
}

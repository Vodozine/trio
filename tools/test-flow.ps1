$ErrorActionPreference = 'Stop'
$repo = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..'))
$outDir = Join-Path $repo 'artifacts/browser/flow'
New-Item -ItemType Directory -Force $outDir | Out-Null

$compiler = Join-Path $env:WINDIR 'Microsoft.NET/Framework64/v4.0.30319/csc.exe'
if (-not (Test-Path -LiteralPath $compiler)) {
    throw "Missing .NET Framework 4 compiler: $compiler"
}

$exe = Join-Path $outDir 'FlowSurfaceTests.exe'
$flowSrc = Join-Path $repo 'substrate/FlowSurface.cs'
$pictureSrc = Join-Path $repo 'substrate/FlowPicture.cs'
$testSrc = Join-Path $repo 'tests/FlowSurfaceTests.cs'

Push-Location $repo
try {
    & $compiler /nologo /codepage:65001 /target:exe /main:FlowSurfaceTests /r:System.Drawing.dll /r:System.Windows.Forms.dll ('/out:' + $exe) $flowSrc $pictureSrc $testSrc
    if ($LASTEXITCODE -ne 0) {
        throw "FlowSurfaceTests compilation failed (exit $LASTEXITCODE)"
    }

    & $exe
    $runExit = $LASTEXITCODE
    if ($runExit -ne 0) {
        throw "FlowSurfaceTests failed (exit $runExit)"
    }
}
finally {
    Pop-Location
}

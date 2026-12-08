$ErrorActionPreference = 'Stop'
$repo = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..'))
$out = Join-Path $repo 'artifacts\browser\layout'
New-Item -ItemType Directory -Force -Path $out | Out-Null
$compiler = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
if (-not (Test-Path $compiler)) {
    throw "Missing C# compiler: $compiler"
}

$needed = @(
    'substrate\Border.cs',
    'substrate\PictureCrossing.cs',
    'substrate\FlowPicture.cs',
    'substrate\FlowSurface.cs',
    'substrate\Browser.cs',
    'substrate\Species.cs',
    'substrate\Matter.cs',
    'substrate\Picture.cs',
    'substrate\Games.cs',
                'substrate\Substrate.cs',
    'tests\BrowserLayoutTests.cs'
)
$missing = @()
foreach ($rel in $needed) {
    if (-not (Test-Path (Join-Path $repo $rel))) { $missing += $rel }
}
if ($missing.Count -gt 0) {
    Write-Host ('WAITING on: ' + ($missing -join ', '))
    exit 2
}

$sources = @(Get-ChildItem -LiteralPath (Join-Path $repo 'substrate') -Filter '*.cs' | ForEach-Object { $_.FullName })
$sources += (Join-Path $repo 'tests\BrowserLayoutTests.cs')
$exe = Join-Path $out 'BrowserLayoutTests.exe'
& $compiler /nologo /codepage:65001 /target:exe /main:BrowserLayoutTests /r:System.Drawing.dll /r:System.Windows.Forms.dll ('/out:' + $exe) @sources
if ($LASTEXITCODE -ne 0) { throw 'BrowserLayoutTests compilation failed' }
& $exe
if ($LASTEXITCODE -ne 0) { throw 'BrowserLayoutTests failed' }
Write-Host 'TEST_BROWSER_LAYOUT_EXIT:0'
$ErrorActionPreference = 'Stop'
$repo = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..'))
$out = Join-Path $repo 'artifacts/browser/e2e'
New-Item -ItemType Directory -Force $out | Out-Null
$compiler = Join-Path $env:WINDIR 'Microsoft.NET/Framework64/v4.0.30319/csc.exe'
if (-not (Test-Path $compiler)) {
    throw "Missing C# compiler: $compiler"
}

Push-Location $repo
try {
    Write-Host '=== 1. Build trio-browser\Trio.exe via build.cmd ==='
    & cmd.exe /c build.cmd
    if ($LASTEXITCODE -ne 0) { throw 'build.cmd failed' }

    Write-Host '=== 2. Verify Trio.exe --check fields\browser.trio ==='
    $checkOut = & (Join-Path $repo 'Trio.exe') --check (Join-Path $repo 'fields/browser.trio') 2>&1 | Out-String
    $checkCode = $LASTEXITCODE
    Write-Host $checkOut.Trim()
    if ($checkCode -ne 0) { throw "Trio.exe --check fields\browser.trio exited with $checkCode" }
    if ($checkOut -notmatch '6 of 6 intentions held') { throw 'Missing "6 of 6 intentions held" in --check output' }
    if ($checkOut -notmatch 'the remote') { throw 'Missing outside "the remote" in --check output' }

    Write-Host '=== 3. Verify Trio.exe --nouns includes browser ==='
    $nounsOut = & (Join-Path $repo 'Trio.exe') --nouns 2>&1 | Out-String
    if ($LASTEXITCODE -ne 0) { throw "Trio.exe --nouns exited with $LASTEXITCODE" }
    if ($nounsOut -notmatch 'browser') { throw 'Missing browser nouns in --nouns output' }
    Write-Host ($nounsOut.Trim().Split("`n") | Where-Object { $_ -match '^browser' })

    Write-Host '=== 4. Compile & run BrowserTests ==='
    $sources = @(Get-ChildItem -LiteralPath (Join-Path $repo 'substrate') -Filter '*.cs' | ForEach-Object { $_.FullName })
    $browserExe = Join-Path $out 'BrowserTests.exe'
    & $compiler /nologo /codepage:65001 /target:exe /main:BrowserTests /r:System.Drawing.dll /r:System.Windows.Forms.dll ('/out:' + $browserExe) @sources (Join-Path $repo 'tests/BrowserTests.cs')
    if ($LASTEXITCODE -ne 0) { throw 'BrowserTests compilation failed' }
    & $browserExe @args | Tee-Object -FilePath (Join-Path $out 'browser-tests.log')
    if ($LASTEXITCODE -ne 0) { throw 'BrowserTests failed' }

    Write-Host '=== 5. Regression: SpeciesTests ==='
    $speciesExe = Join-Path $out 'SpeciesTests.exe'
    & $compiler /nologo /codepage:65001 /target:exe /main:SpeciesTests /r:System.Drawing.dll /r:System.Windows.Forms.dll ('/out:' + $speciesExe) @sources (Join-Path $repo 'tests/SpeciesTests.cs')
    if ($LASTEXITCODE -ne 0) { throw 'SpeciesTests compilation failed' }
    & $speciesExe
    if ($LASTEXITCODE -ne 0) { throw 'SpeciesTests failed' }

    Write-Host '=== 6. Regression: MatterTests ==='
    $matterExe = Join-Path $out 'MatterTests.exe'
    & $compiler /nologo /codepage:65001 /target:exe /main:MatterTests /r:System.Drawing.dll /r:System.Windows.Forms.dll ('/out:' + $matterExe) @sources (Join-Path $repo 'tests/MatterTests.cs')
    if ($LASTEXITCODE -ne 0) { throw 'MatterTests compilation failed' }
    & $matterExe
    if ($LASTEXITCODE -ne 0) { throw 'MatterTests failed' }

    Write-Host '=== 7. Regression: test-pictures.ps1 ==='
    & powershell.exe -NoProfile -ExecutionPolicy Bypass -File (Join-Path $repo 'tools/test-pictures.ps1')
    if ($LASTEXITCODE -ne 0) { throw 'test-pictures.ps1 failed' }

    Write-Host 'ALL BROWSER E2E + REGRESSION CHECKS PASSED'
} finally {
    Pop-Location
}

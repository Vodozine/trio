param([switch]$ModelOnly, [switch]$Export, [switch]$SkipFixtures, [switch]$IncludeUi, [string]$OutputRoot)
$ErrorActionPreference = 'Stop'
$repo = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '../..'))
$outRoot = if ($OutputRoot) { [IO.Path]::GetFullPath($OutputRoot) } else { Join-Path $PSScriptRoot 'output' }
$runName = 'run-' + [DateTime]::UtcNow.ToString('yyyyMMdd-HHmmss-fff')
$runDir = Join-Path $outRoot $runName
New-Item -ItemType Directory -Force $runDir | Out-Null
$scriptExit = 0
$durable = Join-Path $PSScriptRoot ('evidence/' + $runName)
$summary = [ordered]@{ run = $runName; utc = [DateTime]::UtcNow.ToString('o'); command = ('tests/cut/run.ps1 -ModelOnly:' + $ModelOnly + ' -Export:' + $Export + ' -SkipFixtures:' + $SkipFixtures + ' -IncludeUi:' + $IncludeUi); sourceScope = 'all substrate/*.cs, including integrated host and CutUi'; compile = 'pending'; tests = @(); exports = @(); uiPlayback = 'pending separate measurement'; output = $runDir }
Start-Transcript -Path (Join-Path $runDir 'commands.log') | Out-Null
try {
    if (-not $SkipFixtures) {
        & python (Join-Path $PSScriptRoot 'generate_fixtures.py')
        if ($LASTEXITCODE -ne 0) { throw 'Fixture generation failed' }
    }
    & python (Join-Path $PSScriptRoot 'verify_export.py') --self-test
    if ($LASTEXITCODE -ne 0) { throw 'Independent verifier self-test failed' }
    $required = @('CutModel.cs', 'CutField.cs')
    if (-not $ModelOnly) { $required += 'CutMedia.cs' }
    $missing = @($required | Where-Object { -not (Test-Path (Join-Path $repo ('substrate/' + $_))) })
    if ($missing.Count -gt 0) {
        Write-Output ('PENDING product dependencies absent: ' + ($missing -join ', '))
        $scriptExit = 2
    } else {
        $compiler = Join-Path $env:WINDIR 'Microsoft.NET/Framework64/v4.0.30319/csc.exe'
        $sources = @(Get-ChildItem (Join-Path $repo 'substrate/*.cs') | ForEach-Object { $_.FullName })
        # Always compile integrated dependencies. ModelOnly controls execution,
        # not source filtering; IncludeUi remains a compatible explicit flag.
        $exe = Join-Path $runDir 'CutTests.exe'
        $compileArgs = @('/nologo', '/codepage:65001', '/target:exe', '/main:CutTests', ('/out:' + $exe))
        if (-not $ModelOnly) { $compileArgs += '/define:CUT_MEDIA' }
        $compileArgs += $sources
        $compileArgs += Join-Path $repo 'tests/CutTests.cs'
        Get-FileHash -LiteralPath @($sources + (Join-Path $repo 'tests/CutTests.cs')) -Algorithm SHA256 |
            Select-Object Path, Hash | ConvertTo-Json | Set-Content (Join-Path $runDir 'source-hashes.json')
        $verificationInputs = @(Get-ChildItem -LiteralPath $PSScriptRoot -File | Where-Object { $_.Extension -in @('.py', '.ps1', '.trio') } | ForEach-Object { $_.FullName })
        $verificationInputs += @(Get-ChildItem (Join-Path $repo 'fields/cut*.trio') | ForEach-Object { $_.FullName })
        Get-FileHash -LiteralPath $verificationInputs -Algorithm SHA256 | Select-Object Path, Hash |
            ConvertTo-Json | Set-Content (Join-Path $runDir 'verification-input-hashes.json')
        Write-Output ('COMPILE ' + $compiler + ' ' + ($compileArgs -join ' '))
        $compileOutput = @(& $compiler @compileArgs)
        $compileExit = $LASTEXITCODE
        $compileOutput | Write-Output
        $summary.compileOutput = $compileOutput
        $summary.compile = if ($compileExit -eq 0) { 'pass' } else { 'fail' }
        if ($compileExit -ne 0) { throw 'Product/test contract compilation failed; tests did NOT pass' }
        $testArgs = @($repo, $runDir)
        if ($Export) { $testArgs += '--export' }
        $testOutput = @(& $exe @testArgs)
        $scriptExit = $LASTEXITCODE
        $testOutput | Write-Output
        $summary.tests = $testOutput
        $resultLine = $testOutput | Where-Object { $_ -match '^RESULT pass=(\d+) fail=(\d+) pending=(\d+)$' } | Select-Object -Last 1
        if ($resultLine -match '^RESULT pass=(\d+) fail=(\d+) pending=(\d+)$') {
            $summary.counts = [ordered]@{ pass = [int]$Matches[1]; fail = [int]$Matches[2]; pending = [int]$Matches[3] }
        }
        if ($Export -and -not $ModelOnly) {
            foreach ($mode in @('composite', 'trim', 'rational', 'fade')) {
                & python (Join-Path $PSScriptRoot 'verify_export.py') (Join-Path $runDir ($mode + '.mp4')) --mode $mode --json (Join-Path $runDir ($mode + '-evidence.json'))
                $verifyExit = $LASTEXITCODE
                $summary.exports += [ordered]@{ mode = $mode; exit = $verifyExit }
                if ($verifyExit -eq 1) { $scriptExit = 1 }
                elseif ($verifyExit -eq 2 -and $scriptExit -eq 0) { $scriptExit = 2 }
            }
        }
    }
    Write-Output ('GATE exit=' + $scriptExit + ' (0=PASS, 1=FAIL, 2=PENDING); evidence=' + $runDir)
} catch {
    Write-Output ('FAIL ' + $_.Exception.Message)
    $summary.error = $_.Exception.Message
    $scriptExit = 1
} finally {
    Stop-Transcript | Out-Null
    $summary.exit = $scriptExit
    New-Item -ItemType Directory -Force $durable | Out-Null
    $summary | ConvertTo-Json -Depth 8 | Set-Content -Encoding UTF8 (Join-Path $durable 'summary.json')
    Get-ChildItem -LiteralPath $runDir -Filter '*evidence.json' | Copy-Item -Destination $durable
    $hashFile = Join-Path $runDir 'source-hashes.json'
    if (Test-Path -LiteralPath $hashFile) { Copy-Item -LiteralPath $hashFile -Destination $durable }
    $inputHashes = Join-Path $runDir 'verification-input-hashes.json'
    if (Test-Path -LiteralPath $inputHashes) { Copy-Item -LiteralPath $inputHashes -Destination $durable }
    $fixtureManifest = Join-Path $PSScriptRoot 'fixtures/manifest.json'
    if (Test-Path -LiteralPath $fixtureManifest) { Copy-Item -LiteralPath $fixtureManifest -Destination (Join-Path $durable 'fixture-manifest.json') }
    Write-Output ('Durable JSON evidence: ' + $durable)
}
exit $scriptExit

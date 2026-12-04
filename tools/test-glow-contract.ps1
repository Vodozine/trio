$ErrorActionPreference = 'Stop'
$repo = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..'))
$out = Join-Path $repo 'artifacts/pictures/glow-contract'
New-Item -ItemType Directory -Force $out | Out-Null
$compiler = Join-Path $env:WINDIR 'Microsoft.NET/Framework64/v4.0.30319/csc.exe'
if (-not (Test-Path -LiteralPath $compiler)) {
    $compiler = Join-Path $env:WINDIR 'Microsoft.NET/Framework/v4.0.30319/csc.exe'
}
$sources = @(Get-ChildItem -LiteralPath (Join-Path $repo 'substrate') -Filter '*.cs' | ForEach-Object { $_.FullName })
$hashRows = foreach ($rel in @('substrate/Picture.cs','substrate/Substrate.cs','fields/glow.trio','tests/GlowContractTests.cs','docs/UI-SUBSTRATE-ROADMAP.md')) {
    $full = Join-Path $repo ($rel -replace '/','\')
    $hash = (Get-FileHash -LiteralPath $full -Algorithm SHA256).Hash
    [pscustomobject]@{ Path = $rel; Hash = $hash }
}
$hashRows | ConvertTo-Json | Set-Content -LiteralPath (Join-Path $out 'source-hashes.json') -Encoding UTF8
$log = Join-Path $out 'checks.log'
Push-Location $repo
try {
    & $compiler /nologo /codepage:65001 /target:exe /main:GlowContractTests ('/out:' + (Join-Path $out 'GlowContractTests.exe')) @sources (Join-Path $repo 'tests/GlowContractTests.cs')
    if ($LASTEXITCODE -ne 0) { throw 'Glow contract compilation failed' }
    & (Join-Path $out 'GlowContractTests.exe') $out | Tee-Object -FilePath $log
    if ($LASTEXITCODE -ne 0) { throw 'Glow contract checks failed' }
} finally { Pop-Location }

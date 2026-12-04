$ErrorActionPreference = 'Stop'
$repo = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..'))
$out = Join-Path $repo 'artifacts/pictures/checks'
New-Item -ItemType Directory -Force $out | Out-Null
$compiler = Join-Path $env:WINDIR 'Microsoft.NET/Framework64/v4.0.30319/csc.exe'
$sources = @(Get-ChildItem -LiteralPath (Join-Path $repo 'substrate') -Filter '*.cs' | ForEach-Object { $_.FullName })
Push-Location $repo
try {
    & $compiler /nologo /codepage:65001 /target:exe /main:PictureTests ('/out:' + (Join-Path $out 'PictureTests.exe')) @sources (Join-Path $repo 'tests/PictureTests.cs')
    if ($LASTEXITCODE -ne 0) { throw 'Picture test compilation failed' }
    & (Join-Path $out 'PictureTests.exe') $out | Tee-Object -FilePath (Join-Path $out 'checks.log')
    if ($LASTEXITCODE -ne 0) { throw 'Picture checks failed' }
    $hashRows = foreach ($rel in @('substrate/Substrate.cs','substrate/Picture.cs','tests/PictureTests.cs',
        'fields/glass.trio','fields/drawing.trio','fields/glow.trio','Trio.exe','artifacts/pictures/checks/PictureTests.exe')) {
        [pscustomobject]@{ Path = $rel; Hash = (Get-FileHash -LiteralPath (Join-Path $repo ($rel -replace '/','\')) -Algorithm SHA256).Hash }
    }
    $hashRows | ConvertTo-Json | Set-Content -LiteralPath (Join-Path $out 'source-hashes.json') -Encoding UTF8
} finally { Pop-Location }

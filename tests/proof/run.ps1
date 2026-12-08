# Runtime result proof & harvester suite.
# Builds a console Trio into artifacts\proof and verifies:
# - sand & picture/glow runtime proofs (proven, unverified, broken)
# - checkable result-clause claims catching dishonest fields (exit 2)
# - --strict rejecting unverified intentions while passing 100%-proven fields
# - --check and --harvest writing nothing to store\
# - --harvest reporting clean fields (exit 0) and broken fields (exit 2)
$ErrorActionPreference = 'Stop'
$root = Resolve-Path "$PSScriptRoot\..\.."
$out = Join-Path $root 'artifacts\proof'
New-Item -ItemType Directory -Force $out | Out-Null
$csc = "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
& $csc /nologo /codepage:65001 /target:exe /r:System.Drawing.dll /r:System.Windows.Forms.dll /out:"$out\Trio.exe" "$root\substrate\*.cs" | Where-Object { $_ -notmatch 'CS0649' }
if ($LASTEXITCODE -ne 0) { throw 'build failed' }

$fail = 0
function Assert-Check($label, $argsList, $expectedExit, $mustMatch) {
  $text = (& "$out\Trio.exe" @argsList 2>&1 | Out-String).Trim()
  $code = $LASTEXITCODE
  $ok = ($code -eq $expectedExit)
  if ($ok -and $mustMatch) {
    foreach ($pat in $mustMatch) {
      if ($text -notmatch $pat) { $ok = $false; break }
    }
  }
  if (-not $ok) { $script:fail++ }
  $first = ($text -split "`r?`n")[0]
  "{0}  [{1}] exit={2} (want {3})  {4}" -f ($(if ($ok) {'pass'} else {'FAIL'})), $label, $code, $expectedExit, $first
  if (-not $ok) { Write-Host "      OUTPUT:`n$text" }
}

# Positive checks on lived fields
Assert-Check 'sand'    @('--check', '--proofs', (Join-Path $root 'fields\sand.trio'))    0 @('6 proven, 2 unverified', '\[PROVEN\].*the water', '\[UNVERIFIED\].*the pouring')
Assert-Check 'glow'    @('--check', '--proofs', (Join-Path $root 'fields\glow.trio'))    0 @('6 proven', 'halo matches equation', 'PNG\+ICO round-trip')
Assert-Check 'icon'    @('--check', '--strict', (Join-Path $root 'fields\icon.trio'))    0 @('results: \d+ proven')
Assert-Check 'cat'     @('--check', '--strict', (Join-Path $root 'fields\cat.trio'))     0 @('results: \d+ proven')
Assert-Check 'glass'   @('--check', '--strict', (Join-Path $root 'fields\glass.trio'))   0 @('results: \d+ proven')
Assert-Check 'drawing' @('--check', '--strict', (Join-Path $root 'fields\drawing.trio')) 0 @('results: \d+ proven')
Assert-Check 'glow-strict' @('--check', '--strict', (Join-Path $root 'fields\glow.trio')) 0 @('6 proven')

# --strict catches honest unverified intentions
Assert-Check 'sand-strict'     @('--check', '--strict', (Join-Path $root 'fields\sand.trio'))     2 @('6 proven, 2 unverified')
Assert-Check 'calendar-strict' @('--check', '--strict', (Join-Path $root 'fields\calendar.trio')) 2 @('0 proven, 13 unverified')
Assert-Check 'cut-turn'        @('--check', '--proofs', (Join-Path $root 'fields\cut-turn.trio')) 0 @('2 proven, 9 unverified', '\[PROVEN\].*\[kept\]')

# Hostile fields: runtime catches dishonest result claims (exit 2)
Assert-Check 'hostile-always-flat'   @('--check', (Join-Path $root 'tests\proof\sand-always-flat.trio'))   2 @('broken results:', 'separated basins')
Assert-Check 'hostile-wrong-brush'   @('--check', (Join-Path $root 'tests\proof\sand-wrong-brush.trio'))   2 @('broken results:', '20 grains across, not 12')
Assert-Check 'hostile-wrong-count'   @('--check', (Join-Path $root 'tests\proof\glow-wrong-count.trio'))   2 @('broken results:', 'expected 5 halos, but field holds 1')
Assert-Check 'hostile-fake-opaque'   @('--check', (Join-Path $root 'tests\proof\glow-fake-opaque.trio'))   2 @('broken results:', 'claims opaque')
Assert-Check 'hostile-fake-halo'     @('--check', (Join-Path $root 'tests\proof\glow-fake-halo.trio'))     2 @('broken results:', 'claims halo falloff')
Assert-Check 'hostile-off-center'    @('--check', (Join-Path $root 'tests\proof\glow-off-center.trio'))    2 @('broken results:', 'claims centered')
Assert-Check 'hostile-fake-still'    @('--check', (Join-Path $root 'tests\proof\drawing-fake-still.trio')) 2 @('broken results:', 'claims still')

# Side-effect free check: --check on glow must not write store\glow.png beside artifacts\proof\Trio.exe
$storeOut = Join-Path $out 'store'
if (Test-Path $storeOut) { Remove-Item -Recurse -Force $storeOut }
& "$out\Trio.exe" --check (Join-Path $root 'fields\glow.trio') | Out-Null
$noWrite = -not (Test-Path (Join-Path $storeOut 'glow.png'))
if (-not $noWrite) { $fail++ }
"{0}  [no-disk-write] --check writes no store\glow.png" -f ($(if ($noWrite) {'pass'} else {'FAIL'}))

# Harvester checks
Assert-Check 'harvest-fields'  @('--harvest', (Join-Path $root 'fields'))      0 @('TRIO HARVEST', '1\. BROKEN RESULTS \(0\)', 'picture\s+41/41\s+proven', 'matter\s+6/8\s+proven')
Assert-Check 'harvest-hostile' @('--harvest', (Join-Path $root 'tests\proof')) 2 @('1\. BROKEN RESULTS \(7\)')

if ($fail -gt 0) { throw "$fail proof check(s) failed" }
"all runtime proof and harvester checks passed"

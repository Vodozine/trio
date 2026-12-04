# Days grammar checks: builds a console Trio into artifacts\days and settles each field headlessly.
# Expected: 0 = every intention held, 2 = something named unheld.
$ErrorActionPreference = 'Stop'
$root = Resolve-Path "$PSScriptRoot\..\.."
$out = Join-Path $root 'artifacts\days'
New-Item -ItemType Directory -Force $out | Out-Null
$csc = "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
& $csc /nologo /codepage:65001 /target:exe /r:System.Drawing.dll /r:System.Windows.Forms.dll /out:"$out\Trio.exe" "$root\substrate\*.cs" | Where-Object { $_ -notmatch 'CS0649' }
if ($LASTEXITCODE -ne 0) { throw 'build failed' }
$cases = [ordered]@{
  'fields\calendar.trio'      = 0; 'tests\days\shuffled.trio' = 0
  'tests\days\year.trio'      = 2; 'tests\days\glowing.trio'  = 2
  'tests\days\store.trio'     = 2; 'tests\days\place.trio'    = 2
  'tests\days\four.trio'      = 2; 'tests\days\twice.trio'    = 2
  'fields\vpd.trio'           = 0; 'fields\birds.trio'        = 0
  'fields\glow.trio'          = 0; 'fields\sand.trio'         = 0
  'fields\tape.trio'          = 0
  'tests\days\no-year.trio'      = 0; 'tests\days\cascade.trio' = 2
  'tests\days\wrong-parent.trio' = 2; 'tests\days\orphan.trio'  = 2
  'tests\days\position.trio'     = 2
  # places in time
  'tests\tape\old.trio'             = 2; 'tests\tape\while-keep.trio'      = 2
  'tests\tape\after-sounding.trio'  = 2; 'tests\tape\no-taking.trio'       = 2
  'tests\tape\taking-misplaced.trio'= 2; 'tests\tape\sounding-only.trio'   = 0
  'tests\tape\same-lane.trio'       = 2; 'tests\tape\shuffled.trio'        = 0
  'tests\tape\leap-sounding.trio'   = 2; 'tests\tape\no-needle.trio'       = 2
}
$fail = 0
foreach ($c in $cases.Keys) {
  $line = & "$out\Trio.exe" --check (Join-Path $root $c)
  $ok = ($LASTEXITCODE -eq $cases[$c])
  if (-not $ok) { $fail++ }
  "{0}  {1}" -f ($(if ($ok) {'pass'} else {'FAIL'})), $line
}
"$($cases.Count - $fail) of $($cases.Count) days checks pass"
exit $fail

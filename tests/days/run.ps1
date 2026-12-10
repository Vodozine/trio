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
  'tests\tape\copy-self.trio'       = 2; 'tests\tape\copy-nowhere.trio'    = 2
  'tests\tape\copy-twice.trio'      = 2; 'tests\tape\copy-track.trio'      = 2
  # a film told in prose: a list result, in turn; the cut is a place in time between two pieces
  'fields\cut-turn.trio'                 = 0; 'tests\cut-turn\shuffled.trio'          = 0
  'tests\cut-turn\plain.trio'           = 0; 'tests\cut-turn\swapped.trio'           = 2
  'tests\cut-turn\unlisted.trio'        = 2; 'tests\cut-turn\missing.trio'           = 2
  'tests\cut-turn\voice-in-picture.trio'= 2; 'tests\cut-turn\outlast.trio'           = 2
  'tests\cut-turn\over-dissolve.trio'   = 2; 'tests\cut-turn\no-time.trio'           = 2
  'tests\cut-turn\not-material.trio'    = 2; 'tests\cut-turn\unread.trio'            = 2
  'tests\cut-turn\cut-twice.trio'       = 2; 'tests\cut-turn\eased-twice.trio'       = 2
  'tests\cut-turn\not-in-turn.trio'     = 2
  # the width of a cut belongs to its place: "between [x] and [y], half a second wide"
  'tests\cut-turn\old-dissolve.trio'    = 2; 'tests\cut-turn\no-width.trio'          = 2
  'tests\cut-turn\plain-wide.trio'      = 2
  # saving as an intention: there the project, that the state of [film], result the freezing
  'tests\cut-turn\keep-twice.trio'      = 2; 'tests\cut-turn\keep-reel.trio'         = 2
  'tests\cut-turn\keep-shelf.trio'      = 2
  # copying: there the place of the copy, that the thing copied, result a duplicate
  'tests\cut-turn\copy-self.trio'       = 2; 'tests\cut-turn\copy-nowhere.trio'      = 2
  'tests\cut-turn\copy-twice.trio'      = 2; 'tests\cut-turn\copy-reel.trio'         = 2
  # brace, the orbit around trio: its clock is minutes, in turn; time is a place
  'tests\brace\clock.trio'              = 0; 'tests\brace\clock-misplaced.trio'    = 2
  'tests\brace\children.trio'           = 0; 'tests\brace\children-always.trio'   = 2
  'tests\brace\rescue-no-clock.trio'    = 2; 'tests\brace\rescue-swapped.trio'    = 2
  'fields\brace.trio'                    = 0
  # metal: a clock, a timer on pixels, and a built-in tone on sound out
  'tests\metal\clock.trio'              = 0; 'tests\metal\timer.trio'              = 0
  'tests\metal\clock-and-timer.trio'    = 0; 'tests\metal\timer-misplaced.trio'    = 2
  'tests\metal\timer-under-nothing.trio' = 2
  'tests\metal\tone.trio'               = 0; 'tests\metal\tone-wrong-rate.trio'    = 2
  'tests\metal\tone-mono.trio'          = 2; 'tests\metal\tone-misplaced.trio'     = 2
  'tests\metal\tone-missing.trio'       = 2
}
$fail = 0
foreach ($c in $cases.Keys) {
  $line = & "$out\Trio.exe" --check (Join-Path $root $c)
  $ok = ($LASTEXITCODE -eq $cases[$c])
  if (-not $ok) { $fail++ }
  "{0}  {1}" -f ($(if ($ok) {'pass'} else {'FAIL'})), $line
}
# Freezing, as the editor's Save does: edits prose can say are frozen and read back the same;
# the rest are refused by name (exit 2), never written.
# Since 10 December 2026 prose says an in-point ("N seconds into [a]") and a gap in the picture
# lane ("black for N seconds"), so opening.In=10 and closing.Start=100 freeze and read back.
& $csc /nologo /out:"$out\CutFreeze.exe" "$root\tools\days\CutFreeze.cs"
& $csc /nologo /out:"$out\CutCompare.exe" "$root\tools\days\CutCompare.cs"
$freezes = [ordered]@{
  '' = 0; 'closing.Length=120' = 0; 'line.Gain=0.5' = 0; 'opening.Length=97 closing.Start=82' = 0
  'closing.Start=100' = 0; 'line.Length=240' = 2; 'opening.In=10' = 0; 'opening.Scale=2' = 2
}
foreach ($e in $freezes.Keys) {
  $edits = @($e -split ' ' | Where-Object { $_ })
  $text = & "$out\CutFreeze.exe" "$out\Trio.exe" (Join-Path $root 'fields\cut-turn.trio') @edits
  $ok = ($LASTEXITCODE -eq $freezes[$e])
  if (-not $ok) { $fail++ }
  "{0}  freeze [{1}]: {2}" -f ($(if ($ok) {'pass'} else {'FAIL'})), $e, $(if ($LASTEXITCODE -eq 0) {'frozen, read back the same'} else {$text})
}
# The duplicate: made once, the same film, then its own (never written over).
$dup = Join-Path $root 'fields\cut-turn-second.trio'
if (Test-Path $dup) { Remove-Item $dup }
$first = & "$out\CutFreeze.exe" "$out\Trio.exe" (Join-Path $root 'fields\cut-turn.trio') --duplicate
& "$out\Trio.exe" --check $dup | Out-Null; $held = ($LASTEXITCODE -eq 0)
$same = ((& "$out\CutCompare.exe" "$out\Trio.exe" (Join-Path $root 'fields\cut-turn.trio')) -join "`n") -eq ((& "$out\CutCompare.exe" "$out\Trio.exe" $dup) -join "`n")
$again = & "$out\CutFreeze.exe" "$out\Trio.exe" (Join-Path $root 'fields\cut-turn.trio') --duplicate
Remove-Item $dup
$ok = $held -and $same -and ($first -match 'duplicated into') -and ($again -match 'its own')
if (-not $ok) { $fail++ }
"{0}  duplicate: {1} / held={2} same={3} / {4}" -f ($(if ($ok) {'pass'} else {'FAIL'})), $first, $held, $same, $again
# Second species (tape): duplicate carries its belongings (store\*.wav) and never overwrites them.
$tdup = Join-Path $root 'fields\tape-second.trio'
$tstore = Join-Path $out 'store'
New-Item -ItemType Directory -Force $tstore | Out-Null
$tsrc = Join-Path $tstore 'tape-one.wav'; $tdst = Join-Path $tstore 'second-one.wav'
if (Test-Path $tdup) { Remove-Item $tdup }
if (Test-Path $tdst) { Remove-Item $tdst }
[IO.File]::WriteAllText($tsrc, 'take-one')
$tfirst = & "$out\CutFreeze.exe" "$out\Trio.exe" (Join-Path $root 'fields\tape.trio') --duplicate
& "$out\Trio.exe" --check $tdup | Out-Null; $theld = ($LASTEXITCODE -eq 0)
$tbel = (Test-Path $tdst) -and ([IO.File]::ReadAllText($tdst) -eq 'take-one')
$tagain = & "$out\CutFreeze.exe" "$out\Trio.exe" (Join-Path $root 'fields\tape.trio') --duplicate
Remove-Item $tdup
$tcollide = & "$out\CutFreeze.exe" "$out\Trio.exe" (Join-Path $root 'fields\tape.trio') --duplicate
$tnooverwrite = -not (Test-Path $tdup)
Remove-Item $tsrc, $tdst -ErrorAction SilentlyContinue
$tok = $theld -and $tbel -and ($tfirst -match 'with 1 belonging') -and ($tagain -match 'its own') -and ($tcollide -match 'already stands in its place') -and $tnooverwrite
if (-not $tok) { $fail++ }
"{0}  tape duplicate: {1} / held={2} belonging={3} / {4} / {5}" -f ($(if ($tok) {'pass'} else {'FAIL'})), $tfirst, $theld, $tbel, $tagain, $tcollide
# Confession: unknown nouns list the nouns held (with required places), malformed Whole nouns name their form (and place if mismatched), unread modifiers name held modifiers.
$cy = & "$out\Trio.exe" --check (Join-Path $root 'tests\days\year.trio')
$cok1 = ($LASTEXITCODE -eq 2) -and ($cy -match 'nouns held by this substrate:') -and ($cy -match 'the time of day.*\(there: pixels\[, at the middle \| under \[name\]\]\)') -and ($cy -match 'the seconds since the machine woke \(there: pixels\[, at the middle \| under \[name\]\]\)')
if (-not $cok1) { $fail++ }
"{0}  confession unknown-noun: lists held nouns and places={1}" -f ($(if ($cok1) {'pass'} else {'FAIL'})), $cok1
$cg = & "$out\Trio.exe" --check (Join-Path $root 'tests\days\glowing.trio')
$cok2 = ($LASTEXITCODE -eq 2) -and ($cg -match 'holds: glowing')
if (-not $cok2) { $fail++ }
"{0}  confession unread-mod: names held modifiers={1}" -f ($(if ($cok2) {'pass'} else {'FAIL'})), $cok2
$cf = Join-Path $out 'confess-face.trio'
[IO.File]::WriteAllText($cf, "field: cf`n`nthere:   pixels, at the middle`nthat:    the time of day, big digits`nresult:  [face] — time`n")
$cfl = & "$out\Trio.exe" --check $cf
Remove-Item $cf -ErrorAction SilentlyContinue
$cok3 = ($LASTEXITCODE -eq 2) -and ($cfl -match 'face: expected ') -and ($cfl -match 'large\|small digits') -and ($cfl -notmatch '\(there:')
if (-not $cok3) { $fail++ }
"{0}  confession whole-noun: names expected form={1}" -f ($(if ($cok3) {'pass'} else {'FAIL'})), $cok3
$cfp = Join-Path $out 'confess-face-place.trio'
[IO.File]::WriteAllText($cfp, "field: cfp`n`nthere:   the screen, the middle of the window`nthat:    the time of day, big digits`nresult:  [face] — time`n")
$cfpl = & "$out\Trio.exe" --check $cfp
Remove-Item $cfp -ErrorAction SilentlyContinue
$cok4 = ($LASTEXITCODE -eq 2) -and ($cfpl -match 'face: expected ') -and ($cfpl -match '\(there: pixels\[, at the middle \| under \[name\]\]\)')
if (-not $cok4) { $fail++ }
"{0}  confession whole-noun-place: names expected place={1}" -f ($(if ($cok4) {'pass'} else {'FAIL'})), $cok4
$ch = (& "$out\Trio.exe" --help) -join "`n"
$cok5 = ($LASTEXITCODE -eq 0) -and ($ch -match '--check') -and ($ch -match '--nouns') -and ($ch -match '--machine')
if (-not $cok5) { $fail++ }
"{0}  cli --help: prints usage={1}" -f ($(if ($cok5) {'pass'} else {'FAIL'})), $cok5
$cn = (& "$out\Trio.exe" --nouns) -join "`n"
$cok6 = ($LASTEXITCODE -eq 0) -and ($cn -match 'nouns held by this substrate:') -and ($cn -match '\(there: pixels\[, at the middle \| under \[name\]\]\)')
if (-not $cok6) { $fail++ }
"{0}  cli --nouns: lists held nouns and places={1}" -f ($(if ($cok6) {'pass'} else {'FAIL'})), $cok6
$total = $cases.Count + $freezes.Count + 8
"$($total - $fail) of $total days checks pass"
exit $fail

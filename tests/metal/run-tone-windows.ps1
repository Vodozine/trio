# Windows proof for the metal tone field:
#   1. Generates the shared asymmetric stereo fixture (tests/metal/tone.wav).
#   2. Builds console Trio.exe and proves tests/metal/tone.trio holds 2 of 2 using sound out only.
#   3. Proves malformed/wrong-format/missing WAV bytes are refused by name and cascade to [heard].
#   4. Plays tests/metal/tone.trio through Windows sound out (winmm waveOut) and checks consumed == 96000.
#   5. Runs the standalone recording verifier's 12 positive/negative controls (tol=0).
$ErrorActionPreference = 'Stop'
[Console]::OutputEncoding = New-Object System.Text.UTF8Encoding
$OutputEncoding = [Console]::OutputEncoding
$root = Resolve-Path "$PSScriptRoot\..\.."
$out = Join-Path $root 'artifacts\metal-tone-win'
New-Item -ItemType Directory -Force $out | Out-Null

python (Join-Path $root 'tests\metal\make-tone.py') (Join-Path $root 'tests\metal\tone.wav')
if ($LASTEXITCODE -ne 0) { throw 'make-tone.py failed' }

$csc = "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
$trio = Join-Path $out 'Trio.exe'
& $csc /nologo /codepage:65001 /target:exe /r:System.Drawing.dll /r:System.Windows.Forms.dll /out:$trio "$root\substrate\*.cs" | Where-Object { $_ -notmatch 'CS0649' }
if ($LASTEXITCODE -ne 0) { throw 'build failed' }

$fail = 0
function Assert-Check($label, $cond, $detail) {
  if (-not $cond) { $script:fail++ }
  "{0}  {1}: {2}" -f ($(if ($cond) {'pass'} else {'FAIL'})), $label, $detail
}

# 1. Grammar + strip check on tone.trio
$env:TRIO_TONE_WAV = ''
$toneField = Join-Path $root 'tests\metal\tone.trio'
$strip = (& $trio --check $toneField) -join ' '
$rc = $LASTEXITCODE
Assert-Check 'tone.trio --check' ($rc -eq 0 -and $strip -match '2 of 2 intentions held' -and $strip -match 'this field uses sound out . nothing more') $strip

# 2. Bad WAV byte fixtures (same tone.trio, overridden TRIO_TONE_WAV) -> refused by name, cascades to [heard]
$badCases = @(
  @{ name = 'bad-44100';    py = 'import struct, sys; d=b"\x00\x00"*400; open(sys.argv[1],"wb").write(struct.pack("<4sI4s4sIHHIIHH4sI",b"RIFF",36+len(d),b"WAVE",b"fmt ",16,1,2,44100,176400,4,16,b"data",len(d))+d)'; expect = '44100 Hz' }
  @{ name = 'bad-mono';     py = 'import struct, sys; d=b"\x00\x00"*400; open(sys.argv[1],"wb").write(struct.pack("<4sI4s4sIHHIIHH4sI",b"RIFF",36+len(d),b"WAVE",b"fmt ",16,1,1,48000,96000,2,16,b"data",len(d))+d)'; expect = 'mono' }
  @{ name = 'bad-8bit';     py = 'import struct, sys; d=b"\x80"*400; open(sys.argv[1],"wb").write(struct.pack("<4sI4s4sIHHIIHH4sI",b"RIFF",36+len(d),b"WAVE",b"fmt ",16,1,2,48000,96000,2,8,b"data",len(d))+d)'; expect = '8-bit' }
  @{ name = 'bad-float';    py = 'import struct, sys; d=b"\x00"*400; open(sys.argv[1],"wb").write(struct.pack("<4sI4s4sIHHIIHH4sI",b"RIFF",36+len(d),b"WAVE",b"fmt ",16,3,2,48000,384000,8,32,b"data",len(d))+d)'; expect = 'not PCM' }
  @{ name = 'bad-trunc';    py = 'import struct, sys; open(sys.argv[1],"wb").write(struct.pack("<4sI4s4sIHHIIHH4sI",b"RIFF",1000,b"WAVE",b"fmt ",16,1,2,48000,192000,4,16,b"data",960)+b"\x00"*16)'; expect = 'truncated' }
  @{ name = 'bad-missing';  py = ''; expect = 'no built-in tone WAV found' }
)

foreach ($bc in $badCases) {
  $p = Join-Path $out ($bc.name + '.wav')
  if (Test-Path $p) { Remove-Item $p }
  if ($bc.py) {
    $bc.py | python - $p
    if ($LASTEXITCODE -ne 0) { throw ('failed creating ' + $bc.name) }
  }
  $env:TRIO_TONE_WAV = $p
  $outLine = (& $trio --check $toneField) -join ' '
  $brc = $LASTEXITCODE
  Assert-Check ("wav-refuse:" + $bc.name) ($brc -eq 2 -and $outLine -match '0 of 2 intentions held' -and $outLine -match $bc.expect -and $outLine -match '\[tone\] is not held') $outLine
}
$env:TRIO_TONE_WAV = ''

# 3. Real Windows playback proof via winmm waveOut
$playLines = & $trio --play $toneField
$prc = $LASTEXITCODE
$playText = $playLines -join ' | '
Assert-Check 'tone.trio --play (winmm waveOut)' ($prc -eq 0 -and $playText -match '2 of 2 intentions held' -and $playText -match 'consumed: 96000 samples of 96000') $playText

# 4. Recording verifier self-test (12 positive + negative controls, tol=0)
$vOut = & python (Join-Path $root 'tests\metal\verify-tone.py') --self-test
$vrc = $LASTEXITCODE
Assert-Check 'verify-tone.py --self-test (tol=0)' ($vrc -eq 0 -and ($vOut -join ' ') -match '12 of 12 verifier self-tests pass') ($vOut | Select-Object -Last 1)

$total = 1 + $badCases.Count + 2
"$($total - $fail) of $total Windows tone proof checks pass"
exit $fail

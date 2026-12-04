<#
    Final local release verification for the picture / glow delivery.

    Run this AFTER the independent review gate has passed. It is the single
    entry point that builds the root executable, runs every picture suite and
    the host regressions, and then proves that the executable it just built
    actually starts, shows its glow window, keeps its PNG/ICO, and exits.

        powershell -NoProfile -ExecutionPolicy Bypass -File tools/test-picture-release.ps1

    Everything is written to artifacts/pictures/release/<utc timestamp>/.
    Any failure throws and leaves a non-zero exit code.

    It only ever touches the process it started itself, and it restores
    store\glow.png / store\glow.ico to whatever state it found them in.

    Switches (defaults are the real release run; anything else is a rehearsal
    and is labelled as one in the log and in result.json):
      -Exe <path>        verify a different binary instead of the root Trio.exe
      -SkipBuild         do not run build.cmd
      -SkipTests         do not run the three check suites
      -ShowWindow        start the app visible and capture window.png
      -KeepStore         leave the app's kept glow.png/.ico in place
      -TimeoutSeconds N  per-wait timeout, default 30
#>
[CmdletBinding()]
param(
    [string]$Exe,
    [switch]$ShowWindow,
    [switch]$KeepStore,
    [switch]$SkipBuild,
    [switch]$SkipTests,
    [int]$TimeoutSeconds = 30
)

$ErrorActionPreference = 'Stop'

Add-Type @'
using System;
using System.Text;
using System.Runtime.InteropServices;
// Window lookup scoped to one process id. A hidden-started WinForms app has an
// empty Process.MainWindowTitle, so the title has to come from the window.
public static class ReleaseWindow {
    public delegate bool Callback(IntPtr h, IntPtr p);
    [DllImport("user32.dll")] static extern bool EnumWindows(Callback cb, IntPtr p);
    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr h, out uint id);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetWindowText(IntPtr h, StringBuilder s, int n);
    [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr h);
    [DllImport("user32.dll")] static extern bool PostMessage(IntPtr h, uint m, IntPtr w, IntPtr l);
    [StructLayout(LayoutKind.Sequential)] public struct RECT { public int Left, Top, Right, Bottom; }
    [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr h, out RECT r);
    [DllImport("user32.dll")] static extern bool PrintWindow(IntPtr h, IntPtr hdc, uint flags);

    // Ask the window to render itself. A screen grab of its rectangle would
    // photograph whatever happens to sit on top of it instead.
    public static bool Print(IntPtr h, IntPtr hdc) { return PrintWindow(h, hdc, 2); }

    public static string Title(IntPtr h) { StringBuilder s = new StringBuilder(512); GetWindowText(h, s, 512); return s.ToString(); }
    public static bool Visible(IntPtr h) { return IsWindowVisible(h); }
    public static IntPtr Find(int pid) {
        IntPtr found = IntPtr.Zero;
        EnumWindows(delegate(IntPtr h, IntPtr p) {
            if (found != IntPtr.Zero) return true;
            uint id; GetWindowThreadProcessId(h, out id);
            if (id == pid && Title(h).StartsWith("Trio")) found = h;
            return true;
        }, IntPtr.Zero);
        return found;
    }
    public static int[] Rect(IntPtr h) {
        RECT r;
        if (!GetWindowRect(h, out r)) return new int[0];
        return new int[] { r.Left, r.Top, r.Right - r.Left, r.Bottom - r.Top };
    }
    // WM_CLOSE to this one window only. Never a process-wide stop.
    public static void Close(IntPtr h) { PostMessage(h, 16, IntPtr.Zero, IntPtr.Zero); }
}
'@

$repo = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..'))
$waitMs = $TimeoutSeconds * 1000
$expectedTitle = 'Trio ' + [char]0x2014 + ' glow'
$release = Join-Path $repo ('artifacts/pictures/release/' + [DateTime]::UtcNow.ToString('yyyyMMdd-HHmmss'))
New-Item -ItemType Directory -Force $release | Out-Null

$rehearsal = $SkipBuild -or $SkipTests -or $Exe
if (-not $Exe) { $Exe = Join-Path $repo 'Trio.exe' }
$Exe = [IO.Path]::GetFullPath($Exe)
$storeDir = Join-Path ([IO.Path]::GetDirectoryName($Exe)) 'store'

$summary = [ordered]@{
    Mode = $(if ($rehearsal) { 'REHEARSAL' } else { 'RELEASE' })
    Utc = [DateTime]::UtcNow.ToString('o')
    Executable = $Exe
    PreviousExecutableHash = $null
    ExecutableHash = $null
    Built = (-not $SkipBuild)
    SuitesRun = @()
    Pid = $null
    WindowTitle = $null
    WindowRect = $null
    ExitCode = $null
    KeptPngBytes = $null
    Checks = @()
    StoreRestored = $null
}
function Note($text) { Write-Output $text; $summary.Checks += $text }

$app = $null
$appHandle = $null
$window = [IntPtr]::Zero
$savedPng = $null
$savedIco = $null
$hadPng = $false
$hadIco = $false

Start-Transcript -Path (Join-Path $release 'release.log') | Out-Null
Push-Location $repo
try {
    if ($rehearsal) {
        Write-Output '*** REHEARSAL RUN - NOT A RELEASE VERIFICATION ***'
        Write-Output ('    skip build=' + [bool]$SkipBuild + ' skip tests=' + [bool]$SkipTests + ' exe=' + $Exe)
    } else {
        Write-Output 'RELEASE VERIFICATION of the root Trio.exe'
    }
    Write-Output ('repo   ' + $repo)
    Write-Output ('output ' + $release)

    # ---- 1. snapshot the sources this verification speaks for -------------
    $watched = @()
    $watched += @(Get-ChildItem -LiteralPath (Join-Path $repo 'substrate') -Filter '*.cs' | ForEach-Object { $_.FullName })
    foreach ($rel in @('build.cmd', 'fields/glow.trio', 'fields/glass.trio', 'fields/drawing.trio',
                       'tests/PictureTests.cs', 'tests/GlowContractTests.cs',
                       'tools/test-pictures.ps1', 'tools/test-glow-contract.ps1',
                       'tools/cut-media/test-host.ps1', 'tools/test-picture-release.ps1')) {
        $full = Join-Path $repo ($rel -replace '/', '\')
        if (Test-Path -LiteralPath $full) { $watched += $full }
    }
    $before = @($watched | ForEach-Object { Get-FileHash -LiteralPath $_ -Algorithm SHA256 })
    $before | Select-Object Path, Hash | ConvertTo-Json | Set-Content -LiteralPath (Join-Path $release 'sources.json') -Encoding UTF8
    Note ('PASS snapshotted ' + $before.Count + ' source files')

    # ---- 2. build the root executable -------------------------------------
    # Note what is about to be replaced: build.cmd overwrites Trio.exe in place.
    if (Test-Path -LiteralPath $Exe) {
        $summary.PreviousExecutableHash = (Get-FileHash -LiteralPath $Exe -Algorithm SHA256).Hash
        Write-Output ('PREVIOUS BINARY ' + $summary.PreviousExecutableHash)
    }
    if ($SkipBuild) {
        Write-Output 'SKIP build.cmd'
    } else {
        & cmd.exe /c (Join-Path $repo 'build.cmd')
        if ($LASTEXITCODE -ne 0) { throw 'build.cmd failed' }
        Note 'PASS build.cmd produced Trio.exe'
    }
    if (-not (Test-Path -LiteralPath $Exe)) { throw ('Executable not found: ' + $Exe) }

    # ---- 3. every suite, fail fast ----------------------------------------
    if ($SkipTests) {
        Write-Output 'SKIP check suites'
    } else {
        foreach ($suite in @('tools/test-pictures.ps1', 'tools/test-glow-contract.ps1', 'tools/cut-media/test-host.ps1')) {
            Write-Output ('---- ' + $suite + ' ----')
            & powershell -NoProfile -ExecutionPolicy Bypass -File (Join-Path $repo ($suite -replace '/', '\'))
            if ($LASTEXITCODE -ne 0) { throw ('Failed ' + $suite) }
            $summary.SuitesRun += $suite
            Note ('PASS ' + $suite)
        }
    }

    # ---- 4. nothing moved underneath us -----------------------------------
    foreach ($h in $before) {
        if ((Get-FileHash -LiteralPath $h.Path -Algorithm SHA256).Hash -ne $h.Hash) {
            throw ('Source changed during verification: ' + $h.Path)
        }
    }
    Note 'PASS sources unchanged across build and checks'

    $exeHash = (Get-FileHash -LiteralPath $Exe -Algorithm SHA256).Hash
    $summary.ExecutableHash = $exeHash
    [pscustomobject]@{ Path = $Exe; Hash = $exeHash } | ConvertTo-Json |
        Set-Content -LiteralPath (Join-Path $release 'binary.json') -Encoding UTF8
    Write-Output ('BINARY ' + $Exe + ' ' + $exeHash)

    # ---- 5. protect the user's kept files ---------------------------------
    # The app keeps into <exe directory>\store. Save whatever is there, then
    # clear the two names so a stale file cannot pass for a fresh keep.
    New-Item -ItemType Directory -Force (Join-Path $release 'store-before') | Out-Null
    $pngPath = Join-Path $storeDir 'glow.png'
    $icoPath = Join-Path $storeDir 'glow.ico'
    $hadPng = Test-Path -LiteralPath $pngPath
    $hadIco = Test-Path -LiteralPath $icoPath
    if ($hadPng) { $savedPng = Join-Path $release 'store-before/glow.png'; Copy-Item -LiteralPath $pngPath -Destination $savedPng -Force; Remove-Item -LiteralPath $pngPath -Force }
    if ($hadIco) { $savedIco = Join-Path $release 'store-before/glow.ico'; Copy-Item -LiteralPath $icoPath -Destination $savedIco -Force; Remove-Item -LiteralPath $icoPath -Force }
    Write-Output ('STORE ' + $storeDir + ' had glow.png=' + $hadPng + ' glow.ico=' + $hadIco + ' (cleared for this run)')

    # ---- 6. who was already running ---------------------------------------
    $foreign = @(Get-Process -Name 'Trio' -ErrorAction SilentlyContinue | ForEach-Object { $_.Id })
    Write-Output ('PRE-EXISTING Trio processes: ' + $(if ($foreign.Count) { $foreign -join ',' } else { 'none' }) + ' (never touched by this script)')

    # ---- 7. start the actual executable -----------------------------------
    $start = @{
        FilePath = $Exe
        ArgumentList = 'fields/glow.trio'
        WorkingDirectory = $repo
        PassThru = $true
        RedirectStandardOutput = (Join-Path $release 'app.stdout.log')
        RedirectStandardError = (Join-Path $release 'app.stderr.log')
    }
    if (-not $ShowWindow) { $start['WindowStyle'] = 'Hidden' }
    $app = Start-Process @start
    # Cache the handle now: a reattached Get-Process cannot read ExitCode.
    $appHandle = $app.Handle
    $summary.Pid = $app.Id
    if ($foreign -contains $app.Id) { throw 'Refusing to continue: launched pid collides with a pre-existing process' }

    if (-not $app.WaitForInputIdle($waitMs)) { throw 'App never became input-idle' }
    Start-Sleep -Milliseconds 900
    $app.Refresh()
    if ($app.HasExited) { throw ('App exited before verification, code ' + $app.ExitCode) }

    # ---- 8. the window it actually opened ---------------------------------
    $window = [ReleaseWindow]::Find($app.Id)
    if ($window -eq [IntPtr]::Zero) { throw 'No window owned by the launched process' }
    $title = [ReleaseWindow]::Title($window)
    $rect = [ReleaseWindow]::Rect($window)
    $summary.WindowTitle = $title
    if ($rect.Count -eq 4) { $summary.WindowRect = ($rect -join ',') }
    Write-Output ('START pid=' + $app.Id + ' hwnd=' + $window + ' title=' + $title +
                  ' rect=' + $summary.WindowRect + ' visible=' + [ReleaseWindow]::Visible($window) +
                  ' responding=' + $app.Responding)
    if ($title -ne $expectedTitle) { throw ('Unexpected window title: ' + $title) }
    if (-not $app.Responding) { throw 'Window is not responding' }
    if ($rect.Count -ne 4 -or $rect[2] -lt 200 -or $rect[3] -lt 200) { throw ('Degenerate window rectangle: ' + ($rect -join ',')) }
    Note 'PASS actual executable opened a responsive glow window'

    if ($ShowWindow) {
        try {
            Add-Type -AssemblyName System.Drawing
            $shot = New-Object Drawing.Bitmap $rect[2], $rect[3]
            try {
                $gfx = [Drawing.Graphics]::FromImage($shot)
                $printed = $false
                $hdc = $gfx.GetHdc()
                try { $printed = [ReleaseWindow]::Print($window, $hdc) } finally { $gfx.ReleaseHdc($hdc); $gfx.Dispose() }
                # A blank render is not evidence: only keep a picture with content.
                $seen = @{}
                for ($sx = 4; $sx -lt $shot.Width; $sx += 37) {
                    for ($sy = 4; $sy -lt $shot.Height; $sy += 37) { $seen[$shot.GetPixel($sx, $sy).ToArgb()] = $true }
                }
                if ($printed -and $seen.Count -gt 1) {
                    $shot.Save((Join-Path $release 'window.png'), [Drawing.Imaging.ImageFormat]::Png)
                    Write-Output ('CAPTURE window.png - the window rendered itself via PrintWindow, ' + $seen.Count + ' distinct sampled colours')
                } else {
                    Write-Output ('WARN window render was blank or refused (printed=' + $printed + ', colours=' + $seen.Count + '); no capture saved')
                }
            } finally { $shot.Dispose() }
        } catch {
            Write-Output ('WARN window capture failed: ' + $_.Exception.Message)
        }
    }

    # ---- 9. what it kept ---------------------------------------------------
    foreach ($needed in @($pngPath, $icoPath)) {
        if (-not (Test-Path -LiteralPath $needed)) { throw ('App did not keep ' + $needed) }
    }
    Add-Type -AssemblyName System.Drawing
    $bitmap = [Drawing.Bitmap]::FromFile($pngPath)
    try {
        Write-Output ('KEPT ' + $bitmap.Width + 'x' + $bitmap.Height + ' ' + $bitmap.PixelFormat)
        if ($bitmap.Width -ne 256 -or $bitmap.Height -ne 256) { throw 'Kept PNG is not 256 x 256' }
    } finally { $bitmap.Dispose() }

    $png = [IO.File]::ReadAllBytes($pngPath)
    $ico = [IO.File]::ReadAllBytes($icoPath)
    $summary.KeptPngBytes = $png.Length
    if ($ico.Length -ne $png.Length + 22) { throw 'ICO is not a 22-byte header plus the PNG payload' }
    for ($i = 0; $i -lt $png.Length; $i++) {
        if ($ico[$i + 22] -ne $png[$i]) { throw ('ICO payload differs from the PNG at byte ' + $i) }
    }
    Note 'PASS kept 256 PNG and byte-identical ICO payload'

    # The harness keeps the same picture through the same painter. If this run
    # produced it, the released binary must agree with it byte for byte.
    $harness = Join-Path $repo 'artifacts/pictures/checks/store/glow.png'
    if ((Test-Path -LiteralPath $harness) -and -not $SkipTests) {
        $a = (Get-FileHash -LiteralPath $harness -Algorithm SHA256).Hash
        $b = (Get-FileHash -LiteralPath $pngPath -Algorithm SHA256).Hash
        Write-Output ('CROSS-CHECK harness=' + $a + ' app=' + $b)
        if ($a -ne $b) { throw 'The running executable kept different pixels than the checked painter' }
        Note 'PASS running executable keeps the same bytes as the checked painter'
    } else {
        Write-Output 'SKIP harness cross-check (suites not run in this invocation)'
    }

    New-Item -ItemType Directory -Force (Join-Path $release 'store-after') | Out-Null
    Copy-Item -LiteralPath $pngPath -Destination (Join-Path $release 'store-after/glow.png') -Force
    Copy-Item -LiteralPath $icoPath -Destination (Join-Path $release 'store-after/glow.ico') -Force

    # ---- 10. close only what we started ------------------------------------
    [ReleaseWindow]::Close($window)
    if (-not $app.WaitForExit($waitMs)) { throw 'App did not close gracefully in time' }
    $summary.ExitCode = $app.ExitCode
    Write-Output ('EXIT=' + $app.ExitCode)
    if ($app.ExitCode -ne 0) { throw ('App exited with ' + $app.ExitCode) }
    Note 'PASS graceful close and zero exit code'

    Write-Output '---- app stdout ----'
    Get-Content -LiteralPath (Join-Path $release 'app.stdout.log')
    Write-Output '---- app stderr ----'
    Get-Content -LiteralPath (Join-Path $release 'app.stderr.log')

    if ($rehearsal) {
        Write-Output ('REHEARSAL COMPLETE - NOT A RELEASE VERIFICATION - ' + $release)
    } else {
        Write-Output ('RELEASE VERIFICATION PASS ' + $release)
    }
} finally {
    # Graceful only, and only our own process. No Stop-Process, no name sweep.
    if ($app -ne $null) {
        try {
            $app.Refresh()
            if (-not $app.HasExited) {
                Write-Output ('CLEANUP asking pid ' + $app.Id + ' to close')
                if ($window -ne [IntPtr]::Zero) { [ReleaseWindow]::Close($window) } else { $app.CloseMainWindow() | Out-Null }
                if (-not $app.WaitForExit($waitMs)) {
                    Write-Output ('WARN pid ' + $app.Id + ' is still running and was NOT killed. Close it yourself.')
                }
            }
        } catch { Write-Output ('WARN cleanup could not reach the process: ' + $_.Exception.Message) }
    }
    # Put the user's store back exactly as it was found.
    try {
        if ($KeepStore) {
            $summary.StoreRestored = 'left in place (-KeepStore)'
        } elseif ($storeDir -and (Test-Path -LiteralPath $storeDir)) {
            $pngPath = Join-Path $storeDir 'glow.png'
            $icoPath = Join-Path $storeDir 'glow.ico'
            $did = @()
            if ($hadPng) { Copy-Item -LiteralPath $savedPng -Destination $pngPath -Force; $did += 'restored glow.png' }
            elseif (Test-Path -LiteralPath $pngPath) { Remove-Item -LiteralPath $pngPath -Force; $did += 'removed the glow.png this run created' }
            if ($hadIco) { Copy-Item -LiteralPath $savedIco -Destination $icoPath -Force; $did += 'restored glow.ico' }
            elseif (Test-Path -LiteralPath $icoPath) { Remove-Item -LiteralPath $icoPath -Force; $did += 'removed the glow.ico this run created' }
            $summary.StoreRestored = $(if ($did.Count) { $did -join '; ' } else { 'nothing to restore' })
        }
        if ($summary.StoreRestored) { Write-Output ('STORE ' + $summary.StoreRestored) }
    } catch { Write-Output ('WARN could not restore ' + $storeDir + ': ' + $_.Exception.Message) }

    try { ([pscustomobject]$summary) | ConvertTo-Json -Depth 4 | Set-Content -LiteralPath (Join-Path $release 'result.json') -Encoding UTF8 } catch { }
    Pop-Location
    Stop-Transcript | Out-Null
}

param([string]$ApplicationDirectory)
$ErrorActionPreference='Stop'
if(-not $ApplicationDirectory){$ApplicationDirectory=Split-Path -Parent $MyInvocation.MyCommand.Path}
$base=[IO.Path]::GetFullPath($ApplicationDirectory)
try {
 foreach($name in @('ffmpeg','ffprobe')) {
    $local=Join-Path $base ("tools/cut-media/$name.exe")
    if(Test-Path -LiteralPath $local){$binary=$local}
    else {
        $command=Get-Command ($name+'.exe') -CommandType Application -ErrorAction SilentlyContinue
        if(-not $command){throw "Missing $name. Install matching FFmpeg/ffprobe 8.x on PATH or place both executables in '$base\tools\cut-media'. No backend binaries are redistributed in this package."}
        $binary=$command.Source
    }
    $version=@(& $binary -version)
    if($LASTEXITCODE -ne 0){throw "$name at '$binary' could not run. Supply a working matching FFmpeg/ffprobe build."}
    Write-Output "$name location: $binary"
    Write-Output $version[0]
 }
 Write-Output 'PASS backend discovery. Tested build: FFmpeg/ffprobe 8.1.2 with libx264/AAC. Other builds need decoded verification.'
 exit 0
} catch { Write-Output ('BACKEND ERROR: '+$_.Exception.Message); exit 1 }

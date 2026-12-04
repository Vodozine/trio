param([string]$Out = "$PSScriptRoot/../../artifacts/cut-media/prototype")
$ErrorActionPreference='Stop'
New-Item -ItemType Directory -Force $Out | Out-Null
function Run([string[]]$A) { & ffmpeg -hide_banner -loglevel error -y @A; if($LASTEXITCODE -ne 0){throw "ffmpeg failed $LASTEXITCODE"} }
Run @('-f','lavfi','-i','testsrc2=s=320x180:r=30:d=2','-c:v','libx264',"$Out/source.mp4")
Run @('-i',"$Out/source.mp4",'-vf','select=eq(n\,31)','-frames:v','1',"$Out/seek.png")
Run @('-i',"$Out/source.mp4",'-f','lavfi','-i','color=blue:s=160x90:r=30:d=2','-f','lavfi','-i','sine=frequency=440:sample_rate=48000:duration=2','-f','lavfi','-i','sine=frequency=880:sample_rate=48000:duration=2','-filter_complex','[0:v][1:v]overlay=x=80:y=45[v];[2:a][3:a]amix=inputs=2:normalize=0[a]','-map','[v]','-map','[a]','-c:v','libx264','-pix_fmt','yuv420p','-c:a','aac',"$Out/overlap-mix.mp4")
& ffprobe -v error -show_entries stream=codec_name,width,height,nb_frames,sample_rate -of compact "$Out/overlap-mix.mp4"
Run @('-i',"$Out/overlap-mix.mp4",'-vf','select=eq(n\,31)','-frames:v','1',"$Out/overlap.png")
Run @('-i',"$Out/overlap-mix.mp4",'-map','0:a','-c:a','pcm_s16le',"$Out/mix.wav")
Write-Output 'PROTOTYPE PASS: decode, exact frame 31, overlapping video, two-tone audio, H264/AAC export decoded.'

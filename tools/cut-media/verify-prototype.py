"""Independent decoded evidence for prototype.ps1 and the engine smoke run."""
import json, math, pathlib, struct, subprocess, wave
root=pathlib.Path(__file__).resolve().parents[2]/'artifacts/cut-media/prototype'
def run(*args): return subprocess.check_output(args)
def rgb(path,frame=0):
    return run('ffmpeg','-v','error','-i',str(path),'-vf',f'select=eq(n\\,{frame})','-frames:v','1','-pix_fmt','rgb24','-f','rawvideo','pipe:1')
def tone(samples,hz,rate):
    return 2*abs(sum(v*complex(math.cos(2*math.pi*hz*i/rate),-math.sin(2*math.pi*hz*i/rate)) for i,v in enumerate(samples)))/len(samples)
source=rgb(root/'source.mp4',31); seek=rgb(root/'seek.png'); assert source==seek, 'exact frame seek mismatch'
overlap=rgb(root/'overlap-mix.mp4',31); p=(90*320+160)*3; red,green,blue=overlap[p:p+3]; assert blue>180 and red<30 and green<30,(red,green,blue)
with wave.open(str(root/'mix.wav')) as w:
    rate=w.getframerate(); channels=w.getnchannels(); values=struct.unpack('<'+'h'*(w.getnframes()*channels),w.readframes(w.getnframes())); samples=[v/32768 for v in values[::channels]][rate//2:rate]
a,b=tone(samples,440,rate),tone(samples,880,rate); assert a>.08 and b>.08,(a,b)
print(f'PASS exact decoded frame 31; overlay center RGB={red,green,blue}; independent 440/880Hz amplitudes={a:.4f}/{b:.4f}')
if (root/'engine.mp4').exists():
    probe=json.loads(run('ffprobe','-v','error','-show_streams','-of','json',str(root/'engine.mp4')))
    v=next(s for s in probe['streams'] if s['codec_type']=='video'); assert (v['width'],v['height'],int(v['nb_frames']))==(1920,1080,60)
    expected=rgb(root/'engine-frame.png'); actual=rgb(root/'engine.mp4',31)
    # Lossy encode should be close to the exact composited preview, throughout image.
    mae=sum(abs(a-b) for a,b in zip(expected,actual))/len(expected); assert mae<6,mae
    with wave.open(str(root/'engine.wav')) as w: assert w.getnframes()==96000 and w.getnchannels()==2 and w.getframerate()==48000
    print(f'PASS 1080p/60 frames; preview/export RGB mean error={mae:.3f}; WAV exactly 96000 stereo samples')


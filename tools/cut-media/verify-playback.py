"""Check a prepared playback cache with the independent export oracle."""
import importlib.util
from pathlib import Path
import subprocess
import sys
from fractions import Fraction
root=Path(__file__).resolve().parents[2]
spec=importlib.util.spec_from_file_location('oracle',root/'tests/cut/verify_export.py')
oracle=importlib.util.module_from_spec(spec); spec.loader.exec_module(oracle)
cache=Path(sys.argv[1])
raw=subprocess.check_output(['ffmpeg','-v','error','-framerate','30','-i',str(cache/'frame%09d.jpg'),'-vf','scale=320:180','-pix_fmt','rgb24','-f','rawvideo','pipe:1'])
size=320*180*3
frames=[raw[i:i+size] for i in range(0,len(raw),size)]
left,right=oracle.decode_audio(cache/'audio.wav')
result=oracle.analyze(frames,left,right,'composite',Fraction(30))
print('PASS prepared playback: frames=%d PCM samples=%d sync error=%gs'%(len(frames),len(left),result['sync_error_seconds']))

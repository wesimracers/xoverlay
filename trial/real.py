"""Fetches what one Brazilian says in the free collection EdAcc (CC BY-SA), as sound files with their texts."""
import json,urllib.request,urllib.parse,os,sys,re,io,time
import numpy as np, soundfile as sf
from scipy.signal import resample_poly
from math import gcd
import wave
folder=sys.argv[1]; os.makedirs(folder,exist_ok=True); out=[]
def get(u):
    for i in range(6):
        try: return urllib.request.urlopen(u,timeout=60).read()
        except Exception as e: print(e); time.sleep(6)
q=urllib.parse.urlencode(dict(dataset='edinburghcstr/edacc',config='default',split='validation',where="\"accent\"='Brazilian'",length=100))
for r in json.loads(get('https://datasets-server.huggingface.co/filter?'+q))['rows']:
    t=re.sub(r'<[^>]*>','',r['row']['text']).strip(); 
    if 'IGNORE' in t or len(t.split())<3: continue
    x,a=sf.read(io.BytesIO(get(r['row']['audio'][0]['src'])),dtype='float32'); x=x.mean(1) if x.ndim>1 else x; g=gcd(a,16000); x=resample_poly(x,16000//g,a//g)
    if len(x)>16000*20: continue
    f=f"{folder}/{r['row_idx']}.wav"; w=wave.open(f,'wb'); w.setnchannels(1); w.setsampwidth(2); w.setframerate(16000); w.writeframes((np.clip(x,-1,1)*32767).astype(np.int16).tobytes()); w.close()
    out.append(dict(file=f,id=len(out),lang='en',said=t,case='usual',voice='a person',level=0,sec=round(len(x)/16000,2)))
json.dump(out,open(folder+'/list.json','w')); print(len(out),'sentences of a person,',round(sum(o['sec'] for o in out)),'s')

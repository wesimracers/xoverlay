"""Lets one recogniser write down the clips. listen.py <kind> <model folder> <clips folder> <out.jsonl> <threads> [every nth] [options as json]"""
import sys,json,time,wave,os
import numpy as np, sherpa_onnx as s
kind,m,folder,target,threads=sys.argv[1:6]; m+='/'; threads=int(threads); nth=int(sys.argv[6]) if len(sys.argv)>6 else 1; more=json.loads(sys.argv[7]) if len(sys.argv)>7 else {}
hot={}
if 'hot' in more:
    h=json.load(open(more.pop('hot'),encoding='utf8')); hot={k:'/'.join(dict.fromkeys(w for x in v.split('|') for w in (x,x[0].upper()+x[1:]))) for k,v in h.items()}
def mem(k='VmRSS'): return next(int(l.split()[1])//1024 for l in open('/proc/self/status') if l.startswith(k))
O=s.OfflineRecognizer; made={}
def ears(lang):
    if kind!='turbo': lang=''
    if lang not in made:
        t=time.time()
        if kind in ('v3','ultra'): made[lang]=O.from_transducer(encoder=m+'encoder.int8.onnx',decoder=m+'decoder.int8.onnx',joiner=m+'joiner.int8.onnx',tokens=m+'tokens.txt',num_threads=threads,model_type='nemo_transducer',**more)
        elif kind=='nano': from nano import Nano; made[lang]=Nano(m,threads)
        elif kind=='turbo': made[lang]=O.from_whisper(encoder=m+'turbo-encoder.int8.onnx',decoder=m+'turbo-decoder.int8.onnx',tokens=m+'turbo-tokens.txt',language=lang,num_threads=threads,**{'tail_paddings':1000,**more})
        print(kind,lang,'loaded in %.1f s, %d MB'%(time.time()-t,mem()),flush=True)
    return made[lang]
def hear(x,lang,full='en'):
    r=ears(lang); t=time.time(); c=time.process_time()
    if kind=='nano':
        class R: pass
        a=R(); a.text,p=r.hear(x,lang); a.ys_log_probs=np.log(np.maximum(p,1e-4)) if p else None; return a,time.time()-t,time.process_time()-c
    st=r.create_stream(hotwords=hot[full]) if hot else r.create_stream(); st.accept_waveform(16000,x)
    if kind=='turbo': st.set_option('max_tokens_per_second','12')
    r.decode_stream(st); return st.result,time.time()-t,time.process_time()-c
def load(f):
    w=wave.open(f); return np.frombuffer(w.readframes(w.getnframes()),np.int16).astype(np.float32)/32768
import glob
L=[o for f in sorted(glob.glob(folder+'/list*.json')) for o in json.load(open(f))]; ordered=sorted(L,key=lambda o:(o['lang'],o['id'],o['case']))
three=np.resize(np.concatenate([load(o['file']) for o in ordered[:3]]),48000)
hear(three,'en'); took=sorted(hear(three,'en')[1] for _ in range(7)); print(kind,'3 s of sound with',threads,'threads: %.2f s (best %.2f)'%(took[3],took[0]),flush=True)
out=open(target,'w',encoding='utf8'); last=''
for o in ordered:
    if (o['id']+['usual','loud','late','mumbled'].index(o['case']))%nth: continue
    lang=o['lang'][:2]
    if kind=='turbo' and lang!=last: made.clear(); last=lang
    x=load(o['file']); r,wall,cpu=hear(x,lang,o['lang']); p=[float(np.exp(v)) for v in (lambda q: q if q is not None else [])(getattr(r,'ys_log_probs',None))]
    out.write(json.dumps({**{k:o[k] for k in ('id','lang','case','voice','level','said','sec')},'heard':r.text.strip(),'took':round(wall,3),'cpu':round(cpu,3),'sure':round(float(np.exp(np.mean(np.log(np.maximum(p,1e-4))))),3) if p else None},ensure_ascii=False)+'\n')
print(kind,'most memory %d MB'%mem('VmHWM'),flush=True)

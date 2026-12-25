"""Cohere Transcribe 2 Nano without the engine that does not know it yet: its features and its loop, straight on onnxruntime."""
import numpy as np, onnxruntime as ort, re
def melbank(sr=16000,n=512,m=128,lo=0.,hi=8000.):
    f=lambda h: np.where(h<1000,h/(200/3),15+np.log(np.maximum(h,1e-9)/1000)/(np.log(6.4)/27)); g=lambda z: np.where(z<15,z*200/3,1000*np.exp((z-15)*np.log(6.4)/27))
    p=g(np.linspace(f(np.array(lo)),f(np.array(hi)),m+2)); q=np.arange(n//2+1)*sr/n; w=np.maximum(0,np.minimum((q[None]-p[:-2,None])/(p[1:-1]-p[:-2])[:,None],(p[2:,None]-q[None])/(p[2:]-p[1:-1])[:,None]))
    return w*(2/(p[2:]-p[:-2]))[:,None]
W=melbank(); H=np.zeros(512); H[56:456]=.5-.5*np.cos(2*np.pi*np.arange(400)/399)
def features(x):
    x=np.concatenate([x[:1],x[1:]-.97*x[:-1]]).astype(np.float64); y=np.pad(x,256); n=1+len(x)//160; f=np.stack([y[i*160:i*160+512]*H for i in range(n)]); s=np.abs(np.fft.rfft(f,512))**2
    m=np.log(s@W.T+2**-24); n=len(x)//160; m=m[:max(n,1)]; return ((m-m.mean(0))/(m.std(0,ddof=1)+1e-5)).T[None].astype(np.float32)
class Nano:
    def __init__(self,d,threads):
        o=ort.SessionOptions(); o.intra_op_num_threads=threads; o.inter_op_num_threads=1; self.e,self.d=[ort.InferenceSession(d+f,o,providers=['CPUExecutionProvider']) for f in ('cohere-encoder.int8.onnx','cohere-decoder.int8.onnx')]
        self.t={}; self.i={}
        for l in open(d+'tokens.txt',encoding='utf8'):
            a=l.rstrip('\n').rsplit(' ',1); self.t[int(a[1])]=a[0]; self.i[a[0]]=int(a[1])
    def text(self,ids):
        b=b''
        for i in ids:
            s=self.t[i]
            if re.fullmatch(r'<0x[0-9A-F]{2}>',s): b+=bytes([int(s[3:5],16)])
            elif not s.startswith('<|'): b+=s.replace('\u2581',' ').encode()
        return b.decode('utf8','replace').strip()
    def hear(self,x,lang,mode='verbatim',most=60,hint=''):
        k,v=self.e.run(None,{'mel':features(x)}); a=np.zeros((4,1,4,1024,128),np.float32); c=np.zeros_like(a)
        ids=[self.i[s] for s in ('\u2581','<|startofcontext|>','<|startoftranscript|>','<|pnc|>',f'<|{mode}|>',f'<|{lang}|>' if lang else '<|unklang|>')]; at=0; out=[]; p=[]; end=self.i['<|endoftext|>']; now=np.array([ids],np.int64)
        while len(out)<most:
            l,a,c=self.d.run(None,{'tokens':now,'in_n_layer_self_k_cache':a,'in_n_layer_self_v_cache':c,'n_layer_cross_k':k,'n_layer_cross_v':v,'offset':np.array(at,np.int64)}); at+=now.shape[1]; z=l[0,-1].astype(np.float64); z-=z.max(); q=np.exp(z); q/=q.sum(); i=int(q.argmax())
            if i==end: break
            out.append(i); p.append(float(q[i])); now=np.array([[i]],np.int64)
        return self.text(out),p
if __name__=='__main__':
    import json,wave,time
    n=Nano('models/nano/',4); print(len(n.t),[s for s in n.i if s.startswith('<|')][:40],flush=True)
    for o in json.load(open('clips/try/list.json'))[:28:2]:
        w=wave.open(o['file']); x=np.frombuffer(w.readframes(w.getnframes()),np.int16).astype(np.float32)/32768; t=time.time(); r,p=n.hear(x,o['lang'][:2]); print(o['case'],o['voice'],o['level'],'|',o['said'],'|',r,'| %.2f'%np.exp(np.mean(np.log(p or [1e-4]))),'%.2f s'%(time.time()-t),flush=True)

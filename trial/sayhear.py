"""On GitHub's machine: speaks sentences with free voices, puts engine noise under them and lets the recogniser write them down.
sayhear.py say <sentences.tsv> <folder> <set 0|1> | sayhear.py hear <folder> <out.jsonl> <variant>"""
import sys,os,json,time,wave,zlib,glob
import numpy as np
R=16000
VOICES={'en':(['en_US-norman-medium','en_US-kristin-medium'],['en_US-john-medium','en_US-joe-medium']),'pt-BR':(['pt_BR-faber-medium'],['pt_BR-cadu-medium','pt_BR-jeff-medium']),'pt-PT':(['pt_PT-tugao-medium'],['pt_PT-tugao-medium']),
 'es-ES':(['es_ES-davefx-medium'],['es_ES-carlfm-x_low']),'es-419':(['es_MX-ald-medium'],['es_MX-claude-high'])}
def engine(n,rng):
    """A racing engine that is revved and shifted, tyres and wind."""
    t=np.arange(n)/R; cyl=rng.choice([6,8,10]); top=rng.uniform(6500,9500); low=top*rng.uniform(.55,.75); gear=rng.uniform(.9,2.2); at=rng.uniform(0,gear)
    phase=((t+at)%gear)/gear; rpm=low+(top-low)*phase**.8; f=rpm/60*cyl/2; ph=2*np.pi*np.cumsum(f)/R
    e=sum(np.sin(k*ph+k*k)*(1+.2*np.sin(2*np.pi*rng.uniform(3,9)*t))/k**.9 for k in np.arange(.5,12,.5)); e*=.75+.25*phase
    nz=rng.normal(0,1,n); wind=np.convolve(nz,np.ones(12)/12,'same'); hiss=nz-np.convolve(nz,np.ones(4)/4,'same')
    e=e/np.std(e)+.35*wind/np.std(wind)+.12*hiss/np.std(hiss)
    return e/np.std(e)
def active(x):
    p=np.array([np.mean(x[i:i+320]**2) for i in range(0,len(x)-319,320)]); return np.sqrt(np.mean(p[p>p.max()*.01]))
def save(f,x):
    w=wave.open(f,'wb'); w.setnchannels(1); w.setsampwidth(2); w.setframerate(R); w.writeframes((np.clip(x,-1,1)*32767).astype(np.int16).tobytes()); w.close()
def say(tsv,folder,which):
    import sherpa_onnx as s
    from scipy.signal import resample_poly
    os.makedirs(folder,exist_ok=True); made={}; out=[]
    for line in open(tsv,encoding='utf8'):
        i,lang,text,mean,name=line.rstrip('\n').split('\t'); rng=np.random.default_rng(zlib.crc32(f'{i}{which}'.encode()))
        vs=VOICES[lang][which]; v=vs[int(i)%len(vs)]
        if v not in made:
            d='tts/vits-piper-'+v+'/'; made[v]=s.OfflineTts(s.OfflineTtsConfig(model=s.OfflineTtsModelConfig(vits=s.OfflineTtsVitsModelConfig(model=glob.glob(d+'*.onnx')[0],tokens=d+'tokens.txt',data_dir=d+'espeak-ng-data'),num_threads=4)))
        a=made[v].generate(text,sid=0,speed=float(rng.uniform(1.0,1.2))); x=np.array(a.samples,np.float32)
        if len(x)<800: continue
        if a.sample_rate!=R: x=resample_poly(x,R,a.sample_rate) if a.sample_rate!=22050 else resample_poly(x,320,441)
        x=x/active(x)*10**(-24/20); x=np.concatenate([np.zeros(int(R*rng.uniform(.15,.45))),x,np.zeros(int(R*.3))]); room=rng.normal(0,1,len(x))*10**(-68/20); e=engine(len(x),rng)*10**(-24/20)
        for db in (99,12,6):
            f=f'{folder}/{i}-{db}.wav'; save(f,x+room+(0 if db==99 else e*10**(-db/20))); out.append(dict(file=f,id=int(i),lang=lang,said=text,mean=mean,list=name,voice=v,db=db))
    json.dump(out,open(folder+'/list.json','w'))
    print(len(out),'clips')
def hear(folder,target,variant,part=0,parts=1):
    import sherpa_onnx as s
    m='model/'; more={}
    hot={}
    if variant.startswith('bp'): more=dict(blank_penalty=float(variant[2:]))
    if variant.startswith('hot'):
        more=dict(decoding_method='modified_beam_search',max_active_paths=4,hotwords_score=float(variant[3:]),modeling_unit='bpe',bpe_vocab='bpe.vocab')
        for l,w in json.load(open('hot.txt',encoding='utf8')).items(): w=w.split('|'); hot[l]='/'.join(dict.fromkeys(w+[x[0].upper()+x[1:] for x in w]))
    if variant=='beam': more=dict(decoding_method='modified_beam_search',max_active_paths=4)
    rec=s.OfflineRecognizer.from_transducer(encoder=m+'encoder.int8.onnx',decoder=m+'decoder.int8.onnx',joiner=m+'joiner.int8.onnx',tokens=m+'tokens.txt',num_threads=2,model_type='nemo_transducer',**more)
    pad=dict(pad=.4,pad2=.8).get(variant,0); out=open(target,'w',encoding='utf8')
    for one in json.load(open(folder+'/list.json'))[part::parts]:
        w=wave.open(one['file']); x=np.frombuffer(w.readframes(w.getnframes()),np.int16).astype(np.float32)/32768
        if pad: x=np.concatenate([np.zeros(int(R*pad),np.float32),x,np.zeros(int(R*pad),np.float32)])
        if variant.startswith('hp'):
            from numpy.fft import rfft,irfft,rfftfreq
            f=rfft(x); q=rfftfreq(len(x),1/R); c=float(variant[2:]); f*=1/np.sqrt(1+(c/np.maximum(q,1))**8); x=irfft(f,len(x)).astype(np.float32)
        if variant.startswith('twice'):
            gap=float(variant[5:] or .3); x=np.concatenate([x,np.zeros(int(R*gap),np.float32),x])
        if variant.startswith('slow'):
            k=float(variant[4:]); x=np.interp(np.arange(0,len(x)-1,k),np.arange(len(x)),x).astype(np.float32)
        t=time.time(); st=rec.create_stream(hotwords=hot[one['lang']]) if hot else rec.create_stream(); st.accept_waveform(R,x); rec.decode_stream(st); r=st.result
        one.update(heard=r.text,probs=[round(float(np.exp(p)),3) for p in r.ys_log_probs],seconds=round(len(x)/R,2),took=round(time.time()-t,3)); out.write(json.dumps(one,ensure_ascii=False)+'\n')
    out.close()
if sys.argv[1]=='say': say(sys.argv[2],sys.argv[3],int(sys.argv[4]))
else: hear(sys.argv[2],sys.argv[3],sys.argv[4],int(sys.argv[5]) if len(sys.argv)>5 else 0,int(sys.argv[6]) if len(sys.argv)>6 else 1)

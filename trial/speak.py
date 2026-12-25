"""Makes what a driver says: Brazilian English, Brazilian Portuguese, Spanish; several voices, engine, a press that comes late, mumbling.
speak.py <said.tsv> <folder>"""
import sys,os,re,json,wave,zlib,subprocess
import numpy as np, onnxruntime as ort
from scipy.signal import resample_poly, butter, sosfilt
from math import gcd
R=16000
V=ort.SessionOptions(); V.intra_op_num_threads=2
PIPER={'faber':'voices/pt_BR-faber-medium.onnx','cadu':'voices/pt_BR-cadu-medium.onnx','jeff':'voices/pt_BR-jeff-medium.onnx','davefx':'voices/es_ES-davefx-medium.onnx','claude':'voices/es_MX-claude-high.onnx'}
K='voices/kokoro/'
made={}
def piper(name,ipa,speed,rng):
    if name not in made: made[name]=(ort.InferenceSession(PIPER[name],V,providers=['CPUExecutionProvider']),json.load(open(PIPER[name]+'.json')))
    s,j=made[name]; m=j['phoneme_id_map']; ids=list(m['^'])
    for c in ipa:
        if c in m: ids+=m['_']+m[c]
    ids+=m['_']+m['$']
    x=s.run(None,{'input':np.array([ids],np.int64),'input_lengths':np.array([len(ids)],np.int64),'scales':np.array([.667,1/speed,.8],np.float32)})[0].reshape(-1)
    return x.astype(np.float32),j['audio']['sample_rate']
def kokoro(name,ipa,speed,rng):
    if 'k' not in made:
        s=ort.InferenceSession(K+'model.onnx',V,providers=['CPUExecutionProvider']); names=s.get_modelmeta().custom_metadata_map['speaker_names'].split(','); print(len(names),'voices',flush=True)
        tok={}
        for l in open(K+'tokens.txt',encoding='utf8'):
            a=l.rstrip('\n').rsplit(' ',1); tok[a[0]]=int(a[1])
        made['k']=(s,names,tok,np.fromfile(K+'voices.bin',np.float32).reshape(-1,510,1,256))
    s,names,tok,v=made['k']; ipa=ipa.replace('dʒ','ʤ').replace('tʃ','ʧ').replace('ts','ʦ')
    ids=[tok[c] for c in ipa if c in tok]
    i={a.name for a in s.get_inputs()}
    x=s.run(None,{('tokens' if 'tokens' in i else 'input_ids'):np.array([[0]+ids+[0]],np.int64),'style':v[names.index(name) if name in names else names.index('em_alex')][len(ids)],'speed':np.array([speed],np.float32)})[0].reshape(-1)
    return x.astype(np.float32),24000
def espeak(text,voice): return subprocess.run(['espeak-ng','-q','--ipa=1','-v',voice,text],capture_output=True,text=True).stdout.replace('\n',' ').strip()
def clauses(text): return re.findall(r'([^,.?!¿¡]+)([,.?!]*)',text)
VOWEL='aeiouɐɑɒɔəɛɪʊʌæɜɚ'
def brazil(word,level):
    """How somebody from Brazil says an English word. 1 = with his vowels, 2 = also with the little i behind a last consonant."""
    p=word.split('_'); out=[]
    for i,a in enumerate(p):
        mark=''.join(c for c in a if c in 'ˈˌ'); b=''.join(c for c in a if c not in 'ˈˌ'); first,last=i==0,i==len(p)-1; nxt=''.join(c for c in p[i+1] if c not in 'ˈˌ') if not last else ''
        b={'ð':'d','θ':'t' if first or level<2 else 'f','ɪ':'i','ᵻ':'i','iː':'i','ʊ':'u','uː':'u','æ':'ɛ','ʌ':'a','ɐ':'a','ə':'a' if not last or p[i-1:i] in (['ð'],) else 'a','ɚ':'eɾ','ɜː':'ɛɾ','ɑː':'ɔ','ɔː':'ɔ','ɛ':'ɛ','ɹ':'x' if first and level>1 else 'ɾ' if not first else 'ɹ','oʊ':'ow','aʊ':'aw','aɪ':'aj','eɪ':'ej','ɔɪ':'ɔj','ɾ':'ɾ','ŋ':'ŋ','aɪɚ':'ajeɾ','ɪɹ':'iɾ','ɛɹ':'ɛɾ','ɑːɹ':'aɾ','ɔːɹ':'ɔɾ','ʊɹ':'uɾ','əl':'ow','aɪə':'aja','oːɹ':'ɔɾ','iə':'ia'}.get(b,b)
        if b=='l' and (last or not any(c in VOWEL for c in nxt)): b='w'
        if b in ('t','d') and nxt in ('ɪ','iː','i','ᵻ'): b={'t':'tʃ','d':'dʒ'}[b]
        if b=='z' and last: b='s'
        if b=='m' and last and level>1: b='ŋ'
        out.append(mark+b)
        if last and level>1 and b and b[-1] in 'kpbɡfvtdʃʒ': out[-1]=(mark+{'t':'tʃ','d':'dʒ'}.get(b,b)); out.append('y' if False else 'i')
    if out and out[0].strip('ˈˌ')=='s' and len(out)>1 and out[1].strip('ˈˌ') and out[1].strip('ˈˌ')[0] in 'tpkmnlw' and level>0: out.insert(0,'i')
    return ''.join(out)
def sounds(text,lang,level):
    r=''
    for words,mark in clauses(text):
        if not words.strip(): continue
        if lang=='en':
            w=espeak(words,'en-us').split(' '); s=' '.join(brazil(x,level) if level else x.replace('_','') for x in w if x)
        else: s=espeak(words,{'pt-BR':'pt-br','es':'es' if level else 'es-419'}[lang]).replace('_','')
        r+=(' ' if r else '')+s+(mark[:1] or '')
    return r
def engine(n,rng):
    t=np.arange(n)/R; cyl=rng.choice([6,8,10]); top=rng.uniform(6500,9500); low=top*rng.uniform(.55,.75); gear=rng.uniform(.9,2.2); at=rng.uniform(0,gear)
    phase=((t+at)%gear)/gear; rpm=low+(top-low)*phase**.8; f=rpm/60*cyl/2; ph=2*np.pi*np.cumsum(f)/R
    e=sum(np.sin(k*ph+k*k)*(1+.2*np.sin(2*np.pi*rng.uniform(3,9)*t))/k**.9 for k in np.arange(.5,12,.5)); e*=.75+.25*phase
    nz=rng.normal(0,1,n); wind=np.convolve(nz,np.ones(12)/12,'same'); hiss=nz-np.convolve(nz,np.ones(4)/4,'same')
    e=e/np.std(e)+.35*wind/np.std(wind)+.12*hiss/np.std(hiss); return e/np.std(e)
def knocks(n,rng):
    """The wheel: its motor, the paddles, the button itself."""
    x=np.zeros(n)
    for a in [0,*rng.integers(0,max(1,n-1200),rng.integers(1,5))]:
        m=min(1200,n-a); x[a:a+m]+=(rng.normal(0,1,m)*np.exp(-np.arange(m)/90)+np.sin(2*np.pi*rng.uniform(70,220)*np.arange(m)/R)*np.exp(-np.arange(m)/350))*rng.uniform(.4,1)
    return x
def loud(x):
    p=np.array([np.mean(x[i:i+320]**2) for i in range(0,len(x)-319,320)]); return np.sqrt(np.mean(p[p>p.max()*.01]))
def filt(x,kind,f,n=2): return sosfilt(butter(n,f,kind,fs=R,output='sos'),x)
def save(f,x):
    w=wave.open(f,'wb'); w.setnchannels(1); w.setsampwidth(2); w.setframerate(R); w.writeframes((np.clip(x,-1,1)*32767).astype(np.int16).tobytes()); w.close()
SKIP=set()
VOICES={'en':['k:pm_alex','p:faber','k:pf_dora','p:cadu','k:pm_santa','p:jeff'],'pt-BR':['p:cadu','k:pm_alex','p:jeff','k:pf_dora','p:faber','k:pm_santa'],'es':['p:davefx','k:em_alex','p:claude','k:ef_dora','k:em_santa']}
CASES=['usual','loud','late','mumbled']
def main(tsv,folder,part,parts):
    os.makedirs(folder,exist_ok=True); out=[]; babble=[]
    for i,l in enumerate(open(tsv,encoding='utf8')):
        lang,text=l.rstrip('\n').split('\t')
        if i%parts!=part: continue
        for c,case in enumerate(CASES):
            rng=np.random.default_rng(zlib.crc32(f'{i}{case}'.encode())); vs=VOICES[lang]; v=vs[(i+c)%len(vs)]
            level=[1,2,1,0][(i*3+c)%4] if lang=='en' else 1 if v=='p:davefx' else 0
            speed=float(rng.uniform(1.0,1.15))*(1.17 if case=='mumbled' else 1)
            ipa=sounds(text,lang,level); x,a=(kokoro if v[0]=='k' else piper)(v[2:],ipa,speed,rng); g=gcd(a,R); x=resample_poly(x,R//g,a//g)
            k=np.where(np.abs(x)>np.abs(x).max()*.03)[0]; x=x[max(0,k[0]-160):k[-1]+800]
            x=x/loud(x)
            if case=='mumbled':
                # Hardly any lips: dull, the sounds run into each other, and it gets quieter towards the end.
                x=.35*x+.65*filt(x,'lowpass',1500); y=np.zeros_like(x)
                for d,q in ((0,.62),(190,.22),(410,.12),(730,.06)): y[d:]+=q*x[:len(x)-d]
                x=y*np.linspace(1,.55,len(y)); x=x/loud(x)
            if case=='late': x=x[int(R*rng.uniform(.12,.24)):]
            else: x=np.concatenate([np.zeros(int(R*rng.uniform(.12,.4))),x])
            x=np.concatenate([x,np.zeros(int(R*.28))]); n=len(x)
            x=filt(filt(x,'highpass',110),'lowpass',7000)
            db={'usual':14,'loud':4,'late':9,'mumbled':9}[case]; e=engine(n,rng)*10**(-db/20)
            if case=='loud':
                e+=knocks(n,rng)*.8
                if babble: b=babble[rng.integers(len(babble))]; b=np.resize(b,n); e+=filt(b,'lowpass',2500)*10**(-13/20)
            x=(x+e+rng.normal(0,1,n)*10**(-44/20))*10**(rng.uniform(-30,-19)/20)
            f=f'{folder}/{i:03d}-{case}.wav'; save(f,x); open(f[:-4]+'.txt','w',encoding='utf8').write(text)
            out.append(dict(file=f,id=i,lang=lang,said=text,case=case,voice=v,level=level,ipa=ipa,sec=round(n/R,2)))
            if case=='usual' and len(babble)<40: babble.append(x/loud(x))
        if i%20==0: print(i,flush=True)
    json.dump(out,open(f'{folder}/list-{part}.json','w'),ensure_ascii=False,indent=0); print(len(out),'clips,',round(sum(o['sec'] for o in out)/60,1),'minutes')
main(sys.argv[1],sys.argv[2],int(sys.argv[3]),int(sys.argv[4]))

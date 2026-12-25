"""Real noises, music, people who talk to somebody else, and real people who say one word: cut to what a press of the button gives."""
import csv,io,os,sys,tarfile,wave,zipfile,urllib.request,time,traceback
import numpy as np, soundfile as sf
R=16000; rng=np.random.default_rng(11); LANGS=['en','pt-BR','pt-PT','es-ES','es-419']; LENGTHS=[.55,.8,1.1,1.5,2,2.7,3.6,4.8]
H='https://huggingface.co/datasets/'
raw=open('clips.raw','wb'); lines=[]; at=0
def fetch(url,name):
    for i in range(8):
        try:
            with urllib.request.urlopen(urllib.request.Request(url,headers={'User-Agent':'test'}),timeout=60) as a, open(name,'wb') as f:
                while (b:=a.read(1<<20)): f.write(b)
            return name
        except Exception as e: print('again',name,e); time.sleep(15)
    raise IOError(name)
def to16(x,a):
    if x.ndim>1: x=x.mean(1)
    if a==R: return x.astype(np.float32)
    n=int(len(x)*R/a); f=np.fft.rfft(x); g=np.zeros(n//2+1,complex); k=min(len(f),len(g)); g[:k]=f[:k]; return (np.fft.irfft(g,n)*n/len(x)).astype(np.float32)
def put(x,name,lang,label,kind):
    global at
    p=(np.clip(x,-1,1)*32767).astype(np.int16); raw.write(p.tobytes()); lines.append(f'{name}\t{at}\t{len(p)}\t{lang}\t{label}\t{kind}'); at+=len(p)
def cuts(x,name,label,kind,count):
    for k in range(count):
        n=min(len(x),int(rng.choice(LENGTHS)*R)); a=int(rng.integers(0,len(x)-n+1)); put(x[a:a+n],f'{name}#{k}',LANGS[len(lines)%5],label,kind)
def part(what):
    t=time.time(); n=len(lines)
    try: what(); print(what.__name__,len(lines)-n,'clips',round(time.time()-t),'s',flush=True)
    except Exception: traceback.print_exc()
def noises():
    z=zipfile.ZipFile(fetch('https://codeload.github.com/karolpiczak/ESC-50/zip/refs/heads/master','esc.zip')); base='ESC-50-master/'
    for r in csv.DictReader(io.TextIOWrapper(z.open(base+'meta/esc50.csv'),'utf8')):
        w=wave.open(io.BytesIO(z.read(base+'audio/'+r['filename']))); x=np.frombuffer(w.readframes(w.getnframes()),np.int16).astype(np.float32)/32768
        cuts(to16(x,w.getframerate()),r['filename'],r['category'],'noise',1)
def words():
    t=tarfile.open(fetch('https://storage.googleapis.com/download.tensorflow.org/data/speech_commands_test_set_v0.02.tar.gz','sc.tgz')); seen={}
    for m in t:
        if not m.name.endswith('.wav'): continue
        word=m.name.split('/')[1]; seen[word]=seen.get(word,0)+1
        if word not in ('yes','no','_silence_') and seen[word]>20: continue
        x,a=sf.read(io.BytesIO(t.extractfile(m).read()),dtype='float32'); put(to16(x,a),m.name.split('/')[-1],'en',word,'noise' if word=='_silence_' else 'word')
def spoken(lang,url,want,others):
    t=tarfile.open(fetch(H+'MLCommons/ml_spoken_words/resolve/main/data/opus/'+url,lang+'.tgz')); seen=0
    for m in t:
        if not m.name.endswith('.opus'): continue
        word=m.name.split('/')[-1].split('_common_voice')[0]
        if word not in want:
            seen+=1
            if seen%others: continue
        elif word=='não' and rng.random()<.5: continue
        x,a=sf.read(io.BytesIO(t.extractfile(m).read()),dtype='float32'); put(to16(x,a),m.name.split('/')[-1],lang,word,'word')
def portuguese(): spoken('pt-BR','pt/test/audio/0.tar.gz',{'não','sim','volta','obrigado','quanto','quantas','frente','agora'},40)
def spanish(): spoken('es-ES','es/test/audio/2.tar.gz',{'vale','vuelta','vueltas'},40)
def music():
    import pyarrow.parquet as pq
    f=pq.ParquetFile(fetch(H+'benjamin-paine/free-music-archive-small/resolve/main/data/train-00003-of-00015.parquet','music.parquet')); n=0
    for b in f.iter_batches(batch_size=20):
        for r in b.to_pylist():
            try: x,a=sf.read(io.BytesIO(r['audio']['bytes']),dtype='float32')
            except Exception as e: print('music',e); continue
            k=int(rng.integers(0,max(1,len(x)-5*a))); cuts(to16(x[k:k+5*a],a),f'music{n}','music','noise',1); n+=1
        if n>=450: break
def people(lang):
    t=tarfile.open(fetch(H+f'google/fleurs/resolve/main/data/{lang}/audio/dev.tar.gz',lang+'.tgz')); n=0
    for m in t:
        if not m.name.endswith('.wav'): continue
        x,a=sf.read(io.BytesIO(t.extractfile(m).read()),dtype='float32'); cuts(to16(x,a),m.name.split('/')[-1],'people-'+lang,'people',1); n+=1
        if n>=250: break
def german(): people('de_de')
def brazilian(): people('pt_br')
for what in sys.argv[1].split(','): part(globals()[what])
raw.close(); open('clips.tsv','w',encoding='utf8',newline='\n').write('\n'.join(lines)+'\n'); print(len(lines),'clips',round(at/R/60),'minutes')
for f in ('esc.zip','sc.tgz','pt-BR.tgz','es-ES.tgz','music.parquet','de_de.tgz','pt_br.tgz'):
    if os.path.exists(f): os.remove(f)

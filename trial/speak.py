import sherpa_onnx as s,numpy as np,wave,os,sys,glob
R=16000
src=open(sys.argv[1],encoding='utf8').read(); exec(src[src.index('def engine('):src.index('def say(')])
def resample(x,a):
    n=int(len(x)*R/a); f=np.fft.rfft(x); g=np.zeros(n//2+1,complex); k=min(len(f),len(g)); g[:k]=f[:k]; return (np.fft.irfft(g,n)*n/len(x)).astype(np.float32)
Q={'en':('en_US-kristin-medium',[('How is my fuel?',99),("What's the gap to the car in front?",99),('How many laps are left?',12),('Do we box this lap?',99),('Who is behind me?',12),('ENGINE',0),('CLICKS',0),('What was my last lap?',6),('What position am I in?',99),('Remind me in three laps.',99),('Tell me when there are ten laps left.',99),('QUIET How is my fuel?',99),('LONG',99)]),
'pt-BR':('pt_BR-faber-medium',[('Quanta gasolina eu tenho?',99),('Qual a diferença pro carro da frente?',99),('Paro nesta volta?',99),('Quem tá atrás de mim?',12),('Quantas voltas faltam?',99),('ENGINE',0),('Me avisa quando faltarem dez voltas.',99)]),
'es-ES':('es_ES-davefx-medium',[('¿Cuánta gasolina tengo?',99),('¿Qué distancia tengo con el de delante?',99),('¿Paro en esta vuelta?',12),('¿Cuántas vueltas quedan?',99),('Avísame cuando queden diez vueltas.',99)])}
for lang,(v,lines) in Q.items():
    d='tts/vits-piper-'+v+'/'; t=s.OfflineTts(s.OfflineTtsConfig(model=s.OfflineTtsModelConfig(vits=s.OfflineTtsVitsModelConfig(model=glob.glob(d+'*.onnx')[0],tokens=d+'tokens.txt',data_dir=d+'espeak-ng-data'),num_threads=4)))
    os.makedirs('spoken/'+lang,exist_ok=True); rng=np.random.default_rng(7)
    for i,(text,db) in enumerate(lines,1):
        if text=='ENGINE': x=engine(2*R,rng)*10**(-30/20)
        elif text=='CLICKS': x=rng.normal(0,1,int(1.5*R))*10**(-68/20); x[4000:4060]+=.3; x[15000:15080]-=.25
        else:
            # LONG: somebody who does not come to an end. QUIET: a microphone that is 20 dB too quiet and whose silence is not zero.
            say=[l for l,_ in lines[:5]]*2 if text=='LONG' else [text.replace('QUIET ','')]; x=np.zeros(0,np.float32)
            for one in say: a=t.generate(one,sid=0,speed=1.1); y=np.array(a.samples,np.float32); x=np.concatenate([x,resample(y,a.sample_rate) if a.sample_rate!=R else y,np.zeros(int(.25*R),np.float32)])
            x=x/active(x)*10**(-24/20); x=np.concatenate([np.zeros(int(.25*R)),x,np.zeros(int(.2*R))])+rng.normal(0,1,len(x)+int(.25*R)+int(.2*R))*10**(-68/20)
            if db<99: x=x+engine(len(x),rng)*10**((-24-db)/20)
        if text.startswith('QUIET'): x=x*.1+.01
        save(f'spoken/{lang}/{i:02d}.wav',x); print(lang,i,text,db,round(len(x)/R,1),'s')

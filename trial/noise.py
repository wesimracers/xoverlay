"""Presses in which nobody says a word: an engine, a kerb, a click, breath, music, wind, silence. What does a recogniser make of them?"""
import sys,os,json,zlib,wave
import numpy as np
R=16000
src=open('speak.py',encoding='utf8').read(); a=src.index('def engine(n,rng)'); b=src.index('VOICES='); from scipy.signal import butter,sosfilt
import re
exec(src[a:b].split('\nSKIP=')[0])
def band(x,lo,hi):
    f=np.fft.rfft(x); q=np.fft.rfftfreq(len(x),1/R); f[(q<lo)|(q>hi)]=0; return np.fft.irfft(f,len(x))
folder,count=sys.argv[1],int(sys.argv[2]); os.makedirs(folder,exist_ok=True); kinds=['silence','hiss','engine','engine-hard','kerb','music','clicks','breath','squeal','wind','hum','bump','knocks']
for i in range(count):
    rng=np.random.default_rng(zlib.crc32(f'noise{i}'.encode())); kind=kinds[i%len(kinds)]; sec=float(rng.choice([.3,.45,.6,.8,1,1.3,1.7,2.2,3,4.5])); n=int(sec*R); t=np.arange(n)/R; level=float(rng.choice([-55,-45,-35,-25,-18])); room=rng.normal(0,1,n)*10**(-68/20)
    if kind=='silence': x=np.zeros(n); level=-90
    elif kind=='hiss': x=rng.normal(0,1,n)
    elif kind=='engine': x=engine(n,rng)
    elif kind=='engine-hard': x=engine(n,rng); at=rng.integers(0,max(1,n-1)); x[at:]*=rng.uniform(1.5,3); m=int(min(n-at,rng.uniform(.05,.2)*R)); x[at:at+m]*=.05
    elif kind=='kerb': x=engine(n,rng)*.5+band(rng.normal(0,1,n),60,900)*3*(np.sin(2*np.pi*rng.uniform(12,30)*t)>0)
    elif kind=='music':
        x=np.zeros(n); step=rng.uniform(.15,.5)
        for k in range(int(sec/step)+1):
            p=int(k*step*R); m=n-p
            if m<=0: break
            tt=np.arange(m)/R; f=110*2**(rng.integers(0,30)/12); x[p:]+=sum(np.sin(2*np.pi*f*h*tt)/h for h in (1,2,3,4))*np.exp(-tt*rng.uniform(2,8))
    elif kind=='clicks': x=knocks(n,rng)
    elif kind=='breath': x=band(rng.normal(0,1,n),300,4000)*np.clip(np.sin(2*np.pi*t/rng.uniform(.6,1.8)+rng.uniform(0,6)),0,1)
    elif kind=='squeal': x=engine(n,rng)*.6+np.sin(2*np.pi*np.cumsum(900+150*np.sin(2*np.pi*rng.uniform(2,6)*t)+rng.normal(0,40,n))/R)*np.clip(np.sin(2*np.pi*t/rng.uniform(.8,3)),0,1)*1.5
    elif kind=='wind': x=band(rng.normal(0,1,n),20,400)*(1+.7*np.sin(2*np.pi*rng.uniform(.3,1.5)*t))
    elif kind=='hum': x=sum(np.sin(2*np.pi*50*k*t+k)/k for k in range(1,9))
    elif kind=='knocks': x=engine(n,rng)*.3+knocks(n,rng)
    else: x=rng.normal(0,1,n)*.02; p=rng.integers(0,max(1,n-3000)); m=min(3000,n-p); x[p:p+m]+=np.sin(2*np.pi*rng.uniform(60,160)*np.arange(m)/R)*np.exp(-np.arange(m)/900)*3
    s=np.std(x); x=x/s*10**(level/20) if s>0 else x; x=x+room
    w=wave.open(f'{folder}/{i:04d}-{kind}.wav','wb'); w.setnchannels(1); w.setsampwidth(2); w.setframerate(R); w.writeframes((np.clip(x,-1,1)*32767).astype(np.int16).tobytes()); w.close()

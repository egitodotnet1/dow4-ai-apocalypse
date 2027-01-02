# Copyright 2026 Demeisen. SPDX-License-Identifier: LicenseRef-Demeisen-AIA-NoClaude-1.0
"""Rebuild the two mechanical banks from the eleven credited effects listed in Effects.tsv."""
import argparse
import csv
import hashlib
import io
from pathlib import Path
import struct
import wave
import zlib

import numpy as np
from scipy.signal import butter, resample_poly, sosfilt

RATE=48000
KEYS={'Arm','Catch','Coil','Kicker','Bank','Break','Fly','Weight','Hull','Blow','Distant'}

def frame(t):
    return round(t*RATE)

def norm(x,level=1.):
    return x*(level/(np.max(np.abs(x))+1e-12))

def band(x,lo,hi,n=2):
    return sosfilt(butter(n,[lo,hi],btype='bandpass',fs=RATE,output='sos'),x)

def pcm(x):
    return np.rint(np.clip(x,-.99996,.99996)*32768).astype('<i2').tobytes()

def fade(y,inward=.002,out=.14):
    y=y.copy()
    for a,s in ((y,inward),(y[::-1],out)):
        n=min(len(a),frame(s))
        if n:
            a[:n]*=np.sin(np.linspace(0,np.pi*.5,n))**2
    return y

def source(rate,channels,raw):
    data=np.frombuffer(raw,'<i2').reshape(-1,channels).mean(1)/32768.
    return data if rate==RATE else resample_poly(data,160,147)

def samples(folder):
    stock={}
    with Path(__file__).with_name('Effects.tsv').open(encoding='utf-8',newline='') as file:
        for row in csv.DictReader(file,delimiter='\t'):
            key=row['Key']
            path=(folder/row['Effect']).resolve()
            if key not in KEYS or key in stock or not path.is_relative_to(folder) or path.suffix!='.wav':
                raise ValueError(key)
            raw=path.read_bytes()
            if hashlib.sha256(raw).hexdigest()!=row['SHA256']:
                raise ValueError(key+' input checksum')
            with wave.open(io.BytesIO(raw),'rb') as w:
                if w.getsampwidth()!=2 or w.getnchannels() not in (1,2) or w.getframerate() not in (44100,48000):
                    raise ValueError(key+' format')
                stock[key]=source(w.getframerate(),w.getnchannels(),w.readframes(w.getnframes()))
    return stock

def build(stock):
    if set(stock)!=KEYS:
        raise ValueError('Incomplete effect library')
    packed={}
    log={}
    y=t=None

    def clip(name,seconds):
        nonlocal t,y
        t=np.arange(frame(seconds))/RATE
        y=np.zeros(t.size)
        log[name]=[]

    def lay(name,at,gain,rate=1,start=0,end=None,low=40,high=18000,attack=.003,tail=.14,shape=None):
        item=stock[name]
        w=item[frame(start):frame(end) if end else len(item)]
        if rate!=1:
            w=resample_poly(w,100,round(rate*100))
        first=frame(at)
        n=min(len(w),len(y)-first)
        if n<=frame(.015):
            raise ValueError(name+' is too short')
        part=fade(norm(band(w[:n],low,high)),attack,tail)
        if shape is not None:
            part*=shape[first:first+n]
        y[first:first+n]+=gain*part
        log[next(reversed(log))].append(name)

    def seal(level,release=.13):
        scaled=y/(np.std(y)+1.e-8)
        mixed=fade(np.tanh(scaled*.269),.0005,release)
        packed[next(reversed(log))]=norm(mixed,level)

    # Keep the ten locking points, the sonic crack and both impact materials.
    clip('Charge',4.8)
    u=t/4.8
    lay('Arm',0,.36,.78,high=5200)
    lay('Coil',0,.45,1.02,high=6300,low=95,attack=.079,shape=.22+.78*u**2)
    lay('Bank',.12,.67,1.0,5.35,None,60,5600,.36,.052,.24+.76*u)
    lay('Kicker',2.09,.59,.91,.06,None,145,13400,.18,.034,.57+.43*u)
    for i in range(10):
        delay=.59+3.14*((i+.55)/10)**.82
        lay('Catch',delay,.12+.009*i,.63+i*.025,.002,.155,195,7300,.003,.062)
    lay('Break',3.946,.47,.86,.004,None,800,14500,.061,.03)
    lay('Catch',4.407,.36,.75,.0,None,50,8600,.001,.114)
    seal(.70,.058)

    # Build a shared muzzle impulse. The rail reader begins 3408 samples into its cue.
    clip('Report',4.169)
    lay('Catch',0,.39,1.18,.004,.133,350,14300,.00025,.047)
    lay('Break',0,.51,1.32,.129,.68,1250,15800,.00024,.092)
    lay('Blow',.001,.95,.86,.073,None,40,13000,.00035,.32,np.exp(-1.35*t))
    lay('Weight',.003,.84,.62,.026,None,32,405,.00085,.28,np.exp(-1.2*t))
    lay('Fly',.014,.41,.8,.037,None,270,11400,.002,.25)
    lay('Arm',.178,.24,.7,.07,None,130,6400)
    lay('Distant',.085,.36,.73,.014,None,145,7600,.005,.44,np.exp(-.79*t))
    lay('Hull',.04,.26,.94,.53,4.9,30,1350,.014,.48,np.exp(-.95*t))
    impulse=y.copy()

    clip('Sonic',1.39)
    lay('Catch',0,.51,1.32,.005,.146,790,16500,.00032,.064)
    lay('Fly',.002,.91,1.11,.07,None,95,14700,.001,.19)
    lay('Weight',.004,.47,1.25,.06,None,47,420,.001,.18,np.exp(-4.85*t))
    lay('Break',.028,.325,1.26,.048,.79,980,13800,.001,.134)
    seal(.77,.127)

    for metal in (False,True):
        clip('Metal' if metal else 'Earth',3.89 if metal else 3.46)
        lay('Blow',0,.80 if metal else .58,.88 if metal else .68,.029,None,63,16500,.0007,.22)
        lay('Weight',.004,.78,.67,.045,None,29,540,.001,.3)
        lay('Hull',.035,.57 if metal else .42,.91,.287,3.79,42,4200,.008,.38,np.exp(-.69*t))
        lay('Distant',.069,.396,.86,.014,None,89,7800,.003,.37)
        if metal:
            lay('Break',.002,.69,.81,.075,None,1300,16500,.0008,.087)
            lay('Catch',.074,.58,.46,low=400,high=10400)
            lay('Arm',.31,.29,.66,low=160,high=7600)
        seal(.75,.23)

    # An inside and outside pair share the contact sample through the cockpit crossfade.
    def finish(x,db,peak=.84):
        x=fade(x,.00040,.245)
        rms=10.**(db/20.)
        scale=1.0/np.std(x)
        for _ in range(6):
            a=peak*np.tanh(x*scale*rms/peak)
            scale*=rms/np.std(a)
        return a*min(1.,peak/np.max(np.abs(resample_poly(a,4,1))))

    def pair(key,x,outer,inner):
        packed[key+'Out']=finish(x,outer)
        shell=band(x,42,1620,3)+.44*band(x,48,260)
        shell[360:]+=.19*shell[:-360]
        packed[key+'In']=finish(shell,inner,.77)
        log[key+'Out']=log[key+'In']=log.pop(key)

    for left in (True,False):
        key='Left' if left else 'Right'
        clip(key,2.19)
        lay('Catch',0,.70,.71 if left else .78,.008,.35,160,10100,.00034,.048)
        lay('Weight',.001,.92,.75 if left else .81,.036 if left else .050,None,38,315,.00053,.19,np.exp(-2.68*t))
        lay('Arm',.008,.81,.8 if left else .71,.145,None,82,5100,.00051,.26,np.exp(-1.36*t))
        lay('Hull',.012,.43,.84,1.63 if left else 1.99,4.15,28,690,.003,.25,np.exp(-2.42*t))
        lay('Catch',.197 if left else .173,.16,.55,.014,.31,185,6800)
        pair(key,y,-20.4 if left else -19.9,-21.1 if left else -20.8)

    clip('Piston',1.51)
    lay('Catch',0,.79,.94,.006,.235,130,11300,.00027,.047)
    lay('Arm',.0004,.89,.96,.17,None,38,7900,.00045,.21,np.exp(-1.14*t))
    lay('Fly',.006,.37,1.38,.059,None,720,11300,.002,.22)
    lay('Weight',.001,.38,.92,.038,None,42,220,.0013,.1,np.exp(-5*t))
    lay('Catch',.37,.18,.8,.006,.162,380,6600)
    pair('Piston',y,-20.3,-22.4)

    log['Railgun']=log['Report']
    pair('Railgun',impulse[:196704],-18.25,-18.35)
    packed['Report']=np.pad(finish(impulse[:196704],-22.0,.56),(3408,0))
    return packed,log

RAIL=['Charge','Report','Sonic','Earth','Metal']
HULL=[side+place for side in ['Left','Right','Piston','Railgun'] for place in ['Out','In']]

def encode(clips):
    raw=bytearray(struct.pack('<8sii',b'AIARAIL1',RATE,len(RAIL)))
    for slot,name in enumerate(RAIL):
        x=clips[name]
        raw.extend(struct.pack('<iii',slot,len(x),3408 if slot==1 else 0)+pcm(x))
    bank=bytearray(struct.pack('<8sii',b'F30KEEL1',RATE,len(HULL)))
    for name in HULL:
        x=clips[name]
        bank.extend(struct.pack('<i',len(x))+pcm(x))
    return {'Kit/Rail.sfx':zlib.compress(raw,6),'City/Transfer.bank':bytes(bank)}

def main():
    ap=argparse.ArgumentParser(description=__doc__)
    ap.add_argument('effects',type=Path)
    ap.add_argument('output',type=Path)
    args=ap.parse_args()
    clips,_=build(samples(args.effects.resolve()))
    args.output.mkdir(parents=True,exist_ok=False)
    for name,data in encode(clips).items():
        path=args.output/name
        path.parent.mkdir(exist_ok=True)
        with path.open('xb') as f:
            f.write(data)
        print(hashlib.sha256(data).hexdigest(),name)

if __name__=='__main__':
    main()

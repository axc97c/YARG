"""Lists and reads the files in the archives of the Harmonix games (gen/main*.hdr with its .ark parts)."""
import glob, os, struct
import numpy as np

def decrypt(data):
    key=struct.unpack_from('<i',data)[0]; n=len(data)-4; ks=np.empty(n,np.uint8)
    for i in range(n):
        q=int(key/0x1F31D); key=(key-q*0x1F31D)*0x41A7-q*0xB14
        if key<=0: key+=0x7FFFFFFF
        ks[i]=key&0xFF
    return (np.frombuffer(data,np.uint8,n,4)^ks).tobytes()

class Archive:
    def __init__(s,gen):
        hdr=glob.glob(os.path.join(gen,'main*.hdr'))[0]; h=decrypt(open(hdr,'rb').read()); p=0
        def u(f='<I'):
            nonlocal p; v=struct.unpack_from(f,h,p)[0]; p+=struct.calcsize(f); return v
        s.version=u()
        if s.version>=6: p+=20
        n=u(); m=u(); s.sizes=[u() for _ in range(m)]
        if s.version>=5:
            names=[]
            for _ in range(u()):
                k=u(); names.append(h[p:p+k].decode()); p+=k
        s.parts=[hdr[:-4]+'_%d.ark'%i for i in range(m)]
        if s.version>=6: k=u(); p+=4*k
        k=u(); text=h[p:p+k]; p+=k
        off=[u() for _ in range(u())]
        nm=lambda i: text[off[i]:text.index(b'\0',off[i])].decode('latin1')
        s.files={}
        for _ in range(u()):
            o=u('<Q' if s.version>=5 else '<I'); f,d=u('<i'),u('<i'); size,inf=u(),u()
            s.files[(nm(d)+'/' if d>=0 else '')+nm(f)]=(o,size,inf)
        s.end=(p,len(h))
    def read(s,name):
        o,size,_=s.files[name]
        for part,n in zip(s.parts,s.sizes):
            if o<n:
                with open(part,'rb') as f: f.seek(o); return f.read(size)
            o-=n
# RB2_DIR and so on in the environment replace these folders; Tools/venues/convert_venues.py sets them.
GAMES={k:os.environ.get(k+'_DIR',f'E:/Temp/{v}/PS3_GAME/USRDIR/gen') for k,v in dict(RB1='Rock Band BLUS30050',RB2='Rock Band 2 BLES00385',RB3='Rock Band 3 BLUS30463',LRB='Lego Rock Band BLES00636',GDRB='Green Day Rock Band BLUS30350').items()}

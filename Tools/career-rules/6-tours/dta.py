import re
def parse(s):
    s=re.sub(r'(?m)^\s*;[^\n]*','',s)
    toks=re.findall(r"\(|\)|'(?:[^'\\]|\\.)*'|\"[^\"]*\"|[^\s()]+",s); pos=0
    def p():
        nonlocal pos
        out=[]
        while pos<len(toks):
            t=toks[pos]; pos+=1
            if t=='(': out.append(p())
            elif t==')': return out
            else: out.append(re.sub(r"\\(.)",r"\1",t[1:-1]) if t[0] in "'\"" and len(t)>1 else t)
        return out
    return p()
def songs(game):
    d=parse(open(f'D:/Projects/RockHero/Content/career-scripts/{game}/songs_gen_songs.txt',encoding='utf8',errors='replace').read())
    out={}
    def walk(x):
        for e in x:
            if isinstance(e,list) and e and isinstance(e[0],str):
                f={a[0]:a[1:] for a in e[1:] if isinstance(a,list) and a and isinstance(a[0],str)}
                if 'name' in f and 'artist' in f and 'rank' in f: out[e[0]]=dict(title=f['name'][0],artist=f['artist'][0],rank={r[0]:float(r[1]) for r in f['rank'] if isinstance(r,list) and len(r)>1},f={k:v for k,v in f.items() if k in('game_origin','context','downloaded','master','extra_authoring','song_id','no_band','genre')})
            if isinstance(e,list): walk(e)
    walk(d); return out

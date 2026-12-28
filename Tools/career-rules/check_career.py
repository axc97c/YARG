"""Checks career.json of a set: which songs are there (exact upper and lower case), whether they have guitar and bass, and
whether every venue and character is installed.

    py -3 -X utf8 check_career.py career.json
"""
import json,os,re,sys
sys.dont_write_bytecode=True; sys.path.insert(0,'D:/Projects/RockHero/Game/Tools/achievements')
import check as c
C=json.load(open(sys.argv[1],encoding='utf-8')); G='E:/Games/Rock Hero Dev/'; miss=[]; n=0; seen=set()
def exact(p):
    d=G+'Songs'
    for x in p.split('/'):
        if not os.path.isdir(d) or x not in os.listdir(d): return False
        d+='/'+x
    return True
for t in C['tiers']:
    for v in t['venues']: assert os.path.exists(f'{G}Content/venues/{v}_Band.yarground'),v
    for s in t['songs']:
        n+=1; f=s['file']; assert f not in seen,f; seen.add(f)
        for x in s.get('characters',[]): assert os.path.exists(f'{G}Content/characters/{x}.yargchar'),x
        if not exact(f): miss.append(f); continue
        with open(G+'Songs/'+f,'rb') as h: q=c.cd.Sng(h); m=c.measure(q.read_chart(h),q.meta,q.chart[0].lower().endswith('.mid'))
        if min(m['guitar'],m['bass'])<100: print('few notes',f,m['guitar'],m['bass'])
print(len(C['tiers']),'tiers',n,'songs,',n-len(miss),'there and readable'); print('\n'.join('not there: '+x for x in miss))

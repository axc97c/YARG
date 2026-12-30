# Plays a whole song on the virtual gamepad at double speed, then checks what the game saved.
import json,time,urllib.request,sqlite3,os,subprocess
G='http://127.0.0.1:8765'
def call(path,body=None):
    r=urllib.request.Request(G+path,None if body is None else json.dumps(body).encode())
    try: return json.load(urllib.request.urlopen(r,timeout=10))
    except urllib.error.HTTPError as e: return json.loads(e.read())
call('/back',{}); time.sleep(4)
print(str(call('/song',{'song':'The Dark Side','speed':2,'players':[{'instrument':'FiveFretGuitar','difficulty':'Hard','bot':False}]}))[:200])
for _ in range(40):
    time.sleep(1); s=call('/state').get('song')
    if s and s['started']: break
notes=call('/notes'); ev=[]
for i,n in enumerate(notes):
    nx=notes[i+1]['time'] if i+1<len(notes) else 1e9
    end=min(n['time']+max(n['length'],.05),nx-.02)
    for c in n['controls']: ev+=[{'time':n['time']-(.01 if n['strum'] else 0),'control':c},{'time':end,'control':c,'value':0}]
    if n['strum']: ev+=[{'time':n['time'],'control':n['strum']},{'time':min(n['time']+.03,nx-.02),'control':n['strum'],'value':0}]
print('notes',len(notes),str(call('/input',{'events':ev}))[:200])
print('audio:',[l.strip() for l in subprocess.run(['pmset','-g','assertions'],capture_output=True,text=True).stdout.splitlines() if 'audio' in l.lower()][:4])
st=None
for _ in range(200):
    time.sleep(1); st=call('/state')
    if st.get('results'): break
print('results',json.dumps(st.get('results'))[:700]); print('scene',st['scene'],'unlocked',str(st['achievements'])[:300])
call('/screenshot',{'name':'score'}); time.sleep(1)
db=sqlite3.connect('file:'+os.path.expanduser('~/dev/RockHero/Save/scores/scores.db')+'?mode=ro',uri=True)
for (t,) in db.execute("select name from sqlite_master where type='table'").fetchall():
    c=db.execute(f'select count(*) from "{t}"').fetchone()[0]
    if c: print(t,c)

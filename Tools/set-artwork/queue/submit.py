"""Puts pictures in the queue.

    py submit.py "<set>" pictures.json [priority] [--replace]

pictures.json is {"career/01": "prompt", "menu": {"prompt": "...", "refs": ["full path", ...]}, ...}. They are saved as
sets/<set>/raw/<name>.png. A picture that is already there is skipped; with --replace it is made again and the old one moves to raw/replaced.
"""
import json, re, sys
from pathlib import Path

HERE = Path('D:/Projects/RockHero/Content/artwork/queue')
replace = '--replace' in sys.argv
a = [x for x in sys.argv[1:] if x != '--replace']
name, pictures, priority = a[0], json.loads(Path(a[1]).read_text('utf8')), int(a[2]) if len(a) > 2 else 5
folder = HERE.parent.parent / 'sets' / name
if not (folder / 'style.json').exists():
    raise SystemExit(f'Write {folder / "style.json"} first: {{"style": "...", "refs": [...]}}')
n = 0
for i, (k, p) in enumerate(pictures.items()):
    p = p if isinstance(p, dict) else {'prompt': p}
    if not re.fullmatch(r'(career|loading)/\d\d|background|menu|pause|results', k):
        raise SystemExit(f'Unknown picture {k}')
    missing = [r for r in p.get('refs', []) if not Path(r).exists()]
    if missing:
        raise SystemExit(f'{k}: no such reference {missing}')
    dest = folder / 'raw' / f'{k}.png'
    if dest.exists() and not replace:
        print('already there:', k)
        continue
    job = dict(set=name, dest=str(dest), prompt=p['prompt'], refs=p.get('refs', []), priority=priority, replace=replace)
    tmp = HERE / f'{name}-{k.replace("/", "-")}.tmp'
    tmp.write_text(json.dumps(job, ensure_ascii=False), 'utf8')
    tmp.replace(HERE / 'jobs' / f'{name}-{i:02}-{k.replace("/", "-")}.json')
    n += 1
print(n, 'pictures in the queue')

"""Waits until the queue has no more pictures of a set, then lists what was made and what failed.   py wait.py "<set>" """
import json, sys, time
from pathlib import Path

HERE, name = Path('D:/Projects/RockHero/Content/artwork/queue'), sys.argv[1]
start = time.time()
while list((HERE / 'jobs').glob(f'{name}-[0-9][0-9]-*.json')) and time.time() - start < 9 * 3600:
    time.sleep(5)
raw = HERE.parent.parent / 'sets' / name / 'raw'
print('there now:', ', '.join(f.relative_to(raw).as_posix() for f in sorted(raw.rglob('*.png')) if 'replaced' not in f.parts))
for f in (HERE / 'failed').glob(f'{name}-[0-9][0-9]-*.json'):
    print('FAILED', f.name, json.loads(f.read_text('utf8'))['note'][:700])

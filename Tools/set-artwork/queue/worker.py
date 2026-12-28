"""Makes the pictures in jobs/ one after another with the ChatGPT app, and carries on after a usage limit has reset.

    py worker.py            until the file `stop` exists

Each set has one ChatGPT conversation, so its pictures keep one style. Three sets run at the same time, lowest priority number first.
A job is {"set", "dest", "prompt", "refs", "priority"}; submit.py makes them. The set's style.json is sent when a conversation starts.
"""
import json, re, subprocess, sys, threading, time, traceback
from pathlib import Path

HERE = Path('D:/Projects/RockHero/Content/artwork/queue')
SETS = HERE.parent.parent / 'sets'
MADE = Path.home() / '.codex/generated_images'
PER_CONVERSATION = 14   # Long conversations get slow and expensive, so a new one starts from the style and its reference pictures
LIMIT = re.compile(r'usage limit|rate.?limit|limit (was |has been )?reached|too many requests|\b429\b|quota', re.I)
lock, busy, paused = threading.Lock(), set(), [0.0]
state_file = HERE / 'conversations.json'
state = json.loads(state_file.read_text('utf8')) if state_file.exists() else {}
CODEX = Path(subprocess.run(['powershell', '-NoProfile', '-Command', '(Get-AppxPackage OpenAI.Codex).InstallLocation'],
                            capture_output=True, text=True).stdout.strip()) / 'app/resources/codex.exe'


def log(*text):
    line = time.strftime('%H:%M:%S ') + ' '.join(map(str, text))
    print(line, flush=True)
    with open(HERE / 'log.txt', 'a', encoding='utf8') as f:
        f.write(line + '\n')


def reset_time():
    """When the used-up limit resets according to the newest conversation, or in 15 minutes if that isn't known."""
    files = sorted((Path.home() / '.codex/sessions').rglob('*.jsonl'), key=lambda f: f.stat().st_mtime)[-6:]
    found = []
    for f in files:
        for m in re.finditer(r'"used_percent":([\d.]+),"window_minutes":\d+,"resets_at":(\d+)', f.read_text('utf8', 'replace')):
            if float(m[1]) >= 100 and int(m[2]) > time.time():
                found.append(int(m[2]) + 60)
    return min(max(found), time.time() + 5.2 * 3600) if found else time.time() + 900


def make(file, job):
    name, dest = job['set'], Path(job['dest'])
    if dest.exists() and not job.get('replace'):
        return 'done', 'was already there'
    talk = state.get(name, {})
    fresh = not talk or talk['pictures'] >= PER_CONVERSATION
    refs, style = list(job.get('refs', [])), ''
    if fresh and (SETS / name / 'style.json').exists():
        s = json.loads((SETS / name / 'style.json').read_text('utf8'))
        refs, style = s.get('refs', []) + refs, s['style'] + '\n\n'
    prompt = ('Use the built-in image_gen tool exactly once to make this picture, then stop. Do not run shell commands, copy files or use '
              f'the API fallback.\n\n{style}{job["prompt"]}')
    args = [str(CODEX), 'exec', '--ignore-user-config', '--skip-git-repo-check', '-s', 'read-only', '-c', 'approval_policy=never',
            '-C', str(HERE / 'empty'), '--json']
    args += ['-'] if fresh else ['resume', talk['id'], '-']
    for r in refs:
        args += ['-i', r]
    start = time.time() - 2
    run = subprocess.run(args, input=prompt, capture_output=True, text=True, encoding='utf8', errors='replace', timeout=600)
    out = run.stdout + run.stderr
    ids = re.findall(r'"thread_id":"([^"]+)"', out)
    thread = ids[0] if ids else (None if fresh else talk['id'])
    made = sorted((f for f in (MADE / thread).glob('*.png') if f.stat().st_mtime > start), key=lambda f: f.stat().st_mtime) \
        if thread and (MADE / thread).exists() else []
    if not made:
        said = [l for l in out.splitlines() if '"error"' in l or '"agent_message"' in l or 'rror' in l]
        if LIMIT.search('\n'.join(said) or out[-3000:]):
            return 'limit', ' '.join(said)[-300:]
        with lock:
            state.pop(name, None)
        return 'failed', (' '.join(said) or out)[-1500:]
    dest.parent.mkdir(parents=True, exist_ok=True)
    if dest.exists():
        old = dest.parent.parent / 'replaced' if dest.parent.name in ('career', 'loading') else dest.parent / 'replaced'
        old.mkdir(exist_ok=True)
        dest.rename(old / f'{dest.parent.name}-{dest.stem}-{time.strftime("%H%M%S")}.png')
    dest.write_bytes(made[-1].read_bytes())
    with lock:
        state[name] = {'id': thread, 'pictures': 1 if fresh else talk['pictures'] + 1}
        state_file.write_text(json.dumps(state, indent=1), 'utf8')
    return 'done', f'{time.time() - start:.0f} s'


def work(file, job):
    try:
        result, note = make(file, job)
    except Exception:
        result, note = 'failed', traceback.format_exc()[-800:]
    if result == 'limit':
        with lock:
            paused[0] = max(paused[0], reset_time())
        log('LIMIT, waiting until', time.strftime('%H:%M', time.localtime(paused[0])), note)
    elif result == 'failed' and job.get('tries', 0) < 1:
        job['tries'] = job.get('tries', 0) + 1
        file.write_text(json.dumps(job, ensure_ascii=False), 'utf8')
        log('again', job['set'], Path(job['dest']).name, note[:300])
    else:
        job['note'] = note
        (HERE / result / file.name).write_text(json.dumps(job, ensure_ascii=False, indent=1), 'utf8')
        file.unlink()
        log(result, job['set'], '/'.join(Path(job['dest']).parts[-2:]), note[:300])
    with lock:
        busy.discard(job['set'])


(HERE / 'empty').mkdir(exist_ok=True)
log('worker started')
while not (HERE / 'stop').exists():
    if time.time() > paused[0] and len(busy) < 3:
        jobs = []
        for f in (HERE / 'jobs').glob('*.json'):
            try:
                jobs.append((f, json.loads(f.read_text('utf8'))))
            except (ValueError, OSError):
                pass
        jobs.sort(key=lambda j: (j[1].get('priority', 5), j[0].stat().st_mtime if j[0].exists() else 0, j[0].name))
        for f, job in jobs:
            with lock:
                if len(busy) >= 3 or job['set'] in busy:
                    continue
                busy.add(job['set'])
            threading.Thread(target=work, args=(f, job)).start()
    time.sleep(3)
while busy:
    time.sleep(2)
log('worker stopped')

# 사고 시험: 아무 때나 강제로 끄기 · 압축하는 동안 원본이 바뀜. python tests/faults.py <PackRat.exe (포터블)> <임시 폴더> [초] [씨앗]
# 지켜야 할 것: 원본은 그대로, 있던 압축 파일은 전의 것이거나 온전한 새것, 있던 파일은 전의 내용이거나 온전한 새 내용
import sys, os, time, random, shutil, subprocess, zipfile, hashlib, collections
exe, tmp = os.path.abspath(sys.argv[1]), os.path.abspath(sys.argv[2]); sec = float(sys.argv[3]) if len(sys.argv) > 3 else 60; seed = int(sys.argv[4]) if len(sys.argv) > 4 else int(time.time()); R = random.Random(seed); env = dict(os.environ, NOWKIT_AUTOSTART_SIM=os.path.join(tmp, 'sim.json')); bad = []; n = collections.Counter()
shutil.rmtree(tmp, ignore_errors=True); os.makedirs(tmp); os.chdir(tmp)
def w(p, b): os.makedirs(os.path.dirname(p) or '.', exist_ok=True); open(p, 'wb').write(b)
def tree(d): return {os.path.relpath(os.path.join(a, f), d).replace('\\', '/'): hashlib.sha1(open(os.path.join(a, f), 'rb').read()).hexdigest() for a, _, fs in os.walk(d) for f in fs}
def body(): k = R.choice([0, 30, 5000, 200000, 1500000, 4000000]); return os.urandom(k) if R.random() < .5 else (b'line %d\n' % R.randrange(99)) * (k // 8)
def inside(z):
    with zipfile.ZipFile(z) as f: return {i.filename: hashlib.sha1(f.read(i)).hexdigest() for i in f.infolist() if not i.is_dir()}
def run(args, kill, touch=None):
    p = subprocess.Popen([exe, *args, '-q', '-y'], env=env, stdin=subprocess.DEVNULL, stdout=subprocess.DEVNULL, stderr=subprocess.PIPE)
    if touch: time.sleep(R.uniform(0, .1)); touch()
    if kill is not None:
        try: p.wait(kill)
        except subprocess.TimeoutExpired: p.kill(); n['killed'] += 1
    try: e = p.communicate(timeout=120)[1].decode('utf-8', 'replace')
    except subprocess.TimeoutExpired: p.kill(); bad.append(('hangs', args)); e = ''
    return p.returncode, e
end = time.time() + sec; r = 0
while time.time() < end:
    r += 1; d = 'r%d' % r; os.makedirs(d); [w(f'{d}/s/{R.choice("abc")}/f{i}.{R.choice(["txt", "bin"])}', body()) for i in range(R.randrange(2, 9))]; src = tree(d + '/s'); z = d + '/z.zip'
    with zipfile.ZipFile(z, 'w', zipfile.ZIP_DEFLATED) as f: [f.writestr('old/o%d.txt' % i, body()) for i in range(R.randrange(1, 6))]
    old = inside(z); op = R.choice(['u', 'd', 'rn', 'note', 'a', 'cv', 'x', 'stash', 'changed']); kill = None if R.random() < .15 else R.uniform(0.02, .9); n[op] += 1; kept = set(old)
    if op == 'changed':
        f = R.choice(list(src)); q = f'{d}/s/{f}'; c, e = run(['a', d + '/c.zip', d + '/s'], None, lambda: w(q, body() + b'!')); got = inside(d + '/c.zip') if os.path.exists(d + '/c.zip') else {}; miss = [k for k in src if k != f and got.get('s/' + k) != src[k]]
        if miss: bad.append((d, op, 'others wrong', miss, e[:200])); continue
    elif op == 'x':
        with zipfile.ZipFile(z) as f: names = [i.filename for i in f.infolist()]
        have = {k: body() for k in names if R.random() < .6}; [w(f'{d}/o/{k}', b) for k, b in have.items()]; run(['x', z, '-o', d + '/o'], kill); now = tree(d + '/o') if os.path.isdir(d + '/o') else {}
        for k in names:
            if k in have and now.get(k) not in (old[k], hashlib.sha1(have[k]).hexdigest()): bad.append((d, op, 'existing file lost', k))
            elif k not in have and k in now and now[k] != old[k]: n['new file cut short'] += 1; os.path.getsize(f'{d}/o/{k}') > 0 and bad.append((d, op, 'half a file under its own name', k))
    elif op == 'stash': run(['stash', z, '-o', d + '/p'], kill); ps = [x for x in os.listdir(d + '/p') if x.endswith('.stash')] if os.path.isdir(d + '/p') else []; c, e = run(['gather', d + '/p', '-o', d + '/back'], None) if len(ps) >= 3 else (1, ''); len(ps) >= 3 and (c != 0 or open(d + '/back/z.zip', 'rb').read() != open(z, 'rb').read()) and bad.append((d, op, 'not restored', e[:200]))
    elif op == 'cv': run(['cv', z, d + '/new' + R.choice(['.7z', '.tar.gz'])], kill)
    else:
        args = {'u': ['u', z, d + '/s'], 'd': ['d', z, 'old/o0.txt'], 'rn': ['rn', z, 'old', 'neu'], 'note': ['note', z, 'x'], 'a': ['a', z, d + '/s']}[op]; c, e = run(args, kill)
    if tree(d + '/s') != src and op != 'changed': bad.append((d, op, 'originals changed'))
    try: now = inside(z)
    except Exception as x: bad.append((d, op, 'archive broken', repr(x))); continue
    new = {'s/' + k: v for k, v in src.items()}; ok = {'u': [old, {**old, **new}], 'd': [old, {k: v for k, v in old.items() if k != 'old/o0.txt'}], 'rn': [old, {k.replace('old/', 'neu/'): v for k, v in old.items()}], 'a': [old, new]}.get(op, [old])
    if now not in ok: bad.append((d, op, 'archive is neither the old nor the new one', len(now)))
    else: shutil.rmtree(d, ignore_errors=True)
print('seed', seed, '·', r, 'rounds ·', dict(n)); [print('BAD', b) for b in bad[:12]]; print(len(bad), 'bad'); os.chdir('..'); bad or shutil.rmtree(tmp, ignore_errors=True); sys.exit(1 if bad else 0)

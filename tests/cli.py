# 명령줄을 진짜 exe 로: 종료 코드 · 결과 파일 · 메시지. python tests/cli.py <PackRat.exe (포터블)> <임시 폴더>
import subprocess, sys, os, zipfile, shutil, json, hashlib
exe, tmp = os.path.abspath(sys.argv[1]), os.path.abspath(sys.argv[2])
shutil.rmtree(tmp, ignore_errors=True); os.makedirs(tmp); os.chdir(tmp)
env = dict(os.environ, NOWKIT_AUTOSTART_SIM=os.path.join(tmp, 'sim.json')); ok = bad = 0
def run(*a, inp=''):
    p = subprocess.run([exe, *a], input=inp.encode(), capture_output=True, env=env, timeout=60); return p.returncode, p.stdout.decode('utf-8', 'replace'), p.stderr.decode('utf-8', 'replace')
def t(name, want, *a, also=None, inp=''):
    global ok, bad
    r = run(*a, inp=inp); good = r[0] == want and (also is None or also(r))
    if good: ok += 1
    else: bad += 1; print('FAIL', name, '-> exit', r[0], (r[1] + r[2]).strip()[:300])
def w(p, s): os.makedirs(os.path.dirname(p) or '.', exist_ok=True); open(p, 'wb').write(s if isinstance(s, bytes) else s.encode())
w('docs/a.txt', 'a'); w('docs/나.txt', '나' * 5000); w('docs/sub/c.bin', os.urandom(300000)); w('other/a.txt', 'other')
E = os.path.exists
t('make', 0, 'a', 'x.zip', 'docs', '--verify'); t('python reads it', 0, 'l', 'x.zip', also=lambda r: zipfile.ZipFile('x.zip').testzip() is None and len([n for n in zipfile.ZipFile('x.zip').namelist() if not n.endswith('/')]) == 3)
t('same names', 0, 'a', 's.zip', 'docs/a.txt', 'other/a.txt', '--json', also=lambda r: sorted(zipfile.ZipFile('s.zip').namelist()) == ['a (2).txt', 'a.txt'] and len(json.loads(r[1])['notes']) == 1)
for e in ('7z', 'tar', 'tar.gz', 'tgz', 'tar.xz', 'txz', 'tar.bz2', 'tbz2', 'tar.zst', 'tzst'):
    t(e, 0, 'a', 'm.' + e, 'docs', '--verify'); t(e + ' out', 0, 'x', 'm.' + e, '-o', 'out-' + e, also=lambda r: open('out-%s/docs/나.txt' % e, encoding='utf-8').read() == '나' * 5000 and open('out-%s/docs/sub/c.bin' % e, 'rb').read() == open('docs/sub/c.bin', 'rb').read())
    t(e + ' really is one', 0, 't', 'm.' + e, also=lambda r: open('m.' + e, 'rb').read(3) != b'docs'[:3] or e == 'tar')
t('unknown format', 2, 'a', 'x.foo', 'docs', also=lambda r: not E('x.foo')); t('no format', 2, 'a', 'backup', 'docs', also=lambda r: not E('backup'))
t('password with 7z refused', 2, 'a', 'p.7z', 'docs', '-p', 'abc', also=lambda r: not E('p.7z')); t('password with tar.gz refused', 2, 'a', 'p.tar.gz', 'docs', '-p', 'abc', also=lambda r: not E('p.tar.gz'))
t('empty password refused', 2, 'a', 'p.zip', 'docs', '-p', '', also=lambda r: not E('p.zip')); t('Korean password refused', 2, 'a', 'p.zip', 'docs', '-p', '암호', also=lambda r: not E('p.zip'))
t('AES', 0, 'a', 'p.zip', 'docs', '-p', '-y', '--verify', also=lambda r: all(i.flag_bits & 1 for i in zipfile.ZipFile('p.zip').infolist() if not i.is_dir()))
t('AES: password asked for', 2, 'x', 'p.zip', '-o', 'po', also=lambda r: not E('po')); t('AES: wrong', 3, 'x', 'p.zip', '-o', 'po', '-p', 'no', also=lambda r: not E('po')); t('AES: test wrong', 3, 't', 'p.zip', '-p', 'no'); t('AES: right', 0, 'x', 'p.zip', '-o', 'po', '-p', '-y', also=lambda r: open('po/docs/a.txt').read() == 'a')
t('missing input', 2, 'a', 'n.zip', 'nope'); t('missing archive', 2, 'x', 'nope.zip'); t('not an archive', 1, 'x', 'docs/sub/c.bin'); t('unknown command', 2, 'zz'); t('unknown option', 2, 'a', 'n.zip', 'docs', '--fats', also=lambda r: not E('n.zip')); t('option without value', 2, 'a', 'n.zip', 'docs', '-p', also=lambda r: not E('n.zip')); t('-t abc', 2, 'a', 'n.zip', 'docs', '-t', 'abc'); t('-l 12', 2, 'a', 'n.zip', 'docs', '-l', '12')
t('no overwrite without yes', 1, 'a', 'x.zip', 'other', also=lambda r: 'docs/a.txt' in zipfile.ZipFile('x.zip').namelist()); t('overwrite', 0, 'a', 'y.zip', 'other', '-y')
t('entry not there', 1, 'x', 'x.zip', '-o', 'e1', 'docs/zzz.txt', also=lambda r: '풀기: ' not in r[1]); t('one entry', 0, 'x', 'x.zip', '-o', 'e2', 'docs/나.txt', also=lambda r: os.listdir('e2/docs') == ['나.txt']); t('one entry of a 7z', 0, 'x', 'm.7z', '-o', 'e3', 'docs/나.txt', also=lambda r: os.listdir('e3/docs') == ['나.txt'])
w('k/docs/a.txt', 'mine'); t('skip by default', 0, 'x', 'x.zip', '-o', 'k', also=lambda r: open('k/docs/a.txt').read() == 'mine'); t('rename', 0, 'x', 'x.zip', '-o', 'k', '--rename', also=lambda r: open('k/docs/a (2).txt').read() == 'a' and open('k/docs/a.txt').read() == 'mine'); t('overwrite', 0, 'x', 'x.zip', '-o', 'k', '-y', also=lambda r: open('k/docs/a.txt').read() == 'a')
b = open('x.zip', 'rb').read(); w('cut.zip', b[:len(b) * 2 // 3]); t('cut zip: test', 3, 't', 'cut.zip'); t('cut zip: list', 3, 'l', 'cut.zip'); t('cut zip: extract says so', 3, 'x', 'cut.zip', '-o', 'cut'); t('cut zip: no change', 1, 'u', 'cut.zip', 'docs/a.txt', also=lambda r: open('cut.zip', 'rb').read() == b[:len(b) * 2 // 3])
w('empty.zip', b'PK\5\6' + bytes(18)); t('empty zip: test is not fine', 3, 't', 'empty.zip')
z = zipfile.ZipFile('many.zip', 'w'); [z.writestr('f%d' % i, str(i)) for i in range(65600)]; z.close(); t('65,600 entries', 0, 't', 'many.zip', '--json', also=lambda r: json.loads(r[1])['files'] == 65600); t('add to it', 0, 'u', 'many.zip', 'docs/a.txt', also=lambda r: len(zipfile.ZipFile('many.zip').namelist()) == 65601); t('delete from it', 0, 'd', 'many.zip', 'f7', also=lambda r: len(zipfile.ZipFile('many.zip').namelist()) == 65600)
t('update', 0, 'u', 'x.zip', 'other/a.txt', '--in', 'docs', also=lambda r: zipfile.ZipFile('x.zip').read('docs/a.txt') == b'other' and len(zipfile.ZipFile('x.zip').namelist()) == 5); t('delete missing', 1, 'd', 'x.zip', 'zzz'); t('delete', 0, 'd', 'x.zip', 'docs/sub', also=lambda r: 'docs/sub/c.bin' not in zipfile.ZipFile('x.zip').namelist())
t('convert', 0, 'cv', 'm.7z', 'c.zip', '--verify', also=lambda r: zipfile.ZipFile('c.zip').read('docs/나.txt').decode() == '나' * 5000); t('convert to nothing known', 2, 'cv', 'm.7z', 'c.foo'); t('exclude', 0, 'a', 'x2.7z', 'docs', '-x', '*.bin', also=lambda r: 'c.bin' not in run('l', 'x2.7z')[1])
ps = [subprocess.Popen([exe, 'u', 'y.zip', 'docs/' + n, '--in', 'k%d' % i, '-q'], env=env) for i in range(6) for n in ('a.txt',)]; codes = [p.wait(60) for p in ps]; n = len(zipfile.ZipFile('y.zip').namelist()); good = codes == [0] * 6 and sum(x.endswith('/a.txt') and x[0] == 'k' for x in zipfile.ZipFile('y.zip').namelist()) == 6; ok += good; bad += not good; good or print('FAIL six at once', codes, n)
left = [f for d, _, fs in os.walk('.') for f in fs + [os.path.basename(d)] if f.endswith(('.part', '.tmp')) or f.startswith('.zipnow')]; ok += not left; bad += bool(left); left and print('FAIL left behind', left[:5])
print(ok, 'ok,', bad, 'failed'); os.chdir('..'); shutil.rmtree(tmp, ignore_errors=True); sys.exit(1 if bad else 0)

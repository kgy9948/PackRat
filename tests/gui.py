# 창 시험 (보이지 않는 데스크톱): python tests/gui.py <포터블 폴더> <임시 폴더> [이름…]. 레지스트리 · 휴지통 · 다른 프로그램은 건드리지 않음 (NOWKIT_AUTOSTART_SIM). 도우미 desk.py 는 DESK 폴더에
import sys, os, time, shutil, json, zipfile, ctypes as C, traceback
sys.path.insert(0, os.environ['DESK']); import desk
u = desk.u; src, tmp = os.path.abspath(sys.argv[1]), os.path.abspath(sys.argv[2]); only = sys.argv[3:]; ok = bad = 0
shutil.rmtree(tmp, ignore_errors=True); assert not os.path.exists(tmp), 'old test folder is still in use'
def kids(h):
    r = []
    def f(c, _):
        if u.IsWindowVisible(c): r.append((c, desk.title(c)))
        return True
    u.EnumChildWindows(h, desk.P(f), 0); return r
def is_(name, good, got=''):
    global ok, bad
    if good: ok += 1
    else: bad += 1; print('FAIL', name, str(got)[:500])
class App:
    def __init__(s, name, args, **settings):
        s.dir = os.path.join(tmp, name); s.app = os.path.join(s.dir, 'app')
        if not os.path.isdir(s.app): shutil.copytree(src, s.app, ignore=shutil.ignore_patterns('data')); open(s.app + '/portable.txt', 'w').close()
        s.data = s.app + '/data'; os.makedirs(s.data, exist_ok=True); s.set(**{'setup.done': True, 'boot.anim': False, 'update.auto': False, 'lang': 'ko', 'theme': 'light', **settings}); s.p = None; s.args = args
    def set(s, **k): f = s.data + '/settings.json'; d = json.load(open(f, encoding='utf-8')) if os.path.exists(f) else {}; d.update(k); json.dump(d, open(f, 'w', encoding='utf-8'))
    def start(s, args=None): s.p = desk.Proc('"%s" %s' % (os.path.join(s.app, 'PackRat.exe'), args or s.args), cwd=s.dir, env={'NOWKIT_AUTOSTART_SIM': os.path.join(s.app, 'sim.json')}); return s
    def text(s): return ' | '.join(t for h in s.p.tops() for _, t in kids(h) if t)
    def wait(s, words, sec=20):
        t = time.time()
        while time.time() - t < sec:
            x = s.text()
            if words in x: return True
            if s.p.code() is not None: return False
            time.sleep(.1)
        return False
    def click(s, words):
        for h in s.p.tops():
            for c, t in kids(h):
                if t == words: r = desk.rect(c); p = (r[3] // 2 << 16) | r[2] // 2; [u.PostMessageW(c, m, w, p) for m, w in ((0x200, 0), (0x201, 1), (0x202, 0))]; return True
        return False
    def type(s, words):
        for h in s.p.tops():
            for c, _ in kids(h):
                b = C.create_unicode_buffer(100); u.GetClassNameW(c, b, 100)
                if '.EDIT.' in b.value.upper(): u.SendMessageW(c, 0xB1, 0, -1); [u.PostMessageW(c, 0x102, ord(x), 1) for x in words]; time.sleep(.3); return True
        return False
    def end(s, sec=20):
        t = time.time()
        while s.p.code() is None and time.time() - t < sec: time.sleep(.1)
        c = s.p.code(); c is None and s.p.kill(); return c
    def shot(s, name): os.environ.get('SHOTS') and [desk.shot(h, os.path.join(os.environ['SHOTS'], name + ('%d.png' % i))) for i, h in enumerate(s.p.tops())]
def w(p, b): os.makedirs(os.path.dirname(p), exist_ok=True); open(p, 'wb').write(b if isinstance(b, bytes) else b.encode())
def nav(h, y):   # 왼쪽 메뉴 (한 컨트롤에 그려져 있어 자리로 누름)
    c = min((c for c, t in kids(h) if 150 < desk.rect(c)[2] < 260 and desk.rect(c)[3] > 300), key=lambda c: desk.rect(c)[0]); [u.PostMessageW(c, m, k, y << 16 | 70) for m, k in ((0x200, 0), (0x201, 1), (0x202, 0))]
def bin_(a): d = a.data + '/test-bin'; return os.listdir(d) if os.path.isdir(d) else []

def t_recycle():
    a = App('recycle', '', **{'after.compress.recycle': True, 'format': '.zip'}); d = a.dir + '/docs'; w(d + '/a.txt', 'a'); w(d + '/k/b.txt', 'b'); a.start('--compress "%s"' % d); c = a.end(); is_('packed, original to the bin', os.path.exists(a.dir + '/docs.zip') and not os.path.exists(d) and len(bin_(a)) == 1, (c, bin_(a)))
    d = a.dir + '/more'; w(d + '/a.txt', 'a'); w(d + '/x.tmp', 'left out'); a.set(exclude='*.tmp'); a.start('--compress "%s"' % d); is_('left-out file: says the originals stay', a.wait('그대로 두었습니다'), a.text()); a.shot('stay'); a.click('확인'); a.end(); is_('left-out file: originals stay', os.path.exists(d + '/x.tmp') and os.path.exists(d + '/a.txt') and len(bin_(a)) == 1)
    a.set(exclude='Thumbs.db', **{'format': '.7z'}); d = a.dir + '/seven'; w(d + '/a.txt', 'a'); a.start('--compress "%s"' % d); a.end(); is_('7z: original to the bin after the check', not os.path.exists(d) and len(bin_(a)) == 2, bin_(a))
def t_extract():
    a = App('extract', '', conflict='skip'); z = a.dir + '/x.zip'; os.makedirs(a.dir, exist_ok=True)
    with zipfile.ZipFile(z, 'w') as f: f.writestr('d/a.txt', 'new'); f.writestr('d/b.txt', 'b')
    w(a.dir + '/d/a.txt', 'old'); a.start('--extract-smart-del "%s"' % z); is_('skipped file: archive stays, said', a.wait('풀지 않은 항목이 1개'), a.text()); a.click('확인'); a.end(); is_('skipped: old file and archive there', os.path.exists(z) and open(a.dir + '/d/a.txt').read() == 'old' and open(a.dir + '/d/b.txt').read() == 'b' and not bin_(a))
    a.set(conflict='overwrite'); a.start('--extract-smart-del "%s"' % z); a.end(); is_('all out: archive to the bin', not os.path.exists(z) and len(bin_(a)) == 1 and open(a.dir + '/d/a.txt').read() == 'new')
    b = open(a.data + '/test-bin/' + bin_(a)[0], 'rb').read(); w(a.dir + '/cut.zip', b[:60]); a.start('--extract-folder-del "%s"' % (a.dir + '/cut.zip')); is_('cut ZIP: said', a.wait('잘렸습니다'), a.text()); a.shot('cut'); a.click('확인'); time.sleep(1); a.click('확인'); a.end(); is_('cut ZIP stays', os.path.exists(a.dir + '/cut.zip'))
    w(a.dir + '/two.zip', b); a.start('--unpack-at "%s" "%s" 0 d/b.txt' % (a.dir + '/two.zip', a.dir + '/at')); time.sleep(2); txt = a.text(); a.end(5); is_('as administrator: only the chosen entry, in the chosen folder', os.path.isdir(a.dir + '/at/d') and os.listdir(a.dir + '/at/d') == ['b.txt'], txt)
def t_password():
    a = App('password', ''); os.makedirs(a.dir, exist_ok=True); w(a.dir + '/s/a.txt', 'secret' * 50); import subprocess; subprocess.run([a.app + '/PackRat.exe', 'a', 'p.zip', 's', '-p', 'Right1!'], cwd=a.dir, capture_output=True); shutil.rmtree(a.dir + '/s')
    a.start('--extract-here "%s"' % (a.dir + '/p.zip')); is_('asks', a.wait('암호를 입력하세요'), a.text()); a.type('nope'); a.click('확인'); is_('wrong: asks again', a.wait('암호가 틀렸습니다'), a.text()); a.shot('pw'); is_('nothing written', not os.path.exists(a.dir + '/s')); a.type('Right1!'); a.click('확인'); a.end(); is_('right: extracted', os.path.exists(a.dir + '/s/a.txt') and open(a.dir + '/s/a.txt').read() == 'secret' * 50)
def t_edit():
    a = App('edit', ''); os.makedirs(a.dir, exist_ok=True); z = a.dir + '/e.zip'
    with zipfile.ZipFile(z, 'w') as f: f.writestr('memo.txt', 'first'); f.writestr('other.txt', 'other')
    a.start('--open "%s"' % z); is_('window', a.wait('e.zip'), a.text()); time.sleep(2.5); main = max(a.p.tops(400), key=lambda h: desk.rect(h)[2]); a.shot('browse')
    lst = [c for c, t in kids(main) if 'SysListView32' in cls(c)]; is_('list has rows', bool(lst) and u.SendMessageW(lst[0], 0x1004, 0, 0) == 2, [cls(c) for c, _ in kids(main)][:40]); is_('list', bool(lst)); c = lst[0]; [(u.PostMessageW(c, 0x100, k, 1), time.sleep(.4)) for k in (0x24, 0x28, 0x26)]; is_('a row is selected', u.SendMessageW(c, 0x1032, 0, 0) == 1, u.SendMessageW(c, 0x1032, 0, 0))
    op = a.data + '/open'; t = time.time(); f = None
    u.PostMessageW(c, 0x100, 0x0D, 1)
    while time.time() - t < 10 and not f: time.sleep(.3); f = next((os.path.join(d, x) for d, _, fs in os.walk(op) for x in fs if x in ('memo.txt', 'other.txt')), None)
    is_('opened copy', bool(f), (a.text(), [x for x in os.walk(a.data)]));
    if not f: a.p.kill(); return
    time.sleep(1); n = os.path.basename(f); open(f, 'w').write('changed by hand'); [(u.SendMessageW(main, 6, k, 0), time.sleep(.3)) for k in (0, 1)]; is_('asks to put it back', a.wait('고친 것으로 바꿀까요', 8), a.text()); a.shot('edit'); a.click('바꾸기'); time.sleep(3)
    q = zipfile.ZipFile(z); is_('changed file is in the ZIP, the rest stays', q.read(n) == b'changed by hand' and len(q.namelist()) == 2 and q.testzip() is None); q.close()
    open(f, 'w').write('second'); u.PostMessageW(main, 0x112, 0xF060, 0); is_('closing asks', a.wait('고친 것으로 바꿀까요', 8), a.text()); a.click('바꾸기'); c = a.end(); q = zipfile.ZipFile(z); is_('saved while closing', q.read(n) == b'second', c); is_('copy cleaned up', not os.path.exists(f))
def t_settings():
    a = App('settings', ''); os.makedirs(a.dir, exist_ok=True); z = a.dir + '/m.zip'
    with zipfile.ZipFile(z, 'w') as f: [f.writestr('d%d/s%d/f.txt' % (i % 40, i), 'x') for i in range(20000)]
    a.start('--open "%s"' % z); t = time.time(); is_('20,000 folders open quickly', a.wait('파일 20,000개', 30), a.text()); is_('in time', time.time() - t < 25, time.time() - t); main = max(a.p.tops(400), key=lambda h: desk.rect(h)[2]); nav(main, 164); is_('settings', a.wait('빼고 압축할 이름'), a.text()[:300])
    e = [c for c, t in kids(main) if '.EDIT.' in cls(c).upper() and 'Thumbs.db' in t]; is_('box', bool(e)); [u.PostMessageW(e[0], 0x102, ord(x), 1) for x in 'zz;']; time.sleep(1); u.PostMessageW(main, 0x112, 0xF060, 0); a.end(); is_('typed names are kept when the window is closed at once', 'zz;' in json.load(open(a.data + '/settings.json', encoding='utf-8-sig')).get('exclude', ''), open(a.data + '/settings.json', encoding='utf-8').read())
def t_many():
    a = App('many', '', **{'format': '.zip'}); n = 24; [w(a.dir + '/f%02d.txt' % i, str(i)) for i in range(n)]; ps = []
    for i in range(n): a.start('--compress "%s"' % (a.dir + '/f%02d.txt' % i)); ps.append(a.p)
    t = time.time()
    while any(p.code() is None for p in ps) and time.time() - t < 40: time.sleep(.2)
    zs = [x for x in os.listdir(a.dir) if x.endswith('.zip')]; names = [m for z in zs for m in zipfile.ZipFile(a.dir + '/' + z).namelist()]; is_('24 files picked in Explorer: all packed, once', sorted(names) == ['f%02d.txt' % i for i in range(n)], (zs, len(names))); is_('one archive', len(zs) == 1, zs); [p.code() is None and p.kill() for p in ps]
def cls(c): b = C.create_unicode_buffer(200); u.GetClassNameW(c, b, 200); return b.value
def t_shutdown():
    a = App('shutdown', '', **{'format': '.zip', 'level': 0}); d = a.dir + '/big'; w(d + '/a.txt', 'a'); f = open(d + '/big.bin', 'wb'); [f.write(os.urandom(1 << 20) * 8) for _ in range(120)]; f.close(); a.start('--compress "%s"' % d); is_('running', a.wait('big.bin') or a.wait('취소', 5), a.text()); time.sleep(.3)
    part = [x for x in os.listdir(a.dir) if x.endswith('.part')]; [(u.SendMessageW(h, 0x11, 0, 0), u.SendMessageW(h, 0x16, 1, 0)) for h in a.p.tops(100)]; a.end(10); left = [x for x in os.listdir(a.dir) if x not in ('app', 'big')]; is_('Windows shutdown: no half archive left', part and not left, (part, left)); is_('originals there', os.path.exists(d + '/big.bin'))
def t_new():
    import subprocess; a = App('new', ''); os.makedirs(a.dir, exist_ok=True); z = a.dir + '/safe.zip'; run = lambda *x: subprocess.run([a.app + '/PackRat.exe', *x], cwd=a.dir, capture_output=True, env=dict(os.environ, NOWKIT_AUTOSTART_SIM='x')).returncode
    with zipfile.ZipFile(z, 'w') as f: f.writestr('사진.jpg.exe', 'x'); f.writestr('memo.txt', 'hello'); f.comment = '첫 메모'.encode()
    a.start('--open "%s"' % z); is_('warns when opening', a.wait('조심할 것 1가지'), a.text()); main = max(a.p.tops(400), key=lambda h: desk.rect(h)[2]); a.shot('warn'); a.click('자세히'); is_('says which', a.wait('사진.jpg.exe') and a.wait('바이러스 검사는 아닙니다'), a.text()); a.click('확인'); time.sleep(.5)
    lst = [c for c, t in kids(main) if 'SysListView32' in cls(c)][0]; [(u.PostMessageW(lst, 0x100, k, 1), time.sleep(.2)) for k in (0x28, 0x24)]; u.PostMessageW(lst, 0x100, 0x71, 1); is_('F2 asks for the name', a.wait('새 이름을 적어 주세요', 8), a.text()); a.type('renamed.txt'); a.shot('rename'); a.click('확인'); is_('renamed', a.wait('이름을 바꿨습니다', 15), a.text()); q = zipfile.ZipFile(z); is_('in the ZIP, note kept', 'renamed.txt' in q.namelist() and len(q.namelist()) == 2 and q.comment.decode() == '첫 메모', q.namelist()); q.close(); a.click('정보'); is_('info shows the note', a.wait('첫 메모', 8), a.text()); a.click('확인'); u.PostMessageW(main, 0x112, 0xF060, 0); a.end()
    w(a.dir + '/big.zip', os.urandom(300000)); run('stash', 'big.zip', '-n', '4', '--lose', '2'); os.remove(a.dir + '/big.zip.2-4.stash'); os.rename(a.dir + '/big.zip', a.dir + '/keep.bin'); a.start('--open "%s"' % (a.dir + '/big.zip.1-4.stash')); is_('a piece opens the gather window', a.wait('조각 4개 가운데 3개를 찾았습니다'), a.text()); a.shot('gather'); a.click('되살리기'); is_('restored', a.wait('원본과 똑같은지 확인했습니다', 15) and open(a.dir + '/big.zip', 'rb').read() == open(a.dir + '/keep.bin', 'rb').read(), a.text()); main = max(a.p.tops(400), key=lambda h: desk.rect(h)[2]); u.PostMessageW(main, 0x112, 0xF060, 0); a.end()
    with zipfile.ZipFile(a.dir + '/bomb.zip', 'w', zipfile.ZIP_DEFLATED) as f:
        with f.open('zeros.bin', 'w', force_zip64=True) as g: [g.write(bytes(1 << 20)) for _ in range(2200)]
    a.start('--extract-here "%s"' % (a.dir + '/bomb.zip')); is_('bomb: asks first', a.wait('디스크를 가득 채우려고'), a.text()); a.shot('bomb'); a.click('풀지 않기'); a.end(); is_('bomb: nothing written', not os.path.exists(a.dir + '/zeros.bin'))
def t_check():
    import subprocess; a = App('check', ''); d = a.dir; w(d + '/s/a.txt', 'hello ' * 3000); w(d + '/s/b.bin', os.urandom(200000)); run = lambda *x: subprocess.run([a.app + '/PackRat.exe', *x], cwd=d, capture_output=True, env=dict(os.environ, NOWKIT_AUTOSTART_SIM='x')).returncode
    os.makedirs(d + '/z'); run('a', 'z/good.zip', 's'); run('a', 'z/locked.zip', 's', '-p', 'Right1!'); b = bytearray(open(d + '/z/good.zip', 'rb').read()); b[zipfile.ZipFile(d + '/z/good.zip').getinfo('s/b.bin').header_offset + 9000] ^= 1; w(d + '/z/bad.zip', bytes(b)); w(d + '/z/page.zip', '<html>no</html>'); was = {f: open(d + '/z/' + f, 'rb').read() for f in os.listdir(d + '/z')}
    a.start('--test "%s"' % (d + '/z')); is_('a folder from the Explorer menu: all tested', a.wait('이상 없음 1') and a.wait('문제 1') and a.wait('암호 필요 1') and a.wait('그 밖 1'), a.text()); a.shot('check'); is_('the damaged file is shown with its name', a.wait('s/b.bin'), a.text()); is_('nothing changed', was == {f: open(d + '/z/' + f, 'rb').read() for f in os.listdir(d + '/z')})
    a.click('온전한 것만 꺼내기…'); is_('rescue', a.wait('온전한 파일 1개를'), a.text()); a.shot('rescue'); a.click('닫기'); r = d + '/z/bad (구한 파일)/s'; is_('only the good file', os.listdir(r) == ['a.txt'], os.listdir(d + '/z')); time.sleep(.5)
    a.click('암호 넣기…'); is_('asks for the password', a.wait('써 볼 암호를'), a.text()); a.type('Right1!'); a.click('확인'); is_('with the password it is fine too', a.wait('이상 없음 2'), a.text()); main = max(a.p.tops(400), key=lambda h: desk.rect(h)[2]); u.PostMessageW(main, 0x112, 0xF060, 0); is_('closes', a.end() == 0)
    ps = []
    for f in ('good', 'bad', 'page'): a.start('--test "%s"' % (d + '/z/' + f + '.zip')); ps.append(a.p)
    t = time.time(); txt = ''
    while time.time() - t < 20 and '3개 · ' not in txt: txt = ' | '.join(x for p in ps if p.code() is None for h in p.tops() for _, x in kids(h) if x); time.sleep(.3)
    is_('three files picked in Explorer: one window with all three', '3개 · ' in txt and sum(p.code() is None for p in ps) == 1, (txt[:300], [p.code() for p in ps])); [p.code() is None and p.kill() for p in ps]
def t_preset():
    a = App('preset', '', **{'format': '.zip'}); d = a.dir; w(d + '/docs/a.txt', ' '.join('word%d' % (i * 7919 % 5000) for i in range(200000))); w(d + '/docs/b.jpg', os.urandom(300000)); a.start('--compress-ask "%s"' % (d + '/docs')); is_('asks with three strengths', a.wait('다음부터 묻지 않고') , a.text()); is_('sizes are estimated', a.wait('파일 2개 · '), a.text()); time.sleep(4); a.shot('preset'); a.click('압축하기'); a.end(); z = zipfile.ZipFile(d + '/docs.zip'); is_('packed: photo stored, text packed', {os.path.basename(i.filename): i.compress_type for i in z.infolist() if not i.is_dir()} == {'a.txt': 8, 'b.jpg': 0} and z.testzip() is None); z.close(); os.remove(d + '/docs.zip')
    a.start('--compress-ask "%s"' % (d + '/docs')); a.wait('다음부터 묻지 않고'); a.click('취소'); a.end(); is_('cancel makes nothing', sorted(os.listdir(d)) == ['app', 'docs'], os.listdir(d)); a.start('--compress "%s"' % (d + '/docs')); a.end(); is_('the quick menu does not ask', os.path.exists(d + '/docs.zip'))
def t_bench():
    a = App('bench', ''); os.makedirs(a.dir, exist_ok=True); a.start(''); is_('window', a.wait('열린 압축 파일이 없습니다'), a.text()); main = max(a.p.tops(400), key=lambda h: desk.rect(h)[2]); u.SetWindowPos(main, None, 0, 0, 1100, 1500, 0x14); nav(main, 70); is_('home', a.wait('성능 테스트…'), a.text()); time.sleep(.5); a.click('성능 테스트…'); is_('opens', a.wait('내 파일로…'), a.text()); a.click('시작'); time.sleep(1.5); a.click('재기'); is_('runs', a.wait('ZIP · ', 20), a.text()); a.click('잠깐 멈춤'); time.sleep(.5); is_('pauses', a.wait('계속', 5), a.text()); a.click('계속'); is_('finishes with a result', a.wait('가장 작게:', 150), a.text()); a.shot('bench'); s = json.load(open(a.data + '/settings.json', encoding='utf-8')); is_('remembered for Auto', s.get('bench.zip.auto', 0) > 0 and 'bench.best' in s, s); a.p.kill()
for n, f in list(globals().items()):
    if n.startswith('t_') and (not only or n[2:] in only):
        b = bad
        try: f()
        except Exception: bad += 1; traceback.print_exc()
        print('ok  ' if b == bad else 'BAD ', n)
print(ok, 'ok,', bad, 'failed'); time.sleep(1); shutil.rmtree(tmp, ignore_errors=True); sys.exit(1 if bad else 0)

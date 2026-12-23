# 엔진에 들어간 Go 모듈들의 라이선스 글을 한 파일로 (같은 글은 한 번만) → 앱 assets
#   GOROOT=... GOPATH=... python -I -X utf8 engine/licenses.py
import collections, glob, os, subprocess, sys
os.chdir(os.path.dirname(os.path.abspath(__file__)))
env = dict(os.environ, GOOS='android', GOARCH='arm64', CGO_ENABLED='1', GOTOOLCHAIN='local', GOFLAGS='-mod=mod')
go = os.path.join(os.environ['GOROOT'], 'bin', 'go')
out = subprocess.run([go, 'list', '-deps', '-f', '{{with .Module}}{{.Path}}\t{{.Version}}\t{{.Dir}}{{end}}', '.'], env=env, capture_output=True, text=True, encoding='utf8', check=True).stdout
mods = sorted({tuple(l.split('\t')) for l in out.splitlines() if l.count('\t') == 2 and l.split('\t')[1]})
texts, missing = collections.OrderedDict(), []
def add(name, d):
    fs = sorted(f for f in glob.glob(os.path.join(glob.escape(d), '*')) if os.path.isfile(f) and os.path.basename(f).upper().split('.')[0].split('-')[0] in ('LICENSE', 'LICENCE', 'COPYING', 'NOTICE', 'UNLICENSE'))
    if not fs: missing.append(name)
    for f in fs: texts.setdefault(open(f, encoding='utf8', errors='replace').read().replace('\r\n', '\n').strip(), []).append(name)
add('Go standard library', os.environ['GOROOT'])
for p, v, d in mods: add(p + ' ' + v, d)
o = open('../android/app/src/main/assets/engine-licenses.txt', 'w', encoding='utf8', newline='\n')
o.write('Cloud engine: rclone and the Go modules built into it. Source of every module: https://pkg.go.dev/<name>@<version>\n')
for t, names in texts.items(): o.write('\n' + '=' * 70 + '\n' + '\n'.join(names) + '\n' + '-' * 70 + '\n' + t + '\n')
print(len(mods), 'modules', len(texts), 'texts', 'missing:', missing)

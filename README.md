# PackRat

(옛 이름: ZipNow · formerly ZipNow)

**가볍고 빠른 압축 · 풀기 — 모든 코어를 쓰는 ZIP 엔진, 최소한의 화면, CLI.**
**A light, fast archiver — a ZIP engine that uses every core, a minimal UI and a CLI.**

**[🌐 웹사이트 · Website](https://kgy9948.github.io/PackRat/)** · [다운로드 · Download](../../releases/latest)

## 기능
- ZIP 자체 엔진: 파일마다 다른 코어에서 동시에 압축 · 동시에 풀기, ZIP64(4 GB 넘는 파일 · 6만 5천 개 넘는 항목), UTF-8 이름, 옛 한국어(CP949) 이름 자동 인식, CRC 검사, 이미 압축된 파일(jpg · mp4 · zip …)은 저장만
- 7z · tar.gz · tar.zst · tar.xz · tar.bz2 · tar 만들기, rar · cab · iso 등 풀기 — Windows 에 들어 있는 tar(libarchive) 사용
- ZIP 암호(AES-256) 만들기 · 풀기 (암호가 걸린 7z · RAR 과 여러 조각으로 나뉜 압축 파일은 풀 수 없습니다)
- 똑똑하게 풀기: 맨 위 항목이 하나면 그 자리에, 여럿이면 새 폴더에. 같은 이름은 묻기 · 덮어쓰기 · 건너뛰기 · 이름 바꾸기
- 탐색기 오른쪽 클릭 메뉴 · 보내기 · 연결 프로그램 (여러 파일을 골라도 압축 파일 하나로)
- 압축 파일 창: 큰 아이콘 도구 모음(새로 압축 · 열기 · 풀기 · 골라 풀기 · 넣기 · 지우기 · 검사 · 변환 · 정보 · 도구), 폴더 트리 · 경로 줄 · 파일 종류 아이콘
- 끌어다 놓기 한 번으로 압축 · 풀기, 압축 파일 열어 보기 · 고른 항목 풀기 · 검사
- ZIP 고치기: 열어 보기에서 파일 넣기 · 항목 지우기 (남는 항목은 다시 압축하지 않고 그대로 옮겨서 큰 ZIP 도 빠름, 끝까지 성공해야 원본이 바뀜)
- 형식 바꾸기(변환): rar · 7z · tar.* · zip 을 다른 형식으로 (원본은 그대로)
- **나눠 두기**: 파일 하나를 조각(.stash) 여러 개로 나눠 USB · 다른 PC · 클라우드에 둡니다. 예를 들어 5개 가운데 아무거나 3개만 있으면 똑같이 되살아나고, 조각마다 조금씩 상해도 고칩니다. PackRat 없이도 [docs/stash.py](docs/stash.py) 로 되살릴 수 있습니다 ([조각의 모양](docs/STASH.md)). 조각은 암호가 아니니 비밀은 암호 ZIP 으로 만든 뒤 나누세요
- **비교**: 압축 파일끼리 또는 폴더와 견주어 다르거나 빠진 파일을 찾습니다
- **미리 재 보기**: 압축하기 전에 형식마다 크기와 시간을 어림합니다 (고르게 뽑은 조각을 정말로 압축해 봄)
- ZIP 안에서 이름 바꾸기 · 옮기기(F2), ZIP 에 적힌 메모 보기 · 고치기
- 모르는 사람이 보낸 압축 파일: 꾸민 이름(사진.jpg.exe) · 폴더 밖을 노리는 이름 · 지나치게 커지는 파일을 풀기 전에 알려 줍니다. 인터넷에서 받은 표시는 푼 파일에도 남습니다 (바이러스 검사는 아닙니다)
- 압축할 때 뺄 이름 (기본: Thumbs.db · desktop.ini · .DS_Store, `*.tmp; node_modules; .git` 처럼 직접), 여러 개를 놓으면 하나로 묶기 / 각각 따로
- 압축한 뒤 바로 검사, 작업 후 원본 · 다 푼 압축 파일을 휴지통으로 (선택, 기본 꺼짐)
- 실험실 (기본 꺼짐): 🧪 받은 압축 파일 자동으로 풀기 · 🧪 내용을 보고 저장만 하기 · 🧪 안에 든 압축 파일도 풀기 · 🧪 Ctrl+V 로 바로 압축 · 🧪 비슷한 파일끼리 모아 압축(tar.gz · tar.zst)
- 관리자 권한은 쓸 수 없는 폴더에 풀 때만 요청
- 심플 다크 / 심플 라이트(시스템 따름), 한국어 / English, 자체 자동 업데이트
- 처음 설정 마법사: 모양 · 탐색기 연결 · 업데이트 · 압축 · 풀기 · 실험실을 한 단계씩 (건너뛰기 가능, 설정 › 처음 설정 다시)
- 설정 › 정보: 버그 리포트(개인정보를 가린 로그 ZIP + 요약이 채워진 메일) · 이메일 · X · 후원

## 속도 (예시: 12스레드 i5-12400F, 657 MB · 파일 2,008개)
| | 압축 | 풀기 |
|---|---|---|
| PackRat | **2.7초** | 1.7초 |
| Windows tar (zip) | 6.3초 | 1.2초 |
| PowerShell Compress/Expand-Archive | 26.5초 | 18.5초 |

## 리눅스 (베타)
x64 · arm64, X11 (Wayland 는 XWayland). 받아서 실행 권한만 주면 되는 **AppImage** 와 deb · rpm · pacman(pkg.tar.zst) · tar.gz 가 있습니다.

- Windows 판과 같은 ZIP 엔진 · 명령줄. 파일 권한 · 심볼릭 링크 · 하드 링크까지 그대로 묶고 풉니다
- 7z · rar · iso · cab · lzh 는 배포판의 libarchive 로 열고, 없으면 앱에 든 코드로 7z · rar · tar.* 를 엽니다. 7z 만들기는 libarchive 나 7-Zip, 암호 걸린 7z 만들기는 7-Zip 이 필요합니다
- 설정에서 켜는 오른쪽 클릭 메뉴: GNOME 파일 · Nemo · Caja · Dolphin · Thunar · PCManFM. 기본 압축 프로그램으로 지정하고 되돌리기

## CLI
```
packrat a 백업.zip 문서 사진            # 형식은 확장자로: .zip .7z .tar.gz .tar.zst .tar.xz .tar.bz2 .tar
packrat a 소스.tar.zst src --max
packrat a 비밀.zip 서류 -p 암호          # AES-256
packrat a 소스.zip 프로젝트 -x node_modules -x "*.tmp" --verify   # 빼고 압축 · 만든 뒤 검사
packrat cv 받은파일.rar 받은파일.zip      # 형식 바꾸기
packrat x 받은파일.7z                    # 똑똑하게 풀기
packrat x 백업.zip -o D:\복원 -y         # 덮어쓰기
packrat l 백업.zip
packrat t 백업.zip
packrat u 백업.zip 새문서.docx --in 문서      # ZIP 에 넣기 (같은 이름은 바꿈)
packrat d 백업.zip 임시                        # ZIP 에서 지우기 (폴더면 안의 것까지)
packrat rn 백업.zip 문서/옛것.txt 새것.txt      # ZIP 안에서 이름 바꾸기
packrat note 백업.zip "2026년 사진"            # 메모
packrat cmp 백업.zip 문서                      # 비교: 같으면 0, 다르면 1
packrat guess 사진                             # 형식마다 크기 · 시간 어림
packrat look 받은파일.zip                      # 풀기 전에 살펴보기
packrat stash 백업.zip -n 5 --lose 2 -o D:\ -o E:\   # 조각 5개, 2개까지 잃어도 됨
packrat gather E:\백업.zip.2-5.stash D:\       # 조각 모으기 (--check 검사 · --refill 없는 조각 만들기)
packrat formats
암호: -p 암호 · --ask (화면에 보이지 않게 물음)
공통: --json  -q  -y   ·  -t 코어 수
```

## 앱 성격
| 항목 | PackRat |
|---|---|
| 관리자 권한 | O (선택적 — 쓸 수 없는 폴더에 풀 때만) |
| 자동 실행 | X |
| NowDock 실행 버튼 | O |
| NowDock 관리 · 업데이트 | O · O |
| 앱 자체 자동 업데이트 | O |
| 추가 테마 · 클로드 에디션 | O · O |
| CLI | O |

## 빌드
.NET SDK 6 이상: `dotnet build -c Release` → `bin\Release\PackRat.exe` (.NET Framework 4.8, 런타임 설치 불필요).
공용 코드 `src\Kit` 는 NowKit(NAMU.LABS 공용 UI · 업데이트 · CLI)에서 옵니다.

## English
PackRat is a small archiver with its own multi-core ZIP engine (parallel compression and extraction, ZIP64, UTF-8 and legacy CP949 names, CRC checks) plus 7z and tar.* creation and rar/cab/iso extraction through the libarchive-based tar built into Windows. It can convert between formats, leave out names by pattern, verify right after compressing and optionally move originals to the Recycle Bin, plus opt-in Labs features (auto-extract downloads, store-by-content, nested extraction, Ctrl+V to compress, similar files together). **Stash in pieces** splits a file into .stash pieces for several places: for example any 3 of 5 restore it exactly, even if pieces are damaged in different spots, and [docs/stash.py](docs/stash.py) does it without PackRat (pieces are not encrypted). It can also compare archives and folders, estimate size and time per format before compressing, rename inside a ZIP and keep a note in it. Disguised names, names that aim outside the folder and archives that grow enormously are pointed out before extracting, and the "downloaded from the internet" mark is kept on extracted files. It has a drop-to-compress window, an archive browser that can add and delete ZIP entries without recompressing the rest, Explorer right-click and Send to menus, AES-256 ZIP passwords and a full CLI. It can't extract 7z or RAR files with a password, or archives split into parts. A short, skippable first-run setup wizard (also in Settings › Run setup again) walks through look, Explorer integration, updates, compression, extraction and Labs. Windows 10/11.

Themes: Auto, Simple light/dark, Light Plus / Dark Plus with palettes you can make and share, and Claude Edition light/dark with its own layout.

**Linux (beta)**: x64 and arm64 as AppImage, deb, rpm, pacman package and tar.gz. Same ZIP engine and CLI, keeps permissions, symlinks and hard links, right-click menus for GNOME Files, Nemo, Caja, Dolphin, Thunar and PCManFM (Settings). Other formats use the system libarchive, with a built-in fallback for 7z, rar and tar.*.

MIT License · NAMU.LABS

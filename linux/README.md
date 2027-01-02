# PackRat — 리눅스

ZIP · 7z · tar.* · RAR · ISO 등을 열고, 모든 코어로 압축하고 풉니다. 엔진과 명령줄은 Windows 판과 같은 코드(`../src`)이고 버전도 같습니다. 관리자 권한은 쓰지 않습니다.

| 받는 파일 | 누구에게 |
|---|---|
| `PackRat-<버전>-linux-x64.AppImage` · `arm64` | 대부분. NowDock L 로 설치하거나, 실행 권한을 주고 더블 클릭 |
| `.deb` · `.rpm` · `.pkg.tar.zst` | 시스템 꾸러미로 쓰고 싶을 때 |
| `.tar.gz` | 풀어서 바로 (`./packrat`) 또는 `./install-user.sh` |

glibc 2.27 이상 (musl 은 안 됨), X11 또는 XWayland. FUSE 가 없으면 처음 한 번 `--appimage-extract-and-run` 으로 켭니다.

- **권한 · 링크 · 시간**이 그대로 들어가고 나옵니다 (ZIP · 7z · tar.*). 하드 링크는 tar 에만. root 로 하면 tar 의 주인도. setuid 는 붙이지 않습니다. 링크를 통해 푸는 폴더 밖에 쓰지 않습니다.
- **풀 때**: 옆에 다 풀고 확인한 뒤 제 이름으로 바꿉니다. 압축 파일 안에 같은 이름이 둘이면 (2) 를 붙여 모두 남깁니다 (USB 처럼 대소문자를 가리지 않는 디스크에서는 대소문자만 다른 것도). 깨진 파일은 읽은 데까지 '(손상)' 으로.
- **ZIP 을 고칠 때**: 새 파일을 처음부터 끝까지 다시 읽어 확인한 뒤에만 바꿉니다. 링크로 이어 둔 ZIP 은 그 원본을 고칩니다. 여러 번 한꺼번에 고쳐도 차례로.
- **휴지통**: 압축 파일에 모두 들어 있는 것을 확인한 뒤에만, 파일 관리자와 같은 휴지통(freedesktop 규격)으로. 다른 디스크면 그 디스크의 `.Trash-번호` 로. 휴지통을 만들 수 없는 곳이면 원본을 둡니다.
- **압축 파일 안에서 연 파일**을 고치면 다시 넣을지 물어봅니다. 그 전까지 `~/.cache/PackRat/open` 에 남아 있어 앱이나 컴퓨터가 꺼져도 다음에 물어봅니다.
- **이름**: 옛 한국어 Windows 의 이름(CP949)과 macOS 의 풀어 쓴 한글을 제대로 읽습니다.
- **암호**: ZIP 은 AES-256. 암호 걸린 7z · RAR 도 풀지만, 그 안의 권한 · 링크는 되살리지 못합니다. 암호 걸린 7z 를 만들려면 7-Zip(`7zip` 꾸러미)이 필요합니다.
- 7z 만들기 · ISO · CAB · LZH 는 배포판의 libarchive 를 씁니다 (deb · rpm · pacman 은 함께 설치). 없으면 ZIP · tar.* · 7z · RAR 풀기는 앱 안의 코드로 되고, .xz 의 확인 값과 tar 안의 CP949 이름은 보지 못합니다.

## 파일 관리자
AppImage 를 앱 메뉴에 등록하거나 꾸러미로 설치하면 '연결 프로그램'에 나옵니다. 오른쪽 클릭 메뉴와 기본 앱은 **켰을 때만** 내 계정에 씁니다 (처음 설정 · 설정 · `packrat shell on|off`). 끄면 우리가 만든 것만 지우고 기본 앱은 전의 것으로 되돌립니다.

| 관리자 | 쓰는 곳 |
|---|---|
| GNOME 파일 (Nautilus) | nautilus-python 이 있으면 메뉴, 없으면 '스크립트' 하위 메뉴 |
| Nemo · Caja | 동작 · 스크립트 |
| Dolphin · Konqueror | `~/.local/share/kio/servicemenus` |
| Thunar | `uca.xml` 에 우리 항목만 더함 |
| PCManFM | `~/.local/share/file-manager/actions` |

```
packrat a 백업.tar.zst 문서 사진 --verify     # .zip .7z .tar.gz .tar.zst .tar.xz .tar.bz2 .tar
packrat x 받은파일.zip -o 폴더                 # l 목록 · t 검사 · u 넣기 · d 지우기 · cv 형식 바꾸기 · sum 확인 값 · bench 성능 테스트 (모두 --json)
```

## 빌드 · 시험
`dotnet build linux/PackRat.Linux.csproj` (Windows 에서도 됨), 배포본은 `bash ../NowKit/Linux/build.sh ZipNow`. 엔진 시험은 `dotnet publish tests/linux -c Release -r linux-x64 -o out` 뒤 리눅스에서 `./packtests` (unzip · tar · 7z 와 견줌), 명령줄은 `python3 tests/cli.py <packrat> <임시 폴더>`.

## English
PackRat for Linux uses the same engine and command line as the Windows version. Permissions, symbolic links and times are kept (hard links and, as root, owners in tar). Files are written next to their target, checked, and only then renamed. Changing a ZIP reads the new file back before swapping. Originals go to the desktop's trash only after every file was found in the archive. Names from old Korean Windows and macOS are read correctly. File manager menus (Nautilus, Nemo, Caja, Dolphin, Thunar, PCManFM) and the default app are set up only when you switch them on, in your own account, and can be undone. Needs glibc 2.27+ and X11 or XWayland; libarchive adds 7z creation, ISO, CAB and LZH.

# Changelog

## 1.13.0 (2027-01-02) — 압축 파일 검사 · 세 가지 세기 · 성능 테스트 · Test archives, three strengths, speed test
Windows · 리눅스 · Android 모두
- **압축 파일 검사.** 압축 파일 여러 개나 폴더를 한꺼번에 검사합니다. 시작 화면과 왼쪽 메뉴의 '검사', 탐색기 · 파일 관리자의 오른쪽 클릭, 열어 둔 압축 파일의 '검사' 단추에서 시작합니다. 폰에서는 파일을 길게 눌러 여러 개를 골라도 됩니다
  - 파일마다 이상 없음 · 손상됨(어느 파일이, 어디서) · 잘림 · 암호 필요 · 조각 없음(없는 조각의 이름) · 압축 파일 아님을 말하고, 무엇을 하면 되는지 한 문장으로 알려 줍니다
  - 내용의 확인 값이 없는 형식(tar 등)은 '구조 이상 없음' 이라고만 합니다. 확인하지 못한 것을 이상 없다고 하지 않습니다
  - 깨진 압축 파일에서 온전한 파일만 꺼내고, 옆에 나눠 둔 조각(.stash)이 있으면 그것으로 되살립니다. 손상된 것만 고른 폴더로 옮길 수 있습니다. 저절로 지우는 일은 없습니다
  - SHA-256 · SHA-1 · MD5 · CRC32 값과 견줍니다. 옆에 있는 .sha256 · SHA256SUMS · .sfv 는 저절로 찾고, 붙여 넣어도 됩니다. 이런 파일을 만들 수도 있습니다 (만들기는 Windows · 리눅스)
  - 안에 든 압축 파일까지 볼 수 있고, 보고서를 글이나 표로 저장합니다. 꾸민 이름 같은 조심할 것은 손상과 따로 보여 줍니다
  - Windows: 원하면 그 파일만 Microsoft Defender 로도 살펴봅니다. 설정은 바꾸지 않고, 찾아도 지우지 않습니다
- **세 가지 세기: 넉넉하게 · 자동 · 빡빡하게.** 압축하기 전에 셋의 크기와 시간을 나란히 보여 줍니다. '자동' 은 내용과 코어 · 메모리 · 배터리를 보고 고르고, 무엇을 왜 골랐는지 말해 줍니다. 예전의 단계는 '자세히' 안에 있습니다. 묻지 않고 바로 압축하게 끌 수도 있습니다
- **성능 테스트.** 이 기기가 형식과 세기마다 얼마나 빨리, 얼마나 작게 압축하는지 15초나 1분 동안 잽니다
- **7z 를 모든 코어로 만듭니다.** 전에는 한 코어만 썼습니다. 7z 검사도 여러 코어로 합니다. 큰 파일 하나뿐인 ZIP 과 tar.gz 도 여러 코어로 만듭니다
- '빡빡하게' 로 만든 ZIP 은 보통 deflate 라 어디서나 열립니다
- Windows: 나뉜 압축 파일(.001 · .z01 · .part1.rar)을 엽니다. 나뉜 ZIP(.z01)은 리눅스에서도, 나뉜 ZIP 과 7z 의 검사는 폰에서도 됩니다
- 명령줄: `packrat t` 에 여러 파일과 폴더, `packrat sum`(확인 값), `packrat bench`(성능 테스트), `--preset loose|auto|tight`
- 명령줄에서 세기를 정하지 않으면 이제 '자동' 입니다
- Android: 크기를 알 수 없는 파일을 Now 서버로 올리면 늘 실패하던 것을 고쳤습니다

**잰 값** (i5-12400F 12스레드, 다른 작업도 하던 PC, 번갈아 2번 중 빠른 값. 시간 · 원본에 대한 크기, 작을수록 좋음)

| | 문서 · 소스 (157 MB, 12,528개) | 사진 · 영상 (230 MB, 2,524개) | 섞인 폴더 (142 MB, 1,256개) |
|---|---|---|---|
| ZIP PackRat 1.12.0 기본 | 15초 · 31.2% | 1.4초 · 100.2% | 1.0초 · 48.8% |
| ZIP **넉넉하게** | 2.3초 · 35.4% | 0.8초 · 100.2% | 0.7초 · 51.6% |
| ZIP **자동** | 7.1초 · 30.4% | 1.0초 · 100.2% | 1.2초 · 48.9% |
| ZIP **빡빡하게** | 7.5초 · 30.4% | 2.9초 · 94.9% | 3.3초 · 46.6% |
| ZIP 7-Zip 보통 (-mx5) | 5.0초 · 30.8% | 1.5초 · 94.7% | 2.1초 · 47.0% |
| ZIP 7-Zip 최고 (-mx9) | 24초 · 30.4% | 13초 · 94.5% | 12초 · 46.4% |
| 7z PackRat 1.12.0 기본 | 133초 · 16.1% | 86초 · 93.6% | 44초 · 38.7% |
| 7z **넉넉하게** | 6.0초 · 24.1% | 1.3초 · 100.0% | 4.5초 · 42.9% |
| 7z **자동** | 31초 · 14.9% | 14초 · 93.7% | 31초 · 37.3% |
| 7z **빡빡하게** | 80초 · 11.8% | 72초 · 92.1% | 80초 · 35.5% |
| 7z 7-Zip 보통 (-mx5) | 42초 · 13.1% | 12초 · 93.0% | 22초 · 35.2% |
| 7z 7-Zip 최고 (-mx9) | 57초 · 10.0% | 22초 · 89.9% | 24초 · 34.2% |
| tar.zst PackRat 1.12.0 기본 | 2.7초 · 21.2% | 2.1초 · 95.0% | 1.5초 · 44.4% |
| tar.zst **넉넉하게** | 1.9초 · 33.0% | 0.8초 · 96.4% | 0.4초 · 51.4% |
| tar.zst **자동** | 5.5초 · 21.0% | 1.6초 · 95.1% | 1.8초 · 44.4% |
| tar.zst **빡빡하게** | 38초 · 11.0% | 29초 · 90.9% | 32초 · 37.2% |

가장 작은 7z 는 아직 7-Zip 이 만듭니다. '자동' 7z 는 1.12.0 보다 빠르고, '빡빡하게' ZIP 은 7-Zip 최고와 비슷한 크기를 몇 배 빨리 만듭니다. '자동' ZIP 은 거의 줄지 않는 사진 · 영상을 그대로 담습니다.

---
Windows, Linux and Android
- **Test archives.** Tests many archives or whole folders at once. Start it from 'Test' on the start page or the left menu, from the right-click menu of Explorer and Linux file managers, or with the Test button of an open archive. On the phone, long-press files and select several
  - For each file it says fine, damaged (which files and where), cut off, password needed, parts missing (by name) or not an archive, and in one sentence what you can do
  - Formats without checksums for the contents, such as tar, only get "structure is fine". What could not be proven is not called fine
  - Rescues the good files from a damaged archive, or restores it from stash pieces (.stash) lying next to it. Damaged ones can be moved to a folder you choose. Nothing is ever deleted by itself
  - Compares with SHA-256, SHA-1, MD5 and CRC32. A .sha256, SHA256SUMS or .sfv file next to the archive is found automatically, or you paste the value. It can also make such files (Windows, Linux)
  - Looks into archives inside archives if you want, and saves a report as text or table. Things to watch out for, such as disguised names, are shown apart from damage
  - Windows: on request, Microsoft Defender scans just that file. No settings are changed and nothing is deleted
- **Three strengths: Loose, Auto, Tight.** Before compressing, size and time of all three are shown side by side. Auto looks at the contents, cores, memory and battery, and says what it chose and why. The old levels are under Details. The question can be switched off
- **Speed test.** Measures in 15 seconds or a minute how fast and how small this device compresses with each format and strength
- **7z is now made on every core.** It used only one before. Testing 7z uses several cores too, and so do ZIP and tar.gz with a single big file
- ZIPs made with Tight are normal deflate and open everywhere
- Windows: opens split archives (.001, .z01, .part1.rar). Split ZIP (.z01) also works on Linux, and the phone can test split ZIP and 7z
- Command line: `packrat t` takes several files and folders, plus `packrat sum` (checksums), `packrat bench` (speed test) and `--preset loose|auto|tight`
- Without a strength on the command line, Auto is used now
- Android: uploading a file of unknown size to a Now server always failed. Fixed

**Measured** (i5-12400F, 12 threads, PC also busy with other work, best of 2 alternating runs. Time · size compared with the original, smaller is better)

| | Documents, source (157 MB, 12,528 files) | Photos, videos (230 MB, 2,524 files) | Mixed folder (142 MB, 1,256 files) |
|---|---|---|---|
| ZIP PackRat 1.12.0 default | 15 s · 31.2% | 1.4 s · 100.2% | 1.0 s · 48.8% |
| ZIP **Loose** | 2.3 s · 35.4% | 0.8 s · 100.2% | 0.7 s · 51.6% |
| ZIP **Auto** | 7.1 s · 30.4% | 1.0 s · 100.2% | 1.2 s · 48.9% |
| ZIP **Tight** | 7.5 s · 30.4% | 2.9 s · 94.9% | 3.3 s · 46.6% |
| ZIP 7-Zip normal (-mx5) | 5.0 s · 30.8% | 1.5 s · 94.7% | 2.1 s · 47.0% |
| ZIP 7-Zip ultra (-mx9) | 24 s · 30.4% | 13 s · 94.5% | 12 s · 46.4% |
| 7z PackRat 1.12.0 default | 133 s · 16.1% | 86 s · 93.6% | 44 s · 38.7% |
| 7z **Loose** | 6.0 s · 24.1% | 1.3 s · 100.0% | 4.5 s · 42.9% |
| 7z **Auto** | 31 s · 14.9% | 14 s · 93.7% | 31 s · 37.3% |
| 7z **Tight** | 80 s · 11.8% | 72 s · 92.1% | 80 s · 35.5% |
| 7z 7-Zip normal (-mx5) | 42 s · 13.1% | 12 s · 93.0% | 22 s · 35.2% |
| 7z 7-Zip ultra (-mx9) | 57 s · 10.0% | 22 s · 89.9% | 24 s · 34.2% |
| tar.zst PackRat 1.12.0 default | 2.7 s · 21.2% | 2.1 s · 95.0% | 1.5 s · 44.4% |
| tar.zst **Loose** | 1.9 s · 33.0% | 0.8 s · 96.4% | 0.4 s · 51.4% |
| tar.zst **Auto** | 5.5 s · 21.0% | 1.6 s · 95.1% | 1.8 s · 44.4% |
| tar.zst **Tight** | 38 s · 11.0% | 29 s · 90.9% | 32 s · 37.2% |

7-Zip still makes the smallest 7z files. Auto makes 7z faster than 1.12.0 did, and a Tight ZIP comes close to the size of 7-Zip ultra several times faster. Auto stores photos and videos in a ZIP as they are, because they hardly shrink.

## 1.12.0 (2027-01-02) — 나눠 두기 · 비교 · 모르는 압축 파일에 더 안전하게 · Stash in pieces, compare, safer with archives from strangers
Windows · 리눅스 · Android 모두
- **나눠 두기 · 조각 모으기.** 파일 하나를 조각 여러 개로 나눠 USB · 다른 PC · 클라우드에 둡니다. 예를 들어 5개로 나누고 2개까지 잃어도 되게 하면 아무 조각 3개로 원본이 똑같이 되살아납니다. 조각마다 다른 곳이 상해도 서로 고치고, 없는 조각은 다시 만들 수 있습니다. PackRat 이 없어도 되살릴 수 있게 조각의 모양과 작은 Python 프로그램을 함께 공개합니다. 조각은 암호가 아닙니다
- **비교.** 압축 파일끼리, 또는 폴더와 견주어 다르거나 한쪽에만 있는 파일을 보여 줍니다
- **미리 재 보기.** 압축하기 전에 형식마다 크기와 시간을 어림하고, 고른 형식으로 바로 압축합니다
- ZIP 안에서 이름을 바꾸거나 다른 폴더로 옮깁니다 (F2). ZIP 에 적힌 메모를 보고 고칩니다
- 🧪 실험실: 비슷한 파일끼리 모아 tar.gz · tar.zst 를 더 작게 (Windows · 리눅스)

모르는 사람이 만든 압축 파일
- **풀면 디스크를 가득 채우는 작은 파일(압축 폭탄)을 풀기 전에, 크기가 적혀 있지 않으면 푸는 도중에 멈추고 물어봅니다**
- 인터넷에서 받은 압축 파일을 풀면 푼 파일에도 그 표시가 남아 Windows 가 실행 전에 알려 줍니다. 전에는 실험실에서 켜야 했습니다. 설정에서 끌 수 있습니다
- 사진.jpg.exe 처럼 꾸민 이름, 폴더 밖을 노리는 이름, 프로그램마다 다르게 보이는 ZIP 을 열 때 알려 줍니다. 글자 방향을 뒤집는 문자는 풀 때 '_' 로 바꿉니다
- 크기를 터무니없이 적거나 폴더를 수만 겹으로 만든 ZIP 이 앱을 멈추게 하던 것을 고쳤습니다. 오래 걸리는 목록 읽기를 취소하면 뒤에서도 멈춥니다
- 명령줄: 암호를 --ask 로 물어보게 해서 명령 기록에 남지 않게 할 수 있습니다. 이름 속의 제어 문자는 터미널에 그대로 내보내지 않습니다
- 암호 ZIP 의 한 항목이 상했을 때 나머지는 풀립니다. 리눅스에서 libarchive 가 없으면 바뀐 내용을 알아채지 못할 수 있던 것도 고쳤습니다
- 리눅스: 깨진 bzip2 가 든 ZIP 에서 영원히 멈춰 있을 수 있던 것을 고쳤습니다
- 갑자기 꺼져 남은 임시 파일을 다음에 같은 ZIP 을 만들거나 고칠 때 치웁니다
- Android: 확장자 없이 한글로 끝나는 짧은 이름(회의록 · 메모)이 ZIP · tar 안에서 마지막 글자가 깨지던 것을 고쳤습니다
- Android: ZIP 을 고치면 그 안의 메모가 사라지던 것을 고쳤습니다. 메모리를 지나치게 요구하는 7z · xz 가 앱을 죽이지 않습니다

---
Windows, Linux and Android
- **Stash in pieces.** Splits one file into pieces for USB sticks, other PCs or the cloud. With 5 pieces of which 2 may be lost, any 3 restore the file exactly. Pieces damaged in different places repair each other, and missing pieces can be made again. The format and a small Python script are published, so PackRat is not needed to get a file back. Pieces are not encrypted
- **Compare.** Shows files that differ or exist on one side only, between two archives or an archive and a folder
- **Estimate first.** Estimates size and time for each format before compressing, then compresses with the one you pick
- Rename or move files inside a ZIP (F2), and read or change the note in a ZIP
- 🧪 Labs: put similar files together for smaller tar.gz and tar.zst (Windows, Linux)

Archives from strangers
- **Small archives made to fill up your disk are stopped and asked about before extracting, or on the way if they don't state their size**
- Files extracted from a downloaded archive keep the "downloaded from the internet" mark, so Windows warns before running them. This used to be a Labs option and can be switched off in Settings
- Disguised names such as photo.jpg.exe, names that aim outside the folder and ZIPs that look different in other programs are pointed out on opening. Characters that turn a name around become "_"
- ZIPs with absurd sizes or tens of thousands of nested folders no longer stall the app, and cancelling a long listing really stops it
- Command line: --ask asks for the password so it stays out of the command history, and control characters in names no longer reach the terminal
- With one damaged entry in a ZIP with a password, the others still come out. On Linux without libarchive, altered contents in such a ZIP could go unnoticed; fixed
- Linux: a ZIP with damaged bzip2 data could hang forever; fixed
- Temporary files left by a crash are cleaned up the next time the same ZIP is made or changed
- Android: short names that end in Korean letters without an extension no longer lose their last letter in ZIP and tar
- Android: editing a ZIP no longer drops its note, and 7z or xz files that demand too much memory no longer crash the app

## 리눅스 1.11.3 (첫 시험판 · first test version)
- **PackRat 을 리눅스에서도 씁니다.** Windows 판과 같은 엔진 · 화면 · 명령줄이고, NowDock L 에서 설치할 수 있습니다. AppImage · deb · rpm · pacman · tar.gz, x64 와 arm64
- 권한 · 링크 · 시간이 그대로 들어가고 나옵니다. 휴지통은 파일 관리자와 같은 휴지통을 씁니다
- 오른쪽 클릭 메뉴(Nautilus · Nemo · Caja · Dolphin · Thunar · PCManFM)와 기본 앱은 켰을 때만 등록하고, 끄면 되돌립니다
- 여러 배포판에서 화면 없이 시험했고 실제 노트북에서의 확인은 이제부터입니다

---
- **PackRat for Linux.** The same engine, window and command line as on Windows, also in NowDock L. AppImage, deb, rpm, pacman and tar.gz for x64 and arm64
- Permissions, links and times are kept, and the trash is the one your file manager uses
- Right-click menus (Nautilus, Nemo, Caja, Dolphin, Thunar, PCManFM) and the default app are set only when you switch them on, and can be undone
- Tested on several distributions without a real screen; tests on real laptops start now

## Android 1.10.1 (2026-12-26) — 파일을 잃을 수 있던 문제 고침 · Fixes for ways to lose files
- 고른 폴더에 풀며 덮어쓸 때, 다 풀고 확인한 뒤에만 있던 파일을 바꿉니다. 도중에 멈추거나 압축 파일이 깨졌어도 있던 파일이 남습니다
- 압축 파일을 고치면 새 파일을 늘 처음부터 끝까지 다시 읽어 확인한 뒤에 바꿉니다
- 목록이 깨졌거나 잘린 압축 파일은 그렇다고 알리고, 고치지 못하게 막습니다. 내용이 바뀐 .tar.gz 도 알아챕니다. 하나가 깨진 ZIP 에서 나머지는 풀립니다
- 안에 같은 이름이 둘 있거나 링크가 있는 폴더를 옮겨 꺼내면, 꺼내지 못한 것이 사라지지 않게 압축 파일 안의 것을 남깁니다
- 읽을 수 없는 폴더가 있으면 압축이 '완료' 가 아니라 '일부를 넣지 못했습니다' 로 나옵니다
- 앱을 켜면 Google 의 'Android 개발자 확인' 안내가 나옵니다. 이번만 · 다음 업데이트까지 · 평생 보지 않기를 고를 수 있고, 설정 › 정보에서 다시 볼 수 있습니다. 압축 파일을 열거나 공유로 들어왔을 때는 나오지 않습니다

---
- Overwriting while extracting into a folder you picked now replaces a file only after the new one is complete and checked. If you stop or the archive is damaged, the existing file stays
- A changed archive is always read back from start to end before it replaces the old one
- Archives that are cut off or have a damaged file list say so and can't be edited. Altered .tar.gz files are noticed, and the good files of a damaged ZIP are still extracted
- Moving something out keeps it in the archive if a second file of the same name or a link could not be taken out
- If a folder can't be read, compressing reports "Some items were left out" instead of "Compressed"
- When you start the app, a notice about Google's Android developer verification appears. Close it once, until the next update or for good; Settings › About shows it again. It stays away when you open or share a file

## 1.11.3-2 (리눅스 파일만 다시 · Linux files only, 2026-12-27)
- **켤 때 나오는 로고에 흰 줄이 뒤엉켜 보이던 것을 고쳤습니다**
- **KDE Plasma 의 작업 표시줄과 앱 메뉴에 아이콘이 비어 보이던 것을 고쳤습니다.** 한 번 켜면 이미 있던 메뉴 항목도 고쳐집니다
- 글자 칸에 커서가 있는 동안 CPU 를 2% 쯤 쓰던 것을 고쳤습니다. 한글 입력기(ibus · fcitx)를 데스크톱이 알려 주지 않아도 찾습니다
- 1.11.3 의 리눅스 파일을 바꿔 올린 것이라 먼저 받은 것은 스스로 알아채지 못합니다. 새 NowDock L 이 업데이트로 보여 주고, 아니면 한 번 직접 받아 주세요. rpm 은 `sudo dnf install ./파일.rpm`

---
- **The logo at start is no longer a tangle of white lines**
- **The icon no longer stays empty in the KDE Plasma task bar and app menu.** Opening the app once also repairs the existing menu entry
- A window with the cursor in a text box no longer uses about 2% CPU. The input method (ibus, fcitx) is found even if the desktop does not announce it
- The Linux files of 1.11.3 were replaced, which an earlier download cannot notice. The new NowDock L shows it as an update; otherwise please download it once. For the rpm: `sudo dnf install ./file.rpm`

## 1.11.3 (2026-12-26) — 마무리 고침 · Follow-up fixes
- 작은 파일이 아주 많은 ZIP 을 다시 빠르게 풉니다 (1.11.2 에서 느려졌던 것)
- 폴더와 파일이 수만 개인 압축 파일도 바로 열립니다
- 한 ZIP 에 여러 번 한꺼번에 넣거나 지우면 일부가 빠지던 것을 고쳤습니다. 이제 차례로 고치고, 그사이 다른 프로그램이 바꾼 ZIP 은 덮지 않습니다
- 앞부분이 깨진 .tar.gz · .tar.xz 등을 멀쩡한 파일로 보던 것을 고쳤습니다
- '빼고 압축할 이름' 을 적고 바로 창을 닫아도 남습니다. 좁은 창에서 끌어다 놓는 곳이 잘리지 않습니다

---
- ZIPs with very many small files extract fast again (1.11.2 had become slower)
- Archives with tens of thousands of folders and files open at once
- Several changes to one ZIP at the same time no longer lose some of them. They run one after another, and a ZIP that another program changed meanwhile is not overwritten
- .tar.gz, .tar.xz and similar files with a damaged beginning are no longer taken for good ones
- "Names to leave out" stay even if you close the window right after typing, and the drop area is no longer cut off in a narrow window

## 1.11.2 (2026-12-26) — 파일을 잃을 수 있던 문제 고침 · Fixes for ways to lose files
- **4 GB 가 넘거나 파일이 65,535개가 넘는 ZIP 이 빈 것으로 보이던 문제를 고쳤습니다.** 그런 ZIP 에 파일을 넣으면 안에 있던 것이 모두 사라졌고, 검사는 이상이 없다고 했습니다. PackRat 으로 만든 큰 ZIP 자체는 온전하니 그대로 여시면 됩니다
- ZIP 을 고칠 때는 새 파일을 옆에 만들고, 처음부터 끝까지 다시 읽어 확인한 뒤에만 바꿉니다. 리눅스 · macOS 에서 만든 ZIP 의 권한 · 링크 · 설명도 그대로 남습니다
- 풀 때도 다 풀고 확인한 뒤에 제 이름으로 바꿉니다. 압축 파일이 깨졌거나 도중에 멈춰도 있던 파일이 남습니다. 깨진 파일은 읽은 데까지 '(손상)' 을 붙여 따로 남깁니다
- 잘리거나 목록이 깨진 ZIP 은 찾아낸 파일만이라도 풀고, 온전하지 않다고 알립니다. 잘린 .gz, 내용이 바뀐 .tar.gz 도 이제 알아챕니다
- 서로 다른 폴더에서 고른 같은 이름의 파일이 하나만 들어가던 것, 압축 파일 안의 같은 이름(대소문자만 다른 것 등)이 하나만 풀리던 것: 이제 (2) 를 붙여 모두 남깁니다
- **압축한 뒤 원본을 휴지통으로**: 압축 파일을 다시 읽어 모든 파일이 들어 있을 때만 보냅니다. 빼고 압축한 것 · 링크 · 그사이 바뀐 파일이 있거나 휴지통이 없는 드라이브(USB · 네트워크)면 원본을 두고 까닭을 알려 줍니다. 푼 뒤 압축 파일을 보낼 때도 같습니다
- **압축 파일 안에서 연 파일을 고치면** ZIP 에 다시 넣을지 물어봅니다. 다시 넣을 수 없는 형식이면 읽기 전용으로 엽니다
- 암호 ZIP 은 암호가 틀리면 바로 다시 묻습니다. 7z · tar 에 암호를 주면 암호 없이 만들어지던 명령줄의 문제를 고쳤습니다
- Windows 를 끄는 동안 압축하고 있었으면 만들던 파일을 치우고 끝냅니다
- 관리자 권한으로 풀 때 고른 항목과 폴더를 그대로 이어받습니다. .docx · .apk 를 압축하려고 놓으면 풀리던 것, 포터블판을 켜면 설치한 PackRat 의 탐색기 메뉴가 그쪽으로 바뀌던 것도 고쳤습니다
- 7z · tar 계열에서 특수한 글자가 든 이름이 빠지거나 바뀌지 않습니다. 이미 켜져 있을 때 또 켜면 그 창이 앞으로 나옵니다

---
- **ZIP files over 4 GB or with more than 65,535 files were shown as empty.** Adding a file to one threw everything else away, and the test said it was fine. Big ZIPs made with PackRat are intact, so just open them again
- Changing a ZIP now writes a new file next to it, reads it back completely and only then swaps. Permissions, links and comments of ZIPs made on Linux or macOS stay
- Extracting also swaps files in only after they are complete and checked. If the archive is damaged or you stop, the existing file stays. What could be read of a damaged file is kept with "(damaged)" in its name
- Cut or damaged ZIPs: the files that can be found are extracted, and you are told it is not complete. Cut .gz and altered .tar.gz files are noticed now
- Files with the same name picked from different folders, and equal names inside an archive (such as differing only in case), are all kept with (2) added; before, only one survived
- **Originals to the Recycle Bin after compressing** happens only after reading the archive back and finding every file in it. If names were left out, links or changed files are there, or the drive has no Recycle Bin (USB, network), the originals stay and you are told why. The same goes for archives after extracting
- **If you change a file opened from inside an archive**, PackRat asks whether to put it back into the ZIP. Where that is not possible it opens read-only
- A wrong ZIP password is asked for again right away. On the command line, a password with 7z or tar no longer makes an archive without one
- When Windows shuts down while compressing, the unfinished file is removed
- Extracting as administrator keeps the chosen entries and folder. Dropping .docx or .apk files to compress no longer extracts them, and starting a portable copy no longer takes over the Explorer menu of the installed PackRat
- 7z and tar archives keep names with special characters. Starting PackRat again brings the open window to the front

## 1.11.1 (2026-12-25) — 창 크기와 업데이트 고침 · Window size and update fixes
- 최대화하거나 최소화한 창을 되돌릴 때마다 창이 길어져 파일 목록 아래쪽이 화면 밖으로 나가던 문제를 고쳤습니다
- 앱 안에서 업데이트하면 지금 쓰는 PackRat 이 그 자리에서 바뀝니다. 모든 사용자용으로 폴더를 직접 골라 설치했을 때 사용자 폴더에 하나 더 깔리고 쓰던 것은 옛 버전으로 남던 문제를 고쳤습니다 (PC)

---
- Restoring a maximised or minimised window no longer makes it taller, which pushed the bottom of the file list off the screen
- Updating from inside the app now replaces the PackRat you use. If it was installed for all users in a folder of your choice, a second copy went into your user folder and the one in use stayed old (PC)

## 1.11.0 (2026-12-25) — 새 이름 PackRat · New name: PackRat
- **ZipNow 의 이름이 PackRat 으로 바뀌었습니다.** 설정과 기록은 그대로 이어집니다. 옛 명령 `zipnow` 도 계속 쓸 수 있습니다
- 아이콘 · 시작 애니메이션 · 강조 색을 새로 만들었습니다
- **업데이트한 뒤 다시 켜기** (설정 › 업데이트): 업데이트가 끝나면 쓰던 상태로 다시 켤지 고릅니다 (PC · Android)
- 기본 앱으로 골라 둔 압축 파일은 그대로 PackRat 이 엽니다. 탐색기 메뉴 · 보내기 · 연결 프로그램에는 새 이름으로 나옵니다
- Android 는 1.10.0 입니다. 진행 알림의 아이콘도 새로 그렸습니다

---
- **ZipNow is now PackRat.** Your settings and history carry over, and the old `zipnow` command keeps working
- New icon, start animation and accent colour
- **Reopen after an update** (Settings › Updates): choose whether the app comes back the way it was (PC and Android)
- Archive types you had set to open with this app keep doing so. The Explorer menu, Send to and Open with show the new name
- Android is 1.10.0, with a redrawn progress notification icon

## 1.10.1 (2026-12-24) — 압축 파일 암호 · Archive passwords
- **새로 거는 암호는 영어 · 숫자 · 특수문자만**: 한글이 든 암호는 프로그램과 기기마다 다르게 저장되어 다른 곳에서 열리지 않을 수 있었습니다. 이제 압축할 때 그런 글자는 들어가지 않습니다 (띄어쓰기 · " · \ 도). 이미 있는 압축 파일을 열 때는 전처럼 아무 글자나 쓸 수 있습니다

---
- **New passwords use English letters, digits and symbols only**: passwords with other characters are stored differently by each program and device, so some files could not be opened elsewhere. Spaces, " and \ are left out too. Opening existing archives still accepts any password

## 1.10.0 (2026-12-24) — 새 테마 네 가지 · Four new themes
- **라이트 플러스 · 다크 플러스**: 미리 만든 색 묶음을 고르거나 색 · 모서리 · 간격을 바꿔 나만의 팔레트로 저장하고, 코드로 주고받을 수 있습니다 (설정 › 화면)
- **클로드 에디션 라이트 · 다크**: 압축 파일 목록이 줄 노트처럼 정리되고, 열기 · 압축 · 풀기 버튼은 화면 아래에 모입니다
- 비어 있던 왼쪽 메뉴 아이콘을 채웠습니다
- 키보드로 버튼 · 목록 상자 · 슬라이더를 모두 다룰 수 있습니다
- 기본 테마는 그대로 자동(심플 라이트 · 심플 다크)입니다

---
- **Light Plus and Dark Plus**: pick a ready-made palette, or change colours, corners and spacing, save your own and share it as a code (Settings › Display)
- **Claude Edition light and dark**: archive lists read like ruled paper, with Open, Compress and Extract gathered at the bottom
- The side menu now has its icons, which were missing
- Buttons, drop-down lists and sliders all work from the keyboard
- The default stays Auto (Simple light / Simple dark)

## 1.10.0 리눅스 (2026-12-24, 베타 · beta) — 리눅스 판 첫 공개 · First Linux version
- AppImage · deb · rpm · pacman · tar.gz (x64 · arm64). 화면 · 명령줄 · 테마는 Windows 판과 같습니다
- 권한 · 심볼릭 링크 · 하드 링크를 지키고, 압축 파일 밖으로 빠져나가는 경로와 링크는 막습니다
- 파일 관리자 오른쪽 클릭 메뉴와 기본 앱 지정을 설정에서 켜고 끕니다
- libarchive 가 없는 배포판에서도 7z · rar · tar.* 를 엽니다

---
- AppImage, deb, rpm, pacman and tar.gz (x64, arm64) with the same screens, CLI and themes as on Windows
- Keeps permissions, symlinks and hard links; paths and links that would escape the target folder are blocked
- File manager right-click menus and default-app setting can be switched on and off in Settings
- Opens 7z, rar and tar.* even without libarchive

## Android 1.9.1 (2026-12-24) — 서버 · 클라우드를 저장소처럼, 더 단순한 화면 · servers and clouds as storage, a simpler app
- **서버**: SFTP · FTP(S) · WebDAV(Nextcloud) · SMB(PC · NAS 공유, 시험 중)를 폴더처럼 엽니다. 처음 잇는 서버는 키 지문을 보여 주고, 바뀌면 경고합니다. SNCNow 의 서버 목록도 가져옵니다
- **클라우드** (시험 중): Google 드라이브 · OneDrive · Dropbox 를 비롯해 rclone 이 아는 40가지쯤. 로그인은 사용자의 브라우저에서만 하고, 받은 허용 표는 기기 안에 암호화해 둡니다
- 기기 · 서버 · 클라우드 사이의 복사 · 이동, 그 자리에서 압축 · 풀기. 연결이 끊기면 이어서 합니다. 더해 둔 곳은 다른 앱의 파일 고르기 화면에도 나옵니다 (설정에서 끄기). 하나도 더하지 않으면 아무것도 켜지지 않습니다
- **더 단순한 파일 화면**: 휴대폰에서는 저장소 · 찾기 · 새 폴더 · 정렬 · 더보기만 보이고, 파일을 고르면 그 자리가 복사 · 이동 · 이름 · 압축 · 삭제로 바뀝니다. 모두 엄지가 닿는 아래쪽에 있고, 드물게 쓰는 도구는 '도구 더 보기' 안에 있습니다
- **받는 곳 바꾸기**: 복사 · 이동 창에서 다른 폴더를 바로 고를 수 있습니다
- **설정과 처음 설정**이 짧아졌습니다. 이름도 알기 쉽게 고쳤습니다
- **테마**: 라이트 플러스 · 다크 플러스(색을 고르고 만들고 주고받는 팔레트)와 새 클로드 에디션 라이트 · 다크
- **더 안전하게**: 압축을 풀다 멈추거나 압축 파일이 깨져 있어도 덮어쓰려던 원래 파일이 남습니다. 압축 파일 안으로 옮길 때는 새 압축 파일을 끝까지 확인한 뒤에만 원본을 지웁니다. tar 를 고쳐도 권한과 링크가 그대로입니다. 푼 파일은 원래 날짜를 지킵니다
- **ZIP 암호**: 새로 만들 때는 영어 · 숫자 · 특수문자만 쓸 수 있습니다 (어디서나 열리도록). 이미 있는 압축 파일은 한글 암호도 그대로 열리고, 어느 프로그램에서 만들었는지 알아서 맞춥니다
- **고침**: PC 판과 함께 나온 새 버전을 앱이 찾지 못하던 것, 정리하는 중에 앱이 멈출 수 있던 것, 고르지 않은 줄이 고른 것으로 세어지던 것, 긴 창의 아래 단추가 자판이나 화면 아래 막대에 가리던 것
- **실험실로 옮김** (기본 꺼짐): Shizuku · 루트로 Android/data 보기, 두 폴더를 양쪽으로 맞추기. 새로 들어온 것: SNCNow 찾기 · NOW 연결
- **크기**: 클라우드 엔진이 들어 있어 앱이 약 20MB 로 커졌습니다. 엔진은 64비트 ARM 기기(요즘 폰 대부분)에만 들어가고, 다른 기기에서는 클라우드만 빼고 모두 됩니다. 클라우드를 쓸 때만 켜집니다

---
- **Servers**: SFTP, FTP(S), WebDAV (Nextcloud) and SMB (PC and NAS shares, being tested) open like folders. New servers show their key fingerprint, and a changed key raises a warning. SNCNow's server list can be imported
- **Clouds** (being tested): Google Drive, OneDrive, Dropbox and about 40 more that rclone knows. You sign in only in your own browser, and the token is stored encrypted on the device
- Copy and move between device, servers and clouds, and compress or extract right there. Lost connections are picked up again. Your places also show up in other apps' file pickers (can be turned off). Until you add one, nothing of this runs
- **A simpler file screen**: on phones you see Places, Search, Folder, Sort and More; pick a file and they turn into Copy, Move, Rename, Zip and Delete. All within reach of your thumb, with rarely used tools under "More tools"
- **Change the destination** right in the copy and move windows
- **Settings and first-run setup** are shorter, with clearer names
- **Themes**: Light Plus and Dark Plus (palettes you can pick, make and share) and the new Claude Edition light and dark
- **Safer**: if extraction stops or the archive is damaged, the file it was going to replace stays. Moving into an archive deletes the originals only after the new archive has been read back in full. Editing a tar keeps permissions and links. Extracted files keep their dates
- **ZIP passwords**: new ones take English letters, digits and symbols only, so they open anywhere. Existing archives still open with Korean and other passwords, whichever program made them
- **Fixed**: the app missing new versions released together with the PC app, a possible crash while cleaning up, an unselected row being counted as selected, and the buttons of long windows hiding behind the keyboard or the navigation bar
- **Moved to Labs** (off by default): Android/data through Shizuku or root, and two-way folder sync. New there: finding SNCNow and its NOW link
- **Size**: the cloud engine makes the app about 20 MB. It is only for 64-bit ARM devices (almost all current phones); on others everything except clouds works. It runs only while you use a cloud

## 1.9.0 (2026-12-24, 베타 · beta) — Android: 두 창 커맨더와 공간 정리 · two-pane commander and storage clean-up
> Android 앱만 바뀐 사전 릴리스입니다. PC 판은 1.8.0 이 최신입니다. · A pre-release for the Android app only; the latest PC version is still 1.8.0.

- **커맨더**: 두 창(넓은 화면은 나란히, 폰은 옆으로 밀기 + 받는 창 표시줄), 창마다 탭, 아래 기능 단추(보기 · 편집 · 복사 · 이동 · 새 폴더 · 삭제 · 압축), 끌어다 놓기, 키보드(F3~F9 · Tab · Ctrl+A …)
- **작업 줄**: 화면을 벗어나도 이어지는 복사 · 이동. 잠시 멈춤 · 이어 하기 · 취소 · 속도, 같은 이름은 건너뛰기 · 덮어쓰기 · 더 새것만 · 둘 다 두기(모두 같게), 복사한 뒤 내용 확인. 앱이 꺼져도 원본이나 완성본이 반드시 남고, 다시 열면 이어 합니다
- **압축 파일을 폴더처럼**: 들어가 보고, 꺼내고, 넣고, 지우고, 이름을 바꿉니다 (ZIP · 암호 ZIP · 7z · tar 계열)
- **도구**: 여러 개 이름 바꾸기(번호 · 날짜 · 정규식 · 미리 보기 · 되돌리기), 찾기(이름 · 내용 · 크기 · 날짜), 두 폴더 비교와 맞추기, 확인 값, 조각 나누기 · 합치기, 글 · 16진수 보기, 글 편집, 사진 · 동영상 · 소리 보기, 즐겨찾기 · 다녀온 곳, 홈 화면 바로 가기
- **공간 정리**: 저장 공간 지도, 정크, 중복 파일, 큰 파일, 안 쓰는 파일, 빈 폴더, 앱 크기, (실험실) 비슷한 사진. 지우는 것은 모두 먼저 휴지통으로 갑니다
- **휴지통**: 저장소마다 하나. 되돌리기, 정한 날이 지나면 저절로 비우기
- **저장소**: 내부 · SD · USB, 다른 앱과 클라우드가 내주는 폴더, 폰에 Shizuku 나 루트가 있으면 Android/data
- **앱 안에서 새 판 받기**(베타 받기 스위치), 버그 리포트, 태블릿 화면, 클로드 에디션 테마(종이 · 등불)
- 홈의 파일 탐색기는 커맨더로 바뀌었고 정렬 · 숨김 파일 · 고른 폴더 설정은 이어집니다

---
- **Commander**: two panes (side by side on wide screens; swipe on phones, with a strip showing the target pane), tabs per pane, a function bar (view, edit, copy, move, new folder, delete, zip), drag and drop, keyboard shortcuts (F3–F9, Tab, Ctrl+A …)
- **Job queue** that keeps going off screen: pause, resume, cancel, speed; name clashes can be skipped, overwritten, kept if newer or both kept, for all at once; optional verified copies. If the app dies, either the original or the finished copy always remains, and the job can continue next time
- **Archives as folders**: go in, copy out, add, delete and rename (ZIP, encrypted ZIP, 7z, tar family)
- **Tools**: multi-rename (counter, date, regex, preview, undo), search (name, content, size, date), folder compare and sync, checksums, split and join, text/hex viewer, text editor, picture/video/audio viewer, bookmarks and history, home screen shortcuts
- **Clean up**: storage map, junk, duplicates, large and unused files, empty folders, app sizes and (Labs) similar photos. Everything goes to the bin first
- **Bin** on every storage, with restore and automatic emptying
- **Storages**: internal, SD, USB, folders offered by cloud and other apps, and Android/data if the phone has Shizuku or root
- **In-app updates** with a "get betas" switch, bug report, tablet layout, Claude Edition themes
- The old file browser is now the commander; sorting, hidden files and picked folders carry over

## 1.8.0 (2026-12-22) — 부팅 애니메이션 · Startup animation
- **앱을 켤 때 짧은 부팅 애니메이션**: 상자가 그려지고 지퍼가 끝까지 내려옵니다. 이어서 로고 자리에서 원이 열리며 바로 앱 화면이 나옵니다 (약 1.5초)
- **끄기**: 설정 › 화면 의 부팅 애니메이션 항목. 클릭하거나 키를 누르면 그때만 건너뜁니다. Windows 의 애니메이션 효과를 꺼 두었으면 나오지 않습니다
- **Android 앱**에도 같은 애니메이션과 끄기 스위치 (설정). 화면을 누르면 건너뜁니다

---
- **A short startup animation**: the box is drawn and the zipper runs all the way down, then a circle opens from the logo onto the app (about 1.5 s)
- **Turn it off** with the startup animation switch in Settings › Display. Click or press a key to skip it once. It does not play when animation effects are off in Windows
- **The Android app** has the same animation and switch (in Settings). Tap the screen to skip it

## 1.7.0 (2026-12-22) — 앱 안에서 업데이트 · In-app updates
- **ZipNow 업데이트 창**: 새 버전 확인 → 달라진 점 → 받기 → 설치 → 다시 열기까지 브라우저를 열지 않고 앱 안에서 끝납니다. ZipNow 에 맞는 안내가 나오고, '끝낼 때 설치' 와 '이 버전 건너뛰기' 를 고를 수 있습니다
- 설치 권한 요청을 취소하면 앱을 끄지 않고 지금 버전을 그대로 씁니다

---
- **ZipNow update window**: check, read what changed, download, install and reopen without leaving the app or opening a browser. It shows guidance written for ZipNow, plus "Install on exit" and "Skip this version"
- Cancelling the administrator prompt now leaves the app running on the current version

## 1.6.1 (2026-12-22) — 깜빡임 · 끊김 고침 · Flicker fixes
- **페이지를 바꿀 때 깜빡이던 것 고침**: 예전에는 덜 그려진 화면이 최대 0.1초 동안 조각조각 보였습니다. 이제 다 그린 뒤 한 번에 바뀝니다
- **창이 사라졌다 나타나지 않음**: 테마 · 언어 · 모니터 배율이 바뀔 때 새 창을 다 그린 뒤 바꿔 끼웁니다. 알림 영역에 있거나 최소화한 창은 저절로 튀어나오지 않고, 다른 프로그램(게임)을 쓰는 중이면 포커스를 가져오지 않으며, 최대화한 창은 그대로 최대화됩니다
- 게임 전체 화면 전환처럼 배율이 잠깐 바뀔 때 여러 번 다시 그리지 않음 · 같은 페이지를 다시 그려도 보던 자리 유지

---
- **No more flicker when switching pages**: half-drawn pages used to show for up to 0.1 s; the new page now appears all at once
- **The window no longer vanishes and comes back** when the theme, language or monitor scale changes. Hidden or minimized windows stay put, focus is not taken from the app or game you are using, and maximized windows stay maximized
- Brief scale changes (a game going full screen) no longer redraw the window several times; refreshing a page keeps your scroll position

## 1.6.0 (2026-12-19) — Windows 11 기본 메뉴 · 형식 바꾸기 · 폰 파일 탐색기
- **Windows 11 기본 오른쪽 클릭 메뉴**: '더 많은 옵션 표시' 를 누르지 않아도 첫 메뉴에 **ZipNow ›** (풀기 3가지 · 각각 풀고 삭제 · 형식 바꾸기 · 열기) 와 **ZipNow 로 압축**. 설정 › 탐색기 연결 (처음 설정에도) 의 'Windows 11 기본 오른쪽 클릭 메뉴에도' — 처음 한 번 관리자 권한으로 ZipNow 서명 인증서를 신뢰하고, 앱 신원 패키지(sparse package)를 현재 사용자에게 등록. 업데이트하면 저절로 새 판으로, 제거하면 지움
- **형식 바꾸기를 오른쪽 클릭에서도**: ZipNow › 형식 바꾸기 › ZIP · 7z · tar.zst · tar.xz · tar.gz · tar.bz2 · tar (원본 옆에 새 파일, 원본은 그대로). **RAR**: WinRAR 가 깔려 있으면 그 Rar.exe 로 만들 수 있음 (RAR 은 압축 방식이 공개되지 않아 ZipNow 가 직접 만들 수 없음)
- 안드로이드 1.6.0: **파일 탐색기** — 복사 · 이동 (붙여넣기 줄), 이름 바꾸기, 삭제 (확인), 새 폴더, 공유, 이 폴더에서 찾기, 압축 파일 **형식 바꾸기** (ZIP · 7z · tar.gz · tar.xz · tar.bz2 · tar). 같은 저장소 안 이동은 즉시, 다른 저장소 · SD · USB 사이는 복사 뒤 원본 삭제

---

- **Windows 11 main right-click menu**: **ZipNow ›** (three extract modes, each with 'then delete', Convert to, Open) and **Compress with ZipNow** right in the first menu, no 'Show more options'. Settings › Explorer integration (also in setup) › 'Also in the Windows 11 main right-click menu' — trusts ZipNow's signing certificate once with admin rights and registers an app identity (sparse) package for the current user; updates follow automatically, uninstall removes it
- **Convert from the right-click menu**: ZipNow › Convert to › ZIP · 7z · tar.zst · tar.xz · tar.gz · tar.bz2 · tar (a new file next to the original). **RAR** is created through WinRAR's Rar.exe if WinRAR is installed (RAR is a closed format)
- Android 1.6.0: **file browser** — copy · move (paste bar), rename, delete (with confirmation), new folder, share, filter this folder, **convert** archives (ZIP · 7z · tar.gz · tar.xz · tar.bz2 · tar). Moves within the same storage are instant; across storage, SD or USB they copy then delete

## 1.5.0 (2026-12-19) — 오른쪽 클릭 풀기 메뉴 · Right-click extract menu
- 압축 파일 오른쪽 클릭 › **ZipNow** 하위 메뉴: **압축 해제 (여기에)** · **파일 이름 폴더로 압축 해제** · **알아서 압축 해제** (맨 위 항목이 하나면 그 자리에, 여럿이면 새 폴더), 그리고 각각의 **…후 삭제** (오류 없이 다 풀었을 때만 압축 파일을 휴지통으로) · ZipNow 로 열기. 여러 파일을 골라도 한 번에 처리
- 예전의 '여기에 풀기 (똑똑하게)' · '새 폴더에 풀기' 두 줄은 이 하위 메뉴로 바뀝니다 (창을 한 번 열면 자동으로)
- Windows 11: '더 많은 옵션 표시'(Shift+F10) 메뉴에 나옵니다

---

- Right-click an archive › **ZipNow** submenu: **Extract here** · **Extract to a folder named after the file** · **Extract smartly** (one top-level item goes right there, several go into a new folder), plus a **…then delete** version of each (the archive goes to the Recycle Bin only if everything extracted without errors) · Open with ZipNow. Works with several files selected at once
- The old 'Extract here (smart)' and 'Extract to new folder' entries are replaced by this submenu (automatically the next time the window opens)
- Windows 11: shown under 'Show more options' (Shift+F10)

## 1.4.0 (2026-12-18) — 처음 설정 · First-run setup
- 새 기능: **처음 설정 마법사** (PC · 안드로이드). 처음 켤 때 한 번만 단계별로 보여 주고, 중간에 닫아도 · 업데이트 뒤에도 다시 뜨지 않습니다. 모든 단계를 건너뛸 수 있고(모두 건너뛰기), 아무것도 안 바꾸면 지금 기본값 그대로입니다. 설정 › **처음 설정 다시** 로 언제든 다시 엽니다
- PC 단계: ① 모양 (테마 자동 / 심플 라이트 / 심플 다크, 언어 자동 / 한국어 / English — 바로 적용) → ② 탐색기 · 업데이트 (오른쪽 클릭 메뉴 · 보내기 · 연결 프로그램, 자동 확인 · 자동 설치) → ③ 압축 (형식 · 수준 · 여러 개를 놓으면 · 압축한 뒤 검사) → ④ 풀기 (풀 위치 · 같은 이름 · 푼 뒤 폴더 열기) → ⑤ 실험실 (시스템을 바꾸는 것은 원래 경고 · 관리자 권한을 그대로 거침) → ⑥ 준비 완료 (고른 내용 요약 · 쓰는 법). 키보드: Enter · Alt+→ 다음, Alt+← 이전, Esc 닫기
- 안드로이드 단계: ① 모양 (테마 · **언어 고르기** 새로 추가) → ② 파일 접근 (모든 파일 접근(권장) 또는 저장소마다 폴더 하나, 진행 알림) → ③ 압축 (기본 형식 · 수준) → ④ 파일 탐색기 (정렬 · 숨김 파일 보기) → ⑤ 실험실 → ⑥ 준비 완료
- 안드로이드: 설정 › 화면에 언어(자동 · 한국어 · English), 파일 탐색기의 정렬 · 숨김 파일 보기를 기억합니다
---
- New: **first-run setup wizard** (PC and Android). Shown once on first launch, step by step; closing it midway or updating won't bring it back. Every step can be skipped (Skip all), and changing nothing keeps the current defaults. Reopen it any time from Settings › **Run setup again**
- PC steps: ① Look (theme Auto / Simple light / Simple dark, language Auto / 한국어 / English — applied right away) → ② Explorer · Updates (right-click menu · Send to · Open with, auto check · auto install) → ③ Compress (format · level · several items · verify after) → ④ Extract (where · same names · open folder afterwards) → ⑤ Labs (system tweaks still go through their original warning and admin prompt) → ⑥ All set (summary · how to use). Keyboard: Enter · Alt+→ next, Alt+← back, Esc close
- Android steps: ① Look (theme · new **language choice**) → ② File access (All files access (recommended) or one folder per storage, progress notifications) → ③ Compression (default format · level) → ④ File browser (sort · show hidden files) → ⑤ Labs → ⑥ All set
- Android: Settings › Appearance gets a language choice (Auto · 한국어 · English); the file browser remembers its sort order and hidden-files setting

## 1.3.1 (2026-12-18) — 업데이트 확인 · Update check
- 업데이트 확인이 사이트의 releases.json 을 먼저 읽어 GitHub 요청 한도(403)에 덜 걸립니다 (3시간 이내 정보는 그대로 쓰고, 아니면 GitHub 에 물어봄).
---
- Update checks read the site's releases.json first, so they hit GitHub's rate limit (403) less often (data under 3 hours old is used as is, otherwise GitHub is asked).

## 1.3.0 — 2026-12-18
- 안드로이드 새 기능: **파일 탐색기** — 홈의 '저장소 · 파일' 에서 내부 저장소 · SD 카드 · USB 저장소(OTG)를 이름 · 남은 공간과 함께 보여 주고, 폴더를 둘러보며 바로 압축 · 풀기 · 열기. 길게 눌러 여러 개 골라 '압축'(이 폴더에 저장) · '여기에 풀기', 압축 파일을 누르면 열어 보고 '여기에 풀기', 그 밖의 파일은 다른 앱으로 열기. 이름 · 날짜 · 크기순, 숨김 파일 보기
- 안드로이드: USB · SD 를 꽂거나 뽑으면 목록이 바로 바뀌고 알려 줌. 접근은 '모든 파일 접근'(권장, 설명 후 요청) 또는 저장소마다 폴더 하나만 허용(SAF) 중에서 고름
- 안드로이드 실험실 (설정 맨 아래, 모두 기본 꺼짐, 모두 되돌리기 버튼): 🧪 작업 중 화면 켜 두기 · 🧪 USB · SD 를 꽂으면 바로 열기 · 🧪 폴더 크기 보기 · 🧪 화면 전환 빠르게 (⚠ 시스템 설정: Settings.Global 애니메이션 배율 3개 → 0.5, 경고 후 켜짐, 원래 값을 저장해 두고 끄면 정확히 되돌림, adb 로 WRITE_SECURE_SETTINGS 를 줘야 함)
- PC 실험실 추가: 🧪 뒤에서 조용히 작업 (작업 중 Windows 백그라운드 모드) · 🧪 인터넷에서 받은 표시 옮기기 (Zone.Identifier) · 🧪 긴 경로 켜기 (⚠ 시스템 설정: LongPathsEnabled = 1) · 🧪 8.3 짧은 이름 만들기 끄기 (⚠ 시스템 설정: NtfsDisable8dot3NameCreation = 1)
- PC 시스템 튜닝은 켤 때 바꾸는 값 · 생길 수 있는 문제 · 되돌리는 법을 보여 주고 관리자 권한(UAC)을 묻습니다. 원래 값은 HKLM\SOFTWARE\NAMU.LABS\ZipNow\LabBackup 에 저장해 끄면 정확히 되돌리고, 설정 › 실험실 › 모두 되돌리기 · ZipNow 제거 때도 되돌립니다

---

- Android new: **file browser** — 'Storage · Files' on the home screen lists internal storage, SD cards and USB drives (OTG) with their name and free space; browse folders and compress, extract or open right there. Long-press to select several and 'Compress' (saved in this folder) or 'Extract here'; tap an archive to open it and 'Extract here'; other files open in another app. Sort by name · date · size, show hidden files
- Android: plugging in or removing a USB drive or SD card updates the list right away and tells you. Access is either 'All files access' (recommended, asked with an explanation) or one folder per storage (SAF)
- Android Labs (bottom of Settings, all off by default, with an Undo all button): 🧪 keep the screen on while working · 🧪 open USB · SD as soon as it's plugged in · 🧪 show folder sizes · 🧪 faster transitions (⚠ system setting: the three Settings.Global animation scales → 0.5, enabled only after a warning, originals saved and restored exactly when turned off, needs WRITE_SECURE_SETTINGS granted via adb)
- More PC Labs: 🧪 work quietly in the background (Windows background mode during jobs) · 🧪 carry over the downloaded-from-the-internet mark (Zone.Identifier) · 🧪 enable long paths (⚠ system setting: LongPathsEnabled = 1) · 🧪 stop creating 8.3 short names (⚠ system setting: NtfsDisable8dot3NameCreation = 1)
- PC system tweaks show the value changed, possible problems and how to undo before turning on, and ask for admin rights (UAC). The original value is saved in HKLM\SOFTWARE\NAMU.LABS\ZipNow\LabBackup and restored exactly when turned off, with Settings › Labs › Undo all, and when ZipNow is uninstalled

## 1.2.0 — 2026-12-18
- 새 기능: 형식 바꾸기 — 압축 파일 창의 '변환' 단추로 rar · 7z · tar.* · zip 을 다른 형식으로 (원본은 그대로, 암호 ZIP → ZIP 은 암호 유지). CLI `zipnow cv 원본 새파일`
- 새 기능: 압축할 때 뺄 이름 (설정 › 압축, 기본 Thumbs.db · desktop.ini · .DS_Store, `*` `?` 사용). CLI `-x 패턴`
- 새 기능: 여러 개를 놓으면 하나로 묶기 / 각각 따로 압축 (탐색기 메뉴 · 보내기에도 적용)
- 새 기능: 압축한 뒤 바로 검사 (다시 읽어 CRC 확인). CLI `--verify`
- 새 기능: 작업 후 정리 — 압축한 뒤 원본을, 다 푼 뒤 압축 파일을 휴지통으로 (기본 꺼짐, 오류 없이 끝났을 때만)
- 실험실 (설정 맨 아래, 모두 기본 꺼짐): 🧪 받은 압축 파일 자동으로 풀기 (다운로드 폴더 감시) · 🧪 내용을 보고 저장만 하기 · 🧪 안에 든 압축 파일도 풀기 · 🧪 Ctrl+V 로 바로 압축

---

- New: Convert — the 'Convert' button in the archive window turns rar · 7z · tar.* · zip into another format (the original is kept; password ZIP → ZIP keeps the password). CLI `zipnow cv source new`
- New: names to leave out when compressing (Settings › Compress, default Thumbs.db · desktop.ini · .DS_Store, `*` `?` allowed). CLI `-x pattern`
- New: with several items, compress into one or each separately (also for the Explorer menu and Send to)
- New: check right after compressing (re-read and verify CRC). CLI `--verify`
- New: clean up afterwards — move the originals after compressing, or the archive after extracting, to the Recycle Bin (off by default, only when everything finished without errors)
- Labs (bottom of Settings, all off by default): 🧪 auto-extract downloaded archives (watches the Downloads folder) · 🧪 store by content · 🧪 extract nested archives · 🧪 Ctrl+V to compress

## 1.1.3 — 2026-12-18
- 고침: 다른 프로세스(명령 줄 · 관리자로 다시 실행 등)가 바꾼 설정을 켜져 있는 앱이 몰랐고, 나중에 저장하면서 그 값을 덮어쓰던 문제 (설정 파일이 바뀌면 다시 읽고, 저장 직전에도 다시 읽음)

## 1.1.2 — 2026-12-16
- 고침: 창을 열거나 페이지를 바꿀 때 잠깐 검은 화면 · 반쯤 그린 회색 칸으로 깨져 보이던 문제 (다 그린 뒤 한 번에 보이도록)

## 1.1.1 — 2026-12-11
- 설정 › 정보에 버그 리포트 버튼: 개인정보(사용자 이름 · 경로 · 이메일 · 토큰)를 가린 로그 ZIP 을 만들고, 기기 · 조건 · 오류 · 시각 · 원인 요약이 채워진 메일 창을 엽니다 (요약 복사도 가능)
- 이메일 · X · 후원 버튼 추가 (후원은 웹사이트의 후원 안내로 연결)
- 버그 리포트에 Windows '이 장치로 듣기'가 켜진 마이크 감지 포함 (방송 · 녹화에서 목소리가 울리는 원인)

## 1.1.0 — 2026-12-09
- 압축 파일 창을 새로: 큰 아이콘 도구 모음(새로 압축 · 열기 · 풀기 · 골라 풀기 · 넣기 · 지우기 · 검사 · 위치 보기 · 정보), 폴더 트리, 경로 줄, 파일 종류 아이콘
- 폴더째 골라 풀기 · 지우기, Backspace 로 위 폴더

## 1.0.0 — 2026-12-09
- 첫 출시: 병렬 ZIP 엔진(압축 · 풀기 · 검사, ZIP64, UTF-8 · CP949 이름), 7z · tar.gz · tar.zst · tar.xz · tar.bz2 · tar 만들기, rar · cab · iso 등 풀기(Windows tar), ZIP AES-256 암호
- 똑똑하게 풀기, 같은 이름 처리(묻기 · 덮어쓰기 · 건너뛰기 · 이름 바꾸기), 탐색기 메뉴 · 보내기 · 연결 프로그램
- ZIP 고치기: 넣기 · 지우기 (다시 압축하지 않고 옮김, 원본은 성공해야 바뀜)
- CLI: a · x · l · t · u · d · formats · shell · assoc (`--json`)
- 심플 다크 / 라이트(자동), 한국어 / English, 자체 자동 업데이트

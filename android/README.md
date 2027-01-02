# PackRat for Android

**압축 · 풀기, 두 창 파일 관리, 공간 정리 — 폰과 태블릿용 PackRat.**
**Archiver, two-pane file commander and storage cleaner — PackRat for phones and tablets.**

패키지 · Package: `com.namulabs.zipnow` · Android 8.0 (API 26) 이상

## 기능
- **압축하기**: 파일 여러 개 · 폴더를 골라 ZIP(기본) · 7z · tar.gz · tar.xz · tar.bz2 · tar 로 압축. 수준: 빠르게 · 보통 · 작게
- ZIP 은 모든 코어에서 파일마다 동시에 압축 (암호가 없을 때), ZIP64 · UTF-8 이름, 이미 압축된 파일(jpg · png · mp4 · zip · apk …)은 저장만
- ZIP 암호 (AES-256). 새 암호는 영어 · 숫자 · 특수문자만, 있는 압축 파일의 한글 암호는 만든 프로그램의 글자 방식(UTF-8 · CP949)을 알아서 찾아 엽니다
- **열기 · 풀기**: ZIP · 7z · RAR(RAR4) · tar · tar.gz · tar.xz · tar.bz2 · gz · xz · bz2. 폴더 트리로 둘러보기, 크기 표시, 모두 풀기 · 고른 것 풀기
- 똑똑하게 풀기: 맨 위 항목이 하나면 고른 폴더에 그대로, 여럿이면 압축 파일 이름의 새 폴더에
- 같은 이름이 있으면 묻기: 덮어쓰기 · 건너뛰기 · 이름 바꾸기 (남은 항목에도 모두 같게)
- 암호 걸린 ZIP · 7z · RAR 풀기, 옛 한국어(CP949) ZIP 이름 자동 인식
- 압축 파일 검사: 여러 개 · 폴더째, 손상된 파일 · 빠진 조각의 이름, 온전한 것만 꺼내기, 확인 값 견주기
- 세 가지 세기(넉넉하게 · 자동 · 빡빡하게)와 성능 테스트
- 다른 앱에서 **공유 › PackRat** 으로 보내면 바로 압축 화면, 압축 파일을 **연결 프로그램**으로 열기
- 긴 작업은 진행 알림과 함께 계속됨 (화면 회전 · 다른 앱으로 가도 유지): 진행률 · 지금 파일 · 속도 · 취소
- **파일**: 두 창 · 탭 · 끌어다 놓기 · 키보드. 휴대폰은 고른 것이 없으면 폴더에서 하는 일, 고르면 복사 · 이동 · 이름 · 압축 · 삭제를 아래에 보여 줍니다. 작업 목록(잠시 멈춤 · 이어 하기 · 같은 이름 정하기 · 내용 확인), 압축 파일을 폴더처럼, 여러 개 이름 바꾸기, 찾기, 두 폴더 맞추기, 확인 값, 나누기 · 합치기, 글 · 16진수 · 그림 · 동영상 · 소리 보기, 글 편집
- **공간 정리**: 저장 공간 지도 · 정크 · 중복 · 큰 파일 · 안 쓰는 파일 · 빈 폴더 · 앱 크기 · 🧪 비슷한 사진. 모두 먼저 휴지통으로, 휴지통은 되돌리기와 자동 비우기
- **저장소**: 내부 · SD · USB(OTG)를 꽂고 뽑으면 바로 반영. '모든 파일 접근' 또는 저장소마다 폴더 하나(SAF), 다른 앱 · 클라우드 폴더 더하기, 🧪 Shizuku · 루트로 Android/data
- 도중에 꺼져도 안전 (복사 · 이동 · 풀기 · 압축 파일 고치기): 받는 쪽에 임시 이름으로 다 쓴 뒤 제 이름으로 바꾸고, 이동은 그다음에만 원본을 지웁니다. 끊긴 작업은 다음에 이어 할 수 있습니다
- **서버 · 클라우드**: SFTP · FTP(S) · WebDAV · SMB · SyncPier(NOW 고속 연결), Google 드라이브 · OneDrive · Dropbox 등 40가지쯤(rclone). 파일 화면 · 작업 목록 · 압축에서 기기의 폴더처럼 쓰고, 다른 앱의 파일 고르기에도 나옵니다. 클라우드는 시험 중이고 64비트 ARM 기기에서만 됩니다
- 앱 안에서 새 버전 받기 (하루 한 번 확인, 베타 받기 스위치, 크기 · SHA-256 · 서명 확인)
- 최근 압축 파일 목록, 설정: 테마(자동 · 심플 · 라이트/다크 플러스 팔레트 · 클로드 에디션), 기본 형식 · 수준, 정보
- 한국어 / English (자동 = 폰 언어, 설정에서 고르기)
- 처음 설정: 모양 · 파일 접근(모든 파일 접근 / 저장소마다 폴더 하나) · 지우기와 새 버전을 한 단계씩 (건너뛰기 가능, 설정 › 처음 설정 다시)

아직 안 되는 것: RAR5 · zstd(.zst) 풀기, 7z 암호 만들기, 여러 조각(분할) 압축 파일.

## 빌드
JDK 17+ 와 Android SDK (compileSdk 35) 가 필요합니다. `local.properties` 에 `sdk.dir` 를 적어 주세요.

```
cd android
./gradlew assembleRelease      # → app/build/outputs/apk/release/app-release.apk
./gradlew testDebugUnitTest    # 복사 · 이름 바꾸기 · 맞추기 · 중복 찾기 같은 판단 부분 (src/main/…/core)
```

### 클라우드 엔진 (rclone)
클라우드는 따로 만든 실행 파일 `librclone.so` 가 맡습니다. 크기 때문에 저장소에는 없고, 없이 빌드하면 서버 기능만 되는 앱이 나옵니다.

```
bash engine/build.sh arm64-v8a      # Go 1.26+ · Android NDK → android/app/src/main/jniLibs/arm64-v8a/librclone.so
```
`engine/go.mod` · `go.sum` 이 rclone 공식 태그와 모든 모듈의 체크섬을 고정합니다. 앱은 엔진을 127.0.0.1 의 임의 포트 · 임의 암호로만 띄우고, 설정은 Android Keystore 로 감싼 암호로 잠급니다.

### 서명 키 (중요)
- 배포 서명은 `android/signing/release.jks` + `android/signing/keystore.properties` 를 씁니다 (없으면 debug 키로 서명).
- **이 두 파일은 절대 커밋하지 마세요** (`.gitignore` 에 들어 있음). **반드시 안전한 곳에 따로 백업하세요** — 잃어버리면 같은 앱으로 업데이트할 수 없습니다.

## 쓰는 오픈 소스
Apache Commons Compress (Apache-2.0) · XZ for Java (0BSD) · zip4j (Apache-2.0) · junrar (UnRAR 라이선스) · Shizuku API (MIT) · AndroidX · Jetpack Compose · JSch (BSD) · Apache Commons Net (Apache-2.0) · OkHttp (Apache-2.0) · smbj (Apache-2.0) · FreeDroidWarn — woheller69, Apache License 2.0 (text and links) · Bouncy Castle (MIT) · rclone (MIT, 들어 있는 모듈의 라이선스는 앱의 설정 › 정보 와 `app/src/main/assets/engine-licenses.txt`)

---

## English
PackRat for Android compresses files and folders into ZIP (default), 7z, tar.gz, tar.xz, tar.bz2 or tar, with Fast / Normal / Small levels. ZIP without a password is compressed on every core in parallel (ZIP64, UTF-8 names), already-compressed files are stored, and ZIP can be encrypted with AES-256.
It opens ZIP, 7z, RAR (v4), tar, tar.gz, tar.xz, tar.bz2, gz, xz and bz2: browse the folder tree, extract everything (smart: a single top item goes in place, several go into a new folder) or just the selected items, choose overwrite / skip / rename on name clashes, enter passwords for encrypted archives, auto-detect legacy Korean CP949 ZIP names and test archives for CRC errors.
The **commander** shows two panes with tabs, a function bar, drag and drop and keyboard shortcuts. Copies and moves run in a queue that survives leaving the app (pause, resume, clash rules, verified copies), archives open like folders in either pane, and there are multi-rename, search, folder sync, checksums, split/join, viewers and a text editor. **Clean up** maps the storage and finds junk, duplicates, large and unused files, empty folders and app sizes; everything goes to a bin first. It works with All files access or one folder per storage (SAF), folders from other apps, and Android/data through Shizuku or root if the phone has them. Share files to PackRat to compress them, or open archives with it from any file manager. Long jobs run with a progress notification, current file, speed and Cancel, and survive rotation. Theme: Auto / Light / Dark; language: Auto (follows the phone) / Korean / English. A short, skippable first-run setup (also in Settings › Run setup again) covers look, file access (All files access or one folder per storage), compression, the commander, deleting and Labs.

**Servers and clouds**: SFTP, FTP(S), WebDAV, SMB, SyncPier, and about 40 clouds through rclone (Google Drive, OneDrive, Dropbox …) work like folders in the commander, the job queue and archives, and appear in other apps' file pickers. The cloud engine needs a 64-bit device; build it with `bash engine/build.sh` (Go 1.26+, Android NDK).

Not yet supported: RAR5 and zstd extraction, creating encrypted 7z, multi-volume archives.

**Build:** `cd android && ./gradlew assembleRelease` (JDK 17+, Android SDK 35, `sdk.dir` in `local.properties`).

**Signing keys:** release builds are signed with `android/signing/release.jks` and `android/signing/keystore.properties`. **Never commit them** (they are git-ignored) and **back them up somewhere safe** — without them you cannot ship updates to the same app.

MIT License · NAMU.LABS · [Website](https://kgy9948.github.io/PackRat/) · [GitHub](https://github.com/kgy9948/PackRat)

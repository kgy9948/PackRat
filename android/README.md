# ZipNow for Android

**가볍고 빠른 압축 · 풀기 — 폰용 ZipNow.**
**A light, fast archiver — ZipNow for phones.**

패키지 · Package: `com.namulabs.zipnow` · Android 8.0 (API 26) 이상

## 기능
- **압축하기**: 파일 여러 개 · 폴더를 골라 ZIP(기본) · 7z · tar.gz · tar.xz · tar.bz2 · tar 로 압축. 수준: 빠르게 · 보통 · 작게
- ZIP 은 모든 코어에서 파일마다 동시에 압축 (암호가 없을 때), ZIP64 · UTF-8 이름, 이미 압축된 파일(jpg · png · mp4 · zip · apk …)은 저장만
- ZIP 암호 (AES-256)
- **열기 · 풀기**: ZIP · 7z · RAR(RAR4) · tar · tar.gz · tar.xz · tar.bz2 · gz · xz · bz2. 폴더 트리로 둘러보기, 크기 표시, 모두 풀기 · 고른 것 풀기
- 똑똑하게 풀기: 맨 위 항목이 하나면 고른 폴더에 그대로, 여럿이면 압축 파일 이름의 새 폴더에
- 같은 이름이 있으면 묻기: 덮어쓰기 · 건너뛰기 · 이름 바꾸기 (남은 항목에도 모두 같게)
- 암호 걸린 ZIP · 7z · RAR 풀기, 옛 한국어(CP949) ZIP 이름 자동 인식, 검사(CRC)
- 다른 앱에서 **공유 › ZipNow** 로 보내면 바로 압축 화면, 압축 파일을 **연결 프로그램**으로 열기
- 긴 작업은 진행 알림과 함께 계속됨 (화면 회전 · 다른 앱으로 가도 유지): 진행률 · 지금 파일 · 속도 · 취소
- **파일 탐색기**: 내부 저장소 · SD 카드 · USB 저장소(OTG)를 이름 · 남은 공간과 함께 보여 주고, 폴더를 둘러보며 그 자리에서 압축 · 여기에 풀기 · 열기 (USB 를 꽂고 뽑으면 바로 반영). '모든 파일 접근' 또는 저장소마다 폴더 하나(SAF)
- 최근 압축 파일 목록, 설정: 테마(자동 · 라이트 · 다크), 기본 형식 · 수준, 정보
- 한국어 / English (자동 = 폰 언어, 설정에서 고르기)
- 처음 설정: 모양 · 파일 접근(모든 파일 접근 / 저장소마다 폴더 하나) · 압축 · 파일 탐색기 · 실험실을 한 단계씩 (건너뛰기 가능, 설정 › 처음 설정 다시)

아직 안 되는 것: RAR5 · zstd(.zst) 풀기, 7z 암호 만들기, 여러 조각(분할) 압축 파일.

## 빌드
JDK 17+ 와 Android SDK (compileSdk 35) 가 필요합니다. `local.properties` 에 `sdk.dir` 를 적어 주세요.

```
cd android
./gradlew assembleRelease      # → app/build/outputs/apk/release/app-release.apk
```

### 서명 키 (중요)
- 배포 서명은 `android/signing/release.jks` + `android/signing/keystore.properties` 를 씁니다 (없으면 debug 키로 서명).
- **이 두 파일은 절대 커밋하지 마세요** (`.gitignore` 에 들어 있음). **반드시 안전한 곳에 따로 백업하세요** — 잃어버리면 같은 앱으로 업데이트할 수 없습니다.

## 쓰는 오픈 소스
Apache Commons Compress (Apache-2.0) · XZ for Java (0BSD) · zip4j (Apache-2.0) · junrar (UnRAR 라이선스) · AndroidX · Jetpack Compose

---

## English
ZipNow for Android compresses files and folders into ZIP (default), 7z, tar.gz, tar.xz, tar.bz2 or tar, with Fast / Normal / Small levels. ZIP without a password is compressed on every core in parallel (ZIP64, UTF-8 names), already-compressed files are stored, and ZIP can be encrypted with AES-256.
It opens ZIP, 7z, RAR (v4), tar, tar.gz, tar.xz, tar.bz2, gz, xz and bz2: browse the folder tree, extract everything (smart: a single top item goes in place, several go into a new folder) or just the selected items, choose overwrite / skip / rename on name clashes, enter passwords for encrypted archives, auto-detect legacy Korean CP949 ZIP names and test archives for CRC errors.
A built-in **file browser** shows internal storage, SD cards and USB drives (OTG) with their name and free space (updates when a drive is plugged in or removed); browse folders and compress, extract here or open files in place, with All files access or one folder per storage (SAF). Share files to ZipNow to compress them, or open archives with it from any file manager. Long jobs run with a progress notification, current file, speed and Cancel, and survive rotation. Theme: Auto / Light / Dark; language: Auto (follows the phone) / Korean / English. A short, skippable first-run setup (also in Settings › Run setup again) covers look, file access (All files access or one folder per storage), compression, the file browser and Labs.

Not yet supported: RAR5 and zstd extraction, creating encrypted 7z, multi-volume archives.

**Build:** `cd android && ./gradlew assembleRelease` (JDK 17+, Android SDK 35, `sdk.dir` in `local.properties`).

**Signing keys:** release builds are signed with `android/signing/release.jks` and `android/signing/keystore.properties`. **Never commit them** (they are git-ignored) and **back them up somewhere safe** — without them you cannot ship updates to the same app.

MIT License · NAMU.LABS · [Website](https://kgy9948.github.io/ZipNow/) · [GitHub](https://github.com/kgy9948/ZipNow)

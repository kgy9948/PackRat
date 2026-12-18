# Changelog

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

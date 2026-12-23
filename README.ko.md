# Speedwagon STS Client (Windows)

[English](README.md) | **한국어**

[![build](https://github.com/gnh1201/speedwagon-sts-win-client/actions/workflows/build.yml/badge.svg)](https://github.com/gnh1201/speedwagon-sts-win-client/actions/workflows/build.yml)
[![release](https://img.shields.io/github/v/release/gnh1201/speedwagon-sts-win-client)](https://github.com/gnh1201/speedwagon-sts-win-client/releases/latest)
[![license](https://img.shields.io/badge/license-GPL--3.0--or--later-blue)](LICENSE)

회의·영상을 위한 Windows용 실시간 영↔한 동시통역 프로그램입니다. 내가 한국어로 말하면 상대는 영어로 듣고,
상대가 영어로 말하면 나는 한국어로 듣습니다.

![실적 발표 통역 중: 모든 방향을 한 표에 방향별 색으로 표시](docs/screenshot.png)

`speedwagon-sts` 서버(실시간 영↔한 음성 통역)용 Windows 데스크톱 클라이언트입니다.
마이크·앱 오디오를 16 kHz PCM16으로 WebSocket에 스트리밍하고, 번역된 TTS(MP3)를 **선택한 출력 장치**(예: VB-Audio Virtual Cable)로 순서대로 재생합니다.

> **Mac을 쓰시나요?** 소스에서 빌드하는 Apple Silicon용 네이티브 앱이 있습니다: [맥용 시작 안내](docs/macOS/README.ko.md).

## 내려받기

[**Releases**](https://github.com/gnh1201/speedwagon-sts-win-client/releases/latest)에서 `SpeedwagonSts-<버전>-win-x64.zip`을 받아
아무 폴더에나 풀고 `SpeedwagonSts.Client.exe`를 실행하세요. 설치는 필요 없습니다(.NET 포함).
zip 옆의 `.sha256` 파일로 내려받은 파일을 확인할 수 있습니다(`Get-FileHash <zip> -Algorithm SHA256`).

- **요구 사항:** Windows 10 2004(빌드 19041) 이상, x64. 로컬 엔진은 아래 [권장 사양](#로컬-엔진-권장-사양)을 참고하세요.
  서버 모드는 인터넷 연결만 있으면 됩니다.
- **회의에 쓰려면:** [VB-Audio Virtual Cable](https://vb-audio.com/Cable/)(무료)을 설치하고 회의 앱의 마이크를 **CABLE Output**으로 고르세요.
- exe에 아직 코드 서명이 없어 처음 실행할 때 Windows SmartScreen 경고가 나올 수 있습니다: **추가 정보 → 실행**.

### 빠른 시작
1. 프로그램을 실행합니다. 처음에는 **로컬 엔진…** 창이 열립니다: **필요한 항목 다운로드**(약 3.7 GB, 한 번만)를 누르세요.
2. 미리 만들어진 두 탭 — **나 → 상대방**(내 마이크 → 회의), **상대방 → 나**(회의 소리 → 내 스피커) — 의 장치를 확인합니다
   ([기본 구성](#기본-구성-첫-실행-시-자동-생성) 참고).
3. **▶ 모두 시작**을 누르면 **전체 대화** 탭에 두 방향의 통역이 실시간으로 표시됩니다.

### 표시 언어
화면은 한국어와 영어를 지원합니다. 기본은 Windows 표시 언어를 따릅니다(한국어 Windows는 한국어, 그 밖에는 영어).
바꾸려면 창 아래 상태 표시줄 오른쪽 끝의 **🌐**을 눌러 **Windows 설정 따름**, **English**, **한국어** 중 하나를 고른 뒤,
다시 시작할지 물으면 **예**를 누르세요(통역 중이면 다음에 시작할 때 바뀝니다).
선택은 `%APPDATA%\SpeedwagonSts\settings.json`의 `UiLanguage`에 저장됩니다(`""` = Windows 설정, `"en"`, `"ko"`).

### 로컬 엔진 권장 사양

| | 최소 | 권장 |
| --- | --- | --- |
| CPU | AVX2 지원 x64, 4코어 | 6코어 이상 (예: Ryzen 5 7000 / Core i5 12세대) |
| 메모리 | 8 GB (다른 무거운 프로그램은 닫기) | 16 GB |
| GPU | — (모두 CPU로 처리) | Vulkan 드라이버가 있는 GPU, 내장 GPU도 가능 (한국어 인식을 GPU에서 처리) |
| 디스크 | 여유 4 GB | SSD에 여유 4 GB (모델 로딩이 빠름) |

- **사용량** (모든 엔진을 켜고 통역 중 측정): 한국어 인식(Cohere 2B) 1.6 GB, 번역(Hy-MT3) 2.0 GB, 영어 인식(Cohere Nano) 0.55 GB,
  앱(음성 합성 포함) 0.4 GB — **합계 약 4.5 GB**이며, 여기에 Windows와 회의 앱이 더해집니다. 내려받는 용량은 약 3.7 GB입니다.
- **측정 PC:** Ryzen 5 7430U(6코어, Radeon 내장 GPU), 16 GB. 청크당 한국어 인식 GPU 0.5초(CPU 0.8초), 영어 0.23초,
  번역은 문장당 약 1초, 음성 합성 0.3초입니다.
- **권장 사양보다 낮으면** 동작은 하지만 쉬지 않고 말할 때 지연이 더 쌓입니다(밀리면 통역 음성을 최대 2배까지 빠르게 재생).
  코어가 적으면 다른 무거운 프로그램을 닫거나 서버 모드를 쓰세요.
- Radeon 내장 GPU 외의 GPU는 시험하지 않았습니다. GPU에서 실패하면 앱이 알아서 CPU로 전환합니다.

로컬 엔진 대신 speedwagon-sts 서버를 쓰려면 **엔진**에서 **서버**를 고르고 **🔑 등록**으로 로그인하세요
([서버 인증](#서버-인증-cloudflare-access) 참고).

## 엔진: 로컬 (기본) / 서버

상단 **엔진** 선택으로 바꿉니다. 로컬 모드는 인터넷 없이 이 PC에서 모든 처리를 합니다.

| 단계 | 로컬 엔진 | 서버 (speedwagon-sts) |
| --- | --- | --- |
| 음성 인식 | 한국어: **Cohere Transcribe 2** (2B, Q5_K) · CrispASR v0.8.61 (GPU Vulkan, 실패 시 CPU), 영어: **Cohere Transcribe 2 Nano** (0.45B, Q8_0) · llama.cpp b13589 (CPU) | whisper large-v3-turbo q8_0 |
| 번역 | llama.cpp b13589 (CPU) + **Hy-MT3 1.8B Q4_K_M** (스트리밍) | Hy-MT3 1.8B 1.25bit |
| 음성 합성 | **Supertonic 2** (ONNX, 앱 내부; 선택: Supertonic 3) | edge-tts (온라인) |

처음 실행 시 **로컬 엔진…** 에서 필요한 파일(약 3.7 GB)을 내려받습니다. 저장 위치: `%LOCALAPPDATA%\SpeedwagonSts\engines`, `models`.
엔진 프로세스는 127.0.0.1 임의 포트에서만 열리고, 앱이 종료되면(비정상 종료 포함) 함께 종료됩니다.

Ryzen 5 7430U (6코어, 외장 GPU 없음) 측정, 약 4초 발화 기준:

| | 서버 | 로컬 |
| --- | --- | --- |
| 음성 인식 (언어 고정) | ~1.0 s | ~0.45–0.5 s |
| 청크 확정 → 첫 통역 음성 | 3.3–5.3 s | 1.9–2.6 s |

- 언어를 **자동 감지**로 두면 로컬 음성 인식이 청크당 약 2초로 느려집니다. 방향별로 언어를 고정하세요.
- **음성 인식 구성** (로컬 엔진… 에서 선택):
  | 구성 | 한국어 청크당 | 영어 청크당 | 비고 |
  | --- | --- | --- | --- |
  | 한국어 Cohere 2B / 영어 Cohere Nano (기본) | 약 0.5초 (GPU), 약 0.8초 (CPU) | 약 0.23초 | 두 언어 모두 가장 정확 (아래 참고) |
  | 한국어 turbo q8_0 / 영어 small | 약 3.4초 (GPU 약 1.5초) | 약 0.45초 | 한국어 6/6 정확 (GitHub·Kubernetes·풀 리퀘스트·59,800원) |
  | 모두 turbo q8_0 | 약 3.4초 | 약 3.1초 | 영어 이득은 작음 (Kubernetes 정도) |
  | 모두 small | 약 0.46초 | 약 0.45초 | 한국어 6문장 중 2문장 오인식 ("기탑의 플리 퀘스트") |
- **한국어는 Cohere Transcribe 2 (기본):** 같은 음성으로 turbo와 비교 —
  녹음된 회의 청크 182개: turbo가 틀린 "자논 본역기"(자동 번역기), "페일을 위해서는"(회의를 위해서는), "햇먹을 로빈"(헤모글로빈), "타이틀리네요"(잘 들리네요) 등을 바르게 인식.
  Zeroth 뉴스 60문장: 글자 오류율 3.41% (turbo 4.76%, 숫자 없는 문장 기준 — Cohere는 숫자를 "열 시"처럼 한글로 적음).
  청크당 Radeon 내장 GPU 0.52초, CPU 0.78초 (turbo GPU 1.55초). CrispASR(`crispasr --server`, 공식 Windows 빌드)로 실행하므로 GPU용 직접 빌드가 필요 없고
  그래픽 드라이버의 `vulkan-1.dll`만 있으면 됩니다. GPU 빌드가 시작하지 못하거나 중간에 멈추면 CPU 빌드로 넘어갑니다.
  prompt를 쓰지 않는 모델이라 한국어 인식 힌트는 표기 보정으로 적용됩니다(아래). 한국어에서는 0.45B Nano 모델이 더 빠르지만(0.19초) 덜 정확했습니다(4.36%).
- **영어는 Cohere Transcribe 2 Nano (기본):** 실제 회의 영어 청크 571개, Cohere 2B 결과를 기준으로:
  단어 오류율 **15.0%** (Whisper small 33.7%), 청크당 **0.23초**(중앙값, small 0.44초), 최악 0.5초(small 6.3초 — 가끔 반복 루프).
  예: "stealing you that" → "telling you that", "Upstich" → "Upstage", "posting now left side" → "posting on our website".
  번역 엔진과 같은 llama.cpp `llama-server`로(모델의 오디오 인코더 파일과 함께) CPU에서 돌립니다. Radeon 내장 GPU는 더 느렸고(0.29초) 한국어 인식에 씁니다.
  - Nano는 영어 방향에서도 한국어 발화를 한글로 적습니다(small은 "(speaking in foreign language)"로 넘기거나 엉뚱한 영어를 지어냄).
    이런 청크는 원문을 그대로 보여 주고 **한국어 발화 — 통역 생략**으로 표시합니다. 듣는 사람이 이미 알아듣기 때문입니다.
  - 그대로 받아 적는 추임새("uh", "um")는 번역 전에 지웁니다.
- turbo는 audio_ctx 448 미만에서 문장 반복 환각이 생기고(320·384 시험), q5_0은 448에서도 반복이 생겨 q8_0 / 448을 씁니다. 반복된 문장은 클라이언트에서 한 번만 남깁니다.
- 이 PC(6코어 노트북 CPU)에서 turbo는 서버(청크당 약 1초)보다 3배 이상 느립니다. 한국어로 쉬지 않고 계속 말하면 번역·합성과 CPU를 나눠 쓰며 대기가 쌓여(연속 6문장 시험: 첫 음성까지 5.4초 → 11초), 문장 사이에 쉼이 있는 대화에 맞습니다. 지연이 더 중요하면 "모두 small"을 고르세요.
- **turbo GPU 가속 (Vulkan):** whisper.cpp는 Windows용 Vulkan 빌드를 배포하지 않아 `tools\build-whisper-vulkan.cmd`로 직접 빌드합니다
  (필요: `winget install KhronosGroup.VulkanSDK`, VS 2022 C++ Build Tools). 빌드가 있으면 로컬 엔진… → "GPU 가속"이 자동으로 켜지고,
  GPU 시작에 실패하면 CPU로 자동 전환합니다. 실행에는 그래픽 드라이버의 `vulkan-1.dll`만 필요합니다.
  - Radeon 내장 GPU(Vega 7급, 행렬 연산 유닛 없음)에서 turbo 단독 속도는 CPU와 비슷하지만(3.4–3.8초), 번역·합성과 CPU를 다투지 않아
    연속 한국어 6문장 시험에서 청크당 3.9–4.5초 → **1.7–2.3초**, 첫 음성까지 5.1–7.3초 → **2.7–4.4초**로 줄었습니다.
  - 번역(llama.cpp)은 이 GPU에서 CPU보다 느려 CPU를 사용합니다. small은 CPU가 더 빠릅니다.
- 로컬 음성은 Supertonic 스타일 F1–F5(여성), M1–M5(남성)이며 영어·한국어 모두 같은 목소리로 합성됩니다.

### 서버 인증 (Cloudflare Access)
서버(`speedwagon-sts.catswords.net`)는 Cloudflare Access로 보호됩니다. 서버 모드에서는 모든 HTTP 요청(`/health`, `/api/voices`, `/api/tts/preview`)과
`/ws` WebSocket 연결 요청에 Access 인증 정보를 붙입니다. Access 앱 설정은 바꿀 필요가 없습니다.

- **🔑 등록:** 기본 브라우저로 Access 로그인 페이지를 엽니다(일회용 PIN, Microsoft Entra ID 등).
  `cloudflared access login`과 같은 방식을 별도 프로그램 없이 앱이 HTTPS만으로 처리합니다: 일회용 X25519 공개 키를 담아 브라우저로
  `/cdn-cgi/access/cli`를 열고, 로그인이 끝나면 Cloudflare 전달 서비스(`login.cloudflareaccess.org`)에서 그 키로만 열 수 있게 봉인된(NaCl box)
  토큰을 받아옵니다. 받은 토큰은 `cf-access-token` 헤더로 보내고, 만료(세션 시간 24시간)까지 Windows 자격 증명 관리자에 보관해
  그동안은 다시 실행해도 브라우저 없이 로그인됩니다.
  인증 없이 서버 모드로 통역을 시작하면 먼저 로그인을 권합니다. 로그인하면 버튼에 이메일이 표시됩니다.
- **▾ 메뉴:** 다시 등록, 등록 해제(저장된 토큰 삭제), **서비스 토큰 (자동화용)**:
  `CF-Access-Client-Id` / `CF-Access-Client-Secret`을 Windows 자격 증명 관리자에 저장(`settings.json`·진단 폴더에는 남지 않음)하거나
  환경 변수 `CF_ACCESS_CLIENT_ID` / `CF_ACCESS_CLIENT_SECRET`을 씁니다. 유효한 사용자 로그인이 있으면 그쪽이 우선합니다.
- 인증 정보는 https/wss로 `speedwagon-sts.catswords.net`에만 보내고 다른 호스트로는 보내지 않습니다. 리다이렉트는 따라가지 않습니다(WebSocket 포함).
- 오류: `*.cloudflareaccess.com`으로의 **302**(로그인 안 됨)는 "Cloudflare Access 인증 필요", **401/403**과 WebSocket **1008** 종료
  (로그인 만료, 허용되지 않은 계정, 틀린 토큰)는 "Cloudflare Access 인증 실패"로, 해야 할 일과 함께 표시합니다.

### 전체 대화 탭

맨 앞의 **전체 대화** 탭은 모든 통역 방향의 인식·번역을 한 표에 시간 순으로 보여 줍니다. 방향마다 색이 정해져 있어
(위쪽 범례와 각 행의 방향 칸·배경색) 누가 한 말인지 바로 구분됩니다. 번역은 굵게 표시되고, 번역 중인 문장은 그 자리에서 채워집니다.
- **▶ 모두 시작**을 누르면 이 탭으로 넘어갑니다. **새 내용 따라가기**를 끄면 스크롤이 고정됩니다.
- 행을 두 번 누르면 그 방향의 탭으로 이동합니다(오인식 표시·청크 음성 재생은 방향 탭에서).
- **전체 CSV 저장…**은 모든 방향을 시간 순으로 합쳐 `방향` 열과 함께 저장합니다.

### 인식 내용 CSV 저장

각 탭의 **인식 내용 CSV 저장…** 버튼으로 그 탭에서 인식·번역된 내용을 CSV로 저장합니다(Excel에서 바로 열리는 UTF-8 BOM).
열: 번호, 날짜, 시각, 언어, 원문, 번역, 상태. 화면 목록은 최근 300행만 보이지만, 저장은 프로그램을 켠 뒤의 전체 기록(최대 5만 행)이 대상입니다.
`=`·`+`·`@`로 시작하는 문장은 Excel이 수식으로 실행하지 않도록 앞에 `'`를 붙입니다.

### 말소리 감지 (로컬 엔진)

- **자동 VAD 임계값:** 말이 없는 동안의 배경 소음을 추적해 임계값을 소음의 약 6배(최소 RMS 0.003)로 낮춥니다. 탭의 "VAD 임계값 (최대)"는 상한입니다.
- **말 끝 판정:** 그 발화 자체의 크기보다 20 dB 작아지면 말이 끝난 것으로 봅니다. 마이크 볼륨을 올렸을 때 방 울림·숨소리가
  문장 사이를 이어 붙여 3.8초 상한에서 단어 중간이 잘리던 문제("배포해야" → "배포합니다" + "포해야 합니다")를 막습니다.
- **음성 판별:** 성대 떨림(60–400 Hz 주기성)이 100 ms 이상 있는 청크만 인식합니다. 숨소리·키보드·책상 소리는 인식 전에 버립니다.
- **음량 보정:** 작게 들어온 청크는 인식 전에 최대 20배까지 키웁니다(원본은 진단 기록에 그대로 저장).
- **잡음 판별 (2):** 성대 떨림이 0.3초 미만이면서 말소리 구간의 35% 미만인 청크도 버립니다(기침·한숨·키보드+방 소음).
  진단 기록 18회분에서 이런 청크는 "아", "안녕하세요", "감사합니다"로 잘못 나왔고, 짧은 실제 대답("예", "OK", "다행이다")은 떨림 비율이 높아 통과합니다.
- **소리 표기·감탄사 제거:** whisper가 말 대신 적는 `[beeping]`, `(gurgling)`, `*쾌*`, `♪`는 지우고, 남은 것이
  "아", "어...", "음", "하하하", "Uh, um" 같은 감탄사뿐이면 통역하지 않습니다("네", "예", "야", "OK"는 유지). 깨진 글자(�)도 지웁니다.
  진단 기록에 적용하면 표시되던 532행 중 57행이 걸러지며, 모두 잡음·감탄사였습니다.
- **한국어 인식 힌트 (로컬 엔진…):** 자주 나오는 이름·회사명·용어를 쉼표로 적습니다.
  3글자 이상 한글 용어는 모든 한국어 인식 결과에서 단어 첫머리에 비슷한 표기가 나오면 바로잡습니다 (자모 편집 거리 25% 이하, 첫 자음 계열이 같을 때).
  녹음·시험 인식 결과 908줄에 적용해 21곳을 고쳤고 모두 맞았으며, 다른 곳은 바꾸지 않았습니다 (예: "캐처즈 리서치" → "캐츠워즈리서치", "권남현" → "고남현").
  whisper turbo를 쓸 때는 whisper에 prompt로도 주어 표기를 맞춥니다.
  말소리(성대 떨림)가 0.6초 이상인 한국어 청크에만 쓰고, 결과가 반복·다른 문자·영어로 쏠리면 힌트 없이 다시 인식합니다.
  진단 기록 182청크 재인식: "캐츠워즈리서치" 6번 중 2→5번 정확, "고온담 현"→"고남현", "햇먹을 로빈"→"햇모글로빈" 등 약 10문장 개선, 4문장 소폭 악화.
  짧은 청크에까지 쓰면 "예"→"Yeah", 다국어 쓰레기 출력 같은 부작용이 있어 제한했습니다.
  (시험했지만 채택하지 않음: 직전 문장을 prompt로 주기 — 없는 말을 지어냄, 빔 서치 5 — 37% 느리고 반복 오류 증가.)
- **환각 필터:** "다음 영상에서 만나요" 같은 방송 맺음말은 항상 버리고, "감사합니다"·"Thank you"는 말소리가 0.4초 미만일 때만 버립니다.
  같은 단어·문장 반복("좋아요 좋아요")은 한 번만 남깁니다.
- 필터로 버린 인식 결과와 "말소리는 있었지만 인식 결과 없음"은 자막에 회색으로 남겨, 무엇이 무시됐는지 보입니다.
- 시험 (한국어 6문장, 배경 소음 RMS 0.0003): 방 울림을 넣은 큰 음량에서 9조각 → 6문장 그대로. 1/20 음량(말소리 최대 RMS 0.013)에서 이전 고정 임계값 0.012는 6문장 모두 무시, 지금은 6/6 정확.
  1/40 음량(0.0065)에서도 6/6 감지되지만 오인식이 생기므로, 입력이 이 정도로 작으면 로그에 마이크 볼륨을 올리라는 안내가 나옵니다.
- 서버 모드에서는 서버의 VAD를 쓰므로 이 개선이 적용되지 않습니다.

### 통역 음성이 밀릴 때

번역문(특히 영→한)은 원문보다 길어서, 상대가 쉬지 않고 말하면 재생 대기열이 쌓입니다. 다음 세 가지로 따라잡습니다.

- **평소 말빠르기 (로컬):** 영어 0.9×(약 132 단어/분), 한국어 1.05×. 로컬 엔진… 에서 언어별로 0.7–1.3 조정.
  Supertonic 영어는 1.05×에서 약 154 단어/분으로, 통역을 따라 듣기에는 빠르다는 의견이 있어 영어만 낮췄습니다.
- **적응 말빠르기 (로컬):** 재생 대기 음성이 2.5초를 넘을 때만 1초당 0.25×씩 빠르게 합니다(기본 최대 2.0×, 1.0–2.0 조정).
  대기 음성에는 지금 재생 중인 구절의 나머지가 늘 들어 있어서, 이전 기준(0.3초)은 한가할 때도 한 문장의 두 번째 구절부터
  1.3×를 넘기곤 했습니다(문장 사이 0.45초 연속 발화 시험: 이전 기준 1.30–1.37×, 지금 0.90× 유지).
  Supertonic은 모델 자체 속도를 1.3× 넘게 올리면 단어를 빠뜨리므로(재인식 오류율: 기본 1.05× 2.3%, 1.5× 12.7%, 2.0× 54.8%),
  1.3×까지는 모델이 빠르게 말하고 그 이상은 음 높이를 유지하는 시간 압축(WSOLA)으로 더 줄입니다(합계 2.0×에서도 2.3%).
- **무음 제거:** 각 클립 앞뒤의 무음을 잘라내고, 문장 사이에 0.08초만 띄웁니다(서버 모드에도 적용).
- **통역 음성 (탭별):** `항상 재생` / `밀리면 건너뜀` (기본) / `끄기 (자막만)`.
  - `밀리면 건너뜀`: 대기 음성이 **최대 음성 지연 초**(기본 8초)를 넘으면 오래된 문장부터 건너뜁니다. 건너뛴 문장은 자막에 ⏭ 로 표시됩니다.
  - `끄기`: 자막만 표시합니다. 로컬 엔진은 음성 합성을 아예 하지 않습니다(서버 모드에서는 받은 음성을 버립니다).
  - 🔒 출력이나 모니터가 가상 케이블(= 상대방이 듣는 경로)인 방향은 항상 `항상 재생`으로 고정됩니다. 상대방은 음성으로만 내용을 받으므로 건너뛰거나 끌 수 없고, 밀리면 말 빠르기만 올라갑니다(최대 2.0×).
- 음성 합성은 별도 작업자에서 돌아가므로 다음 청크의 음성 인식이 합성을 기다리지 않습니다.

상태 표시줄에 1초 이상 밀리면 "대기 음성 n초"가 표시됩니다. 25초 연속 영어 발화 시험에서 최대 대기는 6.8초 → 4.6초로 줄었습니다.

## 진단 기록 (오인식 원인 찾기)

탭의 **진단 기록**을 켜고 시작하면 `%LOCALAPPDATA%\SpeedwagonSts\diagnostics\<시각>_<탭 이름>\` 에 저장합니다(이 PC에만 저장, 최근 30회·14일만 보관).

| 파일 | 내용 |
| --- | --- |
| `session.json` | 그 시점의 탭 설정과 엔진(모델·GPU/CPU) |
| `input.wav` | 인식 엔진으로 보낸 입력 전체 (16 kHz, 하프 듀플렉스 음소거 반영) |
| `chunk_0001.wav` … | 각 청크를 whisper가 받은 그대로 (로컬 엔진만; 서버 모드는 서버가 청크를 나눔) |
| `output.wav` | 출력 장치에서 실제로 재생된 소리 (16 kHz, `input.wav`와 같은 시간축 — 말빠르기·무음 다듬기·건너뛴 구간이 그대로 보임). 출력 장치가 없으면 모니터 장치 |
| `tts_0001_00.wav` … | 합성된 통역 음성 클립 그대로 (청크 1의 0번째 구절; 서버 모드는 `.mp3`). "끄기" 상태에서 재생하지 않은 클립도 저장 |
| `events.jsonl` | chunk(분할 이유·길이·유성 구간·최대 음량), transcript(모델·장치·필터 전 원문), translation, tts_audio(문장·말빠르기·대기·재생 여부·파일·`output_s`), playback_skipped, chunk_done(지연) |
| `marks.jsonl` | 자막 행에서 우클릭 → **오인식으로 표시…** 로 남긴 인식 결과와 실제 발화 |

자막 행 우클릭 메뉴에서 그 청크 음성을 바로 다시 들을 수 있습니다(모니터 장치, 없으면 기본 장치). 대화 음성이 저장되므로 필요할 때만 켜세요.

## 왜 C# / .NET + NAudio 인가

| 요구사항 | C# + NAudio (WASAPI) |
| --- | --- |
| VB-CABLE 같은 **특정 출력 장치 선택** | MMDevice로 장치 ID 단위 지정 |
| **회의 앱 소리 캡처** (상대방 음성) | WASAPI 루프백 + **프로세스 루프백** (특정 앱만 / 이 앱 제외 전체) |
| 저지연 연속 재생 | 상시 열린 WASAPI 스트림에 클립을 FIFO로 이어 붙임 (클립 사이 공백 없음) |
| MP3 디코드 | Windows 내장 ACM / Media Foundation (추가 DLL 없음) |
| 배포 | 단일 exe (`dotnet publish`) |

Python(sounddevice)도 장치 선택은 가능하지만 프로세스 루프백·MP3 디코드에 네이티브 의존성이 늘어나고, 브라우저는 `setSinkId`로 출력 장치는 고를 수 있어도 시스템/앱 오디오 캡처가 어렵습니다. Windows + 가상 케이블이 주 시나리오라면 C#이 가장 적합합니다.

## 빌드 / 실행

```powershell
dotnet run --project src/SpeedwagonSts.Client
# 배포용 단일 exe
dotnet publish src/SpeedwagonSts.Client -c Release -r win-x64 --self-contained -p:PublishSingleFile=true
```

요구사항: Windows 10 2004(빌드 19041) 이상(프로세스 루프백용), .NET 10 SDK.

### 릴리스
[GitHub Actions](.github/workflows/build.yml)가 모든 push와 pull request를 빌드합니다(zip은 워크플로 아티팩트로 보관).
릴리스를 내려면 [CHANGELOG.md](CHANGELOG.md)에 해당 버전 절을 쓰고 csproj의 `<Version>`을 맞춘 뒤 태그를 올립니다:

```powershell
git tag v0.1.0
git push origin v0.1.0
```

워크플로가 그 버전으로 빌드하고(exe 파일 속성에 `0.1.0+<커밋>`으로 표시), `SpeedwagonSts-0.1.0-win-x64.zip`과 `.sha256`,
CHANGELOG의 해당 절을 릴리스 노트로 하는 릴리스를 만듭니다.

## 기본 구성 (첫 실행 시 자동 생성)

탭 하나가 **통역 방향** 하나이며, 각 탭은 독립된 WebSocket 세션을 씁니다.

| 탭 | 입력 | 출력 | 용도 |
| --- | --- | --- | --- |
| 나 → 상대방 | 기본 마이크 | **CABLE Input** (VB-CABLE 감지 시) | 내가 한 말을 번역해 회의 앱으로 송출 |
| 상대방 → 나 | 시스템 오디오 (이 앱 제외) | 기본 스피커/헤드폰 | 회의 상대 음성을 번역해 내가 듣기 |

### VB-Audio Virtual Cable 연결

1. [VB-CABLE](https://vb-audio.com/Cable/) 설치 → `CABLE Input`(재생) / `CABLE Output`(녹음) 장치가 생깁니다.
2. 이 클라이언트의 출력 장치를 **CABLE Input** 으로 지정합니다 (🔌 표시).
3. Zoom / Teams / Discord / Meet 의 **마이크**를 **CABLE Output** 으로 바꿉니다.
4. 번역 음성을 직접 들으려면 **모니터 장치**에 헤드폰을 지정합니다.

> 원래 목소리도 함께 보내고 싶다면 VoiceMeeter 등으로 마이크와 CABLE을 믹싱하세요.

### 입력 방식

- **녹음 장치**: 마이크, 또는 다른 앱이 CABLE Input으로 내보낸 소리를 `CABLE Output`으로 받기.
- **재생 장치 루프백**: 특정 스피커로 나오는 모든 소리. 같은 장치로 출력하면 루프가 생기므로 경고합니다.
- **특정 앱 오디오**: Discord, Chrome 등 한 앱의 소리만 캡처 (🔊 = 현재 소리를 내는 앱).
- **시스템 오디오 (이 앱 제외)**: 이 클라이언트가 재생하는 통역 음성은 빼고 캡처 → 같은 스피커로 출력해도 무한 루프가 없습니다.

### 피드백 방지

- 같은 가상 케이블의 Input으로 출력하면서 Output을 녹음하거나, 루프백 장치와 출력 장치가 같으면 시작 전에 경고합니다.
- **하프 듀플렉스**: TTS 재생 중에는 입력 대신 무음을 보냅니다(서버 VAD 타임라인 유지).
- 스피커+마이크 환경이라면 헤드셋 사용을 권장합니다 (WASAPI 공유 모드는 OS 에코 제거를 보장하지 않음).

## 구현된 사양 (speedwagon-sts-client-spec.md)

- `ready` 수신 직후 `config` 전송 (`vad: true`, `pcm16`, 16 kHz, 음성, VAD 파라미터 범위 보정)
- 100 ms(3200 B) PCM16 프레임 스트리밍. 루프백 소스가 조용해서 데이터가 끊기면 무음을 채워 서버 VAD가 발화 끝을 감지하도록 함
- `audio_meta` → 다음 바이너리 프레임 페어링, `audio_encoding: base64` 도 처리
- MP3 클립을 FIFO 순서로 재생 (동시 재생 없음)
- `translation_delta`를 실시간 자막으로 표시, `chunk_done` 지연시간(STT/MT/TTS/첫 음성) 표시
- 20초마다 `ping`, 65초간 수신이 없으면 끊긴 것으로 보고 재연결 (지수 백오프, 재연결 시 `config` 재전송)
- 언어·음성·VAD·볼륨 변경은 실행 중에도 `config`로 즉시 반영
- `/health`, `/api/voices`(동적 로드, 실패 시 내장 목록), `/api/tts/preview`(▶ 버튼; 가상 케이블이 아닌 모니터/기본 스피커로 재생)
- 중지 시 `end` 전송 → `done` 대기 → 남은 음성 재생 후 종료, `지금 번역`(`end`), `초기화`(`clear`)

설정 파일: `%APPDATA%\SpeedwagonSts\settings.json`, 오류 로그: `%APPDATA%\SpeedwagonSts\error.log`

## 코드 구조

```
src/SpeedwagonSts.Client/
  Core/IStsSession.cs           세션 인터페이스 (서버/로컬 공통 이벤트 스트림)
  Core/StsSession.cs            WebSocket 프로토콜, 재연결, keepalive, audio_meta 페어링
  Core/Local/LocalSession.cs    로컬 파이프라인: VAD → STT → 스트리밍 번역 → 절 단위 TTS
  Core/Local/VadSegmenter.cs    서버와 같은 규칙의 음성 구간 분할
  Core/Local/LocalEngineHost.cs whisper-server / llama-server 프로세스 관리, Supertonic 로드
  Core/Local/SupertonicTts.cs   온디바이스 TTS (ONNX Runtime)
  Core/Local/LocalEngineCatalog.cs  고정 버전 엔진·모델 목록과 설치기
  Core/Audio/TimeStretch.cs     음 높이를 유지하는 시간 압축 (WSOLA)
  Core/InterpreterPipeline.cs   캡처 → 엔진 → 재생을 묶는 통역 방향 하나
  Core/DiagnosticsRecorder.cs   진단 기록
  Core/ServerApi.cs             /health, /api/voices, /api/tts/preview
  Core/CloudflareAccess.cs      Cloudflare Access 인증 정보 (사용자 토큰 / 서비스 토큰, 헤더, 인증 오류)
  Core/AccessLogin.cs           Cloudflare Access 브라우저 로그인 (cloudflared의 전달 방식을 cloudflared 없이)
  Core/Settings.cs              설정 모델과 기본 구성
  Core/Audio/Pcm16kFramer.cs    임의 포맷 → 16 kHz mono PCM16 프레임 (WDL 리샘플러)
  Core/Audio/CaptureSources.cs  WASAPI 캡처 / 루프백 / 프로세스 루프백
  Core/Audio/ClipPlayer.cs      장치별 FIFO 클립 재생
  Core/Audio/AudioDeviceCatalog.cs  장치·앱 목록, VB-CABLE 감지
  UI/MainForm.cs, UI/PipelinePanel.cs, UI/ConversationView.cs, UI/LocalEngineForm.cs, UI/ServerAuthForm.cs
```

## 라이선스

Copyright © 2026 Catswords OSS, Namhyeon Go

이 프로그램은 자유 소프트웨어입니다. [GNU General Public License](LICENSE) 버전 3 또는 (선택에 따라) 그 이후 버전의
조건에 따라 재배포하거나 수정할 수 있습니다. 이 프로그램은 유용하기를 바라며 배포되지만, 상품성이나 특정 목적 적합성에 대한
묵시적 보증을 포함한 어떠한 보증도 하지 않습니다. 자세한 내용은 [LICENSE](LICENSE)를 참고하세요.

사용하는 구성 요소와 그 라이선스(이 저장소에는 포함되지 않음):

| 구성 요소 | 라이선스 | 비고 |
|---|---|---|
| [NAudio](https://github.com/naudio/NAudio) | MIT | NuGet |
| [ONNX Runtime](https://github.com/microsoft/onnxruntime) | MIT | NuGet |
| [whisper.cpp](https://github.com/ggml-org/whisper.cpp), [llama.cpp](https://github.com/ggml-org/llama.cpp) | MIT | 로컬 엔진 설치 시 내려받음 |
| Whisper 모델 (small, large-v3-turbo) | MIT | 로컬 엔진 설치 시 내려받음 |
| [Cohere Transcribe 2 Nano GGUF](https://huggingface.co/ggml-org/cohere-transcribe-2.0-nano-GGUF) (Cohere) | Apache-2.0 | 로컬 엔진 설치 시 내려받음 |
| [CrispASR](https://github.com/CrispStrobe/CrispASR) | MIT | 로컬 엔진 설치 시 내려받음 |
| [NaCl.Net](https://github.com/somdoron/NaCl.net) | MPL-2.0 | NuGet (Cloudflare가 봉인해 보낸 로그인 토큰 열기) |
| [Cohere Transcribe 2 GGUF](https://huggingface.co/cstr/cohere-transcribe-2.0-GGUF) (Cohere) | Apache-2.0 | 로컬 엔진 설치 시 내려받음 |
| Hy-MT3 1.8B (Tencent) | Apache-2.0 | 로컬 엔진 설치 시 내려받음 |
| Supertonic 코드 / TTS 모델 (Supertone) | MIT / OpenRAIL-M | 로컬 엔진 설치 시 내려받음 |

모델과 엔진 실행 파일은 이 프로그램과 함께 배포되지 않고 사용자가 설치할 때 각 제공처에서 내려받으며, 각자의 라이선스를 따릅니다.

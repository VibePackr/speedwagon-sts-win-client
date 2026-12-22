# Speedwagon STS Client (Windows)

`speedwagon-sts` 서버(실시간 영↔한 음성 통역)용 Windows 데스크톱 클라이언트입니다.
마이크·앱 오디오를 16 kHz PCM16으로 WebSocket에 스트리밍하고, 번역된 TTS(MP3)를 **선택한 출력 장치**(예: VB-Audio Virtual Cable)로 순서대로 재생합니다.

## 엔진: 로컬 (기본) / 서버

상단 **엔진** 선택으로 바꿉니다. 로컬 모드는 인터넷 없이 이 PC에서 모든 처리를 합니다.

| 단계 | 로컬 엔진 | 서버 (speedwagon-sts) |
| --- | --- | --- |
| 음성 인식 | whisper.cpp b5907 (BLAS): 한국어 `large-v3-turbo-q8_0` (audio_ctx 448), 영어 `small-q5_1` | whisper large-v3-turbo q8_0 |
| 번역 | llama.cpp b13589 (CPU) + **Hy-MT3 1.8B Q4_K_M** (스트리밍) | Hy-MT3 1.8B 1.25bit |
| 음성 합성 | **Supertonic 2** (ONNX, 앱 내부; 선택: Supertonic 3) | edge-tts (온라인) |

처음 실행 시 **로컬 엔진…** 에서 필요한 파일(약 2.7 GB)을 내려받습니다. 저장 위치: `%LOCALAPPDATA%\SpeedwagonSts\engines`, `models`.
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
  | 한국어 turbo q8_0 / 영어 small (기본) | 약 3.4초 | 약 0.45초 | 한국어 6/6 정확 (GitHub·Kubernetes·풀 리퀘스트·59,800원) |
  | 모두 turbo q8_0 | 약 3.4초 | 약 3.1초 | 영어 이득은 작음 (Kubernetes 정도) |
  | 모두 small | 약 0.46초 | 약 0.45초 | 한국어 6문장 중 2문장 오인식 ("기탑의 플리 퀘스트") |
- turbo는 audio_ctx 448 미만에서 문장 반복 환각이 생기고(320·384 시험), q5_0은 448에서도 반복이 생겨 q8_0 / 448을 씁니다. 반복된 문장은 클라이언트에서 한 번만 남깁니다.
- 이 PC(6코어 노트북 CPU)에서 turbo는 서버(청크당 약 1초)보다 3배 이상 느립니다. 한국어로 쉬지 않고 계속 말하면 번역·합성과 CPU를 나눠 쓰며 대기가 쌓여(연속 6문장 시험: 첫 음성까지 5.4초 → 11초), 문장 사이에 쉼이 있는 대화에 맞습니다. 지연이 더 중요하면 "모두 small"을 고르세요.
- **GPU 가속 (Vulkan, 음성 인식 turbo 전용):** whisper.cpp는 Windows용 Vulkan 빌드를 배포하지 않아 `tools\build-whisper-vulkan.cmd`로 직접 빌드합니다
  (필요: `winget install KhronosGroup.VulkanSDK`, VS 2022 C++ Build Tools). 빌드가 있으면 로컬 엔진… → "GPU 가속"이 자동으로 켜지고,
  GPU 시작에 실패하면 CPU로 자동 전환합니다. 실행에는 그래픽 드라이버의 `vulkan-1.dll`만 필요합니다.
  - Radeon 내장 GPU(Vega 7급, 행렬 연산 유닛 없음)에서 turbo 단독 속도는 CPU와 비슷하지만(3.4–3.8초), 번역·합성과 CPU를 다투지 않아
    연속 한국어 6문장 시험에서 청크당 3.9–4.5초 → **1.7–2.3초**, 첫 음성까지 5.1–7.3초 → **2.7–4.4초**로 줄었습니다.
  - 번역(llama.cpp)은 이 GPU에서 CPU보다 느려 CPU를 사용합니다. small은 CPU가 더 빠릅니다.
- 로컬 음성은 Supertonic 스타일 F1–F5(여성), M1–M5(남성)이며 영어·한국어 모두 같은 목소리로 합성됩니다.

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
- **환각 필터:** "다음 영상에서 만나요" 같은 방송 맺음말은 항상 버리고, "감사합니다"·"Thank you"는 말소리가 0.4초 미만일 때만 버립니다.
  같은 단어·문장 반복("좋아요 좋아요")은 한 번만 남깁니다.
- 필터로 버린 인식 결과와 "말소리는 있었지만 인식 결과 없음"은 자막에 회색으로 남겨, 무엇이 무시됐는지 보입니다.
- 시험 (한국어 6문장, 배경 소음 RMS 0.0003): 방 울림을 넣은 큰 음량에서 9조각 → 6문장 그대로. 1/20 음량(말소리 최대 RMS 0.013)에서 이전 고정 임계값 0.012는 6문장 모두 무시, 지금은 6/6 정확.
  1/40 음량(0.0065)에서도 6/6 감지되지만 오인식이 생기므로, 입력이 이 정도로 작으면 로그에 마이크 볼륨을 올리라는 안내가 나옵니다.
- 서버 모드에서는 서버의 VAD를 쓰므로 이 개선이 적용되지 않습니다.

### 통역 음성이 밀릴 때

번역문(특히 영→한)은 원문보다 길어서, 상대가 쉬지 않고 말하면 재생 대기열이 쌓입니다. 다음 세 가지로 따라잡습니다.

- **적응 말빠르기 (로컬):** 재생 대기 중인 음성이 0.3초를 넘으면 1초당 0.2×씩 빠르게 합니다(기본 최대 2.0×, 로컬 엔진… 에서 1.0–2.0 조정).
  Supertonic은 모델 자체 속도를 1.3× 넘게 올리면 단어를 빠뜨리므로(재인식 오류율: 기본 1.05× 2.3%, 1.5× 12.7%, 2.0× 54.8%),
  1.3×까지는 모델이 빠르게 말하고 그 이상은 음 높이를 유지하는 시간 압축(WSOLA)으로 더 줄입니다(합계 2.0×에서도 2.3%).
- **무음 제거:** 각 클립 앞뒤의 무음을 잘라내고, 문장 사이에 0.08초만 띄웁니다(서버 모드에도 적용).
- **통역 음성 (탭별):** `항상 재생` / `밀리면 건너뜀` (기본) / `끄기 (자막만)`.
  - `밀리면 건너뜀`: 대기 음성이 **최대 음성 지연 초**(기본 8초)를 넘으면 오래된 문장부터 건너뜁니다. 건너뛴 문장은 자막에 ⏭ 로 표시됩니다.
  - `끄기`: 자막만 표시합니다. 로컬 엔진은 음성 합성을 아예 하지 않습니다(서버 모드에서는 받은 음성을 버립니다).
  - 🔒 출력이나 모니터가 가상 케이블(= 상대방이 듣는 경로)인 방향은 항상 `항상 재생`으로 고정됩니다. 상대방은 음성으로만 내용을 받으므로 건너뛰거나 끌 수 없고, 밀리면 말 빠르기만 올라갑니다(최대 2.0×).
- 음성 합성은 별도 작업자에서 돌아가므로 다음 청크의 음성 인식이 합성을 기다리지 않습니다.

상태 표시줄에 1초 이상 밀리면 "대기 음성 n초"가 표시됩니다. 25초 연속 영어 발화 시험에서 최대 대기는 6.8초 → 4.6초로 줄었습니다.

라이선스: whisper.cpp·llama.cpp·Supertonic 코드 MIT, Hy-MT3 Apache-2.0, Supertonic 모델 OpenRAIL-M.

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
  Core/InterpreterPipeline.cs   캡처 → 서버 → 재생을 묶는 통역 방향 하나
  Core/ServerApi.cs             /health, /api/voices, /api/tts/preview
  Core/Settings.cs              설정 모델과 기본 구성
  Core/Audio/Pcm16kFramer.cs    임의 포맷 → 16 kHz mono PCM16 프레임 (WDL 리샘플러)
  Core/Audio/CaptureSources.cs  WASAPI 캡처 / 루프백 / 프로세스 루프백
  Core/Audio/ClipPlayer.cs      장치별 FIFO MP3 재생
  Core/Audio/AudioDeviceCatalog.cs  장치·앱 목록, VB-CABLE 감지
  UI/MainForm.cs, UI/PipelinePanel.cs
```

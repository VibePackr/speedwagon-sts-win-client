# Speedwagon STS Client (Windows)

**English** | [한국어](README.ko.md)

[![build](https://github.com/gnh1201/speedwagon-sts-win-client/actions/workflows/build.yml/badge.svg)](https://github.com/gnh1201/speedwagon-sts-win-client/actions/workflows/build.yml)
[![release](https://img.shields.io/github/v/release/gnh1201/speedwagon-sts-win-client)](https://github.com/gnh1201/speedwagon-sts-win-client/releases/latest)
[![license](https://img.shields.io/badge/license-GPL--3.0--or--later-blue)](LICENSE)

Real-time English ↔ Korean interpretation for meetings and videos, on Windows. Speak Korean and the other side hears English;
they speak English and you hear Korean.

![Interpreting an earnings call: every direction in one table, colored per direction](docs/screenshot.png)

A Windows desktop client for real-time English ↔ Korean speech-to-speech interpretation, built for the
`speedwagon-sts` server. It streams microphone or app audio as 16 kHz PCM16 and plays the translated speech,
in order, on **the output device you choose** (for example VB-Audio Virtual Cable, so a meeting app hears it).
It can also do everything on this PC with a local engine.

> The user interface is in Korean. Button and setting names are given below in Korean with an English gloss.

> **On a Mac?** There is a native client for Apple Silicon, built from source: [Speedwagon STS for macOS](docs/macOS/README.md).

## Download

Get `SpeedwagonSts-<version>-win-x64.zip` from [**Releases**](https://github.com/gnh1201/speedwagon-sts-win-client/releases/latest),
unzip it anywhere and run `SpeedwagonSts.Client.exe`. Nothing to install: .NET is included.
The `.sha256` file next to the zip lets you check the download (`Get-FileHash <zip> -Algorithm SHA256`).

- **Requirements:** Windows 10 version 2004 (build 19041) or later, x64. For the local engine see
  [Recommended specs](#recommended-specs-local-engine) below; server mode needs only a network connection.
- **For meetings:** install [VB-Audio Virtual Cable](https://vb-audio.com/Cable/) (free) and pick **CABLE Output** as the microphone in the meeting app.
- The exe is not code-signed yet, so Windows SmartScreen may warn on first run: **More info → Run anyway**.

### Quick start
1. Run the app. On first run **로컬 엔진…** (Local engine…) opens: select **필요한 항목 다운로드** (Download required items), about 3.7 GB, once.
2. Check the two tabs that are set up for you — **나 → 상대방** (my microphone → the meeting) and **상대방 → 나** (the meeting → my speakers) —
   and the devices in each (see [Default setup](#default-setup-created-on-first-run)).
3. Select **▶ 모두 시작** (Start all). The **전체 대화** (Conversation) tab shows both directions as they are interpreted.

### Display language
The UI is in English or Korean. By default it follows the Windows display language: Korean on Korean Windows, English otherwise.
To choose, select **🌐** at the right end of the status bar (bottom of the window) and pick **Windows setting**, **English** or **한국어**,
then restart the app when asked (if interpretation is running, the change applies at the next start).
The choice is saved as `UiLanguage` in `%APPDATA%\SpeedwagonSts\settings.json` (`""` = Windows setting, `"en"`, `"ko"`).
Labels in this README are given in Korean with the English in parentheses, e.g. **모두 시작** (Start all).

### Recommended specs (local engine)

| | Minimum | Recommended |
| --- | --- | --- |
| CPU | x64 with AVX2, 4 cores | 6 cores or more (e.g. Ryzen 5 7000 / Core i5 12th gen) |
| Memory | 8 GB (close other large apps) | 16 GB |
| GPU | — (everything runs on the CPU) | Any GPU with a Vulkan driver, integrated is fine (Korean recognition runs on it) |
| Disk | 4 GB free | 4 GB free on an SSD (models load faster) |

- **What it uses** (measured with all engines loaded while interpreting): Korean recognition (Cohere 2B) 1.6 GB,
  translation (Hy-MT3) 2.0 GB, English recognition (Cohere Nano) 0.55 GB, the app with speech synthesis 0.4 GB — **about 4.5 GB** in total,
  on top of Windows and the meeting app. Download: about 3.7 GB.
- **Measured PC:** Ryzen 5 7430U (6 cores, Radeon integrated GPU), 16 GB. Per chunk: Korean recognition 0.5 s on the GPU (0.8 s on the CPU),
  English 0.23 s; translation about 1 s per sentence; speech 0.3 s.
- **Below the recommendation** it still works but lags more when people talk without pauses; speech speeds up (up to 2×) to catch up.
  If the CPU has few cores, close other heavy apps, or use server mode.
- Other GPUs than the Radeon integrated GPU were not tested; if the GPU fails, the app switches to the CPU by itself.

For the speedwagon-sts server instead of the local engine, choose **서버** (Server) under **엔진** and select **🔑 등록** (Register) to sign in
(see [Server authentication](#server-authentication-cloudflare-access)).

## Engines: local (default) / server

Switch with **엔진** (Engine) at the top. Local mode does all processing on this PC, with no internet connection.

| Stage | Local engine | Server (speedwagon-sts) |
| --- | --- | --- |
| Speech recognition | Korean: **Cohere Transcribe 2** (2B, Q5_K) on CrispASR v0.8.61 (GPU Vulkan, CPU fallback); English: **Cohere Transcribe 2 Nano** (0.45B, Q8_0) on llama.cpp b13589 (CPU) | whisper large-v3-turbo q8_0 |
| Translation | llama.cpp b13589 (CPU) + **Hy-MT3 1.8B Q4_K_M** (streaming) | Hy-MT3 1.8B 1.25-bit |
| Speech synthesis | **Supertonic 2** (ONNX, in-process; optional: Supertonic 3) | edge-tts (online) |

On first run, **로컬 엔진…** (Local engine…) downloads the required files (about 3.7 GB) to
`%LOCALAPPDATA%\SpeedwagonSts\engines` and `models`. Engine processes listen only on 127.0.0.1 (random ports) and
exit together with the app, including when it crashes.

Measured on a Ryzen 5 7430U (6 cores, no discrete GPU), for an utterance of about 4 seconds:

| | Server | Local |
| --- | --- | --- |
| Speech recognition (fixed language) | ~1.0 s | ~0.45–0.5 s |
| Chunk final → first interpreted speech | 3.3–5.3 s | 1.9–2.6 s |

- With the language set to **auto-detect**, local recognition slows to about 2 s per chunk. Fix the language for each direction.
- **Speech recognition profile** (chosen in 로컬 엔진…):
  | Profile | Per Korean chunk | Per English chunk | Notes |
  | --- | --- | --- | --- |
  | Korean Cohere 2B / English Cohere Nano (default) | ~0.5 s (GPU), ~0.8 s (CPU) | ~0.23 s | Most accurate for both (see below) |
  | Korean turbo q8_0 / English small | ~3.4 s (~1.5 s GPU) | ~0.45 s | Korean 6/6 correct (GitHub, Kubernetes, pull request, 59,800원) |
  | turbo q8_0 for both | ~3.4 s | ~3.1 s | Little gain for English (Kubernetes and the like) |
  | small for both | ~0.46 s | ~0.45 s | 2 of 6 Korean sentences misrecognized ("기탑의 플리 퀘스트") |
- **Cohere Transcribe 2 for Korean (default):** compared with turbo on the same audio —
  182 recorded meeting chunks: turbo errors such as "자논 본역기" (자동 번역기), "페일을 위해서는" (회의를 위해서는), "햇먹을 로빈" (헤모글로빈) and "타이틀리네요" (잘 들리네요) came out right;
  60 Zeroth news sentences: character error rate 3.41% vs 4.76% (sentences without digits; Cohere writes numbers as words, "열 시").
  Per chunk 0.52 s on the Radeon iGPU and 0.78 s on the CPU, against 1.55 s for turbo on the iGPU. It runs in CrispASR (`crispasr --server`, official Windows build),
  so no local build is needed for the GPU: only the graphics driver's `vulkan-1.dll`. If the GPU build fails to start or stops, the CPU build takes over.
  It ignores prompts, so the Korean recognition hint is applied as a spelling correction instead (below). For Korean, the 0.45B Nano model was faster (0.19 s) but less accurate (4.36%).
- **Cohere Transcribe 2 Nano for English (default):** 571 English chunks of a recorded meeting, with Cohere 2B as the reference:
  word error rate **15.0%** against 33.7% for Whisper small; per chunk **0.23 s** (median) against 0.44 s, and at worst 0.5 s against 6.3 s
  (small sometimes loops). Examples: "stealing you that" → "telling you that", "Upstich" → "Upstage", "posting now left side" → "posting on our website".
  It runs in llama.cpp's `llama-server` (the translation engine's own binary, with the model's audio encoder file) on the CPU:
  the Radeon iGPU was slower (0.29 s) and is kept for Korean.
  - Nano writes Korean speech in Hangul even in an English direction (small said "(speaking in foreign language)" or made up English).
    Such a chunk is shown as said and marked **한국어 발화 — 통역 생략** (Korean speech, not interpreted): the listener understands it already.
  - Hesitations it writes verbatim ("uh", "um") are removed before translation.
- turbo hallucinates repeated sentences below audio_ctx 448 (320 and 384 tested), and q5_0 repeats even at 448, so q8_0 at 448 is used. Repeated sentences are collapsed to one in the client.
- On this PC (6-core laptop CPU), turbo is more than 3× slower than the server (~1 s per chunk). Speaking Korean continuously makes it share the CPU with translation and synthesis, and a backlog builds up (6 back-to-back sentences: first speech 5.4 s → 11 s). It suits conversations with pauses between sentences. If latency matters more, choose "small for both".
- **GPU acceleration for turbo (Vulkan):** whisper.cpp does not ship a Vulkan build for Windows, so build it with `tools\build-whisper-vulkan.cmd`
  (requires `winget install KhronosGroup.VulkanSDK` and the VS 2022 C++ Build Tools). When the build is present, "GPU 가속" (GPU acceleration) in 로컬 엔진… turns on automatically,
  and if the GPU fails to start the app falls back to the CPU. At run time only the graphics driver's `vulkan-1.dll` is needed.
  - On a Radeon integrated GPU (Vega 7 class, no matrix units), turbo alone runs at about CPU speed (3.4–3.8 s), but because it no longer competes with translation and synthesis for the CPU,
    a test of 6 continuous Korean sentences went from 3.9–4.5 s to **1.7–2.3 s** per chunk, and from 5.1–7.3 s to **2.7–4.4 s** until first speech.
  - Translation (llama.cpp) is slower than the CPU on this GPU, so it stays on the CPU. small is also faster on the CPU.
- Local voices are the Supertonic styles F1–F5 (female) and M1–M5 (male); English and Korean are spoken by the same voice.

### Server authentication (Cloudflare Access)
The server (`speedwagon-sts.catswords.net`) sits behind Cloudflare Access. In server mode every HTTP request (`/health`, `/api/voices`,
`/api/tts/preview`) and the WebSocket upgrade to `/ws` carry Access credentials. No change to the Access application is needed.

- **🔑 등록 (Register):** opens the Access login page in the default browser (one-time PIN, Microsoft Entra ID, …).
  It is the same flow as `cloudflared access login`, done by the app itself with HTTPS only (no extra program): the browser opens
  `/cdn-cgi/access/cli` with a one-off X25519 public key, and after sign-in the app picks the token up from Cloudflare's transfer service
  (`login.cloudflareaccess.org`), sealed for that key (NaCl box), so nobody else can read it. The application token is sent as the
  `cf-access-token` header and kept in Windows Credential Manager until it expires (the app's session duration, 24 h), so restarts need no browser.
  Starting a direction in server mode without credentials offers the sign-in first. The button shows the signed-in email.
- **▾ menu:** 다시 등록 (sign in again), 등록 해제 (unregister: deletes the saved token), and **서비스 토큰 (자동화용)** (service token, for automation):
  `CF-Access-Client-Id` / `CF-Access-Client-Secret`, kept in Windows Credential Manager (never in `settings.json` or diagnostics), or the environment
  variables `CF_ACCESS_CLIENT_ID` / `CF_ACCESS_CLIENT_SECRET`. A valid user sign-in takes precedence.
- Credentials are sent only to `speedwagon-sts.catswords.net` over https/wss, never to another host. Redirects are not followed, also on the WebSocket.
- Errors: a **302** to `*.cloudflareaccess.com` (not signed in) shows "Cloudflare Access 인증 필요"; **401/403** or a WebSocket close with **1008**
  (expired sign-in, account not allowed, wrong token) shows "Cloudflare Access 인증 실패", each with what to do.

### Conversation tab

The first tab, **전체 대화** (Conversation), shows what every interpretation direction recognizes and translates in one table, in time order. Each direction has its own color
(legend at the top, direction column and row tint), so you can tell at a glance who said what. Translations are shown in bold, and a sentence being translated fills in in place.
- **▶ 모두 시작** (Start all) switches to this tab. Turn off **새 내용 따라가기** (Follow new rows) to keep the scroll position.
- Double-click a row to go to that direction's tab (marking misrecognitions and replaying chunk audio are done there).
- **전체 CSV 저장…** (Save all as CSV…) merges every direction in time order and saves it with a `방향` (direction) column.

### Saving recognized text as CSV

Each tab's **인식 내용 CSV 저장…** (Save recognized text as CSV…) button saves that tab's recognition and translation as CSV (UTF-8 with BOM, so Excel opens it directly).
Columns: number, date, time, language, source text, translation, status. The on-screen list shows only the latest 300 rows, but the export covers everything since the app started (up to 50,000 rows).
Text starting with `=`, `+` or `@` is prefixed with `'` so Excel does not run it as a formula.

### Speech detection (local engine)

- **Adaptive VAD threshold:** tracks the background noise while nobody speaks and lowers the threshold to about 6× the noise (RMS 0.003 at least). The tab's "VAD 임계값 (최대)" (VAD threshold, max) is the upper limit.
- **End of speech:** speech ends when the level falls 20 dB below that utterance's own loudness. This stops room echo and breathing from joining sentences together when the
  microphone volume is high, which used to cut words in half at the 3.8 s limit ("배포해야" → "배포합니다" + "포해야 합니다").
- **Voice check:** only chunks with at least 100 ms of vocal-fold periodicity (60–400 Hz) are recognized. Breathing, keyboard and desk sounds are dropped before recognition.
- **Level correction:** quiet chunks are amplified up to 20× before recognition (the diagnostics keep the original).
- **Noise check (2):** chunks with less than 0.3 s of pitched sound that is also under 35% of the voiced part are dropped too (coughs, sighs, keyboard plus room noise).
  In 18 recorded diagnostics runs such chunks came out as "아", "안녕하세요" or "감사합니다", while short real answers ("예", "OK", "다행이다") have a high pitched ratio and pass.
- **Sound tags and fillers:** captions whisper writes instead of speech — `[beeping]`, `(gurgling)`, `*쾌*`, `♪` — are removed, and if all that is left is a filler
  such as "아", "어...", "음", "하하하" or "Uh, um", nothing is interpreted ("네", "예", "야" and "OK" are kept). Broken characters (�) are removed as well.
  Applied to the recorded diagnostics, 57 of the 532 rows that had been shown are filtered out, all of them noise or fillers.
- **Korean recognition hint (로컬 엔진…):** names, company names and terms that come up often, separated by commas.
  Hangul terms of 3+ syllables are corrected in every Korean transcript when a near miss appears at a word start (jamo edit distance ≤ 25%, same initial consonant group):
  on all recorded and test transcripts (908 lines) it made 21 corrections, all right, and changed nothing else.
  With whisper turbo the hint is also given to whisper as a prompt so they are spelled consistently.
  The hint is used only for Korean chunks with at least 0.6 s of pitched voice, and if the result loops, uses other scripts or drifts into English, the chunk is recognized again without it.
  Re-recognizing 182 recorded chunks: a company name was spelled correctly 5 times out of 6 instead of 2, a person's name and "햇모글로빈" were fixed — about 10 sentences better and 4 slightly worse.
  Used on short chunks too, it caused side effects such as "예" → "Yeah" and multilingual garbage, hence the limits.
  (Tested and not adopted: giving the previous sentence as the prompt — it invents text; beam search 5 — 37% slower with more repetition errors.)
- **Hallucination filter:** broadcast sign-offs such as "다음 영상에서 만나요" are always dropped; "감사합니다" and "Thank you" only when there is less than 0.4 s of speech.
  Repeated words or sentences ("좋아요 좋아요") are kept once.
- Recognition results dropped by a filter, and "speech was received but nothing was recognized", stay in the subtitles in gray, so you can see what was ignored.
- Test (6 Korean sentences, background noise RMS 0.0003): loud with added room echo, 9 pieces → the 6 sentences intact. At 1/20 volume (speech peak RMS 0.013) the former fixed threshold of 0.012 ignored all 6 sentences; now 6/6 are correct.
  At 1/40 volume (0.0065) all 6 are still detected but with misrecognitions, so when the input is this quiet the log suggests raising the microphone volume.
- In server mode the server's VAD is used, so these improvements do not apply.

### When interpreted speech falls behind

Translations (especially English → Korean) are longer than the original, so if the other person speaks without pausing, the playback queue grows. Three things help it catch up:

- **Normal speaking rate (local):** English 0.9× (about 132 words per minute), Korean 1.05×. Adjustable per language from 0.7 to 1.3 in 로컬 엔진….
  Supertonic English speaks about 154 words per minute at 1.05×, which listeners found fast to follow as interpretation, so only English was lowered.
- **Adaptive speaking rate (local):** speech speeds up by 0.25× per second only once more than 2.5 s of speech is waiting (up to 2.0× by default, adjustable from 1.0 to 2.0).
  The waiting audio always includes the rest of the clause playing now, so the former threshold (0.3 s) pushed the second clause of a sentence past 1.3× even when nothing was behind
  (test with 0.45 s between sentences: former rule 1.30–1.37×, now a steady 0.90×).
  Supertonic drops words when the model itself is pushed past 1.3× (re-recognition error rate: 2.3% at the default 1.05×, 12.7% at 1.5×, 54.8% at 2.0×),
  so up to 1.3× the model speaks faster and beyond that pitch-preserving time compression (WSOLA) shortens it further (still 2.3% at 2.0× overall).
- **Silence trimming:** silence before and after each clip is cut, leaving only 0.08 s between sentences (also in server mode).
- **Interpreted speech (per tab):** `항상 재생` (Always play) / `밀리면 건너뜀` (Skip when behind, default) / `끄기 (자막만)` (Off, subtitles only).
  - `밀리면 건너뜀`: when the waiting speech exceeds **최대 음성 지연 초** (Max speech delay, s; default 8), the oldest sentences are skipped. Skipped sentences are marked ⏭ in the subtitles.
  - `끄기`: subtitles only. The local engine does not synthesize speech at all (in server mode the received audio is discarded).
  - 🔒 A direction whose output or monitor is a virtual cable (the path the other party hears) is always locked to `항상 재생`. The other party receives the content only as speech, so it cannot be skipped or turned off; when it falls behind, only the speaking rate goes up (to 2.0× at most).
- Speech synthesis runs on its own worker, so recognition of the next chunk never waits for synthesis.

When playback is more than 1 s behind, the status bar shows "대기 음성 n초" (n s of speech waiting). In a 25 s test of continuous English, the maximum wait dropped from 6.8 s to 4.6 s.

## Diagnostics (finding the cause of misrecognitions)

Turn on **진단 기록** (Diagnostics) in a tab before starting, and each run is saved to `%LOCALAPPDATA%\SpeedwagonSts\diagnostics\<time>_<tab name>\` (on this PC only; the latest 30 runs within 14 days are kept).

| File | Contents |
| --- | --- |
| `session.json` | The tab settings and engine (models, GPU/CPU) at that moment |
| `input.wav` | Everything sent to the recognizer (16 kHz, with half-duplex muting applied) |
| `chunk_0001.wav` … | Each chunk exactly as whisper received it (local engine only; in server mode the server splits chunks) |
| `output.wav` | What the output device actually played (16 kHz, same timeline as `input.wav` — speaking rate, trimmed silence and skipped parts all show). The monitor device if there is no output device |
| `tts_0001_00.wav` … | Each synthesized clip as received (chunk 1, clause 0; `.mp3` in server mode). Clips not played because playback is off are saved too |
| `events.jsonl` | chunk (split reason, length, voiced time, peak level), transcript (model, device, text before filters), translation, tts_audio (sentence, speaking rate, backlog, played or not, file, `output_s`), playback_skipped, chunk_done (latencies) |
| `marks.jsonl` | Results you marked with right-click → **오인식으로 표시…** (Mark as misrecognized…) on a subtitle row, with what was actually said |

The right-click menu on a subtitle row can also replay that chunk's audio (on the monitor device, or the default device). Conversation audio is saved, so turn this on only when you need it.

## Why C# / .NET + NAudio

| Requirement | C# + NAudio (WASAPI) |
| --- | --- |
| **Choosing a specific output device** such as VB-CABLE | MMDevice, by device ID |
| **Capturing a meeting app's audio** (the other party) | WASAPI loopback + **process loopback** (one app only / everything except this app) |
| Low-latency continuous playback | Clips appended FIFO to an always-open WASAPI stream (no gap between clips) |
| MP3 decoding | Built-in Windows ACM / Media Foundation (no extra DLLs) |
| Distribution | A single exe (`dotnet publish`) |

Python (sounddevice) can pick devices too, but process loopback and MP3 decoding add native dependencies, and a browser can choose an output device with `setSinkId` but can hardly capture system or app audio. With Windows plus a virtual cable as the main scenario, C# fits best.

## Build / run

```powershell
dotnet run --project src/SpeedwagonSts.Client
# Single exe for distribution
dotnet publish src/SpeedwagonSts.Client -c Release -r win-x64 --self-contained -p:PublishSingleFile=true
```

Requirements: Windows 10 2004 (build 19041) or later (for process loopback), .NET 10 SDK.

### Releases
[GitHub Actions](.github/workflows/build.yml) builds every push and pull request (the zip is kept as a workflow artifact).
To publish a release, add its section to [CHANGELOG.md](CHANGELOG.md), set `<Version>` in the csproj, then push a tag:

```powershell
git tag v0.1.0
git push origin v0.1.0
```

The workflow builds with that version (shown in the exe's file properties as `0.1.0+<commit>`), and creates the release with
`SpeedwagonSts-0.1.0-win-x64.zip`, its `.sha256`, and the CHANGELOG section as release notes.

## Default setup (created on first run)

Each tab is one **interpretation direction**, and each tab uses its own session.

| Tab | Input | Output | Purpose |
| --- | --- | --- | --- |
| 나 → 상대방 (Me → other party) | Default microphone | **CABLE Input** (when VB-CABLE is found) | Translate what I say and send it to the meeting app |
| 상대방 → 나 (Other party → me) | System audio (excluding this app) | Default speakers/headphones | Translate the other party's voice for me to hear |

### Connecting VB-Audio Virtual Cable

1. Install [VB-CABLE](https://vb-audio.com/Cable/) → it adds the `CABLE Input` (playback) and `CABLE Output` (recording) devices.
2. Set this client's output device to **CABLE Input** (marked 🔌).
3. In Zoom / Teams / Discord / Meet, change the **microphone** to **CABLE Output**.
4. To hear the interpreted speech yourself, set your headphones as the **monitor device**.

> To send your own voice as well, mix the microphone and the cable with VoiceMeeter or similar.

### Input types

- **Recording device**: a microphone, or `CABLE Output` to receive what another app sends to CABLE Input.
- **Playback device loopback**: everything coming out of a given speaker. Outputting to the same device would create a loop, so the app warns about it.
- **Specific app audio**: captures only one app's sound, such as Discord or Chrome (🔊 = app currently making sound).
- **System audio (excluding this app)**: captures everything except the interpreted speech this client plays → no endless loop even when output goes to the same speakers.

### Preventing feedback

- The app warns before starting if it would output to a virtual cable's Input while recording that cable's Output, or if the loopback device and the output device are the same.
- **Half duplex**: while TTS is playing, silence is sent instead of the input (keeping the server's VAD timeline).
- With speakers and a microphone, a headset is recommended (WASAPI shared mode does not guarantee OS echo cancellation).

## Implemented specification (speedwagon-sts-client-spec.md)

- `config` is sent right after `ready` (`vad: true`, `pcm16`, 16 kHz, voice, VAD parameters clamped to range)
- Streams 100 ms (3200 B) PCM16 frames. When a loopback source goes quiet and data stops, silence is filled in so the server's VAD can detect the end of speech
- Pairs `audio_meta` with the next binary frame, and handles `audio_encoding: base64`
- Plays MP3 clips in FIFO order (never simultaneously)
- Shows `translation_delta` as live subtitles and the `chunk_done` latencies (STT/MT/TTS/first audio)
- `ping` every 20 s; no data for 65 s counts as disconnected and triggers a reconnect (exponential backoff, `config` resent on reconnect)
- Language, voice, VAD and volume changes apply immediately while running, via `config`
- `/health`, `/api/voices` (loaded dynamically, built-in list on failure), `/api/tts/preview` (▶ button; played on the monitor or default speakers, not the virtual cable)
- On stop: send `end` → wait for `done` → play the remaining audio, then finish; `지금 번역` (Translate now) sends `end`, `초기화` (Reset) sends `clear`

Settings file: `%APPDATA%\SpeedwagonSts\settings.json`, error log: `%APPDATA%\SpeedwagonSts\error.log`

## Code structure

```
src/SpeedwagonSts.Client/
  Core/IStsSession.cs           Session interface (event stream shared by server and local)
  Core/StsSession.cs            WebSocket protocol, reconnect, keepalive, audio_meta pairing
  Core/Local/LocalSession.cs    Local pipeline: VAD → STT → streaming translation → per-clause TTS
  Core/Local/VadSegmenter.cs    Speech segmentation with the same rules as the server
  Core/Local/LocalEngineHost.cs whisper-server / llama-server process management, Supertonic loading
  Core/Local/SupertonicTts.cs   On-device TTS (ONNX Runtime)
  Core/Local/LocalEngineCatalog.cs  Pinned engine and model list, and the installer
  Core/Audio/TimeStretch.cs     Pitch-preserving time compression (WSOLA)
  Core/InterpreterPipeline.cs   One interpretation direction: capture → engine → playback
  Core/DiagnosticsRecorder.cs   Diagnostics recording
  Core/ServerApi.cs             /health, /api/voices, /api/tts/preview
  Core/CloudflareAccess.cs      Cloudflare Access credentials (user token / service token, headers, auth errors)
  Core/AccessLogin.cs           Browser sign-in to Cloudflare Access (cloudflared's transfer flow, without cloudflared)
  Core/Settings.cs              Settings model and default setup
  Core/Audio/Pcm16kFramer.cs    Any format → 16 kHz mono PCM16 frames (WDL resampler)
  Core/Audio/CaptureSources.cs  WASAPI capture / loopback / process loopback
  Core/Audio/ClipPlayer.cs      Per-device FIFO clip playback
  Core/Audio/AudioDeviceCatalog.cs  Device and app lists, VB-CABLE detection
  UI/MainForm.cs, UI/PipelinePanel.cs, UI/ConversationView.cs, UI/LocalEngineForm.cs, UI/ServerAuthForm.cs
```

## License

Copyright © 2026 Catswords OSS, Namhyeon Go

This program is free software: you can redistribute it and/or modify it under the terms of the
[GNU General Public License](LICENSE) as published by the Free Software Foundation, either version 3 of the License,
or (at your option) any later version. This program is distributed in the hope that it will be useful, but WITHOUT
ANY WARRANTY; without even the implied warranty of MERCHANTABILITY or FITNESS FOR A PARTICULAR PURPOSE.
See [LICENSE](LICENSE) for details.

Components used, and their licenses (not included in this repository):

| Component | License | Notes |
|---|---|---|
| [NAudio](https://github.com/naudio/NAudio) | MIT | NuGet |
| [ONNX Runtime](https://github.com/microsoft/onnxruntime) | MIT | NuGet |
| [whisper.cpp](https://github.com/ggml-org/whisper.cpp), [llama.cpp](https://github.com/ggml-org/llama.cpp) | MIT | Downloaded when the local engine is installed |
| Whisper models (small, large-v3-turbo) | MIT | Downloaded when the local engine is installed |
| [Cohere Transcribe 2 Nano GGUF](https://huggingface.co/ggml-org/cohere-transcribe-2.0-nano-GGUF) (Cohere) | Apache-2.0 | Downloaded when the local engine is installed |
| [CrispASR](https://github.com/CrispStrobe/CrispASR) | MIT | Downloaded when the local engine is installed |
| [NaCl.Net](https://github.com/somdoron/NaCl.net) | MPL-2.0 | NuGet (opens the sign-in token sealed by Cloudflare) |
| [Cohere Transcribe 2 GGUF](https://huggingface.co/cstr/cohere-transcribe-2.0-GGUF) (Cohere) | Apache-2.0 | Downloaded when the local engine is installed |
| Hy-MT3 1.8B (Tencent) | Apache-2.0 | Downloaded when the local engine is installed |
| Supertonic code / TTS models (Supertone) | MIT / OpenRAIL-M | Downloaded when the local engine is installed |

The models and engine executables are not distributed with this program; they are downloaded from their providers at install time and are subject to their own licenses.

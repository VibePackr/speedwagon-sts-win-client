# Speedwagon STS for macOS

**회의와 영상에서 한국어와 영어를 실시간으로 통역하는 Mac 앱입니다.** 마이크로 말한 내용을 상대방에게 들려주거나, 브라우저와 회의 앱의 소리를 한국어 자막과 음성으로 받아볼 수 있습니다.

[한국어 시작 안내](README.ko.md) · [화면으로 보는 기능](docs/macOS-screenshots.md) · [기능별 사용 설명서](docs/macOS.md) · [English](#english-quick-start)

[![전시 부스 회의 예시에서 한국어·영어·일본어 자막과 피트·달러 자동 환산을 표시한 Speedwagon STS](docs/images/macos/conversation.png)](docs/macOS-screenshots.md)

[미니 창과 앱 소리](docs/macOS-screenshots.md#영상-자막) · [진행자 보드와 참가자 브라우저](docs/macOS-screenshots.md#다국어-회의) · [대화 보고서](docs/macOS-screenshots.md#보고서)

| 하고 싶은 일 | 시작 방법 |
| --- | --- |
| YouTube 영어 영상에 한국어 자막 띄우기 | [브라우저 소리만 선택하기](README.ko.md#영상-자막) |
| 회의에서 내 말과 상대방의 말 통역하기 | [마이크와 출력 장치 연결하기](README.ko.md#양방향-회의) |
| 대화가 끝난 뒤 정리하기 | [자막 CSV와 보고서 PDF 저장하기](docs/macOS.md#대화-보고서) |
| 화면에 함께 그림 그리기 | [공유 보드 열기](docs/macOS.md#화면-공유와-화이트보드) |
| 참가자마다 원하는 언어로 듣고 답하기 | [다국어 회의 시작하기](docs/macOS.md#다국어-자막과-참가자-답변) |
| 대화에 나온 피트와 달러를 미터와 원으로 보기 | [자막 자동 환산과 오른쪽 변환기](docs/macOS.md#환율과-단위-변환) |

## Mac에서 시작하기

Apple Silicon Mac과 macOS 14 이상이 필요합니다. 이 브랜치는 소스로 제공하며, 빌드에는 Xcode와 .NET 10 SDK를 사용합니다.

```sh
git clone --branch feature/macos --single-branch https://github.com/VibePackr/speedwagon-sts-win-client.git speedwagon-mac
cd speedwagon-mac
./script/build_and_run.sh --build
open "dist/Speedwagon STS.app"
```

1. **엔진 설정**에서 **로컬**을 고르고 **다운로드**를 누릅니다. 기본 엔진과 모델은 약 3.7GB이며 설치 후 오프라인으로 통역할 수 있습니다.
2. 창 위의 요정이나 **한 문장 통역**을 누르고 듣는 중에 한국어로 짧게 말해 보세요. 잠시 쉬면 원문과 번역이 표시됩니다.
3. 영어 영상을 볼 때는 **상대방 → 나**만 시작합니다. 양쪽 대화를 통역하려면 장치를 확인한 뒤 **모두 시작**을 누릅니다.

영어 화면에서 한국어로 바꾸려면 왼쪽 위 세 줄 메뉴에서 **Display language (restart) → 한국어**를 선택하고 앱을 다시 여세요.

> **저장과 공유**
> 대화가 필요하면 앱을 닫기 전에 CSV나 PDF로 저장하세요. 서버 모드를 선택하면 음성이 설정한 서버로 전송됩니다. 보드 링크는 켰을 때만 공유되며, 링크를 가진 사람은 해당 권한으로 참여할 수 있습니다.

## English quick start

This branch contains the Korean ↔ English interpreter for Apple Silicon Macs running macOS 14 or later. Install Xcode and the .NET 10 SDK, then run the commands above. The app uses a local development signature.

Choose **On device → Download** in engine settings. Click the fairy or **One phrase** to try microphone input. Turn off **Animate fairy** in settings for a still image. For video captions, select your browser under **Input → Audio → One app**, choose **English → Korean** and **Captions only**, then start just that direction. For a two-way meeting, check both sets of devices before choosing **Start all**.

The globe adds subtitles for this Mac. Use **Convert** (⇧⌘U) for currency and units. A **Board** link (⇧⌘B) shares the canvas. Turn on captions and replies separately. With local models installed, guests can type or hold the microphone button for up to 12 seconds on HTTPS. Choose a local browser voice to hear new captions. Anyone with either link can see shared material. End sharing when done.

[Feature screenshots](docs/macOS-screenshots.md) · [Original project](https://github.com/gnh1201/speedwagon-sts-win-client) · [Windows documentation](https://github.com/VibePackr/speedwagon-sts-win-client/blob/main/README.md)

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

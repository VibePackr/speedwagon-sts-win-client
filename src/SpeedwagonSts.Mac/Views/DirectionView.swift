import SwiftUI

struct Meter: View {
    let session: Session?
    var body: some View {
        if let s = session {
            if s.muted { Image(systemName: "mic.slash") }
            ProgressView(value: min(1, sqrt(s.level) * 2)).progressViewStyle(.linear)
                .tint(.green).frame(maxWidth: 100)
            if s.backlog > 1000 { Text(String(format: "%.1f s", Double(s.backlog) / 1000)).font(.caption) }
        }
    }
}

struct DirectionView: View {
    @Bindable var model: Client
    let id: Int
    private var t: (String, String) -> String { model.t }
    var body: some View {
        if model.settings.pipelines.indices.contains(id) {
            let session = model.sessions[id]
            let running = session != nil
            VStack(spacing: 0) {
                HStack {
                    Button {
                        if running { model.stop(id) } else { model.start(id) }
                    } label: {
                        Label(running ? t("중지", "Stop") : t("시작", "Start"), systemImage: running ? "stop.fill" : "play.fill")
                    }
                    .buttonStyle(KeyStyle(active: true, stop: running))
                    .disabled(session?.stopping == true || (!running && (model.needsModels || !model.jobs.isEmpty)))
                    Spacer()
                    Meter(session: session)
                    if running {
                        Button { model.send("flush", id) } label: { Image(systemName: "forward.end") }
                            .help(t("지금 번역", "Translate now"))
                        Button { model.send("clear", id) } label: { Image(systemName: "xmark.circle") }
                            .help(t("대기 중인 음성 지우기", "Clear queued audio"))
                    } else {
                        Button { model.refresh() } label: { Image(systemName: "arrow.clockwise") }
                            .help(t("장치 새로 고침", "Refresh devices"))
                    }
                }.padding(.horizontal).frame(height: 50)
                Divider()
                DirectionOptions(model: model, id: id, d: $model.settings.pipelines[id])
            }.onAppear { model.refresh() }
        }
    }
}

private struct DirectionOptions: View {
    var model: Client
    let id: Int
    @Binding var d: Direction
    private var t: (String, String) -> String { model.t }
    private var running: Bool { model.sessions[id] != nil }
    @State private var removing = false
    @State private var advanced = false

    var body: some View {
        Form {
            Section(t("입력", "Input")) {
                TextField(t("이름", "Name"), text: $d.name).disabled(running)
                Picker(t("원문", "Source"), selection: $d.sourceLang) {
                    Text(t("한국어 → 영어", "Korean → English")).tag("ko")
                    Text(t("영어 → 한국어", "English → Korean")).tag("en")
                    Text(t("자동 감지", "Auto-detect")).tag("auto")
                }
                Picker(t("소리", "Audio"), selection: $d.inputKind) {
                    Text(t("마이크 / 장치", "Microphone / device")).tag("CaptureDevice")
                    Text(t("시스템 (이 앱 제외)", "System except this app")).tag("SystemExceptSelf")
                    Text(t("특정 앱", "One app")).tag("AppAudio")
                }.disabled(running)
                if d.inputKind == "CaptureDevice" {
                    device(t("장치", "Device"), $d.inputDeviceId, model.inputs)
                } else if d.inputKind == "AppAudio" {
                    Picker(t("앱", "App"), selection: $d.processName) {
                        Text(t("선택", "Select")).tag(String?.none)
                        ForEach(model.apps.keys.sorted(), id: \.self) { key in
                            Text(model.apps[key] ?? key).tag(Optional(key))
                        }
                        if let app = d.processName, model.apps[app] == nil { Text(app).tag(Optional(app)) }
                    }.disabled(running)
                }
            }
            Section(t("통역 음성", "Interpreted speech")) {
                device(t("출력", "Output"), $d.outputDeviceId, model.outputs, allowOff: true)
                volume($d.outputVolume)
                device(t("모니터", "Monitor"), $d.monitorDeviceId, model.outputs, monitor: true)
                if d.monitorDeviceId != nil { volume($d.monitorVolume) }
                if model.sessions[id]?.remote == true {
                    Text(t("가상 장치에는 항상 재생합니다.", "Always playing to virtual devices.")).font(.caption)
                } else {
                    Picker(t("재생", "Playback"), selection: $d.ttsPlayback) {
                        Text(t("항상 재생", "Always")).tag("Always")
                        Text(t("밀리면 건너뜀", "Skip if behind")).tag("SkipWhenBehind")
                        Text(t("자막만", "Captions only")).tag("Off")
                    }
                    if d.ttsPlayback == "SkipWhenBehind" {
                        Stepper(t("최대 지연", "Max lag") + "  \(d.maxPlaybackLagSec) s", value: $d.maxPlaybackLagSec, in: 1...120)
                    }
                }
                if d.sourceLang != "en" { voice("en", model.local ? $d.localEnVoice : $d.enVoice) }
                if d.sourceLang != "ko" { voice("ko", model.local ? $d.localKoVoice : $d.koVoice) }
                if d.inputKind == "CaptureDevice" {
                    Toggle(t("통역 음성 재입력 방지", "Prevent speaker feedback"), isOn: $d.preventSpeakerEcho)
                    Text(t("양쪽 통역 음성이 재생되는 동안 마이크 입력을 잠시 멈춥니다. 헤드폰을 쓰면 꺼도 됩니다.",
                           "Pauses the mic during playback in either direction. Turn off for headphones."))
                        .font(.caption).foregroundStyle(.secondary)
                }
            }
            Section {
                DisclosureGroup(t("말소리 감지 및 진단", "Speech detection & diagnostics"), isExpanded: $advanced) {
                    Toggle(t("이 방향 재생 중 입력 음소거", "Mute input during this direction’s speech"), isOn: $d.halfDuplex)
                    Stepper("VAD  " + String(format: "%.3f", d.vadThreshold), value: $d.vadThreshold, in: 0.001...0.2, step: 0.001)
                    Stepper(t("침묵", "Silence") + "  \(d.vadSilenceMs) ms", value: $d.vadSilenceMs, in: 150...3000, step: 50)
                    Stepper(t("최대 길이", "Max length") + "  \(d.maxChunkMs) ms", value: $d.maxChunkMs, in: 1500...15000, step: 100)
                    Toggle(t("진단 기록 (음성 저장)", "Diagnostics (save audio)"), isOn: $d.diagnostics).disabled(running)
                }
            }
            Button(t("방향 삭제", "Remove direction"), role: .destructive) { removing = true }
                .disabled(model.locked || model.settings.pipelines.count < 2)
                .confirmationDialog(t("이 방향을 삭제할까요?", "Remove this direction?"), isPresented: $removing) {
                    Button(t("삭제", "Remove"), role: .destructive) { model.removeDirection(id) }
                }
        }.formStyle(.grouped).scrollContentBackground(.hidden)
    }

    private func device(_ title: String, _ selection: Binding<String?>, _ devices: [Device],
                        monitor: Bool = false, allowOff: Bool = false) -> some View {
        Picker(title, selection: selection) {
            Text(monitor ? t("없음", "None") : t("시스템 기본값", "System default")).tag(String?.none)
            if allowOff { Text(t("없음", "None")).tag(Optional("")) }
            ForEach(devices) { item in Text(item.Name).tag(Optional(item.id)) }
            if let current = selection.wrappedValue, !current.isEmpty, !devices.contains(where: { $0.id == current }) {
                Text(t("연결 끊김", "Disconnected")).tag(Optional(current))
            }
        }.disabled(running)
    }

    private func volume(_ value: Binding<Int>) -> some View {
        HStack {
            Image(systemName: "speaker.wave.2")
            Slider(value: Binding(get: { Double(value.wrappedValue) }, set: { value.wrappedValue = Int($0) }), in: 0...200)
            Text("\(value.wrappedValue)%").monospacedDigit().frame(width: 45)
        }
    }

    private func voice(_ lang: String, _ selected: Binding<String>) -> some View {
        HStack {
            Picker(lang.uppercased(), selection: selected) {
                if model.local {
                    ForEach(["F1","F2","F3","F4","F5","M1","M2","M3","M4","M5"], id: \.self) { Text($0) }
                } else {
                    let choices = model.voices[lang] ?? []
                    ForEach(choices) { Text($0.name).tag($0.id) }
                    if !choices.contains(where: { $0.id == selected.wrappedValue }) { Text(selected.wrappedValue).tag(selected.wrappedValue) }
                }
            }
            Button { model.send("preview", id, ["language": lang]) } label: { Image(systemName: "play.circle") }
                .help(t("목소리 미리 듣기", "Preview voice")).disabled(model.needsModels || !model.jobs.isEmpty)
        }
    }
}

import SwiftUI

struct Conversation: View {
    @Bindable var model: Client
    @Binding var editDirection: Bool
    private var t: (String, String) -> String { model.t }

    var body: some View {
        let rows = model.filteredHistory
        VStack(spacing: 0) {
            if rows.isEmpty {
                VStack(spacing: 12) {
                    if model.needsModels {
                        Text(t("로컬 엔진 준비", "Set up local interpretation")).font(.headline)
                        InstallButton(model: model)
                    } else {
                        Waveform(model: model)
                        Text(model.sessions.isEmpty ? t("한국어 ↔ 영어 동시통역", "Korean ↔ English") : model.status)
                            .font(.system(size: 19, weight: .bold))
                        Text(model.singleID != nil ? model.fairyLabel :
                            model.sessions.isEmpty ? t("요정을 눌러 한 문장만 통역하거나, 모두 시작으로 대화를 이어가세요.",
                                                        "Click the fairy for one phrase or start both directions for a conversation.") :
                            t("인식한 원문과 번역이 여기에 표시됩니다.", "Speech and translations will appear here."))
                            .font(.callout).foregroundStyle(Finish.muted).multilineTextAlignment(.center)
                    }
                }.frame(maxWidth: .infinity, maxHeight: .infinity).padding(.horizontal, 15)
            } else {
                ScrollViewReader { reader in
                    ScrollView {
                        LazyVStack(spacing: 13) {
                            ForEach(rows.suffix(300)) { line in Caption(row: line, model: model) }
                            Color.clear.frame(height: 1).id("bottom")
                        }.padding(.horizontal, 16).padding(.top, 14)
                    }
                    .onChange(of: rows.last?.id, initial: true) { if model.follow { reader.scrollTo("bottom") } }
                    .onChange(of: rows.last?.text) { if model.follow { reader.scrollTo("bottom") } }
                    .onChange(of: rows.last?.subtitles.count) { if model.follow { reader.scrollTo("bottom") } }
                    .onChange(of: model.follow) { if model.follow { reader.scrollTo("bottom") } }
                }
            }
            directionStrip
        }
    }

    @ViewBuilder var directionStrip: some View {
        let indices = Array(model.settings.pipelines.indices)
        if indices.count <= 2 {
            HStack(spacing: 10) {
                ForEach(indices, id: \.self) { id in tile(id) }
            }.padding(13)
        } else {
            ScrollView(.horizontal) {
                HStack(spacing: 10) {
                    ForEach(indices, id: \.self) { id in tile(id).frame(width: 236) }
                }.padding(13)
            }.fixedSize(horizontal: false, vertical: true)
        }
    }

    private func tile(_ id: Int) -> some View {
        let d = model.settings.pipelines[id]
        let s = model.sessions[id]
        let mic = d.inputKind == "CaptureDevice"
        let selected = id == model.selected
        return HStack(spacing: 9) {
            Button {
                model.selection = selected ? -1 : id
            } label: {
                HStack(spacing: 9) {
                    Image(systemName: mic ? "mic.fill" : "speaker.wave.2.fill")
                        .foregroundStyle(Finish.teal).font(.system(size: 16))
                        .frame(width: 33, height: 33).background(Finish.wash, in: Circle())
                    VStack(alignment: .leading, spacing: 4) {
                        Text(d.name).font(.system(size: 13, weight: .semibold)).lineLimit(1)
                        HStack(spacing: 4) {
                            if s != nil { SignalLamp(color: s?.state == "Ready" ? .green : .orange) }
                            Text(d.sourceLang == "ko" ? "KO → EN" : d.sourceLang == "en" ? "EN → KO" : "AUTO")
                            Text("·")
                            Text(mic ? t("마이크", "Mic") : d.inputKind == "AppAudio" ? t("앱", "App") : t("시스템", "System"))
                        }.lineLimit(1).font(.caption).foregroundStyle(Finish.muted)
                    }
                    Spacer(minLength: 0)
                }.contentShape(Rectangle())
            }.buttonStyle(.plain).help(t("자막 방향 선택", "Filter captions"))
            Button { model.selection = id; editDirection = true } label: { Image(systemName: "slider.horizontal.3") }
                .buttonStyle(KeyStyle()).help(t("방향 설정", "Direction settings"))
        }
        .padding(11).frame(maxWidth: .infinity)
        .background(InsetSurface(radius: 13, mint: selected, depth: 1.6))
    }
}

private struct Waveform: View {
    var model: Client
    private let heights: [CGFloat] = [4, 9, 6, 13, 8, 18, 28, 14, 36, 51, 21, 34, 16, 45, 61, 29, 18, 39, 24, 14, 30, 15, 9, 13, 6, 9, 4]

    var body: some View {
        let input = model.sessions.values.map(\.level).max() ?? 0
        HStack(spacing: 4) {
            ForEach(heights.indices, id: \.self) { i in
                Capsule().fill(LinearGradient(colors: [Finish.mint, Finish.teal], startPoint: .top, endPoint: .bottom))
                    .frame(width: 4, height: heights[i] * (model.sessions.isEmpty ? 0.84 : min(1.12, 0.32 + sqrt(input) * 2.8)))
                    .opacity(1.0 - Double(abs(i - 13)) / 17)
            }
        }.frame(height: 64).accessibilityHidden(true)
    }
}

private struct Caption: View {
    let row: Line
    var model: Client
    var body: some View {
        let outgoing = row.microphone
        let playing = row.id == model.replaying
        VStack(alignment: .leading, spacing: 6) {
            HStack(spacing: 7) {
                if let guest = row.guestID, let profile = model.links.people.first(where: { $0.id == guest }) {
                    ParticipantIcon(person: profile, size: 22, speaking: model.links.speaking == guest)
                }
                Text(row.name).foregroundStyle(Finish.teal).bold().lineLimit(1)
                Text(row.language.uppercased())
                Text(row.time, style: .time)
                Spacer()
                if !row.text.isEmpty && row.finalized {
                    Button {
                        model.replay(row)
                    } label: {
                        Image(systemName: playing ? "stop.fill" : "speaker.wave.2")
                    }.buttonStyle(.plain).foregroundStyle(Finish.teal)
                    .disabled(model.replaying != nil && !playing)
                    .help(model.t("내 장치에서 다시 듣기", "Listen again on my device"))
                }
            }.font(.caption).foregroundStyle(Finish.muted)
            Text(row.source).foregroundStyle(Finish.muted).textSelection(.enabled)
            if !row.text.isEmpty { Text(row.text).font(.system(size: 15, weight: .semibold)).textSelection(.enabled) }
            ExtraSubtitles(row: row, model: model)
            CaptionValues(items: row.quantities, desk: model.converter, korean: model.korean)
            if !row.warning.isEmpty {
                Label(row.warning, systemImage: "exclamationmark.triangle.fill")
                    .font(.caption.weight(.medium)).foregroundStyle(Color(red: 0.59, green: 0.31, blue: 0.02))
            }
            if !row.summary.isEmpty { Text(row.summary).font(.caption2).foregroundStyle(Finish.muted) }
        }
        .padding(.horizontal, 14).padding(.vertical, 11)
        .background(InsetSurface(radius: 12, mint: outgoing, depth: 1.5))
        .padding(outgoing ? .leading : .trailing, 40)
        .contextMenu {
            Button(model.t("복사", "Copy")) {
                NSPasteboard.general.clearContents()
                NSPasteboard.general.setString(row.source + "\n" + row.text, forType: .string)
            }
            if row.direction >= 0 {
                Button(model.t("방향 보기", "Show direction")) { model.selection = row.direction }
            }
            if let folder = row.folder {
                Button(model.t("진단 폴더 열기", "Open diagnostics")) { NSWorkspace.shared.open(URL(fileURLWithPath: folder)) }
            }
        }
    }
}

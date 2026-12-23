import SwiftUI

struct CaptionLanguages: View {
    @Bindable var model: Client
    @State private var presented = false
    @State private var query = ""
    private var t: (String, String) -> String { model.t }
    private var choices: [CaptionLanguage] {
        model.languages.filter {
            $0.code != "ko" && $0.code != "en" && (query.isEmpty ||
                [$0.code, $0.name, $0.title(korean: model.korean)].contains { $0.localizedCaseInsensitiveContains(query) })
        }
    }

    var body: some View {
        Button { presented.toggle() } label: {
            HStack(spacing: 3) {
                Image(systemName: "globe")
                if !model.selectedLanguages.isEmpty { Text("\(model.selectedLanguages.count)").monospacedDigit() }
            }
        }
        .buttonStyle(KeyStyle(active: !model.selectedLanguages.isEmpty))
        .accessibilityLabel(t("다국어 자막", "Additional subtitles"))
        .help(t("이 Mac에서 볼 자막 언어 추가", "Choose subtitle languages for this Mac"))
        .popover(isPresented: $presented, arrowEdge: .bottom) {
            VStack(alignment: .leading, spacing: 10) {
                HStack {
                    Label(t("다국어 자막", "Additional subtitles"), systemImage: "globe").font(.headline)
                    Spacer()
                    Button(t("모두 해제", "Clear")) { model.selectedLanguages.removeAll() }
                        .disabled(model.selectedLanguages.isEmpty)
                }
                Text(t("기본 한·영 자막에 다음 발언부터 추가됩니다. 언어가 많으면 번역이 늦어질 수 있어요.",
                       "Adds to Korean and English from the next turn. More languages can delay translations."))
                    .font(.caption).foregroundStyle(.secondary).fixedSize(horizontal: false, vertical: true)
                TextField(t("언어 검색", "Search languages"), text: $query).textFieldStyle(.roundedBorder)
                ScrollView {
                    LazyVStack(alignment: .leading, spacing: 9) {
                        ForEach(choices) { language in
                            Toggle(isOn: Binding(get: { model.selectedLanguages.contains(language.code) }, set: { enabled in
                                if enabled { model.selectedLanguages.insert(language.code) }
                                else { model.selectedLanguages.remove(language.code) }
                            })) {
                                HStack {
                                    Text(language.title(korean: model.korean))
                                    Spacer()
                                    Text(language.code).font(.caption.monospaced()).foregroundStyle(.secondary)
                                }
                            }
                        }
                        if choices.isEmpty { Text(t("검색 결과 없음", "No results")).foregroundStyle(.secondary) }
                    }.padding(.trailing, 8)
                }.frame(height: 244)
                HStack {
                    Text("\(model.selectedLanguages.count) " + t("개 선택", "selected")).foregroundStyle(.secondary)
                    Spacer()
                    Button(t("완료", "Done")) { presented = false }.keyboardShortcut(.defaultAction)
                }
            }.padding(16).frame(width: 300).tint(Finish.teal)
        }
    }
}

struct ExtraSubtitles: View {
    let row: Line
    let model: Client
    var body: some View {
        ForEach(row.targets, id: \.self) { code in
            HStack(alignment: .firstTextBaseline, spacing: 7) {
                Text(model.languageTitle(code)).font(.caption.weight(.semibold)).foregroundStyle(Finish.teal)
                if let text = row.subtitles[code] {
                    if text.isEmpty {
                        Text(model.t("번역을 받지 못했습니다", "Translation unavailable")).font(.caption).foregroundStyle(Finish.muted)
                    } else {
                        Text(text).font(.system(size: 14)).textSelection(.enabled)
                    }
                } else { Text("…").foregroundStyle(.secondary) }
            }
        }
    }
}

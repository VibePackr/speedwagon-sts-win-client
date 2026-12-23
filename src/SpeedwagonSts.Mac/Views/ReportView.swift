import SwiftUI

struct ReportView: View {
    let model: Client
    @State private var selected: UUID?
    private var t: (String, String) -> String { model.t }
    private var current: MeetingReport? { model.reports.first { $0.id == selected } ?? model.reports.first }

    var body: some View {
        VStack(spacing: 0) {
            if let report = current {
                HStack {
                    Menu {
                        ForEach(model.reports) { item in
                            Button(item.document.period + " · " + item.document.title) { selected = item.id }
                        }
                    } label: {
                        Label(report.document.period, systemImage: "clock.arrow.circlepath")
                    }.menuStyle(.borderlessButton).fixedSize()
                    Spacer()
                    Button(t("복사", "Copy")) {
                        NSPasteboard.general.clearContents()
                        NSPasteboard.general.setString(report.document.plainText, forType: .string)
                    }.buttonStyle(KeyStyle()).disabled(report.busy || report.draft.isEmpty)
                    Button { report.document.save() } label: {
                        Label(t("PDF 저장", "Save PDF"), systemImage: "square.and.arrow.down")
                    }.buttonStyle(KeyStyle(active: true)).disabled(report.busy || report.draft.isEmpty)
                        .keyboardShortcut("s")
                }.padding(.horizontal, 18).frame(height: 48)
                ReportBody(report: report).id(report.id)
            } else {
                ContentUnavailableView(t("완료된 대화가 없습니다", "No completed conversations"), systemImage: "doc.text",
                    description: Text(t("연속 통역을 마치면 보고서가 여기에 표시됩니다.", "Reports appear after continuous interpretation ends.")))
            }
        }
        .onChange(of: model.reports.first?.id) { selected = nil }
        .frame(minWidth: 565, minHeight: 430)
        .background(Finish.mist).foregroundStyle(Finish.ink).tint(Finish.teal).preferredColorScheme(.light)
    }
}

private struct ReportBody: View {
    @Bindable var report: MeetingReport
    @State private var page = 0
    private func t(_ ko: String, _ en: String) -> String { report.korean ? ko : en }
    private var headings: [String] { ReportDraft.headings(report.korean) }

    var body: some View {
        VStack(spacing: 10) {
            Picker("", selection: $page) {
                Text(t("보고서", "Report")).tag(0)
                Text(t("대화 대조", "Transcript") + " · \(report.input.rows.count)").tag(1)
                Text(t("편집", "Edit")).tag(2).disabled(report.busy)
            }.pickerStyle(.segmented).labelsHidden().frame(maxWidth: 365)
            if report.warningCount > 0 {
                Label(t("숫자·날짜·금액 대조 필요", "Check numbers, dates or amounts") + " · \(report.warningCount)",
                      systemImage: "exclamationmark.triangle.fill").font(.callout).foregroundStyle(.orange)
            }
            if page == 1 {
                ScrollView {
                    LazyVStack(alignment: .leading, spacing: 9) {
                        ForEach(report.input.rows) { row in
                            HStack {
                                Text(row.name).bold()
                                Text(row.time, style: .time)
                                Text(row.warning).foregroundStyle(.orange)
                            }.font(.caption).foregroundStyle(Finish.teal)
                            Text(row.source).textSelection(.enabled)
                            if row.finalized { Text(row.text).foregroundStyle(Finish.muted).textSelection(.enabled) }
                            Divider()
                        }
                    }.padding(22)
                }.background(.white, in: RoundedRectangle(cornerRadius: 12))
            } else if page == 2 {
                ScrollView {
                    VStack(alignment: .leading, spacing: 12) {
                        field(t("제목", "Title"), $report.draft.title)
                        field(headings[0], $report.draft.overview)
                        field(headings[1], $report.draft.discussion)
                        field(headings[2], $report.draft.decisions)
                        field(headings[3], $report.draft.tasks)
                        field(headings[4], $report.draft.pending)
                    }.padding(20)
                }.background(.white, in: RoundedRectangle(cornerRadius: 12))
            } else if report.busy || !report.status.isEmpty {
                VStack(spacing: 15) {
                    if report.busy { ProgressView().controlSize(.small) }
                    Text(report.status).multilineTextAlignment(.center)
                    if report.busy { Button(t("작성 중지", "Cancel")) { report.cancel() } }
                    else { Button(t("다시 시도", "Try again")) { report.write() } }
                }.padding(35).frame(maxWidth: .infinity, maxHeight: .infinity).background(InsetSurface())
            } else {
                ScrollView {
                    VStack(alignment: .leading, spacing: 8) {
                        Text(t("대화 보고서", "CONVERSATION REPORT")).font(.caption.bold()).tracking(1).foregroundStyle(Finish.teal)
                        Text(report.document.title).font(.system(size: 23, weight: .bold))
                        Text(report.document.period).font(.caption).foregroundStyle(Finish.muted)
                        Divider().padding(.vertical, 5)
                        ForEach(Array(report.document.sections.enumerated()), id: \.offset) { _, item in
                            Text(item.0).font(.headline).foregroundStyle(Finish.teal).padding(.top, 6)
                            Text(item.1).lineSpacing(5).fixedSize(horizontal: false, vertical: true)
                        }
                    }.frame(maxWidth: .infinity, alignment: .leading).padding(28).textSelection(.enabled)
                }.background(.white, in: RoundedRectangle(cornerRadius: 12))
            }
            Text(t("자동 작성 초안은 원문과 대조하세요. 최근 10건은 앱을 종료할 때까지 보관합니다.",
                   "Check drafts against the transcript. The latest 10 reports stay in memory until quit."))
                .font(.caption).foregroundStyle(Finish.muted)
        }.padding(.horizontal, 16).padding(.bottom, 14)
    }

    private func field(_ name: String, _ text: Binding<String>) -> some View {
        VStack(alignment: .leading, spacing: 5) {
            Text(name).font(.headline).foregroundStyle(Finish.teal)
            TextField(name, text: text, axis: .vertical).textFieldStyle(.roundedBorder).lineLimit(1...)
        }
    }
}

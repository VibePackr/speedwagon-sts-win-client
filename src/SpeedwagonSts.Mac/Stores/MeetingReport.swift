import Foundation
import Observation

@MainActor @Observable final class MeetingReport: Identifiable {
    nonisolated let id = UUID()
    let input: ReportInput
    let korean: Bool
    let warningCount: Int
    var draft = ReportDraft()
    var status = ""
    var busy = false
    private var work: Task<Void, Never>?
    var document: ReportDocument { ReportDocument(input: input, draft: draft, korean: korean) }

    init(_ input: ReportInput, korean: Bool) {
        self.input = input
        self.korean = korean
        warningCount = input.rows.filter { !$0.warning.isEmpty }.count
    }

    func write() {
        guard !busy else { return }
        busy = true
        update(0, 0)
        work = Task { [self] in
            defer { busy = false; work = nil }
            do {
                let result = try await ReportWriter.write(input, korean: korean) { [weak self] index, total in
                    await self?.update(index, total)
                }
                try Task.checkCancellation()
                draft = result
                status = ""
            } catch ReportWriter.Failure.unavailable {
                status = korean ? "자동 작성에는 macOS 26 이상과 Apple Intelligence가 필요합니다. 대화를 참고해 직접 작성할 수 있습니다." :
                                  "Automatic drafts need macOS 26 or later and Apple Intelligence. You can write a report using the transcript."
            } catch {
                if !draft.isEmpty { status = "" }
                else if Task.isCancelled { status = korean ? "작성을 중지했습니다." : "Draft cancelled." }
                else {
                    status = korean ? "보고서를 완성하지 못했습니다. 다시 시도하거나 직접 작성하세요." :
                                      "Could not complete the report. Retry or edit manually."
                }
            }
        }
    }

    private func update(_ index: Int, _ total: Int) {
        status = total > 0 ? (korean ? "구간별 요약" : "Summarizing sections") + "  \(index) / \(total)" :
                             (korean ? "이 Mac에서 보고서를 작성하고 있습니다…" : "Drafting the report on this Mac…")
    }

    func cancel() { work?.cancel() }
}

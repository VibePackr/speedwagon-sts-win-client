import Foundation
import PDFKit

let translations = [
    "", "문자 메시지 발송이 늦어져 대부분 전화 인증 단계에서 이탈했습니다.",
    "", "인증을 없앨 수 없습니다. 대신 이메일 인증을 2주간 시험하기로 합의했습니다.",
    "", "캐나다 포함 여부는 아직 결정하지 않았습니다."
]
let sample = """
나: 해외 고객의 가입 포기율이 32%로 올랐습니다. 어디서 많이 이탈했나요?
상대방: Most people dropped off during phone verification because the text messages were delayed.
나: 문자 인증을 아예 없애자는 의견도 있었습니다.
상대방: We cannot drop verification. We agreed to test email verification for two weeks instead.
나: 네. 지민 씨가 금요일까지 테스트 화면을 준비하기로 했습니다.
상대방: We still haven't decided whether to include Canada.
"""
var rows = sample.split(separator: "\n").enumerated().map { i, text in
    Line(epoch: UUID(), index: i, direction: i%2, name: "", folder: nil, microphone: i%2 == 0,
        recognized: true, finalized: true, language: i%2 == 0 ? "ko → en" : "en → ko",
        source: String(text.split(separator: " ", maxSplits: 1)[1]), text: translations[i])
}

let span = ConversationSpan()
for index in rows.indices { rows[index].conversation = span.id }
var filtered = rows[0]
filtered.recognized = false
var earlier = rows[1]
earlier.conversation = UUID()
guard let input = span.finish([earlier, filtered] + rows) else { exit(1) }
let source = input.transcript(korean: true)
guard ReportWriter.decisions("계획을 확정했다. 나 나는 자료를 보낸다. 상대방은 검토한다.",
                             excluding: ["나는 자료를 보낸다.", "상대방은 검토한다."]) == "계획을 확정했다.",
      span.finish([earlier, filtered]) == nil, input.rows.count == rows.count,
      source.contains("2주간"), !source.contains("two weeks"),
      input.transcript(korean: false).contains("two weeks"),
      ReportWriter.chunks(String(repeating: "가", count: 100), limit: 21).joined().count == 100,
      ReportWriter.chunks("first\nsecond\nthird", limit: 6) == ["first", "second", "third"] else { exit(1) }
var suspect = rows[1]
suspect.warning = "number"
guard ReportInput(start: Date(), end: Date(), rows: [suspect]).transcript(korean: true).contains("Most people") else { exit(1) }

do {
    let big = ReportDraft(title: "통역 회의", overview: String(repeating: "이메일 인증 시험을 준비합니다.\n", count: 100), tasks: "LAST-TASK")
    let test = ReportDocument(input: input, draft: big, korean: true)
    let data = try test.pdf()
    guard let pdf = PDFDocument(data: data), pdf.pageCount > 1, pdf.string?.contains("통역") == true,
          pdf.string?.contains("LAST-TASK") == true, !test.plainText.contains("미결 사항") else { exit(1) }
    print("PASS · conversation isolation, filtering, language, segmentation, Korean PDF · \(pdf.pageCount) pages")
    if CommandLine.arguments.contains("--test-report") {
        let draft = try await ReportWriter.write(input, korean: true) { _,_ in }
        guard !draft.isEmpty else { exit(1) }
        let report = ReportDocument(input: input, draft: draft, korean: true)
        print(report.plainText)
        try report.pdf().write(to: URL(fileURLWithPath: ".build/ExampleReport.pdf"), options: .atomic)
    }
} catch { print(error); exit(1) }

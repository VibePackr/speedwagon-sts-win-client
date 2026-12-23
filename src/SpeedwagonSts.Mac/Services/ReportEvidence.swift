import Foundation

/// Decisions, promises and outstanding questions are quotes from the meeting.
/// A generated summary is never used as evidence for an assignment.
struct ReportEvidence {
    var decisions = [String]()
    var tasks = [String]()
    var pending = [String]()

    private static func sentences(_ text: String) -> [String] {
        var parts = [String]()
        text.enumerateSubstrings(in: text.startIndex..., options: .bySentences) { value, _, _, _ in
            if let value, !value.isEmpty { parts.append(value.trimmingCharacters(in: .whitespacesAndNewlines)) }
        }
        return parts
    }

    private enum Kind { case other, question, pending, decision, task }
    private static func kind(_ sentence: String, agreed: Bool = false) -> Kind {
        let text = sentence.lowercased().replacingOccurrences(of: "’", with: "'")
        func has(_ pattern: String) -> Bool { text.range(of: pattern, options: .regularExpression) != nil }
        if has(#"[?？]|(?:까요|나요|습니까|는지요|인가요)[.!…\s]*$|^(?:can|could|would|should|shall|will|do|did|may|might|are|is|have|has)\s+(?:we|i|she|he|they|you|it|there)\b"#) {
            return .question
        }
        if has(#"(?:아직|여전히).{0,16}(?:결정|합의|확정).{0,10}(?:않|못|안 됐)|미정(?:입|이|인|[. ]|$)|미결|추후.{0,6}논의|undecided|unresolved|still open|(?:haven't|hasn't|not|no|didn't|never)\s+(?:yet\s+)?(?:agreed|decided|decision|confirmed)"#) {
            return .pending
        }
        guard !has(#"\b(?:if|might|maybe|perhaps|unless|could|would|should|won't|can't|not|never|cancelled|canceled|suggest|propose|instead of)\b|(?:만약|다면|라면|하면|제안|예시|취소|아니|않|미루자는|좋겠|바랍니다|싶어요|필요합니다)|라고\s*(?:말|했)|[“”「」"]"#)
        else { return .other }
        if has(#"\b(?:we|i|they|the team) (?:have |had )?(?:agreed|decided|confirmed|approved) (?:to|on|that|the)\b|(?:합의|결정|확정|승인)(?:했|하였|됐|되었|합니다|되었습니다)|기로\s*(?:정했|결정했)"#)
            || (agreed && has(#"^(?:we will|we'll|let's)\s|(?:하겠습니다|하기로 했습니다)"#)) { return .decision }
        if has(#"^(?:yes[,.! ]+|okay[,.! ]+|sure[,.! ]+)?(?:i will|i'll|we will|we'll|i promise to|i commit to)\s+(?!(?:be|have|probably|likely|try|see|need)\b)\w+|(?:할게요|할게|하겠습니다|드리겠습니다|보내겠습니다|맡겠습니다|준비해 두겠습니다|해 두겠습니다|기로 했습니다|기로 했어요|기로 하였습니다)[.!。…\s]*$"#)
            && !has(#"모르겠습니다|감사하겠습니다|기대하겠습니다|죄송하겠습니다|라고\s*하겠습니다"#) { return .task }
        return .other
    }

    init(_ input: ReportInput, korean: Bool) {
        var lastQuestion: String?
        for row in input.rows where row.recognized {
            let sources = Self.sentences(row.source)
            let translated = Self.sentences(row.reportText(korean: korean))
            let language = row.language.components(separatedBy: " → ").first ?? ""
            var agreed = false
            for (index, source) in sources.enumerated() {
                let candidate = sources.count == translated.count ? translated[index] : source
                let category = Self.kind(source, agreed: agreed)
                // Keep the original when the translation changes intent or a number.
                let value = Self.kind(candidate, agreed: agreed) == category && row.warning.isEmpty ? candidate : source
                let quote = "[\(row.reportSpeaker(korean: korean))] " + value
                lastQuestion = nil
                switch category {
                case .question: lastQuestion = quote
                case .pending: pending.append(quote)
                case .decision, .task:
                    // Be conservative with unreviewed speech and languages for which
                    // an English or Korean commitment pattern could be accidental.
                    guard row.warning.isEmpty, ["", "ko", "en"].contains(language) else { continue }
                    if category == .task { tasks.append(quote) } else { decisions.append(quote) }
                case .other: break
                }
                agreed = ["i agree", "agreed", "동의합니다", "좋습니다"].contains(
                    source.lowercased().trimmingCharacters(in: .punctuationCharacters))
            }
        }
        if let lastQuestion { pending.append(lastQuestion) }
    }
}

extension Line {
    func reportSpeaker(korean: Bool) -> String {
        if guestID != nil {
            let safeName = name.replacingOccurrences(of: "[", with: "［").replacingOccurrences(of: "]", with: "］")
            return (korean ? "참가자 " : "Guest ") + safeName
        }
        return microphone ? (korean ? "나" : "Me") : (korean ? "상대방" : "Other")
    }

    func reportText(korean: Bool) -> String {
        let useTranslation = finalized && !text.isEmpty && warning.isEmpty && language.hasSuffix(korean ? "ko" : "en")
        return (useTranslation ? text : source).replacingOccurrences(of: "\n", with: " ")
    }
}

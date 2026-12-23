import Foundation

/// Conservative cross-check for written numerals. Flags are prompts to review, never edits.
enum CaptionCheck {
    private static let months = ["january", "february", "march", "april", "may", "june",
                                 "july", "august", "september", "october", "november", "december"]
    private static let locale = Locale(identifier: "en_US_POSIX")

    private struct Values {
        var numbers: [String] = []
        var amounts: [String] = []
        var dates: [String] = []
    }

    private static func values(_ text: String) -> Values {
        var s = text.lowercased().replacingOccurrences(of: #"(?<=\d),(?=\d{3}(?!\d))"#, with: "", options: .regularExpression)
        for (index, month) in months.enumerated() where s.contains(String(month.prefix(3))) {
            let pattern = "\\b(?:\(month)|\(month.prefix(3))\\.?)\\s+(\\d{1,2})(?:st|nd|rd|th)?\\b"
            s = s.replacingOccurrences(of: pattern, with: "\(index + 1)월 $1일", options: .regularExpression)
        }
        var found = Values()
        func consume(_ pattern: String, record: ([String]) -> Void) {
            guard let re = try? NSRegularExpression(pattern: pattern) else { return }
            for match in re.matches(in: s, range: NSRange(s.startIndex..., in: s)).reversed() {
                let parts = (0..<match.numberOfRanges).map { i in
                    Range(match.range(at: i), in: s).map { String(s[$0]) } ?? ""
                }
                record(parts)
                if let range = Range(match.range, in: s) { s.replaceSubrange(range, with: " ") }
            }
        }
        consume(#"(?:(\d{4})\s*(?:년|[./-])\s*)?(\d{1,2})\s*(?:월|[/-])\s*(\d{1,2})\s*일?(?:,?\s*(\d{4}))?"#) { p in
            found.dates.append((p[1] + p[4]) + "/\(Int(p[2]) ?? 0)/\(Int(p[3]) ?? 0)")
        }
        consume(#"(us\$|\$|₩|€|krw|usd|eur)?\s*([+-]?\d+(?:\.\d+)?)\s*(만|억|thousand|million|billion)?\s*(달러|원|유로|dollars?\b|won\b|euros?\b|krw|usd|eur|%|percent\b|퍼센트)?"#) { p in
            let unit = p[1].isEmpty ? p[4] : p[1]
            let scale = ["만": 10000, "억": 100000000, "thousand": 1000, "million": 1000000, "billion": 1000000000][p[3]] ?? 1
            let value = (Decimal(string: p[2], locale: locale) ?? 0) * Decimal(scale)
            let number = NSDecimalNumber(decimal: value).stringValue
            switch unit {
            case "": found.numbers.append(number)
            case "원", "won", "₩", "krw": found.amounts.append("KRW " + number)
            case "€", "유로", "euro", "euros", "eur": found.amounts.append("EUR " + number)
            case "%", "퍼센트", "percent": found.numbers.append(number + "%")
            default: found.amounts.append("USD " + number)
            }
        }
        return found
    }

    static func warning(_ source: String, _ translation: String, korean: Bool) -> String {
        let a = values(source), b = values(translation)
        var tags = [String]()
        if a.dates.sorted() != b.dates.sorted() { tags.append(korean ? "날짜" : "date") }
        if a.amounts.sorted() != b.amounts.sorted() { tags.append(korean ? "금액" : "amount") }
        if a.numbers.sorted() != b.numbers.sorted() { tags.append(korean ? "숫자" : "number") }
        guard !tags.isEmpty else { return "" }
        return (korean ? "원문 대조 필요 · " : "Check original · ") + tags.joined(separator: ", ")
    }
}

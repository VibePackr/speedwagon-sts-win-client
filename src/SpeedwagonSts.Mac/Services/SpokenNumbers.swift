import Foundation

/// Some recognizers spell out short quantities. Normalize a working copy only.
/// Require a unit downstream. Never feed these substitutions back into captions.
enum SpokenNumbers {
    private static let small = ["zero", "one", "two", "three", "four", "five", "six", "seven", "eight", "nine",
                                "ten", "eleven", "twelve", "thirteen", "fourteen", "fifteen", "sixteen", "seventeen",
                                "eighteen", "nineteen"]
    private static let tens = ["twenty", "thirty", "forty", "fifty", "sixty", "seventy", "eighty", "ninety"]
    private static let vocabulary = (small + tens).joined(separator: "|")
    private static let english = try! NSRegularExpression(pattern:
        "\\b(?:\(vocabulary))(?:[ -]+(?:(?:hundred|thousand|million)(?: and)?|point|half|\(vocabulary)))*\\b")
    private static let korean = try! NSRegularExpression(pattern:
        #"(?<![가-힣0-9a-z])(?:하나|둘|셋|넷|다섯|여섯|일곱|여덟|아홉|열[한두세네]?|스무|한|두|세|네|[영공일이삼사오육칠팔구십백천만억]+)(?=\s*(?:피트|인치|마일|미터|센티|킬로|파운드|그램|온스|리터|갤런|달러|유로|원|엔|위안|평|도))"#)
    private static let koreanSmall = ["한": 1, "하나": 1, "두": 2, "둘": 2, "세": 3, "셋": 3, "네": 4, "넷": 4,
                                      "다섯": 5, "여섯": 6, "일곱": 7, "여덟": 8, "아홉": 9,
                                      "열": 10, "열한": 11, "열두": 12, "열세": 13, "열네": 14, "스무": 20]
    private static let digits: [Character: Int] = ["영": 0, "공": 0, "일": 1, "이": 2, "삼": 3, "사": 4, "오": 5,
                                                  "육": 6, "칠": 7, "팔": 8, "구": 9]
    private static let powers: [Character: Int] = ["십": 10, "백": 100, "천": 1000, "만": 10000, "억": 100000000]

    private static func parseKorean(_ token: String) -> Int? {
        if let n = koreanSmall[token] { return n }
        var total = 0, part = 0, pending: Int?
        var ceiling = 10000, previous = Int.max
        for c in token {
            if let n = digits[c] {
                guard pending == nil else { return nil }
                pending = n
            } else if let scale = powers[c] {
                if scale >= 10000 {
                    guard scale < previous else { return nil }
                    total += max(1, part + (pending ?? 0)) * scale
                    part = 0
                    ceiling = 10000
                    previous = scale
                } else {
                    guard scale < ceiling else { return nil }
                    part += (pending ?? 1) * scale
                    ceiling = scale
                }
                pending = nil
            } else { return nil }
        }
        return total + part + (pending ?? 0)
    }

    private static func parseEnglish(_ token: String) -> String? {
        let words = token.split(whereSeparator: { $0 == " " || $0 == "-" }).map(String.init)
        var total = 0, block = 0, tail = "", previousScale = Int.max
        var decimal = false, last = 0
        for word in words {
            if decimal {
                guard let digit = small.firstIndex(of: word), digit < 10 else { return nil }
                tail += String(digit)
            } else if word == "point" {
                decimal = true
            } else if word == "half" && words.last == "half" {
                tail = "5"
            } else if let digit = small.firstIndex(of: word) {
                guard last == 0 || (last >= 20 && digit < 10) else { return nil }
                block += digit
                last = digit
            } else if let ten = tens.firstIndex(of: word) {
                guard last == 0 else { return nil }
                last = 10 * (ten + 2)
                block += last
            } else if word == "hundred" {
                guard block > 0 && block <= 99 else { return nil }
                block *= 100
                last = 0
            } else if word == "thousand" || word == "million" {
                let scale = word == "thousand" ? 1000 : 1_000_000
                guard scale < previousScale else { return nil }
                previousScale = scale
                total += block * scale
                block = 0
                last = 0
            } else if word != "and" { return nil }
        }
        if decimal && tail.isEmpty { return nil }
        return String(total + block) + (tail.isEmpty ? "" : "." + tail)
    }

    static func normalize(_ text: String) -> String {
        var result = text.lowercased().replacingOccurrences(of: "’", with: "'")
            .replacingOccurrences(of: "′", with: "'").replacingOccurrences(of: "″", with: "\"")
            .replacingOccurrences(of: "”", with: "\"").replacingOccurrences(of: "−", with: "-")
            .replacingOccurrences(of: " and a half ", with: " half ")
        func replace(_ regex: NSRegularExpression, by evaluate: (String) -> String?) {
            let source = result
            for match in regex.matches(in: source, range: NSRange(source.startIndex..., in: source)).reversed() {
                guard let r = Range(match.range, in: source), let value = evaluate(String(source[r])),
                      let outputRange = Range(match.range, in: result) else { continue }
                result.replaceSubrange(outputRange, with: value)
            }
        }
        replace(english, by: parseEnglish)
        replace(korean) { parseKorean($0).map(String.init) }
        return result.replacingOccurrences(of: #"\b(?:negative|minus)\s+(?=\d)|(?:영하|마이너스)\s*(?=\d)"#,
                                           with: "-", options: .regularExpression)
            .replacingOccurrences(of: #"\b(\d+)\s+half\b"#, with: "$1.5", options: .regularExpression)
    }
}

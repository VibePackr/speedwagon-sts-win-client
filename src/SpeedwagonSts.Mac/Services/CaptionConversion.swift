import Foundation

/// Parse only the recognized source. A translated amount may be wrong or
/// duplicated, and a partial translation is not evidence for a conversion.
enum CaptionConversion {
    private struct Target {
        let category: DimensionGroup?
        let code: String
    }

    private static let currencies = [
        "USD": ["usd", "us$", "$", "dollar", "dollars", "us dollars", "us dollar", "bucks", "buck", "달러", "미국 달러", "미화"],
        "KRW": ["krw", "₩", "won", "korean won", "원", "원화"],
        "JPY": ["jpy", "¥", "yen", "엔", "엔화", "일본 엔"],
        "EUR": ["eur", "€", "euro", "euros", "유로"],
        "GBP": ["gbp", "£", "pounds sterling", "british pounds", "영국 파운드"],
        "CNY": ["cny", "rmb", "yuan", "위안", "위안화"],
        "CAD": ["cad", "c$", "canadian dollars", "캐나다 달러"],
        "AUD": ["aud", "a$", "australian dollars", "호주 달러"],
        "HKD": ["hkd", "hk$", "홍콩 달러"], "SGD": ["sgd", "싱가포르 달러"],
        "THB": ["thb", "baht", "바트"], "PHP": ["php", "필리핀 페소"],
        "CHF": ["chf", "swiss francs", "스위스 프랑"], "INR": ["inr", "₹", "루피"],
        "BRL": ["brl"], "CZK": ["czk"], "DKK": ["dkk"], "HUF": ["huf"], "IDR": ["idr"],
        "ILS": ["ils"], "ISK": ["isk"], "MXN": ["mxn"], "MYR": ["myr"], "NOK": ["nok"],
        "NZD": ["nzd"], "PLN": ["pln"], "RON": ["ron"], "SEK": ["sek"], "TRY": ["try"], "ZAR": ["zar"]
    ]

    private static let labels: [String: Target] = {
        var result: [String: Target] = [:]
        func add(_ group: DimensionGroup?, _ symbol: String, _ aliases: String...) {
            for name in aliases { result[name] = Target(category: group, code: symbol) }
        }
        add(.length, "ft", "foot", "feet", "ft", "피트", "풋")
        add(.length, "in", "inch", "inches", "인치")
        add(.length, "yd", "yard", "yards", "yd", "야드")
        add(.length, "mi", "mile", "miles", "mi", "마일")
        add(.length, "km", "km", "kilometer", "kilometers", "kilometre", "kilometres", "킬로미터", "키로미터")
        add(.length, "cm", "cm", "centimeter", "centimeters", "centimetres", "센티미터", "센치미터", "센티")
        add(.length, "mm", "mm", "millimeter", "millimeters", "밀리미터")
        add(.length, "m", "m", "meter", "meters", "metres", "metre", "미터")
        add(.length, "nmi", "nautical miles", "nmi", "해리")
        add(.mass, "lb", "lb", "lbs", "pound", "pounds", "파운드")
        add(.mass, "kg", "kg", "kilogram", "kilograms", "kilos", "킬로그램", "키로그램")
        add(.mass, "g", "g", "gram", "grams", "그램")
        add(.mass, "mg", "mg", "milligrams", "밀리그램")
        add(.mass, "t", "metric tons", "tonnes", "톤")
        add(.mass, "oz", "oz", "ounce", "ounces", "온스")
        add(.area, "m²", "m²", "m2", "㎡", "square meters", "square meter", "square metres", "sq m", "제곱미터")
        add(.area, "ft²", "ft²", "ft2", "sq ft", "sq. ft", "square foot", "square feet", "square-foot", "제곱피트", "스퀘어 피트")
        add(.area, "평", "평", "pyeong")
        add(.area, "ha", "ha", "hectare", "hectares", "헥타르")
        add(.area, "ac", "acre", "acres", "에이커")
        add(.area, "km²", "km²", "km2", "㎢", "square kilometers", "제곱킬로미터")
        add(.area, "mi²", "mi²", "square miles", "제곱마일")
        add(.volume, "US gal", "gal", "gallon", "gallons", "us gallon", "us gallons", "갤런", "미국 갤런")
        add(.volume, "UK gal", "imperial gallons", "uk gallons", "imperial gallon", "uk gallon", "영국 갤런")
        add(.volume, "US fl oz", "fluid ounces", "fluid ounce", "fl oz", "액량 온스")
        add(.volume, "L", "l", "liter", "liters", "litre", "litres", "리터")
        add(.volume, "mL", "ml", "milliliters", "밀리리터")
        add(.volume, "m³", "m³", "m3", "cubic meters", "세제곱미터")
        add(.temperature, "°F", "°f", "° f", "℉", "fahrenheit", "degrees fahrenheit", "degrees f", "도 화씨")
        add(.temperature, "°C", "°c", "° c", "℃", "celsius", "degrees celsius", "degrees c", "도 섭씨")
        add(.speed, "mph", "mph", "miles per hour", "mile per hour", "miles an hour", "마일 매시")
        add(.speed, "km/h", "km/h", "kph", "kmh", "kilometers per hour", "kilometres per hour", "킬로미터 매시")
        add(.speed, "m/s", "m/s", "meters per second", "미터 매초")
        add(.speed, "kn", "knot", "knots", "노트")
        add(.pressure, "psi", "psi")
        add(.pressure, "kPa", "kpa", "킬로파스칼")
        add(.pressure, "bar", "bar")
        add(.pressure, "atm", "atm", "기압")
        for (code, names) in currencies {
            for name in names { result[name] = Target(category: nil, code: code) }
        }
        return result
    }()

    private static func alternatives(_ names: [String]) -> String {
        names.sorted { $0.count > $1.count }.map { NSRegularExpression.escapedPattern(for: $0) }.joined(separator: "|")
    }
    private static let start = #"(?<![0-9a-z.,/])"#
    private static let number = "(" + ConversionNumber.pattern + ")"
    private static let end = #"(?![a-z0-9²³/])"#
    private static let magnitude = #"(?:\s*(thousand|million|billion|천만|백만|십만|천|만|억))?"#
    private static let scales: [String: Decimal] = [
        "thousand": 1000, "million": 1_000_000, "billion": 1_000_000_000, "천": 1000,
        "만": 10000, "십만": 100000, "백만": 1_000_000, "천만": 10_000_000, "억": 100_000_000
    ]
    private static let prefixed = try! NSRegularExpression(pattern: start + "(" + alternatives(
        ["$", "us$", "c$", "a$", "hk$", "€", "£", "₩", "¥", "₹", "미화"]
        + currencies.keys.filter { $0 != "TRY" }.map { $0.lowercased() }
    ) + #")\s*"# + number + magnitude + #"(?![0-9])"#)
    private static let height = try! NSRegularExpression(pattern:
        start + #"([0-9]{1,4})[\s-]*(feet|foot|ft\.?|피트|풋|')[\s-]*([0-9]{1,2}(?:\.[0-9]+)?)(?:[\s-]*(?:inches|inch|in|인치|")|(?=\s*(?:tall\b|[.,!?]|$)))"# + end)
    private static let climate = try! NSRegularExpression(pattern: #"(화씨|섭씨)\s*"# + number + #"\s*도?"#)
    private static let road = try! NSRegularExpression(pattern:
        #"시속\s*"# + number + #"\s*(마일|킬로미터|키로미터|킬로|키로|km|mi)"# + end)
    private static let suffix = try! NSRegularExpression(pattern:
        start + number + magnitude + #"[\s-]*("# + alternatives(Array(labels.keys)) + ")" + end
        + #"(?<!원(?=인|칙|래|산|하|룸|료|서|조|가량의|문|소|장|동|리|고|어))(?<!평(?=생|균|가|화))"#)

    static func read(_ source: String) -> [CaptionQuantity] {
        guard !source.isEmpty else { return [] }
        let text = SpokenNumbers.normalize(String(source.prefix(2000)))
            .replacingOccurrences(of: #"\s+"#, with: " ", options: .regularExpression)
        let full = NSRange(text.startIndex..., in: text)
        var results = [(NSRange, CaptionQuantity)]()
        func collect(_ pattern: NSRegularExpression, _ make: ([String]) -> CaptionQuantity?) {
            for match in pattern.matches(in: text, range: full) {
                guard !results.contains(where: { NSIntersectionRange($0.0, match.range).length > 0 }) else { continue }
                let fields = (0..<match.numberOfRanges).map {
                    Range(match.range(at: $0), in: text).map { String(text[$0]) } ?? ""
                }
                if let item = make(fields) { results.append((match.range, item)) }
            }
        }

        collect(height) { parts in
            guard let feet = ConversionNumber.parse(parts[1]), let inches = ConversionNumber.parse(parts[3]),
                  inches < 12 else { return nil }
            return CaptionQuantity(amount: feet + inches / 12, group: .length, unit: "ft", heightInches: inches)
        }
        collect(climate) { parts in
            guard let n = ConversionNumber.parse(parts[2]) else { return nil }
            return CaptionQuantity(amount: n, group: .temperature, unit: parts[1] == "화씨" ? "°F" : "°C")
        }
        collect(road) { parts in
            guard let n = ConversionNumber.parse(parts[1]) else { return nil }
            return CaptionQuantity(amount: n, group: .speed, unit: ["마일", "mi"].contains(parts[2]) ? "mph" : "km/h")
        }
        collect(prefixed) { parts in
            guard let n = ConversionNumber.parse(parts[2]), let unit = labels[parts[1]] else { return nil }
            return CaptionQuantity(amount: n * (scales[parts[3]] ?? 1), group: nil, unit: unit.code)
        }
        collect(suffix) { parts in
            guard let n = ConversionNumber.parse(parts[1]), let unit = labels[parts[3]] else { return nil }
            return CaptionQuantity(amount: n * (scales[parts[2]] ?? 1), group: unit.category, unit: unit.code)
        }
        var seen = Set<CaptionQuantity>()
        return Array(results.sorted { $0.0.location < $1.0.location }.map(\.1).filter { seen.insert($0).inserted }.prefix(6))
    }
}

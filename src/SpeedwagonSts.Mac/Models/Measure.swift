import Foundation

/// A unit's value in the base system is (value + offset) * factor.
struct Measure: Identifiable {
    let id, ko, en: String
    let factor, offset: Decimal
    init(_ symbol: String, _ ko: String, _ en: String, _ factor: Decimal, offset: Decimal = 0) {
        id = symbol
        self.ko = ko
        self.en = en
        self.factor = factor
        self.offset = offset
    }

    func title(korean: Bool) -> String {
        let name = korean ? ko : en
        return name == id ? id : "\(id) · \(name)"
    }
}

enum DimensionGroup: CaseIterable, Identifiable {
    case length, mass, area, volume, temperature, speed, pressure, time
    var id: Self { self }

    func title(korean: Bool) -> String {
        switch self {
        case .length: korean ? "길이" : "Length"
        case .mass: korean ? "무게" : "Weight"
        case .area: korean ? "면적" : "Area"
        case .volume: korean ? "부피" : "Volume"
        case .temperature: korean ? "온도" : "Temperature"
        case .speed: korean ? "속도" : "Speed"
        case .pressure: korean ? "압력" : "Pressure"
        case .time: korean ? "시간" : "Time"
        }
    }

    var units: [Measure] {
        // Derive related US units from exact definitions, including the liquid
        // gallon (231 cubic inches). UK gallons are deliberately distinct.
        let inch = Decimal(254) / 10_000
        let foot = 12 * inch
        let mile = 5280 * foot
        let pound = Decimal(45_359_237) / 100_000_000
        let gallon = 231 * inch * inch * inch * 1000
        switch self {
        case .length:
            return [Measure("mi", "마일", "Mile", mile), Measure("km", "킬로미터", "Kilometer", 1000),
                    Measure("m", "미터", "Meter", 1), Measure("cm", "센티미터", "Centimeter", 1 / 100),
                    Measure("mm", "밀리미터", "Millimeter", 1 / 1000), Measure("in", "인치", "Inch", inch),
                    Measure("ft", "피트", "Foot", foot), Measure("yd", "야드", "Yard", foot * 3),
                    Measure("nmi", "해리", "Nautical mile", 1852)]
        case .mass:
            return [Measure("lb", "파운드", "Pound", pound), Measure("kg", "킬로그램", "Kilogram", 1),
                    Measure("g", "그램", "Gram", 1 / 1000), Measure("mg", "밀리그램", "Milligram", 1 / 1_000_000),
                    Measure("t", "미터톤", "Metric ton", 1000), Measure("oz", "온스", "Ounce", pound / 16),
                    Measure("st", "스톤", "Stone", pound * 14), Measure("US ton", "미국 톤", "Short ton", pound * 2000)]
        case .area:
            return [Measure("m²", "제곱미터", "Square meter", 1), Measure("평", "평", "Pyeong", 400 / 121),
                    Measure("ft²", "제곱피트", "Square foot", foot * foot), Measure("ha", "헥타르", "Hectare", 10000),
                    Measure("ac", "에이커", "Acre", 43560 * foot * foot), Measure("km²", "제곱킬로미터", "Square km", 1_000_000),
                    Measure("cm²", "제곱센티미터", "Square cm", 1 / 10_000), Measure("mi²", "제곱마일", "Square mile", mile * mile),
                    Measure("yd²", "제곱야드", "Square yard", 9 * foot * foot)]
        case .volume:
            return [Measure("US gal", "미국 갤런", "US liquid gallon", gallon), Measure("L", "리터", "Liter", 1),
                    Measure("mL", "밀리리터", "Milliliter", 1 / 1000), Measure("m³", "세제곱미터", "Cubic meter", 1000),
                    Measure("US fl oz", "미국 액량 온스", "US fluid ounce", gallon / 128),
                    Measure("US cup", "미국 계량컵", "US customary cup", gallon / 16),
                    Measure("US tbsp", "미국 큰술", "US tablespoon", gallon / 256),
                    Measure("US tsp", "미국 작은술", "US teaspoon", gallon / 768),
                    Measure("US pt", "미국 파인트", "US liquid pint", gallon / 8),
                    Measure("US qt", "미국 쿼트", "US liquid quart", gallon / 4),
                    Measure("UK gal", "영국 갤런", "Imperial gallon", 454609 / 100000)]
        case .temperature:
            return [Measure("°F", "화씨", "Fahrenheit", 5 / 9, offset: 45967 / 100),
                    Measure("°C", "섭씨", "Celsius", 1, offset: 27315 / 100), Measure("K", "켈빈", "Kelvin", 1)]
        case .speed:
            return [Measure("mph", "시속 마일", "Miles per hour", mile / 3600),
                    Measure("km/h", "시속 킬로미터", "Kilometers per hour", 1 / 3.6),
                    Measure("m/s", "초속 미터", "Meters per second", 1),
                    Measure("ft/s", "초속 피트", "Feet per second", foot),
                    Measure("kn", "노트", "Knot", 1852 / 3600)]
        case .pressure:
            let psi = pound * (Decimal(980665) / 100000) / (inch * inch)
            return [Measure("psi", "제곱인치당 파운드", "Pounds per in²", psi), Measure("kPa", "킬로파스칼", "Kilopascal", 1000),
                    Measure("Pa", "파스칼", "Pascal", 1), Measure("bar", "바", "Bar", 100000),
                    Measure("atm", "표준 기압", "Atmosphere", 101325), Measure("Torr", "토르", "Torr", 101325 / 760)]
        case .time:
            return [Measure("h", "시간", "Hour", 3600), Measure("min", "분", "Minute", 60),
                    Measure("s", "초", "Second", 1), Measure("ms", "밀리초", "Millisecond", 1 / 1000),
                    Measure("d", "일", "Day", 86400), Measure("wk", "주", "Week", 604800)]
        }
    }

    func convert(_ value: Decimal, from source: String, to target: String) -> Decimal? {
        let choices = units
        guard let a = choices.first(where: { $0.id == source }),
              let b = choices.first(where: { $0.id == target }) else { return nil }
        let base = (value + a.offset) * a.factor
        guard !base.isNaN, self != .temperature || base >= 0 else { return nil }
        if source == target { return value }
        let result = base / b.factor - b.offset
        guard !result.isNaN else { return nil }
        // Cancel sub-precision remnants of repeating temperature ratios at freezing.
        return self == .temperature && abs(result) < 1 / Decimal(1_000_000_000_000) ? 0 : result
    }
}

struct CaptionQuantity: Hashable {
    let amount: Decimal
    let group: DimensionGroup?   // nil for an ISO currency
    let unit: String
    var heightInches: Decimal?

    var label: String {
        if let inches = heightInches {
            let feet = (amount - inches / 12)
            return "\(ConversionNumber.format(feet, digits: 0)) ft \(ConversionNumber.format(inches)) in"
        }
        return "\(ConversionNumber.format(amount)) \(unit)"
    }

    var target: String {
        switch group {
        case nil: return unit == "KRW" ? "USD" : "KRW"
        case .length:
            switch unit {
            case "mi", "nmi": return "km"
            case "km": return "mi"
            case "m": return "ft"
            case "cm", "mm": return "in"
            case "in": return "cm"
            default: return "m"
            }
        case .mass: return ["g": "oz", "oz": "g", "kg": "lb", "mg": "g", "t": "US ton"][unit] ?? "kg"
        case .area: return unit == "m²" ? "평" : (unit == "mi²" ? "km²" : "m²")
        case .volume: return ["US fl oz": "mL", "US cup": "mL", "US tbsp": "mL", "US tsp": "mL",
                              "mL": "US fl oz", "L": "US gal"][unit] ?? "L"
        case .temperature: return unit == "°C" ? "°F" : "°C"
        case .speed: return unit == "km/h" ? "mph" : "km/h"
        case .pressure: return unit == "kPa" ? "psi" : "kPa"
        case .time: return unit == "h" ? "min" : "h"
        }
    }
}

enum ConversionNumber {
    static let locale = Locale(identifier: "en_US_POSIX")
    static let pattern = #"[+-]?(?:(?:[0-9]{1,3}(?:,[0-9]{3})+|[0-9]+)(?:\.[0-9]*)?|\.[0-9]+)"#

    static func parse(_ raw: String) -> Decimal? {
        let text = raw.trimmingCharacters(in: .whitespacesAndNewlines).replacingOccurrences(of: "−", with: "-")
        guard text.count <= 40, text.range(of: "^" + pattern + "$", options: .regularExpression) != nil,
              text.filter(\.isNumber).count <= 24 else { return nil }
        return Decimal(string: text.replacingOccurrences(of: ",", with: ""), locale: locale)
    }

    static func format(_ number: Decimal, digits: Int = 6) -> String {
        let formatter = NumberFormatter()
        formatter.locale = Locale(identifier: "en_US")
        formatter.numberStyle = .decimal
        formatter.usesGroupingSeparator = true
        formatter.maximumFractionDigits = digits
        formatter.roundingMode = .halfUp
        formatter.minimumFractionDigits = 0
        let value = NSDecimalNumber(decimal: number)
        if abs(number) > 0, abs(number) < Decimal(sign: .plus, exponent: -digits, significand: 1) {
            formatter.numberStyle = .scientific
            formatter.maximumFractionDigits = 5
        }
        return formatter.string(from: value) ?? value.stringValue
    }
}

import Foundation

@MainActor enum ConverterChecks {
    static func check() async throws {
        func validate(_ condition: Bool, _ detail: String) {
            guard condition else { print("FAIL · conversion · \(detail)"); exit(1) }
        }
        func pair(_ group: DimensionGroup, _ value: Decimal, _ from: String, _ to: String, _ result: Decimal) {
            let converted = group.convert(value, from: from, to: to)
            let back = group.convert(result, from: to, to: from)
            validate(converted.map { abs($0 - result) < 1 / Decimal(1000000) } == true, from + " → " + to)
            validate(back.map { abs($0 - value) < 1 / Decimal(1000000) } == true, to + " → " + from)
        }
        pair(.length, 6, "ft", "m", 1.8288)
        pair(.mass, 10, "lb", "kg", 4.5359237)
        pair(.area, 121, "평", "m²", 400)
        pair(.volume, 1, "US gal", "L", 3.785411784)
        pair(.volume, 1, "UK gal", "L", 4.54609)
        pair(.speed, 60, "mph", "km/h", 96.56064)
        pair(.temperature, -40, "°F", "°C", -40)
        pair(.temperature, 32, "°F", "°C", 0)
        pair(.pressure, 1, "atm", "kPa", 101.325)
        pair(.time, 2, "h", "min", 120)
        validate(DimensionGroup.temperature.convert(-1, from: "K", to: "°C") == nil, "negative kelvins")
        validate(DimensionGroup.length.convert(1, from: "m", to: "kg") == nil, "incompatible units")
        for raw in ["", "x", "1,23", "1.2.3", "1e9", "inf", "2 ft", String(repeating: "9", count: 25)] {
            validate(ConversionNumber.parse(raw) == nil, raw)
        }
        let xml = """
        <Envelope><Cube><Cube time="2025-06-13">
        <Cube currency="USD" rate="1.2"/><Cube currency="KRW" rate="1680"/>
        <Cube currency="JPY" rate="156"/></Cube></Cube></Envelope>
        """
        let book = RateBook(file: nil)
        let desk = Converter(book: book)
        let usd = CaptionQuantity(amount: 50, group: nil, unit: "USD")
        await book.refresh { throw URLError(.notConnectedToInternet) }
        validate(book.failed && !book.cached && desk.quote == nil, "no invented rate offline")
        validate(desk.sharedValues([usd]).isEmpty, "unavailable rate shared")
        await book.refresh { Data(xml.utf8) }
        validate(book.table?.day == "2025-06-13" && !book.failed && desk.quote == 1400, "reference rate")
        validate(book.table?.quote(from: "USD", to: "JPY") == 130, "cross rate")
        for bad in [xml.replacingOccurrences(of: "JPY", with: "USD"), xml.replacingOccurrences(of: "1680", with: "-1"),
                    xml.replacingOccurrences(of: "2025", with: "2999"), xml.replacingOccurrences(of: "2025", with: "2024"),
                    "<!DOCTYPE bad>" + xml, "<Cube>"] {
            await book.refresh(force: true) { Data(bad.utf8) }
            validate(book.failed && book.cached && desk.quote == 1400, "preserve valid table")
        }
        desk.manual = true
        desk.rateText = "1350"
        validate(desk.result == 135000 && desk.caption(usd, korean: true)?.contains("70,000") == true, "manual isolation")
        let shared = desk.sharedValues([usd])
        validate(shared.count == 1 && shared[0].contains("70,000") && shared[0].hasSuffix("ECB 2025-06-13"), "dated shared ECB quote")
        desk.inspect(usd)
        validate(!desk.manual && desk.open && desk.result == 70000, "inspect dollars")
        desk.swapUnits()
        validate(desk.draft.source == "KRW" && desk.draft.target == "USD", "swap")

        let feet = CaptionQuantity(amount: 6, group: .length, unit: "ft")
        for phrase in ["six feet", "a six-foot wall", "6 ft", "여섯 피트", "6피트", "six feet and six feet"] {
            validate(CaptionConversion.read(phrase) == [feet], phrase)
        }
        validate(desk.sharedValues([feet]).first?.contains("1.829 m") == true, "web conversion")
        desk.automatic = false
        validate(desk.sharedValues([feet, usd]).isEmpty, "disabled web conversion")
        desk.automatic = true
        desk.inspect(feet)
        validate(!desk.currency && desk.output == "1.8288", "inspect spoken feet")
        for phrase in ["five feet ten inches", "I’m 5′10″.", "오 피트 십 인치"] {
            let height = CaptionConversion.read(phrase)
            validate(height.count == 1 && desk.caption(height[0], korean: true)?.contains("1.778 m") == true, phrase)
        }
        for phrase in ["몇피트", "At 5 in the morning", "3:50 in the afternoon", "전에 이 원인을 안다고 하셨잖아요",
                       "She might try 4 ways tomorrow", "한국에 2명, 2026-12-23이에요."] {
            validate(CaptionConversion.read(phrase).isEmpty, phrase)
        }
        validate(CaptionConversion.read("six feet tall, fifty dollars, ten pounds").map(\.unit) == ["ft","USD","lb"], "mixed")
        validate(CaptionConversion.read("화씨 칠십이 도, 시속 60마일, 20평에 2천만 원").map(\.amount) == [72,60,20,20000000], "Korean")
        print("PASS · eight unit families, Korean and English quantities, ECB dates, cross rates, invalid and offline data")
    }
}

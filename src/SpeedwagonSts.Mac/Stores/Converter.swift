import Foundation
import Observation

struct ConversionDraft {
    var amount, source, target: String
}

@MainActor @Observable final class Converter {
    let book: RateBook
    var open = false
    var automatic = true
    var currency = true
    var group: DimensionGroup = .length
    var manual = false
    var rateText = ""
    private var money = ConversionDraft(amount: "100", source: "USD", target: "KRW")
    private var measures = [DimensionGroup: ConversionDraft]()

    init(book: RateBook? = nil) { self.book = book ?? RateBook() }

    var draft: ConversionDraft {
        get {
            if currency { return money }
            if let saved = measures[group] { return saved }
            if group == .length { return ConversionDraft(amount: "6", source: "ft", target: "m") }
            let choices = group.units
            return ConversionDraft(amount: "1", source: choices[0].id, target: choices[1].id)
        }
        set {
            if currency {
                if newValue.source != money.source || newValue.target != money.target { rateText = "" }
                money = newValue
            } else { measures[group] = newValue }
        }
    }

    var codes: [String] {
        let common = ["USD", "KRW", "JPY", "EUR", "CNY", "GBP", "CAD", "AUD", "HKD", "SGD", "THB"]
        let quoted = book.table.map { Array($0.rates.keys) } ??
            ["BRL","CHF","CZK","DKK","HUF","IDR","ILS","INR","ISK","MXN","MYR","NOK","NZD","PHP","PLN","RON","SEK","TRY","ZAR"]
        let extras = Set(quoted + [money.source, money.target]).subtracting(common)
        return common + extras.sorted()
    }

    func choose(_ symbol: String, source: Bool) {
        var pair = draft
        if source {
            if symbol == pair.target { return swapUnits() }
            pair.source = symbol
        } else {
            if symbol == pair.source { return swapUnits() }
            pair.target = symbol
        }
        draft = pair
    }

    func swapUnits() {
        let old = draft
        let custom = currency && manual ? quote : nil
        draft = ConversionDraft(amount: old.amount, source: old.target, target: old.source)
        if let custom { rateText = ConversionNumber.format(1 / custom, digits: 14) }
    }

    var quote: Decimal? {
        if manual {
            guard let rate = ConversionNumber.parse(rateText), rate > 0 else { return nil }
            return rate
        }
        return book.table?.quote(from: money.source, to: money.target)
    }

    var result: Decimal? {
        guard let value = ConversionNumber.parse(draft.amount) else { return nil }
        if currency { return quote.map { value * $0 } }
        return group.convert(value, from: draft.source, to: draft.target)
    }

    var output: String? {
        guard let result, !result.isNaN else { return nil }
        return ConversionNumber.format(result, digits: currency ? 2 : 8)
    }

    /// Caption hints use the dated ECB feed only. An ad-hoc quote in the drawer
    /// must not silently change values shown under someone else's speech.
    func caption(_ item: CaptionQuantity, korean: Bool) -> String? {
        let value: Decimal
        if let dimension = item.group {
            guard let number = dimension.convert(item.amount, from: item.unit, to: item.target) else { return nil }
            value = number
        } else if let rate = book.table?.quote(from: item.unit, to: item.target) {
            value = item.amount * rate
        } else {
            return item.label + " · " + (book.updating ? (korean ? "환율 조회 중" : "Loading rate") :
                (korean ? "환율 확인" : "Check rate"))
        }
        let number = ConversionNumber.format(value, digits: item.group == nil ? 2 : 3)
        return "\(item.label) ≈ \(number) \(item.target)"
    }

    /// Only share calculated values attached to an opted-in caption. Never
    /// export the user's draft amount or custom exchange rate to a room.
    func sharedValues(_ items: [CaptionQuantity]) -> [String] {
        guard automatic else { return [] }
        return items.prefix(6).compactMap { item in
            guard let label = caption(item, korean: false) else { return nil }
            if item.group != nil { return label }
            guard let table = book.table, table.quote(from: item.unit, to: item.target) != nil else { return nil }
            return label + " · ECB " + table.day
        }
    }

    func inspect(_ item: CaptionQuantity) {
        currency = item.group == nil
        if let group = item.group { self.group = group }
        else { manual = false }
        draft = ConversionDraft(amount: ConversionNumber.format(item.amount, digits: 12),
                                source: item.unit, target: item.target)
        open = true
    }
}

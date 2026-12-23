import Foundation
import Observation

/// The ECB's daily reference file quotes currency units for EUR 1. No amount,
/// selected pair, conversation, or account is sent with this fixed request.
struct ExchangeTable: Equatable {
    static let source = URL(string: "https://www.ecb.europa.eu/stats/policy_and_exchange_rates/euro_reference_exchange_rates/html/index.en.html")!
    static let daily = URL(string: "https://www.ecb.europa.eu/stats/eurofxref/eurofxref-daily.xml")!
    let day: String
    let published: Date
    let rates: [String: Decimal]

    func quote(from: String, to: String) -> Decimal? {
        guard let a = rates[from], let b = rates[to], a > 0, b > 0 else { return nil }
        return b / a
    }

    // Reject partial, malformed, duplicate and nonpositive quotes before storing them.
    static func parse(_ data: Data, now: Date = Date()) throws -> ExchangeTable {
        guard data.count <= 65536, let xml = String(data: data, encoding: .utf8),
              !xml.localizedCaseInsensitiveContains("<!DOCTYPE") else { throw URLError(.cannotParseResponse) }
        let reader = DailyReader()
        let parser = XMLParser(data: data)
        parser.shouldResolveExternalEntities = false
        parser.delegate = reader
        let format = DateFormatter()
        format.locale = Locale(identifier: "en_US_POSIX")
        format.timeZone = TimeZone(secondsFromGMT: 0)
        format.dateFormat = "yyyy-MM-dd"
        format.isLenient = false
        guard parser.parse(), !reader.invalid, let day = reader.day,
              let date = format.date(from: day), format.string(from: date) == day, date <= now,
              reader.rates["USD"] != nil, reader.rates["KRW"] != nil, reader.rates["JPY"] != nil else {
            throw URLError(.cannotParseResponse)
        }
        return ExchangeTable(day: day, published: date, rates: reader.rates)
    }

    static func download() async throws -> Data {
        let config = URLSessionConfiguration.ephemeral
        config.timeoutIntervalForRequest = 9
        config.timeoutIntervalForResource = 14
        config.httpCookieStorage = nil
        config.urlCredentialStorage = nil
        config.urlCache = nil
        let session = URLSession(configuration: config)
        defer { session.finishTasksAndInvalidate() }
        let (data, response) = try await session.data(from: daily)
        guard let response = response as? HTTPURLResponse, response.statusCode == 200,
              response.url?.scheme == "https", response.url?.host == daily.host else { throw URLError(.badServerResponse) }
        return data
    }
}

private final class DailyReader: NSObject, XMLParserDelegate {
    private(set) var rates: [String: Decimal] = ["EUR": 1]
    private(set) var day: String?
    private(set) var invalid = false
    private var depth = 0
    private var dateDepth: Int?

    func parser(_ parser: XMLParser, didStartElement name: String, namespaceURI: String?,
                qualifiedName: String?, attributes: [String: String]) {
        depth += 1
        guard name == "Cube" else { return }
        if let value = attributes["time"] {
            guard day == nil else { invalid = true; return }
            day = value
            dateDepth = depth
        } else if !attributes.isEmpty {
            guard dateDepth == depth - 1, let code = attributes["currency"], let raw = attributes["rate"],
                  code.utf8.count == 3, code.utf8.allSatisfy({ (65...90).contains($0) }), rates[code] == nil,
                  raw.range(of: #"^[0-9]{1,10}(\.[0-9]{1,12})?$"#, options: .regularExpression) != nil,
                  let value = Decimal(string: raw, locale: Locale(identifier: "en_US_POSIX")), value > 0 else {
                invalid = true
                return
            }
            rates[code] = value
        }
    }

    func parser(_ parser: XMLParser, didEndElement name: String, namespaceURI: String?, qualifiedName: String?) {
        if dateDepth == depth { dateDepth = nil }
        depth -= 1
    }
}

@Observable @MainActor final class RateBook {
    private(set) var table: ExchangeTable?
    private(set) var updating = false
    private(set) var failed = false
    private(set) var cached = false
    private let file: URL?
    private var checked: Date?

    init(file: URL? = URL.cachesDirectory.appendingPathComponent("io.github.vibepackr.speedwagon-sts/ecb-daily.xml")) {
        self.file = file
        if let file, let data = try? Data(contentsOf: file), let saved = try? ExchangeTable.parse(data) {
            table = saved
            cached = true
        }
    }

    func request() {
        // A visible caption can go offscreen while a shared fetch is in flight.
        // Keep the single request alive for the other captions and the drawer.
        guard !updating, !failed else { return }
        Task { await refresh() }
    }

    func refresh(force: Bool = false, download: () async throws -> Data = ExchangeTable.download) async {
        guard !updating, force || checked.map({ Date().timeIntervalSince($0) >= 3600 }) ?? true else { return }
        updating = true
        defer { updating = false }
        do {
            let data = try await download()
            try Task.checkCancellation()
            let next = try ExchangeTable.parse(data)
            if let table, table.day > next.day { throw URLError(.cannotParseResponse) }
            table = next
            cached = false
            failed = false
            checked = Date()
            if let file {
                try? FileManager.default.createDirectory(at: file.deletingLastPathComponent(), withIntermediateDirectories: true)
                try? data.write(to: file, options: .atomic)
            }
        } catch {
            if !Task.isCancelled { failed = true; cached = table != nil; checked = nil }
        }
    }
}

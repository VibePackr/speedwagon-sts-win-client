import AppKit
import UniformTypeIdentifiers

enum Transcript {
    static func csv(_ rows: [Line], korean: Bool) -> Data {
        let header = korean ? "번호,날짜,시각,방향,언어,원문,번역,상태" : "Number,Date,Time,Direction,Language,Original,Translation,Status"
        let date = DateFormatter()
        date.locale = Locale(identifier: "en_US_POSIX")
        date.dateFormat = "yyyy-MM-dd,HH:mm:ss"
        func escape(_ s: String) -> String {
            let start = s.trimmingCharacters(in: .whitespacesAndNewlines).first
            let prefix = start.map { "=+-@".contains($0) } == true ? "'" : ""
            return "\"" + prefix + s.replacingOccurrences(of: "\"", with: "\"\"") + "\""
        }
        var file = "\u{feff}" + header + "\r\n"
        for (i, row) in rows.enumerated() {
            file += "\(i + 1),\(date.string(from: row.time)),"
            let status = [row.summary, row.warning].filter { !$0.isEmpty }.joined(separator: " · ")
            file += [row.name, row.language, row.source, row.text, status].map(escape).joined(separator: ",") + "\r\n"
        }
        return Data(file.utf8)
    }

    @MainActor static func save(_ rows: [Line], korean: Bool) {
        let panel = NSSavePanel()
        panel.allowedContentTypes = [.commaSeparatedText]
        panel.nameFieldStringValue = "Speedwagon STS.csv"
        panel.begin { response in
            guard response == .OK, let url = panel.url else { return }
            do { try csv(rows, korean: korean).write(to: url, options: .atomic) }
            catch { NSApp.presentError(error) }
        }
    }
}

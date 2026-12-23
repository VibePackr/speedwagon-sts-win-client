import AppKit
import CoreText
import UniformTypeIdentifiers

struct ReportDocument {
    let input: ReportInput
    let draft: ReportDraft
    let korean: Bool

    var period: String {
        let formatter = DateIntervalFormatter()
        formatter.locale = Locale(identifier: korean ? "ko_KR" : "en_US")
        formatter.dateStyle = .medium
        formatter.timeStyle = .short
        return formatter.string(from: input.start, to: input.end)
    }

    var title: String { draft.title.isEmpty ? (korean ? "대화 보고서" : "Conversation report") : draft.title }
    var sections: [(String, String)] {
        zip(ReportDraft.headings(korean), draft.paragraphs).filter { !$1.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty }
    }

    var plainText: String {
        ([title, period] + sections.map { $0.0 + "\n" + $0.1 }).joined(separator: "\n\n")
    }

    @MainActor func save() {
        let panel = NSSavePanel()
        panel.allowedContentTypes = [.pdf]
        let stamp = DateFormatter()
        stamp.dateFormat = "yyyy-MM-dd_HHmm"
        panel.nameFieldStringValue = "Speedwagon_\(stamp.string(from: input.start)).pdf"
        panel.begin { result in
            guard result == .OK, let path = panel.url else { return }
            do { try pdf().write(to: path, options: .atomic) }
            catch { NSApp.presentError(error) }
        }
    }

    func pdf() throws -> Data {
        let data = NSMutableData()
        var page = CGRect(x: 0, y: 0, width: 595, height: 842)
        guard let consumer = CGDataConsumer(data: data),
              let context = CGContext(consumer: consumer, mediaBox: &page, nil) else { throw CocoaError(.fileWriteUnknown) }
        let ink = NSColor(srgbRed: 0.07, green: 0.18, blue: 0.21, alpha: 1)
        let teal = NSColor(srgbRed: 0, green: 0.40, blue: 0.37, alpha: 1)
        let muted = NSColor(srgbRed: 0.34, green: 0.39, blue: 0.44, alpha: 1)
        func styled(_ text: String, _ size: CGFloat, _ color: NSColor, bold: Bool = false, gap: CGFloat = 0) -> NSAttributedString {
            let p = NSMutableParagraphStyle()
            p.lineSpacing = 4
            p.paragraphSpacingBefore = gap
            return NSAttributedString(string: text, attributes: [.font: NSFont.systemFont(ofSize: size, weight: bold ? .bold : .regular),
                                                                 .foregroundColor: color, .paragraphStyle: p])
        }
        let content = NSMutableAttributedString()
        content.append(styled(title + "\n", 23, ink, bold: true))
        content.append(styled(period + "\n", 10.5, muted, gap: 5))
        for (name, text) in sections {
            content.append(styled(name + "\n", 13, teal, bold: true, gap: 18))
            content.append(styled(text + "\n", 11.5, ink, gap: 4))
        }
        let framesetter = CTFramesetterCreateWithAttributedString(content)
        let area = CGPath(rect: CGRect(x: 48, y: 68, width: 499, height: 686), transform: nil)
        var offset = 0, number = 1
        while offset < content.length {
            context.beginPDFPage(nil)
            context.textMatrix = .identity
            context.setFillColor(teal.cgColor)
            context.fill(CGRect(x: 48, y: 777, width: 499, height: 1.5))
            context.textPosition = CGPoint(x: 48, y: 791)
            CTLineDraw(CTLineCreateWithAttributedString(styled(korean ? "SPEEDWAGON  /  대화 보고서" : "SPEEDWAGON  /  CONVERSATION REPORT", 10, teal, bold: true)), context)
            context.textPosition = CGPoint(x: 48, y: 36)
            CTLineDraw(CTLineCreateWithAttributedString(styled("Speedwagon STS     /     \(number)", 9, muted)), context)
            let frame = CTFramesetterCreateFrame(framesetter, CFRange(location: offset, length: 0), area, nil)
            CTFrameDraw(frame, context)
            context.endPDFPage()
            let length = CTFrameGetVisibleStringRange(frame).length
            guard length > 0 else { throw CocoaError(.fileWriteUnknown) }
            offset += length
            number += 1
        }
        context.closePDF()
        return data as Data
    }
}

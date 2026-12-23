import SwiftUI
import Combine

public typealias SendFrame = @convention(c) (UnsafeRawPointer, Int32) -> Void

struct Participant: Decodable, Identifiable, Equatable {
    let id, name, pixels: String
    var image: CGImage? {
        guard let data = Data(base64Encoded: pixels), data.count == 64 * 64 * 4,
              let provider = CGDataProvider(data: data as CFData) else { return nil }
        return CGImage(width: 64, height: 64, bitsPerComponent: 8, bitsPerPixel: 32, bytesPerRow: 256,
                       space: CGColorSpaceCreateDeviceRGB(),
                       bitmapInfo: CGBitmapInfo(rawValue: CGImageAlphaInfo.noneSkipLast.rawValue),
                       provider: provider, decode: nil, shouldInterpolate: true, intent: .defaultIntent)
    }
}

@MainActor @Observable final class BoardLinks {
    static let colors: [Color] = [Color(red: 0.07, green: 0.19, blue: 0.21),
                                   Color(red: 0, green: 0.42, blue: 0.38), .blue, .red, .orange]
    private let transfer: SendFrame
    let incoming = PassthroughSubject<BoardStroke, Never>()
    var addresses = [String]()
    var room: String?
    var viewURL = ""
    var drawURL = ""
    private(set) var audienceRevision = 0
    var peers = 0 { didSet { audienceRevision &+= 1 } }
    var people = [Participant]()
    var speaking = ""
    var listeners = [String]()
    var grant: String?
    var permit: String?
    var latestReply: UUID?
    var failure: String?
    var active: Bool { room != nil }

    init(_ transfer: @escaping SendFrame) { self.transfer = transfer }

    func receive(_ fields: [String: Any]) {
        guard let room, fields["room"] as? String == room else { return }
        let value = fields["data"]
        let data = value as? [String: Any] ?? [:]
        switch fields["type"] as? String {
        case "links":
            viewURL = data["view"] as? String ?? ""
            drawURL = data["draw"] as? String ?? ""
        case "peers": peers = value as? Int ?? 0
        case "listeners": listeners = value as? [String] ?? []
        case "speaking": speaking = value as? String ?? ""
        case "people":
            if let list = value as? [[String: Any]], let bytes = try? JSONSerialization.data(withJSONObject: list),
               let current = try? JSONDecoder().decode([Participant].self, from: bytes) { people = current }
        case "stroke":
            guard let color = data["color"] as? Int, Self.colors.indices.contains(color),
                  let width = data["width"] as? Double, let points = data["points"] as? [[Double]],
                  !points.isEmpty, points.allSatisfy({ $0.count == 2 }) else { return }
            incoming.send(BoardStroke(points: points.map { CGPoint(x: $0[0], y: $0[1]) },
                                      color: Self.colors[color], width: width, eraser: false))
        case "ended":
            reset()
            failure = value as? String
        default: break
        }
    }

    func publish(_ image: CGImage) -> Bool {
        guard active, peers > 0,
              let data = NSBitmapImageRep(cgImage: image).representation(using: .jpeg, properties: [.compressionFactor: 0.74]) else { return false }
        return data.withUnsafeBytes { raw in
            guard let base = raw.baseAddress else { return false }
            transfer(base, Int32(raw.count))
            return true
        }
    }

    func reset() {
        room = nil
        viewURL = ""
        drawURL = ""
        peers = 0
        people.removeAll()
        listeners.removeAll()
        speaking = ""
        grant = nil
        permit = nil
        latestReply = nil
    }
}

extension Client {
    func shareBoard(_ address: String) {
        guard !links.active else { return }
        let room = UUID().uuidString
        links.room = room
        send("share", -1, ["address": address, "room": room])
    }

    func stopSharing() {
        guard links.active else { return }
        links.reset()
        send("unshare")
        finishIfIdle()
    }
}

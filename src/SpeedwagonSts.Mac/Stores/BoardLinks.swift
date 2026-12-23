import SwiftUI
import Combine

public typealias SendFrame = @convention(c) (UnsafeRawPointer, Int32) -> Void

@MainActor @Observable final class BoardLinks {
    static let colors: [Color] = [Color(red: 0.07, green: 0.19, blue: 0.21),
                                   Color(red: 0, green: 0.42, blue: 0.38), .blue, .red, .orange]
    private let transfer: SendFrame
    let incoming = PassthroughSubject<BoardStroke, Never>()
    var addresses = [String]()
    var room: String?
    var viewURL = ""
    var drawURL = ""
    var peers = 0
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

    func publish(_ image: CGImage) {
        guard active, peers > 0,
              let data = NSBitmapImageRep(cgImage: image).representation(using: .jpeg, properties: [.compressionFactor: 0.74]) else { return }
        data.withUnsafeBytes { raw in
            if let base = raw.baseAddress { transfer(base, Int32(raw.count)) }
        }
    }

    func reset() {
        room = nil
        viewURL = ""
        drawURL = ""
        peers = 0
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
    }
}

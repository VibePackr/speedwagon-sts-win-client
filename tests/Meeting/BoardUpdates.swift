import SwiftUI

@MainActor enum BoardUpdates {
    private static var frames = [Data]()

    // Drive the production view without opening a capture device, a network link or a visible window.
    static func check(_ initial: Initial) async throws {
        _ = NSApplication.shared
        let client = Client(initial, frame: { ptr, length in
            MainActor.assumeIsolated { BoardUpdates.frames.append(Data(bytes: ptr, count: Int(length))) }
        }) { _ in }
        let view = NSHostingView(rootView: BoardView(model: client))
        let window = NSWindow(contentRect: NSRect(x: 0, y: 0, width: 960, height: 624),
                              styleMask: .borderless, backing: .buffered, defer: false)
        window.contentView = view
        defer { window.contentView = nil; frames.removeAll() }
        client.links.room = "test"
        client.links.peers = 1
        view.layoutSubtreeIfNeeded()
        for _ in 0..<30 where frames.isEmpty { try await Task.sleep(for: .milliseconds(50)) }
        guard !frames.isEmpty else { print("FAIL · no initial board frame"); exit(1) }
        try await Task.sleep(for: .milliseconds(480))
        guard frames.count == 1 else { print("FAIL · retransmitted stationary board"); exit(1) }
        client.links.peers = 2
        for _ in 0..<20 where frames.count == 1 { try await Task.sleep(for: .milliseconds(50)) }
        guard frames.count == 2, frames.first == frames.last else { print("FAIL · no snapshot for a new viewer"); exit(1) }
        frames.removeAll()
        // Invalidate the view more often than the 150 ms send interval, as live capture does.
        for index in 1...20 {
            let y = CGFloat(index) / 22
            client.links.incoming.send(BoardStroke(points: [CGPoint(x: 0.2, y: y), CGPoint(x: 0.8, y: y)],
                                                   color: .red, width: 8, eraser: false))
            view.layoutSubtreeIfNeeded()
            try await Task.sleep(for: .milliseconds(65))
        }
        let changes = Set(frames).count
        guard changes >= 3 else { print("FAIL · only \(changes) distinct frames during continuous edits"); exit(1) }
        client.links.peers = 0
        let count = frames.count
        try await Task.sleep(for: .milliseconds(350))
        guard frames.count == count else { print("FAIL · sent frames without participants"); exit(1) }
        client.links.peers = 1
        for _ in 0..<30 where frames.count == count { try await Task.sleep(for: .milliseconds(50)) }
        guard frames.count > count else { print("FAIL · no frame after reconnect"); exit(1) }
        client.links.reset()
        print("PASS · \(changes) distinct board frames during continuous edits, stopped and resumed on reconnect")
    }
}

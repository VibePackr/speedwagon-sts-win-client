import AppKit
import QuartzCore

@MainActor enum FairyChecks {
    static func check(_ initial: Initial) async throws {
        _ = NSApplication.shared
        guard let image = NSImage(contentsOfFile: "src/SpeedwagonSts.Mac/Resources/Fairy.png"),
              let art = FairyArtwork(image),
              art.body.width == 384, art.body.height == 384 else {
            print("FAIL · bundled artwork missing or invalid"); exit(1)
        }
        let view = FairyLayerView(art)
        for size in [CGFloat(112), 74] {
            view.frame.size = CGSize(width: size, height: size)
            view.layoutSubtreeIfNeeded()
            precondition(view.body.frame == view.bounds && view.hitTest(.zero) == nil)
        }
        view.update(.idle, motion: true)
        view.animate(visible: true)
        func angle(_ layer: CALayer) -> Double? {
            ((layer.animation(forKey: "wing") as? CAKeyframeAnimation)?.values?[1] as? NSNumber)?.doubleValue
        }
        guard let left = angle(view.left), let right = angle(view.right), left > 0, right == -left,
              view.wink.animation(forKey: "blink") != nil else {
            print("FAIL · wing or wink animation missing"); exit(1)
        }
        for face in [FairyFace.focused, .hearts, .teary] {
            view.update(face, motion: true)
            view.animate(visible: true)
            precondition(view.eyes.contents != nil && view.wink.animation(forKey: "blink") == nil)
        }
        view.animate(visible: false)
        precondition(view.left.animationKeys() == nil && view.right.animationKeys() == nil)
        view.update(.idle, motion: false)
        view.animate(visible: true)
        precondition(view.eyes.contents == nil && view.left.animationKeys() == nil && view.wink.animationKeys() == nil)
        view.detach()

        let client = Client(initial) { _ in }
        client.fairyAction()
        precondition(client.fairyReaction.face == .focused)
        func emit(_ type: String, _ text: String) throws {
            let fields: [String: Any] = ["type": type, "chunk_index": 1, "text": text]
            let packet: [String: Any] = ["kind": "event", "id": 0, "value": fields]
            client.receive(try JSONSerialization.data(withJSONObject: packet))
        }
        try emit("transcript", "안녕하세요")
        try emit("translation", "Hello.")
        precondition(client.fairyReaction.face == .hearts)
        client.lastError = "test"
        client.fairyReaction.show(.focused)
        precondition(client.fairyReaction.face == .teary)
        client.lastError = nil
        client.fairyReaction.show(.hearts)
        try await Task.sleep(for: .milliseconds(1700))
        precondition(client.fairyReaction.face == .idle)
        print("PASS · full and mini fairy, wing motion, wink, reduced motion, translation and error reactions")
    }
}

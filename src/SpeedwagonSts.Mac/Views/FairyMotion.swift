import AppKit
import QuartzCore
import SwiftUI

enum FairyFace: CaseIterable { case idle, focused, hearts, teary }

/// Keep a reaction across a switch between the large and compact windows.
/// A busy stream of caption fragments should not keep resetting the face.
@MainActor @Observable final class FairyReaction {
    private(set) var face: FairyFace = .idle
    @ObservationIgnored private var returnToIdle: Task<Void, Never>?

    func show(_ next: FairyFace) {
        guard next != face, next != .focused || face == .idle else { return }
        returnToIdle?.cancel()
        face = next
        guard next != .idle else { return }
        returnToIdle = Task { [weak self] in
            do { try await Task.sleep(for: .milliseconds(next == .teary ? 2200 : 1500)) }
            catch { return }
            self?.face = .idle
        }
    }
}

/// Draw only once per process. All coordinates below use the supplied
/// 1254 × 1254 artwork, not the window's size or the display's pixel scale.
@MainActor struct FairyArtwork {
    static let bundled = Finish.customFairy == nil ? Finish.fairy.flatMap(FairyArtwork.init) : nil
    let left, right, body, wink, focused, hearts, teary: CGImage

    private static func raster(_ paint: @escaping (inout GraphicsContext) -> Void) -> CGImage? {
        let canvas = Canvas { context, _ in paint(&context) }.frame(width: 1254, height: 1254)
        let renderer = ImageRenderer(content: canvas)
        renderer.scale = 384 / 1254
        return renderer.cgImage
    }

    private static func wing(_ side: CGFloat, inset: CGFloat = 0) -> Path {
        // Keep the hair, arms and hands in front. A small overlap at the
        // shoulder keeps the join opaque at both extremes of a stroke.
        let coordinates: [(CGFloat, CGFloat)] = [(5,260),(285,260),(313,443),(414,524),
                                                 (357,737),(256,784),(5,810)]
        return Path { path in
            for (index, point) in coordinates.enumerated() {
                let x = point.0 - inset
                let p = CGPoint(x: side < 0 ? x : 1254 - x, y: point.1)
                if index == 0 { path.move(to: p) } else { path.addLine(to: p) }
            }
            path.closeSubpath()
        }
    }

    init?(_ source: NSImage) {
        let sprite = Image(nsImage: source).interpolation(.high)
        let frame = CGRect(x: 0, y: 0, width: 1254, height: 1254)
        func layer(_ path: Path) -> CGImage? {
            Self.raster { context in
                context.clip(to: path, style: FillStyle(eoFill: true))
                context.draw(sprite, in: frame)
            }
        }
        var fixed = Path(frame)
        fixed.addPath(Self.wing(-1, inset: 19))
        fixed.addPath(Self.wing(1, inset: 19))
        guard let l = layer(Self.wing(-1)), let r = layer(Self.wing(1)), let torso = layer(fixed),
              let wink = Self.raster({ Self.closedEye(&$0, left: false, smile: false) }),
              let focused = Self.raster({ c in
                  Self.closedEye(&c, left: true, smile: true)
                  Self.closedEye(&c, left: false, smile: true)
              }),
              let hearts = Self.raster({ Self.emotion(&$0, hearts: true) }),
              let teary = Self.raster({ Self.emotion(&$0, hearts: false) }) else { return nil }
        self.left = l
        self.right = r
        self.body = torso
        self.wink = wink
        self.focused = focused
        self.hearts = hearts
        self.teary = teary
    }

    private static func closedEye(_ c: inout GraphicsContext, left: Bool, smile: Bool) {
        func p(_ x: CGFloat, _ y: CGFloat) -> CGPoint {
            CGPoint(x: left ? 1254 - x : x, y: y + (left ? 18 : 0))
        }
        let skin = Path { lid in
            lid.move(to: p(647,339))
            lid.addCurve(to: p(780,302), control1: p(651,256), control2: p(742,236))
            lid.addCurve(to: p(696,379), control1: p(793,352), control2: p(743,393))
            lid.addQuadCurve(to: p(647,339), control: p(661,379))
        }
        let shade = left ? [Color(red: 0.75, green: 0.55, blue: 0.4), Color(red: 0.99, green: 0.81, blue: 0.70)]
                         : [Color(red: 0.91, green: 0.71, blue: 0.59), Color(red: 1, green: 0.85, blue: 0.75)]
        let color = GraphicsContext.Shading.linearGradient(Gradient(colors: shade),
                        startPoint: p(763,274), endPoint: p(664,371))
        c.drawLayer { soft in
            soft.addFilter(.blur(radius: 6))
            soft.fill(skin, with: color)
            soft.stroke(skin, with: color, lineWidth: 20)
        }
        c.fill(skin, with: color)
        let lash = Path { stroke in
            if smile {
                stroke.move(to: p(729,304))
                stroke.addLine(to: p(675,322))
                stroke.addLine(to: p(730,340))
            } else {
                stroke.move(to: p(665,336))
                stroke.addQuadCurve(to: p(759,330), control: p(711,370))
            }
        }
        c.stroke(lash, with: .color(Color(red: 0.19, green: 0.095, blue: 0.055)),
                 style: StrokeStyle(lineWidth: 10, lineCap: .round, lineJoin: .round))
    }

    private static func emotion(_ context: inout GraphicsContext, hearts: Bool) {
        for center in [CGPoint(x: 562, y: 340), CGPoint(x: 706, y: 320)] {
            var c = context
            c.translateBy(x: center.x, y: center.y)
            func p(_ x: CGFloat, _ y: CGFloat) -> CGPoint { CGPoint(x: x, y: y) }
            if hearts {
                let heart = Path { path in
                    path.move(to: p(0,41))
                    path.addCurve(to: p(-46,-11), control1: p(-8,30), control2: p(-45,13))
                    path.addCurve(to: p(0,-29), control1: p(-48,-42), control2: p(-18,-54))
                    path.addCurve(to: p(46,-11), control1: p(18,-54), control2: p(48,-42))
                    path.addCurve(to: p(0,41), control1: p(45,13), control2: p(8,30))
                }
                let colors = [Color(red: 1, green: 0.45, blue: 0.56), Color(red: 0.79, green: 0.04, blue: 0.21)]
                c.fill(heart, with: .linearGradient(Gradient(colors: colors), startPoint: p(0,-40), endPoint: p(0,40)))
                c.fill(Path(ellipseIn: CGRect(x:-35, y:-30, width:16, height:10)), with: .color(.white.opacity(0.84)))
            } else {
                let tear = Path { path in
                    path.move(to: p(-37,14))
                    path.addQuadCurve(to: p(37,11), control: p(0,36))
                    path.addQuadCurve(to: p(-37,14), control: p(0,68))
                }
                c.fill(tear, with: .linearGradient(Gradient(colors: [.white, .cyan]),
                                                   startPoint: p(0,12), endPoint: p(0,44)))
                c.fill(Path(ellipseIn: CGRect(x:-22, y:-28, width:24, height:24)), with: .color(.white))
                c.fill(Path(ellipseIn: CGRect(x:12, y:-4, width:11, height:11)), with: .color(.white))
            }
        }
    }
}

struct FairySprite: NSViewRepresentable {
    let artwork: FairyArtwork
    let face: FairyFace
    let enabled: Bool
    func makeNSView(context: Context) -> FairyLayerView { FairyLayerView(artwork) }
    func updateNSView(_ view: FairyLayerView, context: Context) { view.update(face, motion: enabled) }
    static func dismantleNSView(_ view: FairyLayerView, coordinator: ()) { view.detach() }
}

/// Core Animation moves the cached parts independently of audio level
/// updates. No timer, display link or continuous SwiftUI redraw is needed.
@MainActor final class FairyLayerView: NSView {
    let left = CALayer(), right = CALayer(), body = CALayer(), wink = CALayer(), eyes = CALayer()
    private let art: FairyArtwork
    private var motion = false
    private var face: FairyFace = .idle
    private var parts: [CALayer] { [left, right, body, wink, eyes] }
    override func hitTest(_ point: NSPoint) -> NSView? { nil }

    init(_ artwork: FairyArtwork) {
        art = artwork
        super.init(frame: .zero)
        wantsLayer = true
        layer?.masksToBounds = false
        left.contents = art.left
        right.contents = art.right
        body.contents = art.body
        wink.contents = art.wink
        wink.opacity = 0
        left.anchorPoint = CGPoint(x: 0.30, y: 0.52)
        right.anchorPoint = CGPoint(x: 0.70, y: 0.52)
        for part in parts {
            part.minificationFilter = .trilinear
            layer?.addSublayer(part)
        }
    }
    required init?(coder: NSCoder) { nil }

    override func layout() {
        super.layout()
        CATransaction.begin()
        CATransaction.setDisableActions(true)
        for part in parts {
            part.bounds = bounds
            part.position = CGPoint(x: bounds.width * part.anchorPoint.x, y: bounds.height * part.anchorPoint.y)
        }
        CATransaction.commit()
    }

    override func viewDidMoveToWindow() {
        super.viewDidMoveToWindow()
        let center = NotificationCenter.default
        center.removeObserver(self, name: NSWindow.didChangeOcclusionStateNotification, object: nil)
        if let window {
            center.addObserver(self, selector: #selector(refresh), name: NSWindow.didChangeOcclusionStateNotification,
                               object: window)
        }
        refresh()
    }
    override func viewDidHide() { super.viewDidHide(); refresh() }
    override func viewDidUnhide() { super.viewDidUnhide(); refresh() }

    func detach() {
        NotificationCenter.default.removeObserver(self)
        update(.idle, motion: false)
    }

    func update(_ next: FairyFace, motion enabled: Bool) {
        guard next != face || motion != enabled else { return }
        motion = enabled
        face = next
        CATransaction.begin()
        CATransaction.setDisableActions(true)
        switch next {
        case .idle: eyes.contents = nil
        case .focused: eyes.contents = art.focused
        case .hearts: eyes.contents = art.hearts
        case .teary: eyes.contents = art.teary
        }
        CATransaction.commit()
        refresh()
    }

    @objc private func refresh() {
        animate(visible: window?.occlusionState.contains(.visible) == true && !isHiddenOrHasHiddenAncestor)
    }

    func animate(visible: Bool) {
        guard motion && visible else {
            left.removeAnimation(forKey: "wing")
            right.removeAnimation(forKey: "wing")
            wink.removeAnimation(forKey: "blink")
            return
        }
        if left.animation(forKey: "wing") == nil {
            let angle = 3.8 * Double.pi / 180
            for (wing, sweep) in [(left, angle), (right, -angle)] {
                let turn = CAKeyframeAnimation(keyPath: "transform.rotation.z")
                turn.values = [0, sweep, 0, -sweep, 0]
                turn.duration = 3.6
                turn.timingFunctions = [CAMediaTimingFunctionName.easeOut, .easeIn, .easeOut, .easeIn].map(CAMediaTimingFunction.init(name:))
                turn.repeatCount = .infinity
                wing.add(turn, forKey: "wing")
            }
        }
        if face != .idle {
            wink.removeAnimation(forKey: "blink")
        } else if wink.animation(forKey: "blink") == nil {
            let blink = CAKeyframeAnimation(keyPath: "opacity")
            blink.values = [0, 0, 1, 1, 0, 0]
            blink.duration = 8.4
            blink.keyTimes = [0.0, 2.1, 2.21, 2.34, 2.48, 8.4].map { NSNumber(value: $0 / 8.4) }
            blink.repeatCount = .infinity
            wink.add(blink, forKey: "blink")
        }
    }
}

import SwiftUI

// SwiftUI owns the mode. Keep the same NSWindow and audio sessions across size changes.
struct WindowFrame: NSViewRepresentable {
    static let drawerSpace: CGFloat = 312
    var mini: Bool
    var drawer: Bool

    final class Anchor: NSView {
        private var restore: NSRect?
        private var applied: Bool?
        private var showingDrawer = false
        private var growth: CGFloat = 0
        private var shift: CGFloat = 0

        func configure(_ mini: Bool, drawer: Bool) {
            guard let window, applied != mini || (!mini && drawer != showingDrawer) else { return }
            let initial = applied == nil
            let returning = applied == true
            applied = mini
            // The transparent space around the fairy must not get a system rim or frame shadow.
            window.styleMask.remove(.titled)
            window.hasShadow = false
            window.isOpaque = false
            window.backgroundColor = .clear
            window.titleVisibility = .hidden
            window.titlebarAppearsTransparent = true
            window.titlebarSeparatorStyle = .none
            window.isMovableByWindowBackground = true
            for item: NSWindow.ButtonType in [.closeButton, .miniaturizeButton, .zoomButton] {
                window.standardWindowButton(item)?.isHidden = true
            }
            window.level = mini ? .floating : .normal
            window.minSize = mini ? NSSize(width: 314, height: 135) : NSSize(width: 560, height: 475)
            let frame = window.frame
            var proposed = frame
            if mini {
                restore = frame
                proposed = NSRect(x: frame.midX - 184, y: frame.maxY - 153, width: 368, height: 153)
            } else {
                if returning, let restore {
                    proposed = NSRect(x: frame.midX - restore.width / 2, y: frame.maxY - restore.height,
                                      width: restore.width, height: restore.height)
                } else if initial && (frame.width > 970 || frame.width < 560) {
                    proposed = NSRect(x: frame.midX - 320, y: frame.maxY - 580, width: 640, height: 580)
                }
                if showingDrawer != drawer {
                    showingDrawer = drawer
                    if drawer {
                        let screen = window.screen?.visibleFrame ?? frame
                        growth = max(0, min(WindowFrame.drawerSpace, screen.width - proposed.width))
                        shift = max(0, proposed.maxX + growth - screen.maxX)
                        proposed.origin.x -= shift
                        proposed.size.width += growth
                    } else {
                        proposed.size.width = max(560, proposed.width - growth)
                        proposed.origin.x += shift
                    }
                }
            }
            window.setFrame(window.constrainFrameRect(proposed, to: window.screen), display: true)
        }
    }

    func makeNSView(context: Context) -> Anchor { Anchor() }
    func updateNSView(_ view: Anchor, context: Context) {
        DispatchQueue.main.async { [weak view] in view?.configure(mini, drawer: drawer) }
    }
}

struct WindowDots: View {
    @State private var hovering = false
    let korean: Bool
    var body: some View {
        HStack(spacing: 5) {
            dot(.red, "xmark", korean ? "닫기" : "Close") { NSApp.keyWindow?.performClose(nil) }
            dot(.orange, "minus", korean ? "최소화" : "Minimize") { NSApp.keyWindow?.miniaturize(nil) }
            dot(.green, "plus", korean ? "확대 / 복원" : "Zoom") { NSApp.keyWindow?.performZoom(nil) }
        }.onHover { hovering = $0 }
    }

    private func dot(_ color: Color, _ symbol: String, _ title: String, _ action: @escaping () -> Void) -> some View {
        Button(action: action) {
            Circle().fill(LinearGradient(colors: [color.opacity(0.62), color], startPoint: .topLeading, endPoint: .bottomTrailing))
                .overlay {
                    Circle().strokeBorder(.black.opacity(0.28), lineWidth: 0.7)
                    Circle().inset(by: 1).strokeBorder(.white.opacity(0.58), lineWidth: 0.8)
                    if hovering { Image(systemName: symbol).font(.system(size: 7, weight: .bold)).foregroundStyle(.black.opacity(0.6)) }
                }.frame(width: 13, height: 13).padding(.vertical, 6).contentShape(Rectangle())
        }.buttonStyle(.plain).accessibilityLabel(title).help(title)
    }
}

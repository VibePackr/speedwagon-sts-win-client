import SwiftUI

enum Finish {
    static let ink = Color(red: 0.07, green: 0.19, blue: 0.21)
    static let muted = Color(red: 0.33, green: 0.40, blue: 0.43)
    static let seam = Color(red: 0.54, green: 0.63, blue: 0.68)
    static let mist = Color(red: 0.94, green: 0.96, blue: 0.975)
    static let teal = Color(red: 0, green: 0.42, blue: 0.38)
    static let mint = Color(red: 0.05, green: 0.72, blue: 0.60)
    static let wash = Color(red: 0.88, green: 0.975, blue: 0.95)
    static let customFairy = Bundle.main.url(forResource: "CustomFairy", withExtension: "png").flatMap(NSImage.init(contentsOf:))
    static let fairy = customFairy ?? Bundle.main.url(forResource: "Fairy", withExtension: "png").flatMap(NSImage.init(contentsOf:))
}

struct CaseSurface: View {
    var radius: CGFloat = 34
    var body: some View {
        let rim = RoundedRectangle(cornerRadius: radius, style: .continuous)
        rim.fill(LinearGradient(colors: [.white, Finish.mist, .white], startPoint: .top, endPoint: .bottom)
            .shadow(.inner(color: Finish.seam.opacity(0.4), radius: 5, y: -2)))
            .overlay {
                rim.strokeBorder(LinearGradient(colors: [Finish.teal, Finish.mint, Finish.teal],
                                                startPoint: .topLeading, endPoint: .bottomTrailing), lineWidth: 2)
                rim.inset(by: 0.6).strokeBorder(Color.mint.opacity(0.85), lineWidth: 0.8)
                rim.inset(by: 2).strokeBorder(.white, lineWidth: 1.5)
                rim.inset(by: 4).strokeBorder(Finish.seam.opacity(0.18), lineWidth: 0.75)
            }.allowsHitTesting(false)
    }
}

struct InsetSurface: View {
    var radius: CGFloat = 18
    var mint = false
    var depth: CGFloat = 4
    var body: some View {
        let shape = RoundedRectangle(cornerRadius: radius, style: .continuous)
        shape.fill(LinearGradient(colors: mint ? [Finish.wash, Finish.wash.opacity(0.5)] : [Finish.mist.opacity(0.58), .white],
                                  startPoint: .top, endPoint: .bottom)
            .shadow(.inner(color: Finish.seam.opacity(0.33), radius: depth, y: depth / 2)))
            .overlay { shape.strokeBorder((mint ? Finish.teal : Finish.seam).opacity(0.24), lineWidth: 0.8) }
            .shadow(color: .white, radius: 0.6, y: 1).allowsHitTesting(false)
    }
}

struct KeyStyle: ButtonStyle {
    var active = false
    var stop = false
    @Environment(\.isEnabled) private var enabled
    func makeBody(configuration: ButtonStyleConfiguration) -> some View {
        let face = RoundedRectangle(cornerRadius: 9, style: .continuous)
        let tint = stop ? Color(red: 0.74, green: 0.25, blue: 0.23) : Finish.teal
        let top = stop ? Color(red: 0.98, green: 0.5, blue: 0.43) : Finish.mint
        let colors = active ? [top, tint] : [.white, Finish.mist]
        configuration.label
            .font(.system(size: 12, weight: .semibold))
            .lineLimit(1)
            .foregroundStyle(active ? .white : Finish.ink)
            .padding(.horizontal, 10).frame(minHeight: 27)
            .background {
                face.fill(LinearGradient(colors: configuration.isPressed ? Array(colors.reversed()) : colors,
                                         startPoint: .top, endPoint: .bottom))
                    .shadow(color: (active ? tint : Finish.seam).opacity(0.25), radius: configuration.isPressed ? 0 : 1.6, y: 1)
            }
            .overlay {
                face.strokeBorder((active ? tint : Finish.seam).opacity(0.5), lineWidth: 0.8)
                face.inset(by: 1).strokeBorder(.white.opacity(active ? 0.33 : 0.88), lineWidth: 0.7)
            }
            .offset(y: configuration.isPressed ? 1 : 0)
            .contentShape(face).opacity(enabled ? 1 : 0.5)
    }
}

struct SignalLamp: View {
    var color: Color = .green
    var body: some View {
        Circle().fill(LinearGradient(colors: [.white, color, color.opacity(0.8)], startPoint: .topLeading, endPoint: .bottom))
            .overlay {
                Circle().strokeBorder(.black.opacity(0.3), lineWidth: 0.8)
                Circle().inset(by: 1).strokeBorder(.white.opacity(0.65), lineWidth: 0.6)
            }.frame(width: 10, height: 10).shadow(color: color.opacity(0.35), radius: 2)
    }
}

struct SpeakerGrille: View {
    var body: some View {
        Grid(horizontalSpacing: 2, verticalSpacing: 2) {
            ForEach(0..<3) { _ in
                GridRow {
                    ForEach(0..<3) { _ in
                        RoundedRectangle(cornerRadius: 1.3)
                            .fill(LinearGradient(colors: [Finish.seam.opacity(0.78), .white], startPoint: .top, endPoint: .bottom))
                            .frame(width: 4.6, height: 4.6)
                            .overlay(RoundedRectangle(cornerRadius: 1.3).strokeBorder(.white.opacity(0.7), lineWidth: 0.6))
                    }
                }
            }
        }.accessibilityHidden(true)
    }
}

// In continuous mode this is a status indicator, even while the
// one-phrase action is unavailable. Keep the current face legible.
struct FairyButtonStyle: ButtonStyle {
    func makeBody(configuration: Configuration) -> some View {
        configuration.label.offset(y: configuration.isPressed ? 1 : 0)
    }
}

struct Fairy: View {
    var live: Bool
    var size: CGFloat
    var face: FairyFace = .idle
    @Environment(\.accessibilityReduceMotion) private var reduceMotion
    @AppStorage("fairyMotionEnabled") private var enabled = true

    var body: some View {
        Group {
            if let artwork = FairyArtwork.bundled {
                FairySprite(artwork: artwork, face: enabled ? face : .idle, enabled: enabled && !reduceMotion)
                    .allowsHitTesting(false)
            } else if let image = Finish.fairy {
                Image(nsImage: image).resizable().interpolation(.high).scaledToFit()
            } else {
                Image(systemName: "waveform.circle.fill").resizable().scaledToFit().foregroundStyle(Finish.teal)
            }
        }.frame(width: size, height: size)
            .contentShape(Rectangle())
            .shadow(color: live ? Finish.mint.opacity(0.46) : Finish.ink.opacity(0.22), radius: live ? 4 : 3, y: 3)
    }
}

import SwiftUI
import ImageIO
import UniformTypeIdentifiers

struct ParticipantIcon: View {
    let person: Participant
    let size: CGFloat
    let speaking: Bool

    var body: some View {
        ZStack {
            Circle().fill(Finish.wash)
            if let image = person.image {
                Image(decorative: image, scale: 1).resizable().scaledToFill()
            } else {
                Text(person.name.prefix(1).uppercased()).font(.system(size: size * 0.43, weight: .bold)).foregroundStyle(Finish.teal)
            }
        }
        .frame(width: size, height: size).clipShape(Circle())
        .overlay(Circle().stroke(speaking ? Finish.teal : Finish.seam, lineWidth: speaking ? 2.5 : 0.6))
        .accessibilityLabel(person.name)
    }
}

struct ParticipantList: View {
    let model: Client
    @State private var name = ""
    @State private var photo = ""
    @State private var choosing = false
    @State private var failed = false
    private var t: (String, String) -> String { model.t }
    private var links: BoardLinks { model.links }

    var body: some View {
        VStack(alignment: .leading, spacing: 12) {
            Text(t("내 프로필", "My profile")).font(.headline)
            HStack {
                ParticipantIcon(person: Participant(id: "host", name: name.isEmpty ? "Host" : name, pixels: photo),
                                size: 48, speaking: false)
                VStack(alignment: .leading, spacing: 5) {
                    TextField(t("진행자 이름", "Presenter name"), text: $name).textFieldStyle(.roundedBorder)
                        .onChange(of: name) { if name.utf16.count > 40 { name = String(name.dropLast()) } }
                    HStack {
                        Button(t("사진 선택", "Choose photo")) { choosing = true }
                        Button(t("사진 지우기", "Remove")) { photo = "" }.disabled(photo.isEmpty)
                    }
                }
            }
            Text(t("적용하면 이 방에 이름과 작은 사진이 공개됩니다. 원본은 전송되지 않습니다.",
                   "Apply to share your name and a small photo in this room. The original stays on this Mac."))
                .font(.caption).foregroundStyle(.secondary).fixedSize(horizontal: false, vertical: true)
            if failed { Text(t("사진을 읽지 못했습니다.", "Could not load photo.")).foregroundStyle(.red) }
            Button(t("방에 적용", "Apply to room")) {
                guard let room = links.room else { return }
                model.send("presenter", -1, ["room": room, "name": name, "pixels": photo])
            }.buttonStyle(KeyStyle(active: true)).disabled(name.utf16.count > 40)
            Divider()
            HStack {
                Text(t("참가자", "Participants") + " · \(links.peers)").bold()
                Spacer()
                Text(t("자막", "Captions") + " · \(links.listeners.count)").foregroundStyle(.secondary)
            }
            if links.peers == 0 { Text(t("아직 참가자가 없습니다.", "No guests yet.")).foregroundStyle(.secondary) }
            ScrollView {
                VStack(alignment: .leading, spacing: 9) {
                    ForEach(links.people.filter { $0.id != "host" }) { person in
                        HStack {
                            ParticipantIcon(person: person, size: 32, speaking: links.speaking == person.id)
                            Text(person.name).lineLimit(1)
                            Spacer()
                            if links.speaking == person.id { Label(t("발언 중", "Speaking"), systemImage: "waveform").foregroundStyle(Finish.teal) }
                        }
                    }
                }
            }.frame(height: min(178, CGFloat(links.peers * 44)))
        }
        .padding(16).frame(width: 310)
        .onAppear {
            if let host = links.people.first(where: { $0.id == "host" }) {
                name = host.name == "Host" ? "" : host.name
                photo = host.pixels
            }
        }
        .fileImporter(isPresented: $choosing, allowedContentTypes: [.jpeg, .png, .heic]) { result in
            guard case let .success(url) = result else { return }
            let scoped = url.startAccessingSecurityScopedResource()
            defer { if scoped { url.stopAccessingSecurityScopedResource() } }
            if let encoded = Self.thumbnail(url) { photo = encoded; failed = false }
            else { failed = true }
        }
    }

    static func thumbnail(_ url: URL) -> String? {
        let options: [CFString: Any] = [kCGImageSourceCreateThumbnailFromImageAlways: true,
                                        kCGImageSourceCreateThumbnailWithTransform: true,
                                        kCGImageSourceThumbnailMaxPixelSize: 256]
        guard let file = CGImageSourceCreateWithURL(url as CFURL, nil),
              let image = CGImageSourceCreateThumbnailAtIndex(file, 0, options as CFDictionary),
              let context = CGContext(data: nil, width: 64, height: 64, bitsPerComponent: 8, bytesPerRow: 256,
                                      space: CGColorSpaceCreateDeviceRGB(), bitmapInfo: CGImageAlphaInfo.premultipliedLast.rawValue),
              let buffer = context.data else { return nil }
        context.setFillColor(CGColor(gray: 1, alpha: 1))
        context.fill(CGRect(x: 0, y: 0, width: 64, height: 64))
        context.interpolationQuality = .high
        let scale = 64 / CGFloat(min(image.width, image.height))
        let w = CGFloat(image.width) * scale, h = CGFloat(image.height) * scale
        context.draw(image, in: CGRect(x: (64 - w) / 2, y: (64 - h) / 2, width: w, height: h))
        return Data(bytes: buffer, count: 16384).base64EncodedString()
    }
}

struct RoomBar: View {
    let model: Client
    private var links: BoardLinks { model.links }
    var body: some View {
        HStack(spacing: 10) {
            ScrollView(.horizontal, showsIndicators: false) {
                HStack(spacing: 10) {
                    ForEach(links.people) { person in
                        HStack(spacing: 6) {
                            ParticipantIcon(person: person, size: 30, speaking: links.speaking == person.id)
                            Text(person.name).lineLimit(1).frame(maxWidth: 105)
                            if links.speaking == person.id { Image(systemName: "waveform").foregroundStyle(Finish.teal) }
                        }.font(.caption.weight(.medium))
                    }
                }
            }.frame(maxWidth: links.latestReply == nil ? .infinity : 220)
            if let id = links.latestReply, let row = model.history.last(where: { $0.id == id }) {
                Divider().frame(height: 24)
                Text(row.name + " · " + (row.text.isEmpty ? row.source : row.text))
                    .lineLimit(2).textSelection(.enabled).frame(maxWidth: .infinity, alignment: .leading)
            }
        }.padding(.horizontal, 16).frame(height: 46)
    }
}

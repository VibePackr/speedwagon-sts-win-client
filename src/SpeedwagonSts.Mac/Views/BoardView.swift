import SwiftUI
import UniformTypeIdentifiers

struct BoardView: View {
    let model: Client
    private var korean: Bool { model.korean }
    @StateObject private var capture = BoardCapture()
    @State private var paper = BoardDrawing()
    @State private var overlay = BoardDrawing()
    @State private var stroke: BoardStroke?
    @State private var color = 0
    @State private var eraser = false
    @State private var width: CGFloat = 4
    @State private var hideTools = false
    @State private var showingScreen = false
    private struct Snapshot: Equatable {
        let drawing: UUID
        let points, frame, audience: Int
    }
    private let colors = BoardLinks.colors
    private var drawing: Binding<BoardDrawing> { showingScreen ? $overlay : $paper }
    private func t(_ ko: String, _ en: String) -> String { korean ? ko : en }

    var body: some View {
        VStack(spacing: 0) {
            if !hideTools {
                HStack(spacing: 10) {
                    source
                    Divider().frame(height: 21)
                    palette
                    Spacer(minLength: 0)
                    icon("arrow.uturn.backward", t("실행 취소", "Undo")) { drawing.wrappedValue.undo() }
                        .disabled(!drawing.wrappedValue.canUndo).keyboardShortcut("z")
                    icon("arrow.uturn.forward", t("다시 실행", "Redo")) { drawing.wrappedValue.redo() }
                        .disabled(!drawing.wrappedValue.canRedo).keyboardShortcut("z", modifiers: [.command, .shift])
                    icon("trash", t("그림 지우기", "Clear drawing")) { drawing.wrappedValue.clear() }
                        .disabled(drawing.wrappedValue.visible.isEmpty)
                    icon("square.and.arrow.down", t("PNG 저장", "Save PNG")) { save() }
                    icon("rectangle.compress.vertical", t("도구 숨기기 · Esc로 복귀", "Hide tools · Esc to return")) { hideTools = true }
                }.padding(.horizontal, 14).frame(height: 50)
                Divider()
            }
            surface
                .aspectRatio(16.0 / 9.0, contentMode: .fit)
                .contentShape(Rectangle())
                .overlay {
                    GeometryReader { proxy in
                        Color.clear.contentShape(Rectangle())
                            .gesture(DragGesture(minimumDistance: 0).onChanged { value in
                                if stroke == nil {
                                    stroke = BoardStroke(color: colors[color], width: eraser ? width * 5 : width, eraser: eraser)
                                    stroke?.append(value.startLocation, in: proxy.size)
                                }
                                stroke?.append(value.location, in: proxy.size)
                            }.onEnded { value in
                                guard var last = stroke else { return }
                                last.append(value.location, in: proxy.size)
                                drawing.wrappedValue.commit(last)
                                stroke = nil
                            })
                    }
                }
                .contextMenu {
                    Button(hideTools ? t("도구 보기", "Show tools") : t("도구 숨기기", "Hide tools")) { hideTools.toggle() }
                    if capture.active { Button(t("화면 중지", "Stop capture")) { capture.stop() } }
                }
                .frame(maxWidth: .infinity, maxHeight: .infinity)
            if model.links.active && model.links.peers > 0 {
                Divider()
                RoomBar(model: model)
            }
            if !hideTools || model.links.active {
                Divider()
                HStack(spacing: 7) {
                    SignalLamp(color: capture.active ? .orange : Finish.teal)
                    Text(capture.active ? t("화면 표시 중", "Screen on board") : t("화이트보드", "Whiteboard")).bold()
                    Spacer()
                    if !model.links.active {
                        Text(t("회의 앱에서 ‘Speedwagon Board’ 창을 선택해 공유하세요.", "Select Speedwagon Board in your meeting app."))
                    }
                    LinkControl(model: model)
                }.font(.caption).foregroundStyle(Finish.muted).padding(.horizontal, 16).frame(height: 38)
            }
        }
        .frame(minWidth: 720, minHeight: 440)
        .background(Finish.mist).foregroundStyle(Finish.ink).tint(Finish.teal).preferredColorScheme(.light)
        .onExitCommand { hideTools = false }
        .onChange(of: capture.active) {
            stroke = nil
            if capture.active { overlay = BoardDrawing(); showingScreen = true }
            else { hideTools = false }
        }
        .onReceive(model.links.incoming) { drawing.wrappedValue.commit($0) }
        // Frequent capture and pen updates rebuild the view faster than the send interval.
        // Keep the sender alive as long as there is a participant, across those rebuilds.
        .task(id: model.links.peers > 0) {
            var previous: Snapshot?
            while !Task.isCancelled, model.links.peers > 0 {
                // Skip both rasterization and network traffic while people talk
                // over a stationary board. New viewers always receive a snapshot.
                let current = Snapshot(drawing: drawing.wrappedValue.revision, points: stroke?.points.count ?? 0,
                                       frame: capture.revision, audience: model.links.audienceRevision)
                if current != previous {
                    let render = ImageRenderer(content: surface.frame(width: 1280, height: 720))
                    if let image = render.cgImage, model.links.publish(image) { previous = current }
                }
                try? await Task.sleep(for: .milliseconds(150))
            }
        }
        .onDisappear { model.stopSharing(); capture.stop(); overlay = BoardDrawing(); showingScreen = false; hideTools = false }
        .alert(t("공유 보드", "Board"), isPresented: Binding(get: { capture.failure != nil }, set: { if !$0 { capture.failure = nil } })) {
            Button(t("확인", "OK")) { capture.failure = nil }
        } message: { Text(capture.failure ?? "") }
    }

    @ViewBuilder private var source: some View {
        if capture.active {
            Button { capture.stop() } label: { Label(t("화면 중지", "Stop capture"), systemImage: "stop.fill") }
                .buttonStyle(KeyStyle(active: true, stop: true))
        } else {
            Menu {
                Button(t("창 선택…", "Choose a window…")) { capture.pickWindow() }
                Divider()
                Section(t("화면 전체 · 이 앱 제외", "Entire screen · excluding this app")) {
                    ForEach(NSScreen.screens.indices, id: \.self) { i in
                        let screen = NSScreen.screens[i]
                        if let id = screen.deviceDescription[NSDeviceDescriptionKey("NSScreenNumber")] as? UInt32 {
                            Button("\(i + 1) · \(screen.localizedName)") { capture.display(id) }
                        }
                    }
                }
            } label: { Label(t("화면 선택", "Screen"), systemImage: "rectangle.on.rectangle") }
                .fixedSize().disabled(capture.choosing)
            if showingScreen {
                Button(t("흰 보드", "Paper")) { showingScreen = false }.buttonStyle(KeyStyle())
            }
        }
    }

    private var palette: some View {
        HStack(spacing: 8) {
            ForEach(colors.indices, id: \.self) { i in
                Button { color = i; eraser = false } label: {
                    Circle().fill(colors[i]).frame(width: 19, height: 19)
                        .overlay { if !eraser && i == color { Image(systemName: "checkmark").foregroundStyle(.white).font(.caption.bold()) } }
                }.buttonStyle(.plain).accessibilityLabel(t("펜 색상 ", "Pen color ") + String(i + 1))
            }
            Slider(value: $width, in: 2...14, step: 1).frame(width: 68).controlSize(.small)
                .accessibilityLabel(t("펜 굵기", "Stroke width"))
            Button { eraser.toggle() } label: { Image(systemName: "eraser") }
                .buttonStyle(KeyStyle(active: eraser)).help(t("지우개", "Eraser"))
        }
    }

    private func icon(_ name: String, _ label: String, action: @escaping () -> Void) -> some View {
        Button(action: action) { Image(systemName: name) }
            .buttonStyle(KeyStyle()).help(label).accessibilityLabel(label)
    }

    private var surface: some View {
        ZStack {
            Color.white
            if let frame = capture.frame {
                Image(decorative: frame, scale: 1).resizable().scaledToFit()
            }
            let visible = drawing.wrappedValue.visible
            let active = stroke
            Canvas { context, size in
                for line in visible { line.paint(&context, size: size) }
                active?.paint(&context, size: size)
            }
        }.clipped()
    }

    private func save() {
        let image = ImageRenderer(content: surface.frame(width: 1920, height: 1080))
        guard let cg = image.cgImage, let bytes = NSBitmapImageRep(cgImage: cg).representation(using: .png, properties: [:]) else { return }
        let panel = NSSavePanel()
        panel.allowedContentTypes = [.png]
        panel.nameFieldStringValue = "Speedwagon Board.png"
        panel.begin { result in
            guard result == .OK, let path = panel.url else { return }
            do { try bytes.write(to: path, options: .atomic) }
            catch { NSApp.presentError(error) }
        }
    }
}

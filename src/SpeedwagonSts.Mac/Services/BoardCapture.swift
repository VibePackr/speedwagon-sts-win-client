import AppKit
import CoreImage
import ScreenCaptureKit

// This video-only stream belongs to the board. It is never connected to the interpreter.
@MainActor final class BoardCapture: NSObject, ObservableObject, SCContentSharingPickerObserver, SCStreamOutput, SCStreamDelegate {
    private(set) var revision = 0
    @Published private(set) var frame: CGImage? { didSet { revision &+= 1 } }
    @Published private(set) var active = false
    @Published private(set) var choosing = false
    @Published var failure: String?
    private var source: SCStream?
    private var request = UUID()
    private let queue = DispatchQueue(label: "speedwagon.board.video", qos: .userInitiated)
    private nonisolated let renderer = CIContext(options: [.cacheIntermediates: false])

    func pickWindow() {
        guard !active && !choosing else { return }
        choosing = true
        let picker = SCContentSharingPicker.shared
        var options = SCContentSharingPickerConfiguration()
        options.allowedPickerModes = .singleWindow
        options.excludedBundleIDs = [Bundle.main.bundleIdentifier].compactMap { $0 }
        options.allowsChangingSelectedContent = false
        picker.defaultConfiguration = options
        picker.add(self)
        picker.isActive = true
        picker.present(using: .window)
    }

    private func dismissPicker() {
        guard choosing else { return }
        choosing = false
        SCContentSharingPicker.shared.remove(self)
        SCContentSharingPicker.shared.isActive = false
    }

    nonisolated func contentSharingPicker(_ picker: SCContentSharingPicker, didCancelFor stream: SCStream?) {
        Task { @MainActor in self.dismissPicker() }
    }

    nonisolated func contentSharingPickerStartDidFailWithError(_ error: Error) {
        Task { @MainActor in
            guard self.choosing else { return }
            self.dismissPicker()
            self.failure = error.localizedDescription
        }
    }

    nonisolated func contentSharingPicker(_ picker: SCContentSharingPicker, didUpdateWith filter: SCContentFilter, for stream: SCStream?) {
        Task { @MainActor in
            guard self.choosing, stream == nil, filter.style == .window else { return }
            self.dismissPicker()
            self.start { filter }
        }
    }

    func display(_ id: CGDirectDisplayID) {
        start {
            let content = try await SCShareableContent.excludingDesktopWindows(true, onScreenWindowsOnly: true)
            guard let display = content.displays.first(where: { $0.displayID == id }),
                  let app = content.applications.first(where: { $0.processID == ProcessInfo.processInfo.processIdentifier })
            else { throw CocoaError(.fileReadNoSuchFile) }
            // Exclude all our windows, including reports and windows opened after capture starts.
            return SCContentFilter(display: display, excludingApplications: [app], exceptingWindows: [])
        }
    }

    private func start(_ select: @escaping @MainActor () async throws -> SCContentFilter) {
        guard !active && !choosing else { return }
        active = true
        let key = request
        Task {
            do {
                let filter = try await select()
                guard request == key else { return }
                let config = SCStreamConfiguration()
                config.capturesAudio = false
                config.width = 1600
                config.height = 900
                config.preservesAspectRatio = true
                config.scalesToFit = true
                config.showsCursor = true
                config.backgroundColor = NSColor.white.cgColor
                config.minimumFrameInterval = CMTime(value: 1, timescale: 15)
                config.queueDepth = 3
                config.streamName = "Speedwagon Board"
                let stream = SCStream(filter: filter, configuration: config, delegate: self)
                source = stream
                try stream.addStreamOutput(self, type: .screen, sampleHandlerQueue: queue)
                try await stream.startCapture()
                if request != key { try? await stream.stopCapture() }
            } catch {
                guard request == key else { return }
                stop()
                failure = error.localizedDescription
            }
        }
    }

    func stop() {
        request = UUID()
        dismissPicker()
        let old = source
        source = nil
        frame = nil
        active = false
        if let old { Task { try? await old.stopCapture() } }
    }

    nonisolated func stream(_ stream: SCStream, didStopWithError error: Error) {
        Task { @MainActor in
            guard self.source === stream else { return }
            self.stop()
            self.failure = error.localizedDescription
        }
    }

    nonisolated func stream(_ stream: SCStream, didOutputSampleBuffer sampleBuffer: CMSampleBuffer, of type: SCStreamOutputType) {
        guard type == .screen, sampleBuffer.isValid,
              let info = CMSampleBufferGetSampleAttachmentsArray(sampleBuffer, createIfNecessary: false) as? [[SCStreamFrameInfo: Any]],
              let status = info.first?[.status] as? Int else { return }
        if status == SCFrameStatus.idle.rawValue { return }
        var image: CGImage?
        if status == SCFrameStatus.complete.rawValue, let pixel = sampleBuffer.imageBuffer {
            let input = CIImage(cvPixelBuffer: pixel)
            image = renderer.createCGImage(input, from: input.extent)
        }
        Task { @MainActor [image] in
            if self.source === stream { self.frame = image }
        }
    }
}

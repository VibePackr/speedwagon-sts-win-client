import AudioToolbox
import AVFoundation
import ScreenCaptureKit

public typealias Transfer = @convention(c) (Int32, UnsafeMutableRawPointer, Int32) -> Void

private struct AudioFailure: LocalizedError {
    let detail: String
    var errorDescription: String? { detail }
    init(_ detail: String) { self.detail = detail }
}

private func check(_ code: OSStatus) throws {
    if code != noErr { throw AudioFailure("Core Audio · OSStatus \(code)") }
}

// The .NET pipeline calls start and stop on workers. Keep the main run loop free for permission dialogs.
private func waitForAudio(_ work: @escaping () async throws -> Void) throws {
    let completed = DispatchSemaphore(value: 0)
    var failure: Error?
    Task.detached {
        do { try await work() } catch { failure = error }
        completed.signal()
    }
    completed.wait()
    if let failure { throw failure }
}

private final class AudioStream: NSObject, SCStreamOutput, SCStreamDelegate {
    let token: Int32
    let transfer: Transfer
    private let queue = DispatchQueue(label: "sts.audio", qos: .userInitiated)
    private var deviceQueue: AudioQueueRef?
    private var stream: SCStream?

    init(_ token: Int32, _ transfer: @escaping Transfer) {
        self.token = token
        self.transfer = transfer
    }

    func start(kind: String, id: String) throws {
        if kind == "AppAudio" || kind == "SystemExceptSelf" {
            try waitForAudio { try await self.startSystem(bundle: kind == "AppAudio" ? id : nil) }
            return
        }
        let output = kind == "Output"
        if !output {
            try waitForAudio {
                guard await AVCaptureDevice.requestAccess(for: .audio) else {
                    throw AudioFailure("시스템 설정 → 개인정보 보호 및 보안 → 마이크에서 Speedwagon STS를 허용하세요. (Microphone access required.)")
                }
            }
        }
        var format = AudioStreamBasicDescription(mSampleRate: 48000, mFormatID: kAudioFormatLinearPCM,
            mFormatFlags: kAudioFormatFlagIsFloat | kAudioFormatFlagIsPacked,
            mBytesPerPacket: 4, mFramesPerPacket: 1, mBytesPerFrame: 4, mChannelsPerFrame: 1, mBitsPerChannel: 32, mReserved: 0)
        let bytes: UInt32 = 960 * 4 // 20 ms, three buffers
        var handle: AudioQueueRef?
        if output {
            try check(AudioQueueNewOutputWithDispatchQueue(&handle, &format, 0, queue) { [transfer, token] q, b in
                memset(b.pointee.mAudioData, 0, Int(bytes))
                transfer(token, b.pointee.mAudioData, Int32(bytes))
                b.pointee.mAudioDataByteSize = bytes
                AudioQueueEnqueueBuffer(q, b, 0, nil)
            })
        } else {
            try check(AudioQueueNewInputWithDispatchQueue(&handle, &format, 0, queue) { [transfer, token] q, b, _, _, _ in
                transfer(token, b.pointee.mAudioData, Int32(b.pointee.mAudioDataByteSize))
                AudioQueueEnqueueBuffer(q, b, 0, nil)
            })
        }
        guard let handle else { throw AudioFailure("Core Audio · AudioQueue") }
        deviceQueue = handle
        let uid = id as CFString
        var device = Unmanaged.passUnretained(uid)
        try withExtendedLifetime(uid) {
            try check(AudioQueueSetProperty(handle, kAudioQueueProperty_CurrentDevice, &device, UInt32(MemoryLayout.size(ofValue: device))))
        }
        for _ in 0..<3 {
            var buffer: AudioQueueBufferRef?
            try check(AudioQueueAllocateBuffer(handle, bytes, &buffer))
            guard let buffer else { throw AudioFailure("Core Audio · buffer") }
            if output {
                memset(buffer.pointee.mAudioData, 0, Int(bytes))
                buffer.pointee.mAudioDataByteSize = bytes
            }
            try check(AudioQueueEnqueueBuffer(handle, buffer, 0, nil))
        }
        try check(AudioQueueStart(handle, nil))
    }

    private func startSystem(bundle: String?) async throws {
        let content = try await SCShareableContent.excludingDesktopWindows(true, onScreenWindowsOnly: false)
        guard let display = content.displays.first else { throw AudioFailure("ScreenCaptureKit · no display") }
        let filter: SCContentFilter
        if let bundle {
            let apps = content.applications.filter { $0.bundleIdentifier == bundle }
            guard !apps.isEmpty else { throw AudioFailure("ScreenCaptureKit · \(bundle) · app unavailable") }
            filter = SCContentFilter(display: display, including: apps, exceptingWindows: [])
        } else {
            filter = SCContentFilter(display: display, excludingApplications: [], exceptingWindows: [])
        }
        let config = SCStreamConfiguration()
        config.capturesAudio = true
        config.excludesCurrentProcessAudio = true
        config.sampleRate = 48000
        config.channelCount = 1
        config.width = 2
        config.height = 2
        config.minimumFrameInterval = CMTime(value: 1, timescale: 1)
        let source = SCStream(filter: filter, configuration: config, delegate: self)
        try source.addStreamOutput(self, type: .audio, sampleHandlerQueue: queue)
        stream = source
        try await source.startCapture()
    }

    func stream(_ stream: SCStream, didStopWithError error: Error) {
        error.localizedDescription.withCString { transfer(token, UnsafeMutableRawPointer(mutating: $0), -1) }
    }

    func stream(_ stream: SCStream, didOutputSampleBuffer sampleBuffer: CMSampleBuffer, of type: SCStreamOutputType) {
        guard type == .audio, sampleBuffer.isValid, sampleBuffer.numSamples > 0 else { return }
        try? sampleBuffer.withAudioBufferList { list, _ in
            guard let b = list.first, let data = b.mData else { return }
            transfer(token, data, Int32(b.mDataByteSize))
        }
    }

    func stop() {
        if let q = deviceQueue {
            AudioQueueStop(q, true)
            AudioQueueDispose(q, true)
            deviceQueue = nil
        }
        if let stream {
            self.stream = nil
            try? waitForAudio { try await stream.stopCapture() }
            try? stream.removeStreamOutput(self, type: .audio)
        }
        queue.sync {}
    }
}

@_cdecl("sw_start")
public func startAudio(_ token: Int32, _ kind: UnsafePointer<CChar>, _ id: UnsafePointer<CChar>,
                _ transfer: @escaping Transfer, _ handle: UnsafeMutablePointer<UnsafeMutableRawPointer?>) -> UnsafeMutablePointer<CChar>? {
    let source = AudioStream(token, transfer)
    do {
        try source.start(kind: String(cString: kind), id: String(cString: id))
        handle.pointee = Unmanaged.passRetained(source).toOpaque()
        return nil
    } catch {
        source.stop()
        return strdup(error.localizedDescription)
    }
}

@_cdecl("sw_stop")
public func stopAudio(_ handle: UnsafeMutableRawPointer) {
    Unmanaged<AudioStream>.fromOpaque(handle).takeRetainedValue().stop()
}

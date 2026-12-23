import AVFoundation

public typealias SpeechResult = @convention(c) (Int32, UnsafePointer<Float>?, Int32, Int32) -> Void

// The synthesizer's buffer handler is serial. Retain each request until completion or cancellation.
private final class SpeechRender: @unchecked Sendable {
    let synth = AVSpeechSynthesizer()
    private var samples: [Float] = []
    private var rate: Double = 0

    func render(_ phrase: AVSpeechUtterance, token: Int32, complete: @escaping SpeechResult) {
        synth.write(phrase) { [weak self] audio in
            guard let self, let pcm = audio as? AVAudioPCMBuffer else { return }
            let n = Int(pcm.frameLength)
            // AVSpeechSynthesizer uses a zero- or one-frame terminal buffer, depending on the voice.
            if n <= 1 {
                samples.withUnsafeBufferPointer { complete(token, $0.baseAddress, Int32($0.count), Int32(self.rate)) }
                return
            }
            rate = pcm.format.sampleRate
            guard samples.count + n <= Int(rate * 120) else { complete(token, nil, 0, 0); return }
            let step = pcm.stride
            if let f = pcm.floatChannelData?[0] {
                for i in 0..<n { samples.append(f[i * step]) }
            } else if let p = pcm.int16ChannelData?[0] {
                for i in 0..<n { samples.append(Float(p[i * step]) / 32768) }
            } else { complete(token, nil, 0, 0) }
        }
    }
}

@MainActor private var readers: [Int32: SpeechRender] = [:]

@_cdecl("sw_read")
public func readCaption(_ token: Int32, _ value: UnsafePointer<CChar>, _ lang: UnsafePointer<CChar>,
                        _ complete: @escaping SpeechResult) {
    let text = String(cString: value)
    let locale = String(cString: lang) == "ko" ? "ko-KR" : "en-US"
    DispatchQueue.main.async {
        guard let voice = AVSpeechSynthesisVoice(language: locale) else { complete(token, nil, 0, 0); return }
        let request = SpeechRender()
        readers[token] = request
        let utterance = AVSpeechUtterance(string: text)
        utterance.voice = voice
        utterance.rate = AVSpeechUtteranceDefaultSpeechRate * 0.95
        request.render(utterance, token: token, complete: complete)
    }
}

@_cdecl("sw_cancel_read")
public func cancelRead(_ token: Int32) {
    DispatchQueue.main.async {
        readers.removeValue(forKey: token)?.synth.stopSpeaking(at: .immediate)
    }
}

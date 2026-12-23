import Foundation
import Dispatch

// Exercise the installed voices and memory-only PCM path without playing sound.
func verify(_ token: Int32, _ samples: UnsafePointer<Float>?, _ count: Int32, _ rate: Int32) {
    guard let samples, count > 0, rate > 0, UnsafeBufferPointer(start: samples, count: Int(count)).contains(where: { abs($0) > 0.001 }) else {
        print("Missing system voice or empty output")
        exit(1)
    }
    print("PASS · system voice \(token) · \(count) frames, \(rate) Hz")
    cancelRead(token)
    if token == 1 { readCaption(2, "The meeting starts at nine.", "en", verify) }
    else { exit(0) }
}
DispatchQueue.main.asyncAfter(deadline: .now() + 25) { print("Read-aloud timeout"); exit(1) }
readCaption(1, "안녕하세요.", "ko", verify)
RunLoop.main.run()

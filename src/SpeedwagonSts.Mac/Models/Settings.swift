import Foundation

struct ClientConfiguration: Codable, Equatable {
    var settingsVersion: Int
    var serverUrl, uiLanguage, engineMode: String
    var local: LocalOptions
    var pipelines: [Direction]
}

struct LocalOptions: Codable, Equatable {
    var sttModel, ttsModel, sttHintKo: String
    var ttsSteps, threads: Int
    var ttsSpeed, ttsSpeedEn, ttsMaxSpeed: Double
    var sttGpu: Bool
}

struct Direction: Codable, Equatable {
    var name, inputKind, sourceLang: String
    var inputDeviceId, processName, outputDeviceId, monitorDeviceId: String?
    var outputVolume, monitorVolume: Int
    var enVoice, koVoice, localEnVoice, localKoVoice: String
    var vadThreshold: Double
    var vadSilenceMs, maxChunkMs, maxPlaybackLagSec: Int
    var halfDuplex, preventSpeakerEcho, diagnostics: Bool
    var ttsPlayback: String
}

struct Voice: Codable, Identifiable {
    let id, name: String
}

struct Installation: Codable {
    let bytes: Int64
    let count: Int
    var size: String { ByteCountFormatter.string(fromByteCount: bytes, countStyle: .file) }
}

struct Initial: Decodable {
    var settings: ClientConfiguration
    let korean: Bool
    let voices: [String: [Voice]]
    let installation: Installation
    let root: String
}

struct Session {
    var state = "Connecting"
    var epoch = UUID()
    var remote = false
    var folder: String?
    var level: Double = 0
    var muted = false
    var backlog = 0
    var stopping = false
}

struct Line: Identifiable {
    let id = UUID()
    let time = Date()
    let epoch: UUID
    let index: Int
    var direction: Int
    let name: String
    let folder: String?
    let microphone: Bool
    var conversation: UUID?
    var recognized = false
    var finalized = false
    var warning = ""
    var language = ""
    var source = ""
    var text = ""
    var status = ""
    var skipped = false
    var summary: String { (skipped ? "⏭ " : "") + status }
}

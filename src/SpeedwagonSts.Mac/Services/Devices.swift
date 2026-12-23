import CoreAudio
import Foundation

struct Device: Codable, Identifiable {
    let Id: String
    let Name: String
    let IsDefault: Bool
    let Personal: Bool
    var id: String { Id }
}

private func property(_ selector: AudioObjectPropertySelector,
                      _ scope: AudioObjectPropertyScope = kAudioObjectPropertyScopeGlobal) -> AudioObjectPropertyAddress {
    AudioObjectPropertyAddress(mSelector: selector, mScope: scope, mElement: kAudioObjectPropertyElementMain)
}

private func string(_ device: AudioObjectID, _ selector: AudioObjectPropertySelector) -> String? {
    var key = property(selector)
    var text: Unmanaged<CFString>?
    var size = UInt32(MemoryLayout.size(ofValue: text))
    guard AudioObjectGetPropertyData(device, &key, 0, nil, &size, &text) == noErr else { return nil }
    return text?.takeRetainedValue() as String?
}

func devices(input: Bool) -> [Device] {
    let system = AudioObjectID(kAudioObjectSystemObject)
    var key = property(input ? kAudioHardwarePropertyDefaultInputDevice : kAudioHardwarePropertyDefaultOutputDevice)
    var preferred = AudioObjectID(0)
    var size = UInt32(MemoryLayout<AudioObjectID>.size)
    AudioObjectGetPropertyData(system, &key, 0, nil, &size, &preferred)
    key = property(kAudioHardwarePropertyDevices)
    guard AudioObjectGetPropertyDataSize(system, &key, 0, nil, &size) == noErr, size > 0 else { return [] }
    var ids = [AudioObjectID](repeating: 0, count: Int(size) / MemoryLayout<AudioObjectID>.size)
    guard AudioObjectGetPropertyData(system, &key, 0, nil, &size, &ids) == noErr else { return [] }
    key = property(kAudioDevicePropertyStreams, input ? kAudioDevicePropertyScopeInput : kAudioDevicePropertyScopeOutput)
    return ids.compactMap { device in
        guard AudioObjectGetPropertyDataSize(device, &key, 0, nil, &size) == noErr, size > 0,
              let id = string(device, kAudioDevicePropertyDeviceUID),
              let name = string(device, kAudioObjectPropertyName) else { return nil }
        var kind = property(kAudioDevicePropertyTransportType)
        var transport: UInt32 = 0
        var length = UInt32(MemoryLayout.size(ofValue: transport))
        AudioObjectGetPropertyData(device, &kind, 0, nil, &length, &transport)
        let local: [UInt32] = [kAudioDeviceTransportTypeBuiltIn, kAudioDeviceTransportTypeBluetooth,
                               kAudioDeviceTransportTypeBluetoothLE, kAudioDeviceTransportTypeUSB]
        return Device(Id: id, Name: name, IsDefault: preferred == device, Personal: local.contains(transport))
    }
}

@_cdecl("sw_devices")
public func listDevices(_ input: Int32) -> UnsafeMutablePointer<CChar>? {
    let data = try? JSONEncoder().encode(devices(input: input != 0))
    return strdup(String(decoding: data ?? Data("[]".utf8), as: UTF8.self))
}

@_cdecl("sw_free")
public func releaseString(_ string: UnsafeMutableRawPointer?) { free(string) }

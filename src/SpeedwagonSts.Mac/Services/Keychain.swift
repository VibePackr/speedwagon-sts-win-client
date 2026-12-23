import Foundation
import Security

private func query(_ target: UnsafePointer<CChar>) -> [String: Any] {
    [kSecClass as String: kSecClassGenericPassword,
     kSecAttrService as String: "Speedwagon STS",
     kSecAttrAccount as String: String(cString: target)]
}

@_cdecl("sw_key_read")
public func keyRead(_ target: UnsafePointer<CChar>) -> UnsafeMutablePointer<CChar>? {
    var search = query(target)
    search[kSecReturnData as String] = true
    var item: CFTypeRef?
    guard SecItemCopyMatching(search as CFDictionary, &item) == errSecSuccess,
          let data = item as? Data, let text = String(data: data, encoding: .utf8) else { return nil }
    return strdup(text)
}

@_cdecl("sw_key_write")
public func keyWrite(_ target: UnsafePointer<CChar>, _ value: UnsafePointer<CChar>?) -> OSStatus {
    var search = query(target)
    guard let value else {
        let code = SecItemDelete(search as CFDictionary)
        return code == errSecItemNotFound ? errSecSuccess : code
    }
    let data = Data(String(cString: value).utf8)
    let code = SecItemUpdate(search as CFDictionary, [kSecValueData as String: data] as CFDictionary)
    guard code == errSecItemNotFound else { return code }
    search[kSecValueData as String] = data
    return SecItemAdd(search as CFDictionary, nil)
}

import SwiftUI

@MainActor private var client: Client?

@_cdecl("sw_run")
@MainActor public func launch(_ initial: UnsafePointer<CChar>, _ callback: @escaping SendCommand) {
    do {
        let initial = try JSONDecoder().decode(Initial.self, from: Data(String(cString: initial).utf8))
        client = Client(initial, callback)
        SpeedwagonApp.main()
    } catch {
        NSLog("Speedwagon STS: %@", String(describing: error))
        NSAlert(error: error).runModal()
    }
}

@_cdecl("sw_post")
public func post(_ message: UnsafePointer<CChar>) {
    let data = Data(String(cString: message).utf8)
    DispatchQueue.main.async { client?.receive(data) }
}

private class AppDelegate: NSObject, NSApplicationDelegate {
    func applicationDidFinishLaunching(_ notification: Notification) {
        NSApp.setActivationPolicy(.regular)
        NSApp.activate(ignoringOtherApps: true)
    }
    func applicationShouldTerminateAfterLastWindowClosed(_ sender: NSApplication) -> Bool { true }
}

private struct SpeedwagonApp: App {
    @NSApplicationDelegateAdaptor(AppDelegate.self) var delegate
    @State private var model = client!

    var body: some Scene {
        Window("Speedwagon STS", id: "main") {
            ContentView(model: model)
                .onChange(of: model.settings) { model.send("save") }
                .onDisappear {
                    for id in model.sessions.keys { model.send("failed", id) }
                }
        }
        .defaultSize(width: 640, height: 580)
        .windowStyle(.hiddenTitleBar)
        .windowResizability(.contentMinSize)
        Settings { SettingsView(model: model) }
    }
}

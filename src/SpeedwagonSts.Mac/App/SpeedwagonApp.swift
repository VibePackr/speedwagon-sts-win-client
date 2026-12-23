import SwiftUI

@MainActor private var client: Client?

@_cdecl("sw_run")
@MainActor public func launch(_ initial: UnsafePointer<CChar>, _ callback: @escaping SendCommand, _ frame: @escaping SendFrame) {
    do {
        let initial = try JSONDecoder().decode(Initial.self, from: Data(String(cString: initial).utf8))
        client = Client(initial, frame: frame, callback)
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
        Window(model.t("대화 보고서", "Conversation report"), id: "report") {
            ReportView(model: model)
        }.defaultSize(width: 666, height: 690).windowResizability(.contentMinSize)
        Window("Speedwagon Board", id: "board") {
            BoardView(model: model)
        }.defaultSize(width: 960, height: 624).windowResizability(.contentMinSize)
        Settings { SettingsView(model: model) }
    }
}

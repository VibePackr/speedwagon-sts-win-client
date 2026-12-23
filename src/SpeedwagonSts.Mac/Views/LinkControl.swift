import SwiftUI

struct LinkControl: View {
    let model: Client
    @State private var target = ""
    @State private var confirm = false
    @State private var copied = false
    private var links: BoardLinks { model.links }
    private var t: (String, String) -> String { model.t }

    var body: some View {
        HStack(spacing: 7) {
            if links.active {
                if links.viewURL.isEmpty {
                    ProgressView().controlSize(.small)
                    Text(t("링크 준비 중", "Opening link"))
                } else {
                    Label("\(links.peers)", systemImage: "person.2.fill").monospacedDigit()
                    Menu {
                        Button(t("보기 전용 링크 복사", "Copy viewer link")) { copy(links.viewURL) }
                        Button(t("함께 그리기 링크 복사", "Copy drawing link")) { copy(links.drawURL) }
                    } label: {
                        Label(copied ? t("복사됨", "Copied") : t("초대 링크", "Invite"), systemImage: "link")
                    }.fixedSize()
                }
                Button(t("공유 종료", "End link")) { model.stopSharing() }.buttonStyle(KeyStyle(active: true, stop: true))
            } else {
                Menu {
                    Button(t("인터넷 링크…", "Internet link…")) { select("internet") }
                    Section(t("신뢰하는 로컬 네트워크", "Trusted local network")) {
                        ForEach(links.addresses, id: \.self) { address in
                            Button(address) { select(address) }
                        }
                    }
                    Button(t("네트워크 새로 고침", "Refresh networks")) { model.send("networks") }
                } label: { Label(t("링크 공유", "Share link"), systemImage: "link") }.fixedSize()
            }
        }
        .onAppear { model.send("networks") }
        .alert(t("보드 링크 공유", "Share this board"), isPresented: $confirm) {
            Button(t("취소", "Cancel"), role: .cancel) { }
            Button(t("공유 시작", "Start sharing")) { model.shareBoard(target) }
        } message: {
            let channel = target == "internet" ?
                t("Cloudflare 임시 터널을 통해 보드 화면과 필기가 전송됩니다. 민감한 자료는 공유하지 마세요.",
                  "Board images and pen strokes travel via a temporary Cloudflare tunnel. Avoid sensitive material.") :
                t("로컬 네트워크의 HTTP 연결은 암호화되지 않습니다. 신뢰하는 네트워크에서만 사용하세요.",
                  "Local HTTP links are unencrypted. Use a trusted network only.")
            Text(channel + "\n\n" + t("링크를 가진 누구나 보드를 볼 수 있습니다. 함께 그리기 링크는 필기도 허용합니다. 공유 종료 시 두 링크 모두 만료됩니다.",
                                       "Anyone with a link can see the board. Drawing links also allow pen input. Both expire when sharing stops."))
        }
        .alert(t("링크 공유 종료", "Sharing ended"), isPresented: Binding(get: { links.failure != nil },
                                                                  set: { if !$0 { links.failure = nil } })) {
            Button(t("확인", "OK")) { links.failure = nil }
        } message: { Text(links.failure ?? "") }
    }

    private func select(_ address: String) { target = address; confirm = true }

    private func copy(_ link: String) {
        guard !link.isEmpty else { return }
        NSPasteboard.general.clearContents()
        NSPasteboard.general.setString(link, forType: .string)
        copied = true
        Task { try? await Task.sleep(for: .seconds(2)); copied = false }
    }
}

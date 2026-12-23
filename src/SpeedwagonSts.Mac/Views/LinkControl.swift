import SwiftUI

struct LinkControl: View {
    let model: Client
    @State private var target = ""
    @State private var confirm = false
    @State private var copied = false
    @State private var roster = false
    @State private var captions = false
    @State private var withReplies = false
    private var links: BoardLinks { model.links }
    private var t: (String, String) -> String { model.t }

    var body: some View {
        HStack(spacing: 7) {
            if links.active {
                if links.viewURL.isEmpty {
                    ProgressView().controlSize(.small)
                    Text(t("링크 준비 중", "Opening link"))
                } else {
                    Button { roster.toggle() } label: {
                        Label("\(links.peers)", systemImage: "person.2.fill").monospacedDigit()
                    }.buttonStyle(KeyStyle()).help(t("참가자와 내 사진", "People and my photo"))
                        .popover(isPresented: $roster) { ParticipantList(model: model) }
                    Menu {
                        if links.grant == nil {
                            Button(t("자막만 공유…", "Share captions…")) { withReplies = false; captions = true }
                        }
                        if links.permit == nil {
                            Button(t("자막 공유 및 답변 허용…", "Share captions and allow replies…")) {
                                withReplies = true; captions = true
                            }.disabled(!model.canReply)
                            if !model.canReply { Text(t("답변은 로컬 엔진을 설치한 뒤 사용할 수 있습니다.", "Replies require installed local engines.")) }
                        } else {
                            Button(t("답변 중지", "Disable replies")) { model.offerCaptions(true) }
                        }
                        if links.grant != nil {
                            Divider()
                            Button(t("자막과 답변 모두 중지", "Stop captions and replies")) { model.offerCaptions(false) }
                        }
                    } label: {
                        Label(links.permit != nil ? t("답변 허용 중", "Replies on") :
                                links.grant != nil ? t("자막 공유 중", "Captions on") : t("자막과 답변", "Captions"),
                              systemImage: links.permit == nil ? "captions.bubble" : "bubble.left.and.bubble.right.fill")
                    }.fixedSize().foregroundStyle(links.grant == nil ? Finish.muted : Finish.teal)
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
        .alert(withReplies ? t("참가자 답변을 허용할까요?", "Allow participant replies?") :
                          t("통역 자막을 공유할까요?", "Share interpreted captions?"), isPresented: $captions) {
            Button(t("취소", "Cancel"), role: .cancel) { }
            Button(t("공유 시작", "Start sharing")) { model.offerCaptions(true, replies: withReplies) }
        } message: {
            let info = t("두 링크 모두에서 참가자가 이후의 마이크·앱 통역 자막을 선택해 읽거나 들을 수 있습니다. 민감한 내용은 공유하지 마세요.",
                         "Anyone with either link can read or listen to future interpreted microphone and app captions. Avoid sensitive material.")
            let replies = t("참가자의 글과 눌러서 말한 음성이 이 Mac에 전달됩니다. 이름과 발언 내용은 방에서 자막으로 공유되고 대화 기록과 보고서에 포함됩니다.",
                            "Guests can send text and short voice clips to this Mac. Their names and statements are shared as captions and included in the transcript and report.")
            Text(withReplies ? info + "\n\n" + replies : info)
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

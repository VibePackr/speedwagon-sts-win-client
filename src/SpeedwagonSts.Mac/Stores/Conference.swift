import Foundation

extension Client {
    var engineLocked: Bool { locked || links.grant != nil }
    var canReply: Bool { local && !needsModels && !jobs.contains("install") }

    func languageTitle(_ code: String) -> String {
        languages.first(where: { $0.code == code })?.title(korean: korean) ?? code
    }

    func extraLanguages(excluding source: String) -> [String] {
        guard local else { return [] }
        return languages.map(\.code).filter { $0 != source && $0 != "ko" && $0 != "en" && selectedLanguages.contains($0) }
    }

    func offerCaptions(_ enabled: Bool, replies: Bool = false) {
        guard let room = links.room else { return }
        let grant = enabled ? (links.grant ?? UUID().uuidString) : nil
        let permit = enabled && replies && canReply ? (links.permit ?? UUID().uuidString) : nil
        if links.grant != grant { links.listeners = [] }
        if links.permit != permit { links.speaking = ""; links.latestReply = nil }
        links.grant = grant
        links.permit = permit
        var fields: [String: Any] = ["room": room]
        if let grant { fields["grant"] = grant }
        if let permit { fields["permit"] = permit }
        send("offerCaptions", -1, fields)
        if permit == nil { finishIfIdle() }
    }

    func finishIfIdle() {
        guard sessions.isEmpty, links.permit == nil, let span = conversation else { return }
        conversation = nil
        if let input = span.finish(history) {
            let report = MeetingReport(input, korean: korean)
            reports.insert(report, at: 0)
            if reports.count > 10 { reports.removeLast().cancel() }
            report.write()
        }
    }

    func numberWarning(_ line: Line) -> String {
        let warning = CaptionCheck.warning(line.source, line.text, korean: korean)
        guard !warning.isEmpty, !line.quantities.isEmpty,
              CaptionConversion.read(line.text) == line.quantities else { return warning }
        return CaptionCheck.warning(SpokenNumbers.normalize(line.source), SpokenNumbers.normalize(line.text), korean: korean)
    }

    // An utterance recognized before sharing started or in a previous room
    // stays private, even when the translation completes after permission changes.
    func shareCaption(_ line: Line, from: String, to: String) {
        guard ["ko", "en"].contains(from), ["ko", "en"].contains(to), from != to else { return }
        var fields: [String: Any] = ["row": line.id.uuidString, "source": line.source, "from": from,
                                     "to": to, "translation": line.text, "targets": line.targets]
        if let grant = line.captionGrant, grant == links.grant {
            fields["grant"] = grant
            fields["hints"] = converter.sharedValues(line.quantities)
        }
        guard !line.targets.isEmpty || fields["grant"] != nil else { return }
        send("caption", -1, fields)
    }

    func receiveReply(_ data: [String: Any]) {
        guard local, let permit = links.permit, data["permit"] as? String == permit,
              let grant = links.grant, data["grant"] as? String == grant,
              let guest = data["guest"] as? String, let name = data["name"] as? String,
              let source = data["text"] as? String, !source.isEmpty,
              let from = data["code"] as? String, languages.contains(where: { $0.code == from }) else { return }
        if conversation == nil { conversation = ConversationSpan() }
        let to = from == "ko" ? "en" : from == "en" || korean ? "ko" : "en"
        var line = Line(epoch: UUID(), index: 0, direction: -1, name: name, folder: nil, microphone: false,
                        conversation: conversation?.id)
        line.guestID = guest
        line.guestTarget = to
        line.captionGrant = grant
        line.recognized = true
        fairyReaction.show(.focused)
        line.source = source
        line.language = from + " → " + to
        line.status = data["voice"] as? Bool == true ? t("참가자 음성", "Voice reply") : t("참가자 글", "Text reply")
        line.quantities = CaptionConversion.read(source)
        line.targets = extraLanguages(excluding: from)
        if history.count >= 50000 { history.removeFirst(1000) }
        history.append(line)
        links.latestReply = line.id
        send("guestCaption", -1, ["row": line.id.uuidString, "source": source, "from": from, "to": to,
                                   "targets": line.targets, "grant": grant, "permit": permit, "guest": guest,
                                   "hints": converter.sharedValues(line.quantities)])
    }

    func receiveCaption(_ data: [String: Any]) {
        guard let row = data["row"] as? String, let uuid = UUID(uuidString: row),
              let index = history.lastIndex(where: { $0.id == uuid }),
              let code = data["code"] as? String, let text = data["text"] as? String else { return }
        var line = history[index]
        if code == line.guestTarget && !line.finalized {
            fairyReaction.show(text.isEmpty ? .teary : .hearts)
            line.text = text
            line.finalized = true
            if text.isEmpty { line.status += t(" · 번역 지연으로 원문 표시", " · Translation unavailable") }
            else if line.language.hasPrefix("ko ") || line.language.hasPrefix("en ") { line.warning = numberWarning(line) }
        } else if line.targets.contains(code), line.subtitles[code] == nil {
            line.subtitles[code] = text
        } else { return }
        history[index] = line
    }
}

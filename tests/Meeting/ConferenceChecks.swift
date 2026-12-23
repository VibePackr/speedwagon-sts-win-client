import Foundation

@MainActor enum ConferenceChecks {
    static func check(_ settings: Initial) throws {
        var initial = settings
        initial.languages = [.init(code: "ko", name: "Korean"), .init(code: "en", name: "English"),
                             .init(code: "ja", name: "Japanese"), .init(code: "es", name: "Spanish")]
        let client = Client(initial) { _ in }
        let room = "test"
        client.links.room = room
        client.selectedLanguages = ["ja", "es", "ko"]
        client.start(1)
        func event(_ kind: String, _ data: [String: Any], id: Int = 1) throws {
            let item: [String: Any] = ["kind": kind, "id": id, "value": data]
            client.receive(try JSONSerialization.data(withJSONObject: item))
        }
        let original = "The wall is six feet tall."
        try event("event", ["type":"transcript","chunk_index":1,"text":original,"language":"en"])
        client.offerCaptions(true, replies: true)
        try event("event", ["type":"translation","chunk_index":1,"text":"벽 높이는 6피트입니다.",
                             "source_lang":"en","target_lang":"ko"])
        guard let row = client.history.last, let grant = client.links.grant, let permit = client.links.permit,
              row.source == original, row.warning.isEmpty, row.quantities.first?.unit == "ft",
              row.captionGrant == nil, row.targets == ["ja","es"] else { print("FAIL · private row or quantity"); exit(1) }
        try event("caption", ["row":row.id.uuidString,"code":"ja","text":"高さは6フィートです。"])
        try event("caption", ["row":row.id.uuidString,"code":"ja","text":"duplicate"])
        try event("caption", ["row":row.id.uuidString,"code":"fr","text":"unselected"])
        guard client.history.last?.subtitles == ["ja":"高さは6フィートです。"] else { exit(1) }
        try event("event", ["type":"transcript","chunk_index":2,"text":"","raw_text":"50 dollars","language":"en"])
        guard client.history.last?.quantities.isEmpty == true && client.history.last?.targets.isEmpty == true else { exit(1) }
        try event("event", ["type":"transcript","chunk_index":3,"text":"2 boxes, six feet each.","language":"en"])
        try event("event", ["type":"translation","chunk_index":3,"text":"상자 3개, 각 6피트.","source_lang":"en","target_lang":"ko"])
        guard client.history.last?.warning.isEmpty == false, client.history.last?.captionGrant == grant else { exit(1) }
        func reply(_ id: String, _ name: String, _ voice: Bool, _ key: String, _ channel: String = "test") throws {
            let payload: [String: Any] = ["grant":grant,"permit":key,"guest":id,"name":name,"code":"en",
                                           "text":"It costs fifty dollars.","voice":voice]
            try event("board", ["type":"reply","room":channel,"data":payload])
        }
        try reply("1", "Alex", false, permit)
        guard let guest = client.history.last, guest.guestTarget == "ko", guest.quantities.first?.amount == 50 else { exit(1) }
        try event("caption", ["row":guest.id.uuidString,"code":"ko","text":"50달러입니다."])
        try reply("2", "Sam", true, permit)
        client.offerCaptions(true)
        try reply("3", "Expired", true, permit)
        try reply("3", "Expired", false, permit, "other")
        guard client.history.count == 5, client.history.last?.guestID == "2",
              client.history[3].finalized && client.history[3].warning.isEmpty else { print("FAIL · guest reply"); exit(1) }
        try event("stopped", [:])
        guard let report = client.reports.first, report.input.rows.count == 4, client.links.grant == nil,
              report.input.transcript(korean: true).contains("[참가자 Alex] 50달러입니다."),
              report.input.transcript(korean: true).contains("[참가자 Sam]") else { print("FAIL · attribution"); exit(1) }
        report.cancel()
        client.stopSharing()
        guard client.links.people.isEmpty, client.links.latestReply == nil else { exit(1) }
        print("PASS · private pre-share rows, translations, stale grants, voice and text guests, report attribution")
    }
}

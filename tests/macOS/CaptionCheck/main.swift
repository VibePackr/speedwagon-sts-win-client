import Foundation

let samples = [
    ("12월 23일에 59,800원입니다.", "It is KRW 59,800 on December 23.", false),
    ("예약은 3월 8일입니다.", "The reservation is for March 9.", true),
    ("비용은 2만 원입니다.", "It costs 20,000 won.", false),
    ("예산은 120달러입니다.", "The budget is 120 euros.", true),
    ("5개를 주문했어요.", "I ordered 50.", true),
    ("12.5퍼센트", "12.5%", false),
    ("오늘 날씨가 좋습니다.", "It's a nice day.", false),
    ("2026년 12월 23일", "December 23, 2026", false),
]
var failures = 0
for (a, b, warning) in samples {
    let message = CaptionCheck.warning(a, b, korean: true)
    if warning == message.isEmpty { failures += 1; print("FAIL · \(a) / \(b) · \(message)") }
}
if failures > 0 { exit(1) }
print("PASS · \(samples.count) number, amount and date checks")

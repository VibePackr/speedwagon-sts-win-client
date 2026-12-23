import SwiftUI

struct ConversionDrawer: View {
    @Bindable var desk: Converter
    let korean: Bool
    @State private var copied: String?
    @FocusState private var typing: Bool
    private func t(_ ko: String, _ en: String) -> String { korean ? ko : en }

    var body: some View {
        VStack(spacing: 10) {
            HStack {
                Label(t("환율 · 단위 변환", "Converter"), systemImage: "arrow.left.arrow.right")
                    .font(.system(size: 14, weight: .bold))
                Spacer()
                Button { desk.open = false } label: { Image(systemName: "xmark").frame(width: 20, height: 20) }
                    .buttonStyle(.plain).foregroundStyle(Finish.muted)
                    .accessibilityLabel(t("변환기 닫기", "Close converter"))
            }
            Picker(t("변환 종류", "Conversion"), selection: $desk.currency) {
                Text(t("환율", "Currency")).tag(true)
                Text(t("도량형", "Units")).tag(false)
            }.labelsHidden().pickerStyle(.segmented)

            ScrollView {
                VStack(alignment: .leading, spacing: 9) {
                    if !desk.currency {
                        Picker(t("종류", "Type"), selection: $desk.group) {
                            ForEach(DimensionGroup.allCases) { group in
                                Text(group.title(korean: korean)).tag(group)
                            }
                        }
                    }
                    numberCard(source: true)
                    HStack(spacing: 8) {
                        Button { desk.swapUnits() } label: {
                            Image(systemName: "arrow.up.arrow.down").fontWeight(.semibold)
                        }.buttonStyle(KeyStyle()).accessibilityLabel(t("변환 방향 바꾸기", "Swap units"))
                            .help(t("입력값을 유지하고 방향만 바꿉니다.", "Swap units and keep the input value."))
                        if desk.currency, let quote = desk.quote {
                            Text("1 \(desk.draft.source) ≈ \(ConversionNumber.format(quote, digits: 8)) \(desk.draft.target)")
                                .font(.caption.monospacedDigit()).foregroundStyle(Finish.muted)
                                .lineLimit(1).minimumScaleFactor(0.8)
                        } else if !desk.currency {
                            Text(t("기기에서 바로 계산", "Calculated on this Mac")).font(.caption).foregroundStyle(Finish.muted)
                        }
                        Spacer(minLength: 0)
                    }
                    numberCard(source: false)
                    if let error = warning {
                        Text(error).font(.callout).foregroundStyle(Color(red: 0.53, green: 0.29, blue: 0.02))
                            .fixedSize(horizontal: false, vertical: true)
                    }
                    if desk.currency { rateInfo }
                }
                .padding(.horizontal, 3).padding(.bottom, 4)
            }.scrollIndicators(.automatic)
            Divider()
            Toggle(t("자막 자동 환산", "Convert captions automatically"), isOn: $desk.automatic)
                .toggleStyle(.switch).controlSize(.small).font(.callout.weight(.medium))
                .frame(maxWidth: .infinity, alignment: .leading)
                .help(t("원문에서 수치와 단위를 찾습니다. 금액이 나오면 ECB 기준 환율표만 조회합니다.",
                        "Detect measurements in the original speech. Currency amounts trigger an ECB rate table request only."))
        }
        .padding(.vertical, 13).padding(.horizontal, 14)
        .background(InsetSurface(radius: 18))
        .onAppear { if desk.currency && !desk.manual { desk.book.request() } }
        .onChange(of: desk.currency) {
            copied = nil
            if desk.currency && !desk.manual { desk.book.request() }
        }
        .onChange(of: desk.draft.amount) { copied = nil }
        .onChange(of: desk.draft.target) { copied = nil }
    }

    private func units(source: Bool) -> some View {
        Picker(t(source ? "입력 단위" : "결과 단위", source ? "From" : "To"),
               selection: Binding(get: { source ? desk.draft.source : desk.draft.target },
                                  set: { desk.choose($0, source: source) })) {
            if desk.currency {
                let locale = Locale(identifier: korean ? "ko_KR" : "en_US")
                ForEach(desk.codes, id: \.self) { code in
                    Text(code + " · " + (locale.localizedString(forCurrencyCode: code) ?? code)).tag(code)
                }
            } else {
                ForEach(desk.group.units) { unit in
                    Text(unit.title(korean: korean)).tag(unit.id)
                }
            }
        }.labelsHidden().frame(maxWidth: .infinity).accessibilityLabel(t(source ? "입력 단위" : "결과 단위", source ? "From" : "To"))
    }

    private func numberCard(source: Bool) -> some View {
        VStack(alignment: .leading, spacing: 5) {
            units(source: source)
            HStack(spacing: 6) {
                if source {
                    TextField("0", text: $desk.draft.amount).textFieldStyle(.plain)
                        .accessibilityLabel(t("변환할 값", "Value to convert"))
                        .font(.system(size: 22, weight: .semibold, design: .rounded).monospacedDigit())
                        .focused($typing).onSubmit { typing = false }
                    if !desk.draft.amount.isEmpty {
                        Button {
                            desk.draft.amount = ""
                            typing = true
                        } label: { Image(systemName: "xmark.circle.fill") }
                        .foregroundStyle(Finish.muted).buttonStyle(.plain).accessibilityLabel(t("입력 지우기", "Clear input"))
                    }
                } else {
                    let result = desk.output
                    Text(result ?? "—")
                        .font(.system(size: 22, weight: .bold, design: .rounded).monospacedDigit())
                        .foregroundStyle(Finish.teal).lineLimit(1).minimumScaleFactor(0.55)
                        .textSelection(.enabled).frame(maxWidth: .infinity, alignment: .leading)
                    Button {
                        guard let value = result else { return }
                        NSPasteboard.general.clearContents()
                        if NSPasteboard.general.setString(value, forType: .string) { copied = value }
                    } label: {
                        Image(systemName: copied != nil && copied == result ? "checkmark" : "doc.on.doc")
                    }.buttonStyle(KeyStyle()).disabled(result == nil).accessibilityLabel(t("결괏값 복사", "Copy result"))
                }
            }.frame(minHeight: 28).padding(.horizontal, 4)
        }.padding(9).background(InsetSurface(radius: 12, mint: !source, depth: 1.6))
    }

    private var warning: String? {
        if !desk.draft.amount.isEmpty, ConversionNumber.parse(desk.draft.amount) == nil {
            return t("숫자와 소수점을 확인하세요. 쉼표는 세 자리마다 씁니다.", "Check the number. Use a decimal point and commas for thousands.")
        }
        if !desk.currency, desk.group == .temperature, !desk.draft.amount.isEmpty && desk.output == nil {
            return t("절대 영도보다 낮은 온도입니다.", "Temperature is below absolute zero.")
        }
        if desk.currency && desk.manual && desk.quote == nil { return t("0보다 큰 환율을 입력하세요.", "Enter a positive rate.") }
        return nil
    }

    private var rateInfo: some View {
        let book = desk.book
        return VStack(alignment: .leading, spacing: 6) {
            if desk.manual {
                HStack {
                    Text("1 \(desk.draft.source) =")
                    TextField(t("직접 입력", "Rate"), text: $desk.rateText)
                        .textFieldStyle(.roundedBorder).accessibilityLabel(t("직접 입력 환율", "Custom rate"))
                    Text(desk.draft.target)
                }.font(.callout)
                Text(t("직접 입력한 환율은 이 계산에만 적용됩니다.", "Your rate applies only in this calculator."))
                    .font(.caption).foregroundStyle(Finish.muted)
            } else {
                HStack {
                    Link(destination: ExchangeTable.source) {
                        Text(book.table.map { "ECB · " + $0.day } ?? t("ECB 기준 환율", "ECB reference rates"))
                            .underline().font(.callout.weight(.medium))
                    }.help(t("유럽중앙은행 원문 보기", "Open the European Central Bank website"))
                    if book.cached { Text(t("저장된 값", "Saved")).font(.caption).foregroundStyle(.orange) }
                    Spacer()
                    if book.updating { ProgressView().controlSize(.small) }
                    else {
                        Button { Task { await book.refresh(force: true) } } label: { Image(systemName: "arrow.clockwise") }
                            .buttonStyle(KeyStyle()).accessibilityLabel(t("환율 새로 고침", "Refresh rates"))
                    }
                }
                if book.failed || (book.table != nil && desk.quote == nil) {
                    Text(book.cached ? t("갱신 실패 · 표시된 날짜를 확인하세요.", "Refresh failed. Check the date.") :
                        t("환율을 가져오지 못했습니다. 다시 시도하거나 직접 입력하세요.", "No rate available. Refresh or enter one below."))
                        .foregroundStyle(Color(red: 0.53, green: 0.29, blue: 0.02)).fixedSize(horizontal: false, vertical: true)
                } else {
                    Text(t("영업일 기준 참고용 · 환전 수수료 제외", "Working-day reference · fees excluded"))
                        .foregroundStyle(Finish.muted)
                }
            }
            Toggle(t("환율 직접 입력", "Use a custom rate"), isOn: $desk.manual)
                .onChange(of: desk.manual) { if !desk.manual { desk.book.request() } }
        }.font(.caption)
    }
}

/// A caption hint is a button so the listener can immediately change the unit
/// without retyping. Values never enter the audio, transcript, or report.
struct CaptionValues: View {
    let items: [CaptionQuantity]
    let desk: Converter
    let korean: Bool
    var compact = false

    var body: some View {
        if desk.automatic && !items.isEmpty {
            VStack(alignment: .leading, spacing: 5) {
                ForEach(items.prefix(compact ? 1 : 6), id: \.self) { item in
                    if let label = desk.caption(item, korean: korean) {
                        if compact {
                            Text(label).lineLimit(1).minimumScaleFactor(0.8)
                        } else {
                            Button { desk.inspect(item) } label: {
                                HStack(spacing: 6) {
                                    Image(systemName: item.group == nil ? "banknote" : "ruler")
                                    Text(label).fixedSize(horizontal: false, vertical: true)
                                    Image(systemName: "chevron.right").font(.caption2)
                                }
                                .padding(.vertical, 5).padding(.horizontal, 9)
                                .background(Finish.wash, in: RoundedRectangle(cornerRadius: 8))
                            }.buttonStyle(.plain)
                                .help(korean ? "오른쪽 변환기에서 확인" : "Open in converter")
                        }
                    }
                }
                if !compact && items.contains(where: { $0.group == nil }), let table = desk.book.table {
                    Text("ECB · " + table.day + (desk.book.cached ? (korean ? " · 저장된 값" : " · Saved") : ""))
                        .font(.caption2).foregroundStyle(Finish.muted)
                }
            }
            .font(.system(size: 12, weight: .semibold, design: .rounded).monospacedDigit())
            .foregroundStyle(Finish.teal)
            .onChange(of: items, initial: true) {
                if items.contains(where: { $0.group == nil }) { desk.book.request() }
            }
        }
    }
}

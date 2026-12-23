#!/usr/bin/env bash
set -euo pipefail
cd "$(dirname "$0")/.."
mode="${1:-run}"
mac=src/SpeedwagonSts.Mac
app="$PWD/dist/Speedwagon STS.app"
out="$app/Contents/MacOS"
exe="$out/SpeedwagonSTS"
case "$mode" in
    run|--debug|--verify|--logs|--telemetry|--build|--test|--test-local|--test-report|--test-dialogue|--test-languages) ;;
    *) echo "Usage: $0 [--build|--test|--test-local|--test-report|--test-dialogue|--test-languages|--verify|--debug|--logs|--telemetry]" >&2; exit 2 ;;
esac
mkdir -p .build dist
export CLANG_MODULE_CACHE_PATH="$PWD/.build/clang"
export DOTNET_CLI_HOME="$PWD/.build/home" NUGET_PACKAGES="$PWD/.build/packages"
export DOTNET_CLI_TELEMETRY_OPTOUT=1 DOTNET_NOLOGO=1 DOTNET_GENERATE_ASPNET_CERTIFICATE=false
if [[ "$mode" == --test || "$mode" == --test-report || "$mode" == --test-dialogue ]]; then
    swiftc -target arm64-apple-macos14.0 "$mac"/Models/{Measure,Settings}.swift "$mac/Services/ReportWriter.swift" "$mac/Services/ReportEvidence.swift" \
        "$mac/Services/ReportDocument.swift" tests/macOS/Report/main.swift -o .build/ReportTests
    .build/ReportTests "$mode"
    if [[ "$mode" == --test-report ]]; then exit 0; fi
    swiftc -target arm64-apple-macos14.0 "$mac"/Models/*.swift "$mac"/Stores/*.swift \
        "$mac"/Services/{BoardCapture,Devices,CaptionCheck,CaptionConversion,SpokenNumbers,ExchangeRates,ReportDocument,ReportEvidence,ReportWriter,Transcript}.swift \
        "$mac"/Views/{BoardView,ConsoleSurface,FairyMotion,LinkControl,Participants}.swift tests/macOS/Meeting/*.swift -o .build/MeetingTests
    .build/MeetingTests
    if command -v node >/dev/null 2>&1; then
        node tests/macOS/Meeting/RoomChecks.cjs
    else
        echo "SKIP · Node.js unavailable for browser microphone tests"
    fi
    swiftc "$mac/Services/CaptionCheck.swift" tests/macOS/CaptionCheck/main.swift -o .build/CaptionCheckTests
    .build/CaptionCheckTests
    swiftc "$mac/Services/ReadAloud.swift" tests/macOS/ReadAloud/main.swift -o .build/VoiceTests
    .build/VoiceTests
fi
stage="$(mktemp -d "$PWD/.build/stage.XXXXXX")"
trap 'rm -rf "$stage"' EXIT
bundle="$stage/Speedwagon STS.app"
bin="$bundle/Contents/MacOS"
res="$bundle/Contents/Resources"
mkdir -p "$bin" "$res"
dotnet publish "$mac" -c Release -r osx-arm64 --self-contained true --disable-build-servers \
    -p:DebugType=None -p:PublishSingleFile=true -o "$bin"
swiftc -target arm64-apple-macos14.0 -whole-module-optimization -emit-library -module-name SpeedwagonMac \
    -Xlinker -install_name -Xlinker @rpath/libSpeedwagonMac.dylib \
    "$mac"/*/*.swift -o "$bin/libSpeedwagonMac.dylib"
cp "$mac/Info.plist" "$bundle/Contents/"
cp LICENSE "$res/"
cp "$mac/Resources/Fairy.png" "$res/Fairy.png"
if [[ -f .local/Fairy.png ]] && ! cmp -s .local/Fairy.png "$res/Fairy.png"; then
    cp .local/Fairy.png "$res/CustomFairy.png"
fi
sips -s format icns src/SpeedwagonSts.Client/app.ico --out "$res/AppIcon.icns" >/dev/null
for library in "$bin"/*.dylib; do codesign --force --sign - "$library"; done
codesign --force --sign - "$bundle"
codesign --verify --strict "$bundle"
nm -gU "$bin/libSpeedwagonMac.dylib" | grep " _sw_run$" >/dev/null
# A .NET single-file app opens its own executable again for delayed assembly loads.
# Run tests in the signed staging bundle. Replacing a live app can break sign-in.
"$bin/SpeedwagonSTS" --test-access
case "$mode" in
    --test|--test-local|--test-languages) "$bin/SpeedwagonSTS" "$mode"; exit 0 ;;
    --test-dialogue) "$bin/SpeedwagonSTS" "$mode"; .build/MeetingTests --test-dialogue; exit 0 ;;
esac

gui_processes() {
    ps -axww -o pid=,command= | awk -v path="$1/Contents/MacOS/SpeedwagonSTS" '{
        id=$1; sub(/^[[:space:]]*[0-9]+[[:space:]]+/, "")
        if ($0 == path || index($0, path " -psn_") == 1) print id
    }'
}
live="$(gui_processes "$app")"
if [[ -n "$live" && "$mode" == --build ]]; then
    mkdir -p "$PWD/dist/Next"
    app="$PWD/dist/Next/Speedwagon STS.app"
    live="$(gui_processes "$app")"
    echo "Speedwagon STS is running. Saving the new build under dist/Next." >&2
elif [[ -n "$live" ]]; then
    # Relaunch modes have always stopped this checkout. Wait for exit before replacing files.
    for pid in $live; do kill "$pid"; done
    for ((attempt=0; attempt<50; attempt++)); do
        live="$(gui_processes "$app")"
        if [[ -z "$live" ]]; then break; fi
        sleep 0.1
    done
fi
if [[ -n "$live" ]]; then echo "Cannot replace the running app at $app" >&2; exit 1; fi
if [[ -d "$app" ]]; then mv "$app" "$stage/previous.app"; fi
mv "$bundle" "$app"
echo "$app"
case "$mode" in
    --build) ;;
    --debug) lldb -- "$exe" ;;
    --logs|--telemetry)
        /usr/bin/open -n "$app"
        /usr/bin/log stream --info --style compact --predicate 'process == "SpeedwagonSTS" OR subsystem == "io.github.vibepackr.speedwagon-sts"' ;;
    --verify)
        /usr/bin/open -n "$app"
        sleep 3
        pgrep -x SpeedwagonSTS ;;
    run) /usr/bin/open -n "$app" ;;
esac

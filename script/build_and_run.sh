#!/usr/bin/env bash
set -euo pipefail
cd "$(dirname "$0")/.."
mode="${1:-run}"
mac=src/SpeedwagonSts.Mac
app="$PWD/dist/Speedwagon STS.app"
out="$app/Contents/MacOS"
exe="$out/SpeedwagonSTS"
case "$mode" in
    run|--debug|--verify|--logs|--telemetry)
        # Only stop this checkout's GUI. Its engine supervisors watch for pipe closure.
        for pid in $(pgrep -x SpeedwagonSTS || true); do
            if [[ "$(ps -p "$pid" -o command=)" == "$exe" ]]; then kill "$pid"; fi
        done ;;
    --build|--test|--test-local|--test-report|--test-dialogue) ;;
    *) echo "Usage: $0 [--build|--test|--test-local|--test-report|--test-dialogue|--verify|--debug|--logs|--telemetry]" >&2; exit 2 ;;
esac
mkdir -p .build dist
export CLANG_MODULE_CACHE_PATH="$PWD/.build/clang"
export DOTNET_CLI_HOME="$PWD/.build/home" NUGET_PACKAGES="$PWD/.build/packages"
export DOTNET_CLI_TELEMETRY_OPTOUT=1 DOTNET_NOLOGO=1 DOTNET_GENERATE_ASPNET_CERTIFICATE=false
if [[ "$mode" == --test || "$mode" == --test-report || "$mode" == --test-dialogue ]]; then
    swiftc -target arm64-apple-macos14.0 "$mac/Models/Settings.swift" "$mac/Services/ReportWriter.swift" \
        "$mac/Services/ReportDocument.swift" tests/Report/main.swift -o .build/ReportTests
    .build/ReportTests "$mode"
    if [[ "$mode" == --test-report ]]; then exit 0; fi
    swiftc -target arm64-apple-macos14.0 "$mac"/Models/*.swift "$mac"/Stores/*.swift \
        "$mac"/Services/{BoardCapture,Devices,CaptionCheck,ReportDocument,ReportWriter,Transcript}.swift \
        "$mac"/Views/{BoardView,ConsoleSurface,LinkControl}.swift tests/Meeting/*.swift -o .build/MeetingTests
    .build/MeetingTests
    swiftc "$mac/Services/CaptionCheck.swift" tests/macOS/main.swift -o .build/CaptionCheckTests
    .build/CaptionCheckTests
    swiftc "$mac/Services/ReadAloud.swift" tests/ReadAloud/main.swift -o .build/VoiceTests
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
if [[ -f .local/Fairy.png ]]; then cp .local/Fairy.png "$res/Fairy.png"; fi
sips -s format icns src/SpeedwagonSts.Client/app.ico --out "$res/AppIcon.icns" >/dev/null
for library in "$bin"/*.dylib; do codesign --force --sign - "$library"; done
codesign --force --sign - "$bundle"
codesign --verify --strict "$bundle"
nm -gU "$bin/libSpeedwagonMac.dylib" | grep " _sw_run$" >/dev/null
if [[ -d "$app" ]]; then mv "$app" "$stage/previous.app"; fi
mv "$bundle" "$app"
echo "$app"
case "$mode" in
    --build) ;;
    --test|--test-local) "$exe" "$mode" ;;
    --test-dialogue) "$exe" "$mode"; .build/MeetingTests --test-dialogue ;;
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

#!/usr/bin/env bash
# Build a release from the current commit, independent of the working tree.
set -euo pipefail
cd "$(dirname "$0")/.."
revision="$(git rev-parse --verify HEAD)"
mkdir -p .build dist
stage="$(mktemp -d "$PWD/.build/release.XXXXXX")"
trap 'rm -rf "$stage"' EXIT
export COPYFILE_DISABLE=1
source_dir="$stage/source"
mkdir "$source_dir"
docs=(LICENSE docs/macOS/{README.md,README.ko.md,Guide.ko.md,Screenshots.md} script/install_board_tunnel.sh
      docs/macOS/images/{conversation,units,app-audio,mini,languages,board,participants,participant,mobile,report}.png)
git archive "$revision" -- "${docs[@]}" script/build_and_run.sh script/macOS-welcome.html.in \
    src/SpeedwagonSts.Mac src/SpeedwagonSts.Client/{Core,Resources,app.ico} | tar -x -C "$source_dir"
version="$(plutil -extract CFBundleShortVersionString raw "$source_dir/src/SpeedwagonSts.Mac/Info.plist")"
[[ "$version" =~ ^[0-9]+\.[0-9]+\.[0-9]+$ ]] || { echo "Invalid bundle version" >&2; exit 1; }
name="Speedwagon-STS-$version-macOS-arm64"
if [[ -e "dist/$name.zip" || -e "dist/$name.zip.sha256" ]]; then
    echo "Move the existing $name archive and checksum before rebuilding." >&2
    exit 1
fi

# The isolated build cannot pick up an existing executable, local artwork or untracked source files.
echo "Building $name from $revision"
"$source_dir/script/build_and_run.sh" --build
app="Speedwagon STS.app"
contents="$app/Contents"
package="$stage/$name"
mkdir "$package"
for path in "${docs[@]}"; do
    mkdir -p "$package/$(dirname "$path")"
    cp "$source_dir/$path" "$package/$path"
done
sed -e "s/@VERSION@/$version/g" -e "s/@COMMIT@/$revision/g" \
    "$source_dir/script/macOS-welcome.html.in" > "$package/시작하기.html"
mv "$source_dir/dist/$app" "$package/$app"

# Reject extra files, hidden folders, empty directories and links, including inside the app.
files=("${docs[@]}" 시작하기.html "$contents"/{Info.plist,_CodeSignature/CodeResources}
       "$contents"/MacOS/{SpeedwagonSTS,libSpeedwagonMac.dylib,libonnxruntime.dylib}
       "$contents"/Resources/{AppIcon.icns,Fairy.png,LICENSE})
check_files() {
    local root="$1" path
    for path in "${files[@]}"; do
        if [[ ! -f "$root/$path" || ! -s "$root/$path" ]]; then
            echo "Missing release file: $path" >&2
            exit 1
        fi
    done
    if [[ "$(find "$root" -type f | wc -l)" -ne "${#files[@]}" ]] ||
       [[ -n "$(find "$root" \( ! -type f ! -type d \) -o \( -type d -empty \))" ]]; then
        echo "Unexpected entries in the package. Check the release file list." >&2
        exit 1
    fi
    cmp "$source_dir/src/SpeedwagonSts.Mac/Resources/Fairy.png" "$root/$contents/Resources/Fairy.png"
    if LC_ALL=C grep -rFq "$HOME/" "$root"; then
        echo "A file contains a local home directory path." >&2
        exit 1
    fi
    codesign --verify --deep --strict "$root/$app"
}
check_files "$package"
ditto -c -k --norsrc --keepParent "$package" "$stage/$name.zip"
mkdir "$stage/check"
ditto -x -k "$stage/$name.zip" "$stage/check"
[[ "$(find "$stage/check" -mindepth 1 -maxdepth 1 | wc -l)" -eq 1 ]] || { echo "Extra ZIP entries" >&2; exit 1; }
unpacked="$stage/check/$name"
check_files "$unpacked"
diff -qr "$package" "$unpacked"
"$unpacked/$contents/MacOS/SpeedwagonSTS" --test-access
(cd "$stage" && shasum -a 256 "$name.zip" > "$name.zip.sha256")
mv "$stage/$name.zip" "$stage/$name.zip.sha256" dist/
echo "Verified ${#files[@]} files in dist/$name.zip"

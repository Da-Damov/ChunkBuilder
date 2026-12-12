#!/usr/bin/env bash
# Headless-сборка распространяемых артефактов ChunkBuilder.
# Только BCL-инструменты: dotnet SDK, python3 (для zip), sha256sum.
set -euo pipefail

root="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
dist="$root/artifacts/dist"
desktop="$root/src/ChunkBuilder.Desktop/ChunkBuilder.Desktop.csproj"
desktop_icon="$root/src/ChunkBuilder.Desktop/ChunkBuilderApp.ico"
ui_icon="$root/src/ChunkBuilder.Ui/Assets/Icon.png"
android="$root/src/ChunkBuilder.Android/ChunkBuilder.Android.csproj"

usage() {
    cat <<'EOF'
Использование: packaging/build-artifacts.sh <linux|windows|android|all|checksums>

  linux     artifacts/dist/ChunkBuilder-linux-x64.zip
  windows   artifacts/dist/ChunkBuilder-win-x64.zip
  android   artifacts/dist/android/ChunkBuilder-1.0-debug.apk
  all       все три артефакта
  checksums пересобрать artifacts/dist/SHA256SUMS.txt
EOF
}

zip_files() {
    local archive="$1" folder="$2"
    shift 2
    python3 - "$archive" "$folder" "$@" <<'PY'
import os
import sys
import zipfile

archive, folder = sys.argv[1], sys.argv[2]
names = sys.argv[3:]
with zipfile.ZipFile(archive, "w", zipfile.ZIP_DEFLATED, compresslevel=9) as out:
    for name in names:
        path = os.path.join(folder, name)
        if os.path.isdir(path):
            for dirpath, _dirnames, filenames in os.walk(path):
                for filename in sorted(filenames):
                    full = os.path.join(dirpath, filename)
                    out.write(full, os.path.relpath(full, folder))
        else:
            out.write(path, name)
PY
}

write_checksums() {
    (
        cd "$dist"
        files=()
        for f in *.zip; do
            if [[ -e "$f" ]]; then
                files+=("$f")
            fi
        done
        if [[ -d android ]]; then
            for f in android/*.apk; do
                if [[ -e "$f" ]]; then
                    files+=("$f")
                fi
            done
        fi
        if ((${#files[@]} > 0)); then
            sha256sum "${files[@]}"
        fi
    ) > "$dist/SHA256SUMS.txt"
}

prune_except() {
    local folder="$1"
    shift
    python3 - "$folder" "$@" <<'PY'
import os
import sys

folder = sys.argv[1]
keep = set(sys.argv[2:])
for name in os.listdir(folder):
    path = os.path.join(folder, name)
    if name not in keep and (os.path.isfile(path) or os.path.islink(path)):
        os.remove(path)
PY
}

publish_desktop() {
    local rid="$1" out="$2" exe="$3"
    rm -rf "$out"
    mkdir -p "$out"
    dotnet publish "$desktop" -c Release -r "$rid" --self-contained true \
        -p:PublishSingleFile=true \
        -p:EnableCompressionInSingleFile=true \
        -p:IncludeNativeLibrariesForSelfExtract=true \
        -p:DebugType=None \
        -p:DebugSymbols=false \
        -o "$out"
    # В self-contained single-file всё нужное уже внутри exe; остальное — мусор публикации.
    prune_except "$out" "$exe"
    # Встроенные пресеты и шаблоны читаются из папки программы (AppContext.BaseDirectory).
    cp -r "$root/Presets" "$out/Presets"
    if [[ -d "$root/Template" ]]; then
        cp -r "$root/Template" "$out/Template"
    fi
}

assert_file_magic() {
    python3 - "$1" "$2" <<'PY'
import sys

path, expected = sys.argv[1], sys.argv[2].encode().decode("unicode_escape").encode("latin-1")
with open(path, "rb") as f:
    if f.read(len(expected)) != expected:
        raise SystemExit("неверный заголовок файла: " + path)
PY
}

assert_zip_entries() {
    python3 - "$1" "${@:2}" <<'PY'
import sys
import zipfile

archive = sys.argv[1]
expected = sorted(sys.argv[2:])
with zipfile.ZipFile(archive) as z:
    names = sorted(z.namelist())
    if names != expected:
        raise SystemExit("состав архива " + archive + ": " + repr(names) + " вместо " + repr(expected))
    bad = z.testzip()
    if bad is not None:
        raise SystemExit("повреждённый entry: " + bad)
PY
}

assert_zip_contains() {
    python3 - "$1" "${@:2}" <<'PY'
import sys
import zipfile

archive = sys.argv[1]
with zipfile.ZipFile(archive) as z:
    names = set(z.namelist())
    for expected in sys.argv[2:]:
        if expected not in names:
            raise SystemExit("нет entry " + expected + " в " + archive)
    bad = z.testzip()
    if bad is not None:
        raise SystemExit("повреждённый entry: " + bad)
PY
}

build_linux() {
    local out="$dist/linux-x64"
    publish_desktop linux-x64 "$out" ChunkBuilderApp
    cp "$ui_icon" "$out/ChunkBuilder.png"

    cat > "$out/README.txt" <<'EOF'
ChunkBuilder — Linux x64, self-contained single-file.

Запуск:
  ./ChunkBuilderApp

Дополнительно: dotnet не требуется. Для установки ярлыка и иконки можно использовать
packaging/linux/install-launcher.sh (ожидает билд в artifacts/dist/linux-x64).

Рядом с ChunkBuilderApp лежат папки Presets (встроенные пресеты) и Template (шаблоны миров).
Свои пресеты и шаблоны кладутся в каталог данных ChunkBuilder.
EOF

    assert_file_magic "$out/ChunkBuilderApp" '\x7fELF'
    zip_files "$dist/ChunkBuilder-linux-x64.zip" "$out" ChunkBuilderApp ChunkBuilder.png README.txt Presets Template
    assert_zip_contains "$dist/ChunkBuilder-linux-x64.zip" ChunkBuilderApp ChunkBuilder.png README.txt \
        Presets/surface/preset.json Template/README.txt
    write_checksums
    echo "Готово: $dist/ChunkBuilder-linux-x64.zip"
}

build_windows() {
    local out="$dist/win-x64"
    publish_desktop win-x64 "$out" ChunkBuilderApp.exe

    cat > "$out/README.txt" <<'EOF'
ChunkBuilder — Windows x64, self-contained single-file.

Запуск:
  ChunkBuilderApp.exe

Дополнительно: .NET Runtime не требуется. Иконка exe встроена в билд.

Рядом с ChunkBuilderApp.exe лежат папки Presets (встроенные пресеты) и Template (шаблоны миров).
Свои пресеты и шаблоны кладутся в каталог данных ChunkBuilder.
EOF

    assert_file_magic "$desktop_icon" '\x00\x00\x01\x00'
    assert_file_magic "$out/ChunkBuilderApp.exe" 'MZ'
    zip_files "$dist/ChunkBuilder-win-x64.zip" "$out" ChunkBuilderApp.exe README.txt Presets Template
    assert_zip_contains "$dist/ChunkBuilder-win-x64.zip" ChunkBuilderApp.exe README.txt \
        Presets/surface/preset.json Template/README.txt
    write_checksums
    echo "Готово: $dist/ChunkBuilder-win-x64.zip"
}

build_android() {
    local out="$dist/android"
    local apk="$root/src/ChunkBuilder.Android/bin/Release/net11.0-android/com.chunkbuilder.app-Signed.apk"
    mkdir -p "$out"

    dotnet publish "$android" -c Release -f net11.0-android
    if [[ ! -f "$apk" ]]; then
        echo "APK не найден: $apk" >&2
        exit 1
    fi
    cp "$apk" "$out/ChunkBuilder-1.0-debug.apk"

    cat > "$out/README.txt" <<'EOF'
ChunkBuilder — Android APK, versionCode 1, versionName 1.0.

minSdkVersion 24, targetSdkVersion 37, Universal ABI: armeabi-v7a + arm64-v8a.
Подпись: Android Debug (CN=Android Debug) — для боковой установки,
не для публикации в магазин. Релизный keystore не предоставлен.

Установка: adb install ChunkBuilder-1.0-debug.apk
EOF

    assert_zip_contains "$out/ChunkBuilder-1.0-debug.apk" \
        META-INF/MANIFEST.MF AndroidManifest.xml classes.dex \
        lib/armeabi-v7a/libSkiaSharp.so lib/armeabi-v7a/libmonodroid.so \
        lib/arm64-v8a/libSkiaSharp.so lib/arm64-v8a/libmonodroid.so \
        assets/Presets/surface/preset.json assets/Template/README.txt
    write_checksums
    echo "Готово: $out/ChunkBuilder-1.0-debug.apk"
}

case "${1:-}" in
    linux) build_linux ;;
    windows) build_windows ;;
    android) build_android ;;
    all) build_linux; build_windows; build_android ;;
    checksums) write_checksums ;;
    *) usage; exit 5 ;;
esac

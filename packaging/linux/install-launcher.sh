#!/usr/bin/env bash
set -euo pipefail

root="$(cd "$(dirname "${BASH_SOURCE[0]}")/../.." && pwd)"
exe="$root/artifacts/dist/linux-x64/ChunkBuilderApp"
icon="$root/artifacts/dist/linux-x64/ChunkBuilder.png"

if [[ ! -x "$exe" ]]; then
    echo "Сначала соберите билд:" >&2
    echo "  ./packaging/build-artifacts.sh linux" >&2
    exit 1
fi

apps="${XDG_DATA_HOME:-$HOME/.local/share}/applications"
icons="${XDG_DATA_HOME:-$HOME/.local/share}/icons/hicolor/256x256/apps"
mkdir -p "$apps" "$icons"
cp "$icon" "$icons/chunkbuilder.png"

cat > "$apps/chunkbuilder.desktop" <<EOF
[Desktop Entry]
Type=Application
Version=1.0
Name=ChunkBuilder
Comment=Генератор чанков для Block Story
Exec=$exe
Path=$root
Icon=chunkbuilder
Terminal=false
Categories=Game;Utility;
EOF

chmod +x "$apps/chunkbuilder.desktop"
if command -v update-desktop-database >/dev/null 2>&1; then
    update-desktop-database "$apps" >/dev/null 2>&1 || true
fi

# Ярлык на Рабочем столе без расширения .desktop: иначе GIO/Nemo воспринимает
# файл как desktop- entry и отдаёт его обработчику application/x-desktop
# (в этой системе — PortProtonQt), а не запускает бинарник.
desktop_dir="$(xdg-user-dir DESKTOP 2>/dev/null || true)"
if [[ -n "$desktop_dir" && -d "$desktop_dir" ]]; then
    ln -sfn "$exe" "$desktop_dir/ChunkBuilderApp"
    echo "Ярлык на рабочем столе: $desktop_dir/ChunkBuilderApp"
fi

echo "Лаунчер установлен: $apps/chunkbuilder.desktop"

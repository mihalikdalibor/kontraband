#!/usr/bin/env bash
# Zostaví hru a spustí ju v Godote. Argumenty sa odovzdajú Godotu, napr.
#   ./spusti.sh --headless --fixed-fps 100 -- --selftest
#   ./spusti.sh -- --shot snimka.png 1 3
# Cestu k Godotu (4.8 .NET) je možné zadať premennou GODOT.
set -euo pipefail

root="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
project="$root/game"

default_godot="$HOME/Downloads/Godot_v4.8-stable_mono_linux_x86_64/Godot_v4.8-stable_mono_linux.x86_64"
if [ -n "${GODOT:-}" ]; then
    godot="$GODOT"
elif [ -x "$default_godot" ]; then
    godot="$default_godot"
elif command -v godot > /dev/null 2>&1; then
    godot="$(command -v godot)"
else
    echo "Chyba: Godot 4.8 .NET sa nenašiel. Nastav premennú GODOT na jeho spustiteľný súbor, napr." >&2
    echo "  GODOT=/cesta/k/Godot_v4.8-stable_mono_linux.x86_64 ./spusti.sh" >&2
    exit 1
fi

if [ ! -x "$godot" ]; then
    echo "Chyba: \"$godot\" nie je spustiteľný súbor. Skontroluj premennú GODOT." >&2
    exit 1
fi

if ! command -v dotnet > /dev/null 2>&1; then
    echo "Chyba: dotnet sa nenašiel. Nainštaluj .NET SDK." >&2
    exit 1
fi

dotnet build "$project/Kontraband.Game.csproj" --nologo -v quiet

# Pri prvom spustení Godot najprv vytvorí svoju medzipamäť (.godot/), inak nenájde skripty.
# Import sa spúšťa znova, keď sa zmenia podklady v game/assets; značka sa dotkne až po úspešnom importe,
# lebo import prepisuje súbory .import.
stamp="$project/.godot/assets-imported"
if [ ! -f "$project/.godot/uid_cache.bin" ] || [ ! -f "$stamp" ] || [ -n "$(find "$project/assets" -newer "$stamp" -print -quit)" ]; then
    "$godot" --headless --path "$project" --import
    touch "$stamp"
fi

exec "$godot" --path "$project" "$@"

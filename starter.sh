#!/bin/bash
# Startet den Modell-Starter unter Linux (mit Mono).
# - baut ihn vorher, wenn ModellStarter.exe fehlt oder der Quellcode neuer ist
# - trägt ihn ins Anwendungsmenü ein (danach reicht ein Klick im Menü)
# Aufruf: bash starter.sh            Starter öffnen
#         bash starter.sh --menue    nur den Menüeintrag anlegen
DIR="$(dirname "$(readlink -f "$0")")"
cd "$DIR" || exit 1
mkdir -p logs

meldung() {  # Fehler sichtbar machen, auch wenn aus dem Menü gestartet (ohne Terminal)
  echo "$1" >&2
  if [ ! -t 1 ] && command -v zenity >/dev/null 2>&1; then
    zenity --error --title="Modell-Starter" --width=420 --text="$1" 2>/dev/null
  fi
}

menue() {
  local ziel="$HOME/.local/share/applications/modell-starter.desktop"
  mkdir -p "$(dirname "$ziel")"
  cat > "$ziel.neu" <<EOF
[Desktop Entry]
Type=Application
Name=Modell-Starter
Comment=Lokale Sprachmodelle mit llama.cpp starten, Chat und Claude Code
Exec=bash "$DIR/starter.sh"
Path=$DIR
Icon=$DIR/bilder/act-app-symbol.png
Terminal=false
Categories=Development;
EOF
  if cmp -s "$ziel.neu" "$ziel"; then rm -f "$ziel.neu"; else mv -f "$ziel.neu" "$ziel"; fi
}

menue
[ "${1:-}" = "--menue" ] && exit 0

if ! command -v mono >/dev/null 2>&1; then
  meldung "Mono fehlt. Einmal im Terminal ausführen:
bash \"$DIR/werkzeuge/ubuntu-einrichten.sh\""
  exit 1
fi

if [ ! -f ModellStarter.exe ] || [ -n "$(find src -name '*.cs' -newer ModellStarter.exe -print -quit)" ]; then
  if ! bash build.sh > logs/build.log 2>&1; then
    meldung "Der Starter konnte nicht gebaut werden. Details in:
$DIR/logs/build.log"
    exit 1
  fi
fi

exec mono ModellStarter.exe

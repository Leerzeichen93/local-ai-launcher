#!/bin/bash
# Startet den Modell-Starter unter Linux (mit Mono).
# Nach einrichten.sh steht er im Anwendungsmenü und auf dem Schreibtisch, dieses Skript
# braucht man dann nicht mehr direkt. Keine Root-Rechte nötig.

cd "$(dirname "$(readlink -f "$0")")" || exit 1
ORDNER="$(pwd)"

meldung() {
  # Meldung auch ohne Terminal sichtbar machen
  if command -v zenity >/dev/null 2>&1; then zenity --error --width=460 --title="Modell-Starter" --text="$1"
  elif command -v kdialog >/dev/null 2>&1; then kdialog --error "$1"
  elif command -v notify-send >/dev/null 2>&1; then notify-send "Modell-Starter" "$1"
  fi
  echo "$1"
}

if ! command -v mono >/dev/null 2>&1; then
  meldung "Mono fehlt noch. Bitte einmal einrichten.sh ausführen (Rechtsklick > Als Programm ausführen)."
  exit 1
fi

mkdir -p logs
# Noch nicht gebaut oder Quelle neuer als das Programm: still neu bauen
if [ ! -f ModellStarter.exe ] || [ -n "$(find src -name '*.cs' -newer ModellStarter.exe 2>/dev/null | head -1)" ]; then
  if ! bash ./build.sh --ohne-pause > logs/build.log 2>&1; then
    meldung "Der Modell-Starter ließ sich nicht bauen. Details stehen in $ORDNER/logs/build.log"
    exit 1
  fi
fi

# Schrift Inter für den Benutzer bereitstellen (einmalig; Mono kann Schriften nicht aus Dateien laden)
if ! fc-list 2>/dev/null | grep -qi "Inter"; then
  mkdir -p "$HOME/.local/share/fonts"
  cp schrift/Inter-*.ttf "$HOME/.local/share/fonts/" 2>/dev/null && fc-cache -f "$HOME/.local/share/fonts" >/dev/null 2>&1
fi

# Eintrag im Anwendungsmenü (zeigt immer auf diesen Ordner, auch wenn er verschoben wurde)
bash ./werkzeuge/menue-eintrag.sh >/dev/null 2>&1

exec mono ModellStarter.exe "$@"

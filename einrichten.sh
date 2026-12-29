#!/bin/bash
# Einrichtung des Modell-Starters unter Ubuntu (auch Debian, Linux Mint, Pop!_OS).
# Einmal ausführen: im Dateimanager Rechtsklick auf diese Datei > "Als Programm ausführen".
# Das Skript öffnet sich in einem Terminal, fragt einmal nach dem Passwort und installiert:
#   Mono (führt den Starter aus), Poppler und Tesseract (PDF-Nachschlagewerk), SQLite,
#   Vulkan (Grafikkarte für llama.cpp), Python mit pygame (Benchmark), curl.
# Danach baut es den Starter und legt ihn ins Anwendungsmenü und auf den Schreibtisch.

cd "$(dirname "$(readlink -f "$0")")" || exit 1

# Per Doppelklick ohne Terminal gestartet? Dann in einem Terminal neu öffnen, damit man sieht, was passiert.
if [ ! -t 0 ] && [ -z "$MODELL_STARTER_IM_TERMINAL" ]; then
  export MODELL_STARTER_IM_TERMINAL=1
  for t in gnome-terminal ptyxis kgx konsole xfce4-terminal mate-terminal x-terminal-emulator xterm; do
    if command -v "$t" >/dev/null 2>&1; then
      case "$t" in
        gnome-terminal|kgx) exec "$t" -- bash "$0" ;;
        ptyxis) exec "$t" --new-window -- bash "$0" ;;
        xfce4-terminal|mate-terminal) exec "$t" -x bash "$0" ;;
        *) exec "$t" -e bash "$0" ;;
      esac
    fi
  done
fi

warten() { echo; read -r -p "Enter schließt dieses Fenster." _; }

echo "=================================================="
echo " Modell-Starter einrichten"
echo "=================================================="
echo

if ! command -v apt-get >/dev/null 2>&1; then
  echo "Dieses Skript ist für Ubuntu und verwandte Systeme (apt)."
  echo "Auf anderen Systemen bitte diese Pakete selbst installieren:"
  echo "  mono-complete poppler-utils tesseract-ocr (+ deutsch) sqlite python3-pygame curl"
  echo "und danach build.sh ausführen. Siehe EINRICHTUNG-LINUX.txt."
  warten; exit 1
fi

PAKETE="mono-complete poppler-utils tesseract-ocr tesseract-ocr-deu tesseract-ocr-eng libsqlite3-0 \
libvulkan1 mesa-vulkan-drivers python3 python3-venv python3-pygame curl git zenity fontconfig unzip"

echo "Installiert jetzt (einmalig, ca. 300 MB):"
echo "  $PAKETE" | fold -s -w 76
echo
echo "Dafür wird das Passwort dieses Benutzers gebraucht. Beim Tippen erscheinen keine Zeichen, das ist normal."
echo
# Mono liegt bei Ubuntu im Bereich "universe"
if command -v add-apt-repository >/dev/null 2>&1 && ! grep -rqs "universe" /etc/apt/sources.list /etc/apt/sources.list.d/; then
  sudo add-apt-repository -y universe || true
fi
if ! sudo apt-get update; then
  echo; echo "Die Paketliste ließ sich nicht laden. Besteht eine Internetverbindung?"; warten; exit 1
fi
if ! sudo apt-get install -y $PAKETE; then
  echo
  echo "Nicht alles ließ sich installieren. Versuche die wichtigsten Pakete einzeln ..."
  for p in $PAKETE; do sudo apt-get install -y "$p" >/dev/null 2>&1 || echo "  nicht installiert: $p"; done
fi
if ! command -v mono >/dev/null 2>&1; then
  echo; echo "Mono fehlt weiterhin. Ohne Mono läuft der Starter nicht. Bitte die Meldungen oben an Claude schicken."
  warten; exit 1
fi

echo
echo "Baut den Modell-Starter ..."
mkdir -p logs
if ! bash ./build.sh --ohne-pause; then warten; exit 1; fi

# Schrift Inter, Menüeintrag, Schreibtisch
mkdir -p "$HOME/.local/share/fonts"
cp schrift/Inter-*.ttf "$HOME/.local/share/fonts/" 2>/dev/null && fc-cache -f "$HOME/.local/share/fonts" >/dev/null 2>&1
bash ./werkzeuge/menue-eintrag.sh --schreibtisch

echo
echo "--------------------------------------------------"
echo " Fertig."
echo " Der Modell-Starter steht jetzt im Anwendungsmenü (Taste mit dem Windows-Symbol,"
echo " dann \"Modell-Starter\" tippen) und als Symbol auf dem Schreibtisch."
echo " Beim ersten Start hilft er, llama.cpp und Claude Code zu installieren."
echo "--------------------------------------------------"
echo
read -r -p "Jetzt starten? [J/n] " a
case "$a" in
  n|N|nein|Nein) ;;
  *) setsid nohup bash ./starter.sh >/dev/null 2>&1 < /dev/null & sleep 2 ;;
esac

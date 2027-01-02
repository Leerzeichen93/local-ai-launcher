#!/bin/bash
# Einrichtung des Modell-Starters unter Ubuntu (auch Debian, Linux Mint, Pop!_OS)
# und Arch Linux (auch CachyOS, EndeavourOS, Manjaro).
# Einmal ausführen: im Dateimanager Rechtsklick auf diese Datei > "Als Programm ausführen",
# oder in einem Terminal:  bash einrichten.sh
# Das Skript öffnet sich in einem Terminal, fragt einmal nach dem Passwort und installiert:
#   Mono (führt den Starter aus), Poppler und Tesseract (PDF-Nachschlagewerk), SQLite,
#   Vulkan (Grafikkarte für llama.cpp), Python mit pygame (Benchmark), curl.
# Danach baut es den Starter und legt ihn ins Anwendungsmenü und auf den Schreibtisch.

cd "$(dirname "$(readlink -f "$0")")" || exit 1

# Per Doppelklick ohne Terminal gestartet? Dann in einem Terminal neu öffnen, damit man sieht, was passiert.
if [ ! -t 0 ] && [ -z "$MODELL_STARTER_IM_TERMINAL" ]; then
  export MODELL_STARTER_IM_TERMINAL=1
  for t in gnome-terminal ptyxis kgx konsole xfce4-terminal mate-terminal kitty alacritty x-terminal-emulator xterm; do
    if command -v "$t" >/dev/null 2>&1; then
      case "$t" in
        gnome-terminal|kgx) exec "$t" -- bash "$0" ;;
        ptyxis) exec "$t" --new-window -- bash "$0" ;;
        xfce4-terminal|mate-terminal) exec "$t" -x bash "$0" ;;
        kitty) exec "$t" bash "$0" ;;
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

passwort_hinweis() {
  echo
  echo "Dafür wird das Passwort dieses Benutzers gebraucht. Beim Tippen erscheinen keine Zeichen, das ist normal."
  echo
}

# ---------------------------------------------------------------- Ubuntu, Debian, Linux Mint, Pop!_OS
pakete_apt() {
  PAKETE="mono-complete poppler-utils tesseract-ocr tesseract-ocr-deu tesseract-ocr-eng libsqlite3-0 \
libvulkan1 mesa-vulkan-drivers python3 python3-venv python3-pygame curl git zenity fontconfig unzip"
  echo "Installiert jetzt (einmalig, ca. 300 MB):"
  echo "  $PAKETE" | fold -s -w 76
  passwort_hinweis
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
}

# ---------------------------------------------------------------- Arch Linux, CachyOS, EndeavourOS, Manjaro
# Vulkan-Treiber passend zur Grafikkarte, falls noch keiner da ist. NVIDIA nur als Hinweis:
# Der Treiber muss zum Kernel passen, den richtigen wählt das System (CachyOS: chwd).
vulkan_arch() {
  [ -z "$(pacman -T vulkan-driver)" ] && return
  case "$(cat /sys/class/drm/card*/device/vendor 2>/dev/null)" in
    *0x1002*) echo "vulkan-radeon" ;;
    *0x8086*) echo "vulkan-intel" ;;
  esac
}

pakete_pacman() {
  # pacman -T nennt nur, was fehlt (und erkennt auch gleichwertige Pakete an)
  FEHLT="$(pacman -T mono poppler tesseract tesseract-data-deu tesseract-data-eng sqlite vulkan-icd-loader \
python python-pygame curl git zenity fontconfig unzip xdg-user-dirs | tr '\n' ' ')$(vulkan_arch)"
  if grep -qs 0x10de /sys/class/drm/card*/device/vendor && ! command -v nvidia-smi >/dev/null 2>&1; then
    echo "Hinweis: NVIDIA-Karte gefunden, aber kein Herstellertreiber. CachyOS: \"sudo chwd -a\","
    echo "Arch: wiki.archlinux.org/title/NVIDIA. Ohne ihn rechnet llama.cpp nicht über CUDA."
    echo
  fi
  if [ -z "${FEHLT// /}" ]; then echo "Alle Pakete sind schon installiert."; return; fi
  echo "Installiert jetzt aus den Paketquellen des Systems:"
  echo "  $FEHLT" | fold -s -w 76
  passwort_hinweis
  if sudo pacman -S --needed $FEHLT; then return; fi
  # Veraltete Paketliste: Arch unterstützt nur vollständige Aktualisierungen, nie "pacman -Sy paket"
  echo
  echo "Das hat nicht geklappt. Meist ist die Paketliste veraltet. Dann hilft nur, das ganze System"
  echo "zu aktualisieren (bei Arch so vorgesehen). Danach am besten einmal neu starten."
  read -r -p "System jetzt aktualisieren und die Pakete installieren? [J/n] " a
  case "$a" in
    n|N|nein|Nein) ;;
    *) sudo pacman -Syu --needed $FEHLT ;;
  esac
}

if command -v apt-get >/dev/null 2>&1; then pakete_apt
elif command -v pacman >/dev/null 2>&1; then pakete_pacman
else
  echo "Dieses Skript kennt Ubuntu (apt) und Arch/CachyOS (pacman) und ihre Verwandten."
  echo "Auf anderen Systemen bitte diese Pakete selbst installieren:"
  echo "  mono-complete poppler-utils tesseract-ocr (+ deutsch) sqlite python3-pygame curl"
  echo "und danach build.sh ausführen. Siehe EINRICHTUNG-LINUX.txt."
  warten; exit 1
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

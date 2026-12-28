#!/bin/bash
# Richtet den Modell-Starter auf Ubuntu ein (geschrieben für 26.04 LTS, geht auch mit 24.04).
# Ordneraufbau wie unter Windows:  ~/ki/starter   (dieser Ordner)
#                                  ~/ki/llama     (llama.cpp, wird hier gebaut)
#                                  ~/ki/modelle   (oder im Starter unter „Ordner …“ wählen)
# Schritte:
#   1. Pakete: Mono, Build-Werkzeuge, CUDA-Toolkit, Python/pygame, PDF-Werkzeuge
#   2. llama.cpp mit CUDA für die vorhandene NVIDIA-Karte bauen
#   3. Claude Code installieren (fragt vorher)
#   4. Starter bauen und ins Anwendungsmenü eintragen
# Noch einmal ausführen = llama.cpp auf den neuesten Stand bringen und neu bauen.
#
# Aufruf im Terminal (ohne sudo, das Skript fragt selbst nach dem Passwort):
#   bash ~/ki/starter/werkzeuge/ubuntu-einrichten.sh

STARTER="$(cd "$(dirname "$(readlink -f "$0")")/.." && pwd)"
BASIS="$(dirname "$STARTER")"
LLAMA="$BASIS/llama"

schritt() { echo; echo "=== $1"; }
abbruch() { echo; echo "ABBRUCH: $1"; exit 1; }

[ "$(id -u)" -eq 0 ] && abbruch "Bitte ohne sudo starten. Das Skript fragt selbst nach dem Passwort."
[ -f "$STARTER/build.sh" ] || abbruch "build.sh nicht gefunden. Liegt das Skript im Ordner starter/werkzeuge?"

if ! nvidia-smi -L >/dev/null 2>&1; then
  abbruch "nvidia-smi findet keine NVIDIA-Karte. Erst den NVIDIA-Treiber installieren
(sudo ubuntu-drivers install), neu starten und dieses Skript dann noch einmal ausführen."
fi
nvidia-smi -L

# ------------------------------------------------------------------ 1. Pakete
schritt "1/4 Pakete installieren"
sudo apt-get update || abbruch "apt-get update fehlgeschlagen. Internetverbindung prüfen."

hat() { apt-cache show "$1" >/dev/null 2>&1; }
PAKETE="build-essential cmake git curl libssl-dev zenity python3 python3-pygame poppler-utils tesseract-ocr tesseract-ocr-deu libsqlite3-dev"
# Mono: bis 24.04 als mono-complete, ab 26.04 heißt das Paket mono-devel
if hat mono-complete; then PAKETE="$PAKETE mono-complete"; else PAKETE="$PAKETE mono-devel"; fi
hat libgdiplus && PAKETE="$PAKETE libgdiplus"
# CUDA: ab 26.04 direkt von Ubuntu (cuda-toolkit), davor das ältere nvidia-cuda-toolkit
if hat cuda-toolkit; then PAKETE="$PAKETE cuda-toolkit"; else PAKETE="$PAKETE nvidia-cuda-toolkit"; fi
echo "Pakete: $PAKETE"
# shellcheck disable=SC2086
sudo apt-get install -y $PAKETE || abbruch "Paketinstallation fehlgeschlagen. Meldungen oben prüfen."

NVCC="$(command -v nvcc)"
for d in /usr/local/cuda/bin /usr/lib/cuda/bin /usr/local/cuda-*/bin; do
  [ -z "$NVCC" ] && [ -x "$d/nvcc" ] && NVCC="$d/nvcc"
done
[ -n "$NVCC" ] || abbruch "Der CUDA-Compiler nvcc wurde nicht gefunden."
"$NVCC" --version | tail -n 2

# ------------------------------------------------------------------ 2. llama.cpp
schritt "2/4 llama.cpp mit CUDA bauen (dauert etwa 10 bis 30 Minuten)"
if [ -d "$LLAMA/.git" ]; then
  git -C "$LLAMA" fetch --depth 1 origin || abbruch "llama.cpp konnte nicht aktualisiert werden."
  git -C "$LLAMA" reset --hard FETCH_HEAD || abbruch "llama.cpp konnte nicht aktualisiert werden."
elif [ -e "$LLAMA" ] && [ -n "$(ls -A "$LLAMA" 2>/dev/null)" ]; then
  abbruch "$LLAMA gibt es schon, ist aber kein llama.cpp-Klon. Bitte umbenennen und neu starten."
else
  git clone --depth 1 https://github.com/ggml-org/llama.cpp "$LLAMA" || abbruch "Download von llama.cpp fehlgeschlagen."
fi

cd "$LLAMA" || abbruch "Ordner $LLAMA fehlt."
konfigurieren() {
  cmake -B build -DGGML_CUDA=ON -DCMAKE_CUDA_ARCHITECTURES=native -DCMAKE_BUILD_TYPE=Release \
    -DCMAKE_CUDA_COMPILER="$NVCC" "$@"
}
if ! konfigurieren; then
  echo "Zweiter Versuch: der C-Compiler ist neuer als von CUDA offiziell unterstützt."
  rm -rf build
  konfigurieren -DCMAKE_CUDA_FLAGS=-allow-unsupported-compiler || abbruch "cmake-Konfiguration fehlgeschlagen."
fi
cmake --build build --config Release -j"$(nproc)" || abbruch "Bauen von llama.cpp fehlgeschlagen."
[ -x build/bin/llama-server ] || abbruch "llama-server wurde nicht gebaut."
echo
echo "llama-server erkennt diese Grafikkarten:"
build/bin/llama-server --list-devices || true

# ------------------------------------------------------------------ 3. Claude Code
schritt "3/4 Claude Code"
if command -v claude >/dev/null 2>&1 || [ -x "$HOME/.local/bin/claude" ]; then
  echo "Schon installiert. Aktualisieren geht im Starter über „Aktualisieren …“."
else
  read -r -p "Claude Code jetzt installieren? [J/n] " antwort
  case "$antwort" in
    [nN]*) echo "Übersprungen. Später: bash $STARTER/werkzeuge/claude-code-installieren.sh" ;;
    *) bash "$STARTER/werkzeuge/claude-code-installieren.sh" ;;
  esac
fi

# ------------------------------------------------------------------ 4. Starter
schritt "4/4 Modell-Starter bauen und ins Anwendungsmenü eintragen"
mkdir -p "$BASIS/modelle"
bash "$STARTER/build.sh" || abbruch "Der Starter konnte nicht gebaut werden."
bash "$STARTER/starter.sh" --menue

echo
echo "Fertig."
echo "- Der Modell-Starter steht jetzt im Anwendungsmenü."
echo "- Liegen die Modelle woanders (z. B. auf einer gemeinsamen Datenpartition):"
echo "  im Starter unter „Ordner …“ den Modellordner auswählen."

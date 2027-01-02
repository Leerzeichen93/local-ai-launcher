#!/bin/bash
# Installiert oder aktualisiert Mistral Vibe (Paket mistral-vibe) mit uv.
# Keine Root-Rechte nötig. Quelle: https://docs.mistral.ai/vibe/code/cli/install-setup
# Rechtsklick > "Als Programm ausführen" (öffnet sich selbst in einem Terminal).
if [ ! -t 0 ] && [ -z "$MODELL_STARTER_IM_TERMINAL" ] && [ "$1" != "--ohne-pause" ]; then
  export MODELL_STARTER_IM_TERMINAL=1
  for t in gnome-terminal ptyxis kgx konsole xfce4-terminal kitty alacritty x-terminal-emulator xterm; do
    command -v "$t" >/dev/null 2>&1 || continue
    case "$t" in gnome-terminal|kgx|ptyxis) exec "$t" -- bash "$0" ;; xfce4-terminal) exec "$t" -x bash "$0" ;; kitty) exec "$t" bash "$0" ;; *) exec "$t" -e bash "$0" ;; esac
  done
fi
ende() { [ "$PAUSE" = 1 ] && read -r -p "Enter zum Schließen" _; exit "$1"; }
PAUSE=1
[ "$1" = "--ohne-pause" ] && PAUSE=0
export PATH="$HOME/.local/bin:$PATH"

echo "Mistral Vibe wird heruntergeladen und installiert. Das dauert ein bis zwei Minuten."
echo
if ! command -v uv >/dev/null 2>&1; then
  if ! command -v curl >/dev/null 2>&1; then
    echo "curl fehlt. Bitte zuerst einrichten.sh ausführen."
    ende 1
  fi
  echo "Zuerst kommt uv (Paketverwaltung für Python, offizieller Installer von Astral)."
  curl -LsSf https://astral.sh/uv/install.sh | sh
  hash -r
fi
if ! command -v uv >/dev/null 2>&1; then
  echo "uv ließ sich nicht installieren. Bitte die Meldungen oben prüfen."
  ende 1
fi
if ! uv tool install --upgrade --python 3.14 mistral-vibe; then
  echo
  echo "Die Installation hat nicht geklappt. Bitte die Meldungen oben prüfen."
  ende 1
fi
echo
echo "Fertig: Mistral Vibe liegt unter $(uv tool dir --bin)/vibe"
ende 0

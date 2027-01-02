#!/bin/bash
# Installiert Claude Code mit dem offiziellen Installer von Anthropic.
# Keine Root-Rechte nötig. Quelle: https://code.claude.com/docs/en/setup
# Rechtsklick > "Als Programm ausführen" (öffnet sich selbst in einem Terminal).
if [ ! -t 0 ] && [ -z "$MODELL_STARTER_IM_TERMINAL" ]; then
  export MODELL_STARTER_IM_TERMINAL=1
  for t in gnome-terminal ptyxis kgx konsole xfce4-terminal kitty alacritty x-terminal-emulator xterm; do
    command -v "$t" >/dev/null 2>&1 || continue
    case "$t" in gnome-terminal|kgx|ptyxis) exec "$t" -- bash "$0" ;; xfce4-terminal) exec "$t" -x bash "$0" ;; kitty) exec "$t" bash "$0" ;; *) exec "$t" -e bash "$0" ;; esac
  done
fi
echo "Claude Code wird heruntergeladen und installiert. Das dauert ein bis zwei Minuten."
echo
if command -v curl >/dev/null 2>&1; then
  curl -fsSL https://claude.ai/install.sh | bash
else
  echo "curl fehlt. Bitte zuerst einrichten.sh ausführen."
fi
echo
if [ -x "$HOME/.local/bin/claude" ]; then
  echo "Fertig: Claude Code liegt unter $HOME/.local/bin/claude"
else
  echo "claude wurde nicht am üblichen Ort gefunden. Bitte die Meldungen oben prüfen."
fi
read -r -p "Enter zum Schließen" _

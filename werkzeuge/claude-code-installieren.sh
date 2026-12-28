#!/bin/bash
# Installiert Claude Code mit dem offiziellen Installer von Anthropic (Gegenstück zu
# claude-code-installieren.cmd). Keine Root-Rechte nötig, landet in ~/.local/bin.
# Quelle: https://code.claude.com/docs/en/setup
echo "Claude Code wird heruntergeladen und installiert. Das dauert ein bis zwei Minuten."
echo
if ! curl -fsSL https://claude.ai/install.sh | bash; then
  echo "Installation fehlgeschlagen. Bitte Internetverbindung prüfen."
  exit 1
fi
echo
if [ -x "$HOME/.local/bin/claude" ]; then
  echo "Fertig: Claude Code ist installiert unter $HOME/.local/bin/claude"
  echo "Den Modell-Starter danach neu öffnen."
else
  echo "claude wurde nicht am üblichen Ort gefunden. Bitte die Meldungen oben prüfen."
fi

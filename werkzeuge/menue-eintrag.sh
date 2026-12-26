#!/bin/bash
# Legt den Modell-Starter ins Anwendungsmenü und (mit --schreibtisch) auf den Schreibtisch.
# Wird von starter.sh und einrichten.sh aufgerufen.
cd "$(dirname "$(readlink -f "$0")")/.." || exit 1
ORDNER="$(pwd)"
INHALT="[Desktop Entry]
Type=Application
Version=1.0
Name=Modell-Starter
Comment=Lokale KI-Modelle mit llama.cpp starten, vergleichen und mit Claude Code nutzen
Exec=bash \"$ORDNER/starter.sh\"
Path=$ORDNER
Icon=$ORDNER/bilder/act-app-symbol.png
Terminal=false
Categories=Development;Utility;
"
mkdir -p "$HOME/.local/share/applications"
MENU="$HOME/.local/share/applications/modell-starter.desktop"
if [ "$(cat "$MENU" 2>/dev/null)" != "$INHALT" ]; then
  printf '%s' "$INHALT" > "$MENU"
  chmod +x "$MENU"
  command -v update-desktop-database >/dev/null 2>&1 && update-desktop-database "$HOME/.local/share/applications" >/dev/null 2>&1
fi
if [ "$1" = "--schreibtisch" ]; then
  DESKTOP="$(xdg-user-dir DESKTOP 2>/dev/null)"
  [ -z "$DESKTOP" ] && DESKTOP="$HOME/Desktop"
  if [ -d "$DESKTOP" ]; then
    printf '%s' "$INHALT" > "$DESKTOP/modell-starter.desktop"
    chmod +x "$DESKTOP/modell-starter.desktop"
    # Ubuntu: Verknüpfung als vertrauenswürdig markieren, sonst fragt der Schreibtisch erst nach
    gio set "$DESKTOP/modell-starter.desktop" metadata::trusted true >/dev/null 2>&1
  fi
fi

#!/bin/bash
# Kompiliert den Modell-Starter unter Linux mit Mono (Gegenstück zu build.cmd).
# Aufruf: bash build.sh   (starter.sh ruft es bei Bedarf selbst auf)
cd "$(dirname "$(readlink -f "$0")")" || exit 1

if ! command -v mcs >/dev/null 2>&1; then
  echo "Der Mono-Compiler (mcs) fehlt."
  echo "Einmal ausführen: bash werkzeuge/ubuntu-einrichten.sh"
  echo "oder nur Mono:     sudo apt install mono-devel"
  exit 1
fi

mkdir -p profile logs
FLAGS="-nologo -platform:x64 -optimize+ -codepage:65001 -warn:0"
REFS="-r:System.dll -r:System.Web.Extensions.dll"

# Erst in eine Zwischendatei bauen, dann umbenennen: ein laufender Starter stört so nicht.
bauen() {  # bauen <ziel.exe> <target> <weitere Argumente ...>
  local ziel="$1" art="$2"; shift 2
  if mcs $FLAGS -target:"$art" -out:"$ziel.neu" $REFS "$@"; then
    mv -f "$ziel.neu" "$ziel"
  else
    rm -f "$ziel.neu"
    return 1
  fi
}

if ! bauen ModellStarter.exe winexe -r:System.Drawing.dll -r:System.Windows.Forms.dll -r:System.IO.Compression.dll src/*.cs; then
  echo
  echo "FEHLER beim Kompilieren. Bitte die Meldungen oben an Claude schicken."
  exit 1
fi

# Kleiner Suchdienst für Claude Code (Websuche im Internet)
bauen websuche.exe exe src/websuche/WebsucheServer.cs src/Websuche.cs \
  || echo "HINWEIS: websuche.exe konnte nicht gebaut werden. Der Starter selbst funktioniert trotzdem."

# Nachschlagewerk für Claude Code (Suche in den eigenen PDFs)
bauen nachschlagewerk.exe exe src/bibliothek/BibliothekServer.cs src/bibliothek/HtmlSeiten.cs src/Bibliothek.cs src/Sqlite.cs \
  || echo "HINWEIS: nachschlagewerk.exe konnte nicht gebaut werden. Der Starter selbst funktioniert trotzdem."

echo "Fertig: ModellStarter.exe wurde erstellt."

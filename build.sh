#!/bin/bash
# Baut den Modell-Starter unter Linux (mit Mono). Das Gegenstück zu build.cmd unter Windows.
# Normalerweise erledigt das einrichten.sh bzw. starter.sh von selbst.
# --ohne-pause: am Ende nicht auf Enter warten (für das automatische Update)
cd "$(dirname "$(readlink -f "$0")")" || exit 1
PAUSE=1
[ "$1" = "--ohne-pause" ] && PAUSE=0
ende() { [ "$PAUSE" = 1 ] && [ -t 0 ] && read -r -p "Enter zum Schließen" _; exit "$1"; }

mkdir -p profile logs
if ! command -v mcs >/dev/null 2>&1; then
  echo "Der Compiler mcs fehlt. Bitte einrichten.sh ausführen (installiert Mono)."
  ende 1
fi
REFS="-r:System.dll -r:System.Drawing.dll -r:System.Windows.Forms.dll -r:System.Web.Extensions.dll -r:System.IO.Compression.dll"
echo "Baut ModellStarter.exe ..."
mcs -nologo -langversion:5 -target:winexe -optimize+ -codepage:65001 -win32icon:logo.ico -out:ModellStarter.exe.neu \
  $REFS src/*.cs 2>&1 | grep -v -e "warning CS" -e "Location of the symbol"
if [ "${PIPESTATUS[0]}" -ne 0 ] || [ ! -s ModellStarter.exe.neu ]; then
  rm -f ModellStarter.exe.neu
  echo
  echo "FEHLER beim Kompilieren. Bitte die Meldungen oben an Claude schicken."
  ende 1
fi
mv -f ModellStarter.exe.neu ModellStarter.exe

# Kleiner Suchdienst für Claude Code (Websuche im Internet)
mcs -nologo -langversion:5 -target:exe -optimize+ -codepage:65001 -out:websuche.exe \
  -r:System.dll -r:System.Web.Extensions.dll src/websuche/WebsucheServer.cs src/Websuche.cs 2>&1 | grep -v -e "warning CS" -e "Location of the symbol" \
  || true
# Nachschlagewerk für Claude Code (Suche in den eigenen PDFs)
mcs -nologo -langversion:5 -target:exe -optimize+ -codepage:65001 -out:nachschlagewerk.exe \
  -r:System.dll -r:System.Web.Extensions.dll src/bibliothek/BibliothekServer.cs src/bibliothek/HtmlSeiten.cs src/Bibliothek.cs src/Sqlite.cs 2>&1 | grep -v -e "warning CS" -e "Location of the symbol" \
  || true

# SQLite liegt unter Linux als libsqlite3.so.0 vor (Ubuntu: Paket libsqlite3-0, Arch: sqlite); Mono sucht sonst nach "libsqlite3.so"
for d in ModellStarter nachschlagewerk; do
  cat > "$d.exe.config" <<'XML'
<?xml version="1.0" encoding="utf-8"?>
<!-- Vom Modell-Starter (build.sh) erzeugt: SQLite-Bibliothek unter Linux. -->
<configuration>
  <dllmap dll="sqlite3" target="libsqlite3.so.0" os="linux" />
  <dllmap dll="sqlite3.dll" target="libsqlite3.so.0" os="linux" />
</configuration>
XML
done
chmod +x ./*.sh werkzeuge/*.sh 2>/dev/null
echo
echo "Fertig: ModellStarter.exe wurde erstellt."
ende 0

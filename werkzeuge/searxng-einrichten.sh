#!/bin/bash
# Richtet SearXNG ohne Docker ein (Linux). Aufruf durch den Modell-Starter:
#   searxng-einrichten.sh <ordner> <port>
# Legt in <ordner> an: programm/ (Quellcode von SearXNG), venv/ (Python-Umgebung), start.sh.
# settings.yml schreibt der Starter vorher. Keine Root-Rechte nötig (nur python3-venv muss da sein).
# Anleitung des Projekts: https://docs.searxng.org/admin/installation-searxng.html
ORDNER="$1"; PORT="$2"
[ -n "$ORDNER" ] && [ -n "$PORT" ] || { echo "Aufruf: $0 <ordner> <port>"; exit 2; }
set -o pipefail
mkdir -p "$ORDNER" || exit 1
cd "$ORDNER" || exit 1
ORDNER="$PWD"

echo "Lädt SearXNG ..."
rm -rf programm.neu venv.neu
mkdir programm.neu || exit 1
curl -fsSL --connect-timeout 20 --max-time 600 https://github.com/searxng/searxng/archive/refs/heads/master.tar.gz \
  | tar xz --strip-components=1 -C programm.neu || { echo "SearXNG ließ sich nicht laden."; rm -rf programm.neu; exit 1; }

echo "Installiert die Python-Pakete (etwa 150 MB) ..."
python3 -m venv venv.neu || { echo "Python-Umgebung ließ sich nicht anlegen (Paket python3-venv)."; rm -rf programm.neu venv.neu; exit 1; }
venv.neu/bin/python -m pip install --quiet --disable-pip-version-check \
  -r programm.neu/requirements.txt -r programm.neu/requirements-server.txt || { echo "Die Python-Pakete ließen sich nicht installieren."; rm -rf programm.neu venv.neu; exit 1; }

# Läuft noch eine frühere Fassung aus diesem Ordner? Nur genau diese beenden.
if [ -f searxng.pid ]; then
  P="$(cat searxng.pid)"
  [ -n "$P" ] && [ "$(readlink "/proc/$P/cwd")" = "$ORDNER/programm" ] && kill "$P" && sleep 2
  rm -f searxng.pid
fi
rm -rf programm venv
mv programm.neu programm && mv venv.neu venv || exit 1

cat > start.sh <<ENDE
#!/bin/bash
# Vom Modell-Starter erzeugt: startet SearXNG im Hintergrund, nur für diesen Rechner (127.0.0.1:$PORT).
cd "\$(dirname "\$(readlink -f "\$0")")/programm" || exit 1
if [ -f ../searxng.pid ] && [ "\$(readlink "/proc/\$(cat ../searxng.pid)/cwd")" = "\$PWD" ]; then exit 0; fi
export SEARXNG_SETTINGS_PATH="\$PWD/../settings.yml"
export GRANIAN_HOST=127.0.0.1 GRANIAN_PORT=$PORT GRANIAN_INTERFACE=wsgi
setsid bash -c 'echo \$\$ > ../searxng.pid; exec ../venv/bin/python -m granian searx.webapp:app' > ../searxng.log 2>&1 < /dev/null &
exit 0
ENDE
chmod +x start.sh
echo "SearXNG ist eingerichtet."

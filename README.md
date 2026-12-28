# Local AI Launcher

*(Programmname: Modell-Starter, `ModellStarter.exe`)*

Windows-Oberfläche zum Starten lokaler Sprachmodelle mit **llama.cpp** (`llama-server`) oder **Strata** und zum Arbeiten mit **Claude Code** gegen das lokale Modell. Alles per Doppelklick, ohne Konsolenbefehle.

Erstellt mit Unterstützung von **Claude Opus 5.5** (Anthropic).

Aktueller Stand: **Version 1.9.15** (Änderungen siehe [LIESMICH.txt](LIESMICH.txt)).

## Funktionen

- **Server**: Modell auswählen, Einstellungen über Schalter, Dropdowns und Regler (Kontext, GPU-Schichten, Stapelgröße, Vorausschreiben …), Profile je Modell, Engine-Wahl llama.cpp oder Strata.
- **Chat**: eigener Chat mit dem lokalen Modell, klappbare Gedanken, Token/s, Kontextanzeige.
- **Claude Code**: Start gegen den lokalen Server, frühere Sitzungen weiterführen, eingebettetes Terminal.
- **Werkzeuge**: festlegen, welche Werkzeuge die KI nutzen darf (aus / fragt / erlaubt), Websuche über SearXNG.
- **Gedächtnis und Nachschlagewerk**: eigene PDFs (Normen, Fachliteratur) als durchsuchbare Bibliothek (SQLite-Volltextsuche, PDF→Markdown, Texterkennung mit Tesseract), als MCP-Dienst für Claude Code.
- **Benchmark**: Aufgabenpakete über mehrere Modelle und Durchläufe, Ergebnisse als CSV.
- **Training**: eigene Modelle mit [Unsloth Studio](https://unsloth.ai/docs/get-started/unsloth-studio) nachtrainieren (LoRA/QLoRA): installieren, starten und öffnen aus dem Starter, Übersicht, welche Modellgrößen auf die Grafikkarte passen.
- **Log** und **Hilfe** (F1, Fragezeichen an jeder Einstellung).

## Einrichten

1. Repository als ZIP herunterladen (grüner Knopf „Code“ > „Download ZIP“) und entpacken, z. B. in einen Ordner `starter` neben dem llama.cpp-Ordner.
2. Im Ordner doppelt auf **`build.cmd`** klicken. Es baut `ModellStarter.exe`, `websuche.exe` und `nachschlagewerk.exe` mit dem .NET-Framework-Compiler, der in Windows schon enthalten ist.
3. `ModellStarter.exe` starten. Findet der Starter `llama-server` oder die Modelle nicht selbst, öffnet sich das Fenster „Ordner …“ zum Einstellen.

Ausführlich: [EINRICHTUNG.txt](EINRICHTUNG.txt).

## Einrichten unter Linux (Ubuntu)

Der Starter läuft unter Linux mit Mono.

1. Repository als ZIP herunterladen und nach `~/ki/starter` entpacken.
2. Im Terminal einmal ausführen (ohne `sudo`, das Skript fragt selbst nach dem Passwort):
   `bash ~/ki/starter/werkzeuge/ubuntu-einrichten.sh`
   Es installiert Mono, das CUDA-Toolkit und die übrigen Pakete, baut llama.cpp mit CUDA nach `~/ki/llama`, installiert auf Wunsch Claude Code und trägt den Starter ins Anwendungsmenü ein. Voraussetzung: NVIDIA-Treiber ist installiert (`nvidia-smi` funktioniert). Noch einmal ausführen aktualisiert llama.cpp.
3. Den Modell-Starter aus dem Anwendungsmenü öffnen.

Andere Linux-Systeme: Mono installieren (`mono-devel`, bei älteren Versionen `mono-complete`), dann `bash build.sh` und `bash starter.sh`.

## Ordner

| Ordner | Inhalt |
|---|---|
| `src/` | Quellcode (C#, WinForms, .NET Framework 4) |
| `src/bibliothek/` | MCP-Dienst Nachschlagewerk |
| `src/websuche/` | MCP-Dienst Websuche |
| `schrift/` | Schrift Inter (OFL-Lizenz) |
| `bilder/` | Logo und Wasserzeichen |
| `werkzeuge/` | Installationsskripte (Claude Code, Einrichtung unter Ubuntu); heruntergeladene Werkzeuge landen hier, werden aber nicht ins Repository übernommen |

Nicht im Repository (siehe `.gitignore`): gebaute `.exe`-Dateien, Modelle, Profile, Logs, Benchmark-Ergebnisse, Chats, Index-Datenbanken und persönliche Einstellungen.

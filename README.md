# Local AI Launcher

*(Programmname: Modell-Starter, `ModellStarter.exe`)*

Oberfläche für Windows und Linux (Ubuntu, Arch Linux, CachyOS) zum Starten lokaler Sprachmodelle mit **llama.cpp** (`llama-server`) oder **Strata** und zum Arbeiten mit **Claude Code** oder **Mistral Vibe** gegen das lokale Modell. Alles per Doppelklick, ohne Konsolenbefehle.

Erstellt mit Unterstützung von **Claude Opus 5.5** (Anthropic).

Aktueller Stand: **Version 1.19** (Änderungen siehe [LIESMICH.txt](LIESMICH.txt)).

## Funktionen

- **Server**: Modell auswählen, Einstellungen über Schalter, Dropdowns und Regler (Kontext, GPU-Schichten, Stapelgröße, Vorausschreiben …), Profile je Modell, Engine-Wahl llama.cpp oder Strata.
- **Chat**: eigener Chat mit dem lokalen Modell, klappbare Gedanken, Token/s, Kontextanzeige.
- **Claude Code**: Start gegen den lokalen Server, frühere Sitzungen weiterführen, eingebettetes Terminal.
- **Mistral Vibe**: wählbare Alternative zu Claude Code mit denselben Freigaben und Projekten, Installation per Knopf.
- **Werkzeuge**: festlegen, welche Werkzeuge die KI nutzen darf (aus / fragt / erlaubt), Websuche über DuckDuckGo, SearXNG, Brave oder Tavily.
- **Gedächtnis und Nachschlagewerk**: eigene PDFs (Normen, Fachliteratur) als durchsuchbare Bibliothek (SQLite-Volltextsuche, PDF→Markdown, Texterkennung mit Tesseract), als MCP-Dienst für Claude Code.
- **Benchmark**: Aufgabenpakete über mehrere Modelle und Durchläufe, Ergebnisse als CSV. Gemessen werden die Modelle im Starter oder das Modell, das gerade in Unsloth Studio im Browser geladen ist.
- **Heimnetz**: Modellserver auf Wunsch für andere Rechner im eigenen Netz freigeben (mit Zugangsschlüssel, standardmäßig aus) und dort mit `claude-lokal` nutzen, siehe [HEIMNETZ.txt](HEIMNETZ.txt).
- **Training**: eigene Modelle mit [Unsloth Studio](https://unsloth.ai/docs/get-started/unsloth-studio) nachtrainieren (LoRA/QLoRA): installieren, starten und öffnen aus dem Starter, Übersicht, welche Modellgrößen auf die Grafikkarte passen.
- **Log** und **Hilfe** (F1, Fragezeichen an jeder Einstellung).

## Einrichten

1. Repository als ZIP herunterladen (grüner Knopf „Code“ > „Download ZIP“) und entpacken, z. B. in einen Ordner `starter` neben dem llama.cpp-Ordner.
2. Im Ordner doppelt auf **`build.cmd`** klicken. Es baut `ModellStarter.exe`, `websuche.exe` und `nachschlagewerk.exe` mit dem .NET-Framework-Compiler, der in Windows schon enthalten ist.
3. `ModellStarter.exe` starten. Findet der Starter `llama-server` oder die Modelle nicht selbst, öffnet sich das Fenster „Ordner …“ zum Einstellen.

Ausführlich: [EINRICHTUNG.txt](EINRICHTUNG.txt).

### Linux (Ubuntu, Arch Linux, CachyOS)

1. Herunterladen und entpacken wie oben (Ordner z. B. `~/ki/starter`).
2. Rechtsklick auf **`einrichten.sh`** > „Als Programm ausführen“, oder im Ordner ein Terminal öffnen und `bash einrichten.sh` eingeben. Das Skript installiert Mono und die übrigen Pakete aus den Quellen des Systems (apt oder pacman, fragt einmal nach dem Passwort), baut den Starter mit `build.sh` und legt ihn ins Anwendungsmenü und auf den Schreibtisch.
3. Den Modell-Starter aus dem Anwendungsmenü starten. Die Systemprüfung lädt llama.cpp für Linux (CUDA, Vulkan oder CPU, passend zur Grafikkarte) und bietet Claude Code an.

Ausführlich: [EINRICHTUNG-LINUX.txt](EINRICHTUNG-LINUX.txt).

## Ordner

| Ordner | Inhalt |
|---|---|
| `src/` | Quellcode (C#, WinForms, .NET Framework 4) |
| `src/bibliothek/` | MCP-Dienst Nachschlagewerk |
| `src/websuche/` | MCP-Dienst Websuche |
| `schrift/` | Schrift Inter (OFL-Lizenz) |
| `bilder/` | Logo und Wasserzeichen |
| `werkzeuge/` | Installationsskripte für Claude Code, Mistral Vibe und den Menüeintrag (Linux); heruntergeladene Werkzeuge landen hier, werden aber nicht ins Repository übernommen |

Nicht im Repository (siehe `.gitignore`): gebaute `.exe`-Dateien, Modelle, Profile, Logs, Benchmark-Ergebnisse, Chats, Index-Datenbanken und persönliche Einstellungen.

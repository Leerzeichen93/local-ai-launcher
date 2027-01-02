// Searxng.cs
// „SearXNG einrichten“ (Reiter Werkzeuge, Karte Websuche): eigene SearXNG-Suchmaschine auf diesem Rechner,
// ohne Konsole. Ablauf:
//   1. Docker suchen. Fehlt es: Docker Desktop über winget installieren (eigenes Fenster) oder Downloadseite öffnen.
//   2. Docker starten, falls es nicht läuft (Docker Desktop), und warten, bis es bereit ist.
//   3. settings.yml im Ordner searxng neben dem Starter schreiben (JSON-Ausgabe an, Limiter aus).
//   4. Container „modell-starter-searxng“ starten: nur von diesem Rechner erreichbar (127.0.0.1),
//      startet mit Docker automatisch wieder (--restart unless-stopped).
//   5. Warten, bis http://127.0.0.1:<Port>/search?format=json antwortet.

// Unter Linux ohne Docker (werkzeuge/searxng-einrichten.sh): Quellcode und Python-Umgebung im Ordner searxng,
// searxng/start.sh startet die Suche im Hintergrund. websuche.exe ruft das bei Bedarf selbst auf.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;

namespace ModellStarter
{
    static class Searxng
    {
        public const string Container = "modell-starter-searxng";
        public const string Abbild = "searxng/searxng:latest";

        public static string DockerFinden()
        {
            string name = Plattform.IstLinux ? "docker" : "docker.exe";
            foreach (string d in (Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator))
            {
                try { string f = Path.Combine(d.Trim().Trim('"'), name); if (d.Trim().Length > 0 && File.Exists(f)) return f; } catch { }
            }
            if (Plattform.IstLinux)
            {
                foreach (string f in new string[] { "/usr/bin/docker", "/usr/local/bin/docker" }) if (File.Exists(f)) return f;
                return null;
            }
            string pf = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
            string f2 = Path.Combine(pf, @"Docker\Docker\resources\bin\docker.exe");
            return File.Exists(f2) ? f2 : null;
        }

        static string DesktopExe()
        {
            string f = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), @"Docker\Docker\Docker Desktop.exe");
            return File.Exists(f) ? f : null;
        }

        public static bool WingetDa()
        {
            if (Plattform.IstLinux) return false;
            string aus;
            return Netz.Ausgabe("winget", "--version", 15000, out aus) == 0;
        }

        // Docker Desktop in einem sichtbaren Fenster installieren (wartet, bis es geschlossen ist)
        public static int DockerInstallieren()
        {
            return Netz.Sichtbar("cmd.exe", "/s /c \"title Docker Desktop installieren && winget install -e --id Docker.DockerDesktop --accept-package-agreements --accept-source-agreements & echo. & echo Fertig. Danach Windows neu starten und Docker Desktop einmal oeffnen. & pause\"", 60 * 60 * 1000);
        }

        static bool Laeuft(string docker)
        {
            string aus;
            return Netz.Ausgabe(docker, "info --format \"{{.ServerVersion}}\"", 20000, out aus) == 0 && aus.Trim().Length > 0 && !aus.Contains("error");
        }

        // Port, auf dem der Container schon läuft (0 = keiner)
        static int VorhandenerPort(string docker)
        {
            string aus;
            if (Netz.Ausgabe(docker, "port " + Container + " 8080", 15000, out aus) != 0) return 0;
            Match m = Regex.Match(aus, @":(\d+)\s*$", RegexOptions.Multiline);
            int p;
            return m.Success && int.TryParse(m.Groups[1].Value, out p) ? p : 0;
        }

        static int FreierPort()
        {
            for (int p = 8888; p < 8900; p++) if (!ServerSteuerung.PortBelegt(p)) return p;
            return 8899;
        }

        static void EinstellungenSchreiben(string ordner)
        {
            Directory.CreateDirectory(ordner);
            string datei = Path.Combine(ordner, "settings.yml");
            string geheim = null;
            if (File.Exists(datei))
            {
                Match m = Regex.Match(File.ReadAllText(datei), @"secret_key:\s*""([0-9a-f]{32,})""");
                if (m.Success) geheim = m.Groups[1].Value;
            }
            if (geheim == null) geheim = Guid.NewGuid().ToString("N") + Guid.NewGuid().ToString("N");
            string text =
                "# Vom Modell-Starter geschrieben (SearXNG einrichten). JSON-Ausgabe ist für Claude Code nötig.\n"
                + "use_default_settings: true\n"
                + "general:\n  instance_name: \"Modell-Starter Suche\"\n"
                + "server:\n  secret_key: \"" + geheim + "\"\n  limiter: false\n  image_proxy: false\n"
                + "search:\n  safe_search: 0\n  default_lang: \"de\"\n  formats:\n    - html\n    - json\n"
                // DuckDuckGo lehnt automatische Anfragen ab, dann auch nicht auf diesem Weg fragen
                + "engines:\n  - name: duckduckgo\n    disabled: true\n";
            File.WriteAllText(datei, text, new UTF8Encoding(false));
        }

        public static bool JsonAntwortet(string adresse, out string fehler)
        {
            fehler = null;
            try
            {
                HttpWebRequest r = (HttpWebRequest)WebRequest.Create(adresse.TrimEnd('/') + "/search?q=test&format=json");
                r.Timeout = 8000;
                r.Proxy = null;
                r.UserAgent = "Modell-Starter";
                using (WebResponse w = r.GetResponse())
                using (StreamReader s = new StreamReader(w.GetResponseStream(), Encoding.UTF8))
                    return s.ReadToEnd().Contains("\"results\"");
            }
            catch (WebException ex)
            {
                HttpWebResponse h = ex.Response as HttpWebResponse;
                fehler = h != null && (int)h.StatusCode == 403 ? "JSON ist in settings.yml nicht freigeschaltet." : ex.Message;
                return false;
            }
            catch (Exception ex) { fehler = ex.Message; return false; }
        }

        // Startskript der eigenen Instanz ohne Docker, wenn die Adresse dazu passt; sonst ""
        public static string StartSkript(string programmOrdner, string adresse)
        {
            if (!Plattform.IstLinux) return "";
            string f = Path.Combine(Path.Combine(programmOrdner, "searxng"), "start.sh");
            int port = LinuxPort(f);
            string a = (adresse ?? "").Trim().TrimEnd('/');
            return port > 0 && (a.EndsWith("127.0.0.1:" + port) || a.EndsWith("localhost:" + port)) ? f : "";
        }

        static int LinuxPort(string startSkript)
        {
            try
            {
                Match m = Regex.Match(File.ReadAllText(startSkript), @"GRANIAN_PORT=(\d+)");
                return m.Success ? int.Parse(m.Groups[1].Value) : 0;
            }
            catch { return 0; }
        }

        static string EinrichtenLinux(string programmOrdner, Action<string> status)
        {
            string aus;
            status("Prüft Python …");
            if (Netz.Ausgabe("python3", "-c \"import venv, ensurepip\"", 20000, out aus) != 0)
            {
                status("Installiert Python mit venv (Terminalfenster, bitte dort das Passwort eingeben) …");
                // bei Arch/CachyOS steckt venv schon im Paket python
                int c = SystemPruefFenster.LinuxPakete("Python für SearXNG vorbereiten", "python3-venv", "python3", "python");
                if (c != 0 || Netz.Ausgabe("python3", "-c \"import venv, ensurepip\"", 20000, out aus) != 0)
                    throw new Exception("Python mit venv fehlt noch. Bitte im Terminal „sudo apt install python3-venv“ (Arch/CachyOS: „sudo pacman -S python“) ausführen und noch einmal drücken.");
            }
            string ordner = Path.Combine(programmOrdner, "searxng");
            string start = Path.Combine(ordner, "start.sh");
            EinstellungenSchreiben(ordner);
            int port = LinuxPort(start);
            if (port == 0) port = FreierPort();
            status("Lädt und installiert SearXNG (etwa 200 MB, das kann ein paar Minuten dauern) …");
            string skript = Path.Combine(Path.Combine(programmOrdner, "werkzeuge"), "searxng-einrichten.sh");
            if (Netz.Ausgabe("/bin/bash", "\"" + skript + "\" \"" + ordner + "\" " + port, 20 * 60 * 1000, out aus) != 0)
                throw new Exception(Netz.LetzteZeilen(aus, 3));
            status("Startet SearXNG auf Port " + port + " …");
            if (Netz.Ausgabe("/bin/bash", "\"" + start + "\"", 15000, out aus) != 0)
                throw new Exception("SearXNG ließ sich nicht starten: " + Netz.LetzteZeilen(aus, 3));
            return Warten("http://127.0.0.1:" + port, status);
        }

        // Ergebnis: Adresse (z. B. http://127.0.0.1:8888) oder Ausnahme mit verständlicher Meldung.
        // ohneDocker wird true, wenn Docker fehlt (dann bietet die Oberfläche die Installation an).
        public static string Einrichten(string programmOrdner, Action<string> status, out bool ohneDocker)
        {
            ohneDocker = false;
            if (Plattform.IstLinux) return EinrichtenLinux(programmOrdner, status);
            string docker = DockerFinden();
            if (docker == null) { ohneDocker = true; return null; }

            status("Prüft, ob Docker läuft …");
            if (!Laeuft(docker))
            {
                string desktop = Plattform.IstLinux ? null : DesktopExe();
                if (desktop == null) throw new Exception("Docker ist installiert, läuft aber nicht. Bitte Docker starten und noch einmal „SearXNG einrichten“ drücken.");
                status("Startet Docker Desktop … (beim ersten Mal bitte dort die Nutzungsbedingungen bestätigen)");
                try { Process.Start(new ProcessStartInfo(desktop) { UseShellExecute = true }); } catch { }
                DateTime bis = DateTime.Now.AddMinutes(4);
                while (!Laeuft(docker))
                {
                    if (DateTime.Now > bis) throw new Exception("Docker ist nach 4 Minuten noch nicht bereit. Docker Desktop öffnen, warten bis unten links „Engine running“ steht, dann noch einmal drücken.");
                    Thread.Sleep(3000);
                    status("Wartet auf Docker … " + (int)(bis - DateTime.Now).TotalSeconds + " s");
                }
            }

            string ordner = Path.Combine(programmOrdner, "searxng");
            EinstellungenSchreiben(ordner);

            int port = VorhandenerPort(docker);
            string aus;
            if (port == 0) port = FreierPort();
            status("Entfernt eine alte SearXNG-Instanz des Starters (falls vorhanden) …");
            Netz.Ausgabe(docker, "rm -f " + Container, 60000, out aus);
            status("Lädt SearXNG (beim ersten Mal etwa 200 MB, das kann ein paar Minuten dauern) …");
            if (Netz.Ausgabe(docker, "pull " + Abbild, 20 * 60 * 1000, out aus) != 0)
                throw new Exception("SearXNG ließ sich nicht laden: " + Netz.LetzteZeilen(aus, 3));
            status("Startet SearXNG auf Port " + port + " …");
            string arg = "run -d --name " + Container + " --restart unless-stopped -p 127.0.0.1:" + port + ":8080"
                + " -v \"" + ordner + ":/etc/searxng\" -e SEARXNG_BASE_URL=http://127.0.0.1:" + port + "/"
                + " -e GRANIAN_HOST=0.0.0.0 " + Abbild;   // IPv4: ohne IPv6 im Container startet SearXNG sonst nicht
            if (Netz.Ausgabe(docker, arg, 120000, out aus) != 0)
                throw new Exception("SearXNG ließ sich nicht starten: " + Netz.LetzteZeilen(aus, 3));

            return Warten("http://127.0.0.1:" + port, status);
        }

        static string Warten(string adresse, Action<string> status)
        {
            DateTime ende = DateTime.Now.AddSeconds(90);
            string fehler = null;
            while (DateTime.Now < ende)
            {
                Thread.Sleep(2000);
                status("Wartet, bis SearXNG antwortet …");
                if (JsonAntwortet(adresse, out fehler)) return adresse;
            }
            throw new Exception("SearXNG läuft, antwortet aber nicht wie erwartet (" + fehler + ").");
        }
    }
}

// VibeStarter.cs
// Mistral Vibe (vibe) als Alternative zu Claude Code, mit dem lokalen Modell.
//   Vibe spricht den Server über /v1/chat/completions an (llama-server und Strata).
//   Eigener Datenordner vibe-daten (VIBE_HOME), eine normale Vibe-Installation in ~/.vibe bleibt unberührt.
//   Die Einstellungen des Starters stehen in <vibe-daten>/config.d/modell-starter.toml und werden bei jedem
//   Start neu geschrieben. Eigenes gehört in <vibe-daten>/config.toml: das liest Vibe danach, es gewinnt.
//   Die Freigaben kommen wie bei Claude Code aus dem Reiter „Werkzeuge“ (freigaben.ini); nie --auto-approve.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using System.Web.Script.Serialization;

namespace ModellStarter
{
    static class VibeStarter
    {
        public const string Seite = "https://docs.mistral.ai/vibe/code/cli/install-setup";
        public const int KontextMindestens = 13334;   // darunter lehnt Vibe das Modell ab (Systemtext und Werkzeuge allein: rund 9.000)
        const string SchluesselVariable = "MODELL_STARTER_SCHLUESSEL";

        // Vibe nennt seine Konsole je nach System anders; die Freigaben gelten für alle drei
        static readonly string[] Konsolen = { "bash", "git_bash", "powershell" };

        // Sperrliste von Vibe selbst (öffnen einen Editor oder eine zweite Konsole und blieben hängen).
        // Eine eigene denylist ersetzt sie, deshalb hier wiederholt.
        static readonly string[] ImmerGesperrt =
        {
            "gdb", "pdb", "passwd", "nano", "vim", "vi", "emacs", "screen", "tmux",
            "bash -i", "sh -i", "zsh -i", "fish -i", "dash -i",
            "cmd /k", "powershell -NoExit", "pwsh -NoExit", "notepad"
        };

        public static string KonfigDatei(Konfiguration k) { return Path.Combine(k.VibeDaten, "config.d", "modell-starter.toml"); }

        // Umgebungsvariablen für Vibe. Leerer Wert = Variable entfernen.
        public static List<KeyValuePair<string, string>> Umgebung(Konfiguration k)
        {
            List<KeyValuePair<string, string>> u = new List<KeyValuePair<string, string>>();
            u.Add(Paar("VIBE_HOME", k.VibeDaten));
            u.Add(Paar(SchluesselVariable, string.IsNullOrEmpty(ClaudeStarter.Token) ? "local" : ClaudeStarter.Token));
            u.Add(Paar("MISTRAL_API_KEY", ""));
            try { u.AddRange(Freigaben.Laden(k).Umgebung()); } catch { }
            return u;
        }

        // zusatz: --resume <Sitzungs-ID> oder --continue; temperatur: null = Standard von Vibe
        public static Process Starten(Konfiguration k, string projektOrdner, int port, int kontext, int agenten, double? temperatur,
            bool gedanken, string zusatz, bool eingebettet)
        {
            if (!File.Exists(k.VibeExe))
                throw new FileNotFoundException("Mistral Vibe wurde nicht gefunden:\n" + k.VibeExe
                    + "\n\nBitte im Reiter „Claude Code“ auf „Vibe installieren“ drücken oder den Pfad über „Ordner …“ wählen.");
            if (!Directory.Exists(projektOrdner) && string.Equals(projektOrdner, k.ProjekteOrdner, StringComparison.OrdinalIgnoreCase))
                try { Directory.CreateDirectory(projektOrdner); } catch { }
            if (!Directory.Exists(projektOrdner))
                throw new DirectoryNotFoundException("Den Projektordner gibt es nicht:\n" + projektOrdner);

            string datei = KonfigDatei(k);
            Directory.CreateDirectory(Path.GetDirectoryName(datei));
            File.WriteAllText(datei, Konfigtext(k, Freigaben.Laden(k), port, kontext, agenten, temperatur, gedanken), new UTF8Encoding(false));

            string argumente = string.IsNullOrEmpty(zusatz) ? "" : " " + zusatz;
            if (Plattform.IstLinux)
            {
                Plattform.LinuxTerminal(k.LogOrdner, projektOrdner, Umgebung(k), Plattform.Zitat(k.VibeExe) + argumente, "Mistral Vibe", "vibe-start.sh");
                return null;
            }

            // cmd /k hält das Fenster offen, damit Fehlermeldungen lesbar bleiben
            ProcessStartInfo psi = new ProcessStartInfo("cmd.exe", "/s /k \"title Mistral Vibe (lokal) && \"" + k.VibeExe + "\"" + argumente + "\"");
            psi.UseShellExecute = false;
            psi.CreateNoWindow = false;
            psi.WorkingDirectory = projektOrdner;
            foreach (KeyValuePair<string, string> p in Umgebung(k))
            {
                if (p.Value.Length == 0) psi.EnvironmentVariables.Remove(p.Key);
                else psi.EnvironmentVariables[p.Key] = p.Value;
            }
            if (eingebettet) return Konsolenwahl.Starten(psi, 5000);
            return Process.Start(psi);
        }

        // Temperatur des laufenden Servers: Vibe schickt immer eine mit und würde die des Servers sonst überschreiben
        public static double? TemperaturAus(string kommandozeile)
        {
            Match m = Regex.Match(kommandozeile ?? "", @"(?:^|\s)--temp(?:erature)?[ =]([0-9]+(?:\.[0-9]+)?)");
            double t;
            return m.Success && double.TryParse(m.Groups[1].Value, NumberStyles.Float, CultureInfo.InvariantCulture, out t) ? t : (double?)null;
        }

        // ------------------------------------------------------------ config.d/modell-starter.toml

        public static string Konfigtext(Konfiguration k, Freigaben f, int port, int kontext, int agenten, double? temperatur, bool gedanken)
        {
            bool planen = f.Modus == "plan";
            bool konsole = f.Stufe("bash") != "aus";

            // Aufrufe gesperrter Werkzeuge lehnt Vibe ab. Die Websuche von Mistral braucht deren Server.
            List<string> aus = new List<string>();
            aus.Add("web_search");
            if (f.Stufe("lesen") == "aus") { aus.Add("read_file"); aus.Add("grep"); }
            if (f.Stufe("aendern") == "aus" || planen) { aus.Add("write_file"); aus.Add("edit"); }
            if (f.Stufe("webfetch") == "aus") aus.Add("web_fetch");
            if (!konsole) foreach (string s in Konsolen) { aus.Add(s); aus.Add(s + "_*"); }

            StringBuilder sb = new StringBuilder();
            sb.Append("# Vom Modell-Starter erzeugt, wird bei jedem Start überschrieben.\n");
            sb.Append("# Eigene Einstellungen gehören in die config.toml im Ordner darüber.\n\n");
            sb.Append("active_model = \"local\"\n");
            sb.Append("default_approval_policy = " + Text(f.Modus == "acceptEdits" ? "accept-edits" : "ask") + "\n");
            sb.Append("disabled_tools = " + Liste(aus) + "\n");
            sb.Append("enable_background_processes = " + Ja(konsole) + "\n");
            sb.Append("show_thinking_nodes = " + Ja(gedanken) + "\n");
            if (agenten > 0) sb.Append("max_concurrent_subagents = " + agenten + "\n");
            if (Directory.Exists(Gedaechtnis.SkillsAn(k))) sb.Append("skill_paths = " + Liste(new string[] { Gedaechtnis.SkillsAn(k) }) + "\n");
            sb.Append("\n# Nichts geht an Mistral: nur das lokale Modell, keine Konnektoren, keine Nutzungsdaten\n");
            sb.Append("enable_builtin_models = false\nenable_model_catalog = false\nenable_connectors = false\n");
            sb.Append("enable_telemetry = false\nenable_update_checks = false\n");
            sb.Append("\n[experiments]\nenable = false\n");

            sb.Append("\n[[providers]]\nname = \"modell-starter\"\n");
            sb.Append("api_base = " + Text("http://127.0.0.1:" + port + "/v1") + "\n");
            sb.Append("api_key_env_var = " + Text(SchluesselVariable) + "\n");
            sb.Append("\n[[models]]\nname = \"local\"\nprovider = \"modell-starter\"\nalias = \"local\"\ndisplay_name = \"Lokales Modell\"\n");
            if (kontext > 0) sb.Append("max_context_length = " + kontext + "\n");
            // Vibe fasst sonst spätestens 60.000 Tokens vor dem Ende zusammen, bei 32K oder 64K schon nach der Hälfte
            if (kontext >= KontextMindestens && kontext < 240000) sb.Append("auto_compact_threshold = " + (kontext - (kontext + 3) / 4) + "\n");
            if (temperatur.HasValue) sb.Append("temperature = " + temperatur.Value.ToString("0.0###", CultureInfo.InvariantCulture) + "\n");

            // Dateien und Webseiten
            Werkzeug(sb, "read_file", f.Stufe("lesen"));
            Werkzeug(sb, "write_file", f.Stufe("aendern"));
            Werkzeug(sb, "edit", f.Stufe("aendern"));
            Werkzeug(sb, "web_fetch", f.Stufe("webfetch"));
            sb.Append("source = \"local\"\n");

            // Befehle: „Bash(git *)“ bei Claude Code ist bei Vibe der Befehlsanfang „git“
            List<string> erlaubt, gesperrt;
            f.Listen(out erlaubt, out gesperrt);
            List<string> ja = Befehle(erlaubt), nein = Befehle(gesperrt);
            nein.InsertRange(0, ImmerGesperrt);
            if (planen) ja.Clear();
            foreach (string s in Konsolen)
            {
                Werkzeug(sb, s, planen ? "fragt" : f.Stufe("bash"));
                if (ja.Count > 0) sb.Append("allowlist_extra = " + Liste(ja) + "\n");
                sb.Append("denylist = " + Liste(nein) + "\n");
            }

            // Websuche und Nachschlagewerk (dieselben MCP-Server wie bei Claude Code)
            foreach (KeyValuePair<string, Dictionary<string, object>> s in f.McpServer())
            {
                sb.Append("\n[[mcp_servers]]\nname = " + Text(s.Key) + "\ntransport = \"stdio\"\n");
                List<string> befehl = new List<string>();
                befehl.Add((string)s.Value["command"]);
                foreach (object a in (object[])s.Value["args"]) befehl.Add((string)a);
                sb.Append("command = " + Liste(befehl) + "\n");
                sb.Append("startup_timeout_sec = 30\ntool_timeout_sec = 900\n");
                sb.Append("prompt = " + Text(s.Key == "websuche" ? "Search the internet and read web pages (web search, online information)"
                    : "The user's own library of standards, books, data sheets and PDFs; also converts PDF to Markdown or HTML") + "\n");
                sb.Append("\n[mcp_servers.env]\n");
                foreach (KeyValuePair<string, object> e in (Dictionary<string, object>)s.Value["env"])
                    sb.Append(e.Key + " = " + Text((string)e.Value) + "\n");
                foreach (string w in Freigaben.McpWerkzeuge(s.Key)) Werkzeug(sb, s.Key + "_" + w, f.Stufe(s.Key == "websuche" ? "internet" : "bibliothek"));
            }
            return sb.ToString();
        }

        static void Werkzeug(StringBuilder sb, string name, string stufe)
        {
            sb.Append("\n[tools." + name + "]\npermission = " + Text(stufe == "erlaubt" ? "always" : stufe == "aus" ? "never" : "ask") + "\n");
        }

        static List<string> Befehle(List<string> regeln)
        {
            List<string> r = new List<string>();
            foreach (string x in regeln)
            {
                Match m = Regex.Match(x, @"^Bash\((.+?)(?: \*)?\)$");
                if (m.Success && !r.Contains(m.Groups[1].Value)) r.Add(m.Groups[1].Value);
            }
            return r;
        }

        static string Ja(bool b) { return b ? "true" : "false"; }

        static string Liste(IEnumerable<string> werte)
        {
            List<string> t = new List<string>();
            foreach (string w in werte) t.Add(Text(w));
            return "[" + string.Join(", ", t.ToArray()) + "]";
        }

        // TOML-Text in doppelten Anführungszeichen
        static string Text(string s)
        {
            StringBuilder sb = new StringBuilder("\"");
            foreach (char c in s ?? "")
            {
                if (c == '"' || c == '\\') sb.Append('\\').Append(c);
                else if (c < ' ' || c == 127) sb.Append("\\u" + ((int)c).ToString("X4"));
                else sb.Append(c);
            }
            return sb.Append('"').ToString();
        }

        static KeyValuePair<string, string> Paar(string a, string b) { return new KeyValuePair<string, string>(a, b); }

        // ------------------------------------------------------------ Installieren und aktualisieren

        // Öffnet das Installationsskript in einem sichtbaren Fenster und wartet auf sein Ende (nicht im Oberflächen-Thread aufrufen)
        public static bool Installieren(Konfiguration k, out string meldung)
        {
            string skript = Path.Combine(k.ProgrammOrdner, "werkzeuge", "vibe-installieren" + (Plattform.IstLinux ? ".sh" : ".cmd"));
            if (!File.Exists(skript)) { meldung = "Das Installationsskript fehlt:\n" + skript; return false; }
            int code;
            if (Plattform.IstLinux)
            {
                code = Plattform.ImTerminal("Mistral Vibe installieren", "bash " + Plattform.Zitat(skript) + " --ohne-pause", null, true, 30 * 60000);
                if (code == -2) { meldung = "Kein Terminalprogramm gefunden."; return false; }
            }
            else
            {
                ProcessStartInfo psi = new ProcessStartInfo("cmd.exe", "/c \"\"" + skript + "\"\"");
                psi.UseShellExecute = false;
                using (Process p = Process.Start(psi))
                {
                    code = p.WaitForExit(30 * 60000) ? p.ExitCode : -1;
                }
            }
            k.PfadeBestimmen();
            if (code != 0) { meldung = "Die Installation wurde nicht fertig. Bitte die Meldungen im Konsolenfenster prüfen."; return false; }
            if (!File.Exists(k.VibeExe)) { meldung = "Mistral Vibe wurde nach der Installation nicht gefunden:\n" + k.VibeExe; return false; }
            string v = ClaudeUpdate.Version(k.VibeExe);
            meldung = "Mistral Vibe " + (v.Length > 0 ? v + " " : "") + "ist installiert:\n" + k.VibeExe;
            return true;
        }
    }

    // Frühere Sitzungen von Vibe: <vibe-daten>/logs/session/unified/<Sitzungs-ID>/meta.json
    static class VibeSitzungen
    {
        public static List<ClaudeSitzung> Lesen(Konfiguration k)
        {
            List<ClaudeSitzung> l = new List<ClaudeSitzung>();
            string w = Path.Combine(k.VibeDaten, "logs", "session", "unified");
            if (!Directory.Exists(w)) return l;
            foreach (string d in Directory.GetDirectories(w))
            {
                ClaudeSitzung s = null;
                try { s = LesenOrdner(d); } catch { }
                if (s != null) l.Add(s);
            }
            return l;
        }

        static ClaudeSitzung LesenOrdner(string ordner)
        {
            Dictionary<string, object> m = Json(Path.Combine(ordner, "meta.json"));
            // Unteragenten gehören zu ihrer Hauptsitzung
            if (m == null || Wert(m, "parent_session_id").Length > 0) return null;
            ClaudeSitzung s = new ClaudeSitzung();
            s.Vibe = true;
            s.Datei = ordner;
            s.Id = Path.GetFileName(ordner);
            s.Ordner = Wert(m, "origin_directory");
            object o;
            if (s.Ordner.Length == 0 && m.TryGetValue("environment", out o) && o is Dictionary<string, object>)
                s.Ordner = Wert((Dictionary<string, object>)o, "working_directory");
            s.ErsteFrage = Wert(m, "first_prompt_preview");
            string titel = Wert(m, "title");
            Dictionary<string, object> liste = Json(Path.Combine(ordner, "listing-summary.json"));
            if (s.ErsteFrage.Length == 0 && liste != null && liste.TryGetValue("entry", out o) && o is Dictionary<string, object>
                && ((Dictionary<string, object>)o).TryGetValue("session", out o) && o is Dictionary<string, object>)
                s.ErsteFrage = Wert((Dictionary<string, object>)o, "preview");
            DateTime zeit;
            if (DateTime.TryParse(Wert(m, "end_time"), CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out zeit)) s.Zeit = zeit.ToLocalTime();
            else s.Zeit = File.GetLastWriteTime(Path.Combine(ordner, "meta.json"));
            s.Titel = titel.Length > 0 ? titel : ClaudeSitzungen.Kurz(s.ErsteFrage, 90);
            if (s.Titel.Length == 0) s.Titel = "(ohne Titel)";
            return s;
        }

        static Dictionary<string, object> Json(string datei)
        {
            if (!File.Exists(datei)) return null;
            using (FileStream fs = new FileStream(datei, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
            using (StreamReader r = new StreamReader(fs, Encoding.UTF8))
            {
                JavaScriptSerializer js = new JavaScriptSerializer();
                js.MaxJsonLength = int.MaxValue;
                return js.DeserializeObject(r.ReadToEnd()) as Dictionary<string, object>;
            }
        }

        static string Wert(Dictionary<string, object> d, string name)
        {
            object o;
            return d.TryGetValue(name, out o) && o is string ? (string)o : "";
        }
    }
}

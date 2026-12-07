// ClaudeStarter.cs
// Startet Claude Code in einem eigenen Fenster mit den Einstellungen aus claude-local.cmd.
// Der Kontext folgt automatisch dem eingestellten -c (bei mehreren Plätzen geteilt).

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Web.Script.Serialization;

namespace ModellStarter
{
    static class ClaudeStarter
    {
        // Zugangsschlüssel für den lokalen Server ("local" bei llama-server, bei Strata ggf. der eigene Schlüssel)
        public static string Token = "local";

        // Wie viele Unteragenten Claude Code gleichzeitig laufen lassen darf (0 = Standard von Claude Code, 20).
        // Mehr als die Plätze des Servers (-np) bringt nichts: die übrigen warten auf einen freien Platz.
        public static int MaxAgenten = 0;

        // Umgebungsvariablen für Claude Code. Leerer Wert = Variable entfernen.
        public static List<KeyValuePair<string, string>> Umgebung(Konfiguration k, int port, int kontext)
        {
            List<KeyValuePair<string, string>> u = new List<KeyValuePair<string, string>>();
            u.Add(Paar("CLAUDE_CONFIG_DIR", k.ClaudeDaten));
            u.Add(Paar("ANTHROPIC_BASE_URL", "http://127.0.0.1:" + port));
            u.Add(Paar("ANTHROPIC_AUTH_TOKEN", string.IsNullOrEmpty(Token) ? "local" : Token));
            u.Add(Paar("ANTHROPIC_API_KEY", ""));
            u.Add(Paar("ANTHROPIC_MODEL", "local"));
            u.Add(Paar("ANTHROPIC_DEFAULT_OPUS_MODEL", "local"));
            u.Add(Paar("ANTHROPIC_DEFAULT_SONNET_MODEL", "local"));
            u.Add(Paar("ANTHROPIC_DEFAULT_HAIKU_MODEL", "local"));
            u.Add(Paar("CLAUDE_CODE_MAX_CONTEXT_TOKENS", kontext.ToString()));
            u.Add(Paar("CLAUDE_CODE_ATTRIBUTION_HEADER", "0"));
            u.Add(Paar("CLAUDE_CODE_DISABLE_NONESSENTIAL_TRAFFIC", "1"));
            u.Add(Paar("ENABLE_TOOL_SEARCH", "false"));
            u.Add(Paar("CLAUDE_CODE_MAX_CONCURRENT_SUBAGENTS", MaxAgenten > 0 ? MaxAgenten.ToString() : ""));
            // gefundene Programme (Reiter Werkzeuge): Ordner in PATH, JAVA_HOME, ANDROID_HOME
            try { u.AddRange(Freigaben.Laden(k).Umgebung()); } catch { }
            return u;
        }

        // Startparameter aus dem Reiter "Werkzeuge" (freigaben.ini); nie --dangerously-skip-permissions
        public static string Startparameter(Konfiguration k)
        {
            Freigaben f = Freigaben.Laden(k);
            string mcp = "";
            try { if (f.McpSchreiben() != null) mcp = f.McpParameter(Plattform.IstLinux); } catch { }
            return mcp + (Plattform.IstLinux ? f.ParameterLinux() : f.Parameter());
        }

        public static void Starten(Konfiguration k, string projektOrdner, int port, int kontext)
        {
            Starten(k, projektOrdner, port, kontext, "", false);
        }

        // zusatz: z. B. --resume <Sitzungs-ID> oder --continue (steht vor den Listen-Schaltern, damit nichts verschluckt wird)
        // eingebettet: Windows-Konsole (conhost) starten, damit der Reiter „Terminal“ sie aufnehmen kann; liefert den Prozess
        public static Process Starten(Konfiguration k, string projektOrdner, int port, int kontext, string zusatz, bool eingebettet)
        {
            string vorne = string.IsNullOrEmpty(zusatz) ? "" : zusatz + " ";
            if (!File.Exists(k.ClaudeExe))
                throw new FileNotFoundException("Claude Code wurde nicht gefunden:\n" + k.ClaudeExe
                    + "\n\nBitte Claude Code installieren oder den Pfad über „Ordner …“ wählen.");
            // Standard-Projektordner und Datenordner legt der Starter selbst an
            if (!Directory.Exists(projektOrdner) && string.Equals(projektOrdner, k.ProjekteOrdner, StringComparison.OrdinalIgnoreCase))
                try { Directory.CreateDirectory(projektOrdner); } catch { }
            try { Directory.CreateDirectory(k.ClaudeDaten); } catch { }
            if (!Directory.Exists(projektOrdner))
                throw new DirectoryNotFoundException("Den Projektordner gibt es nicht:\n" + projektOrdner);

            if (Plattform.IstLinux)
            {
                Plattform.LinuxTerminal(k.LogOrdner, projektOrdner, Umgebung(k, port, kontext),
                    Plattform.Zitat(k.ClaudeExe) + " " + vorne + Startparameter(k));
                return null;
            }

            // cmd /k hält das Fenster offen, damit Fehlermeldungen lesbar bleiben
            string befehl = "/s /k \"title Claude Code (lokal) && \"" + k.ClaudeExe + "\" " + vorne + Startparameter(k) + "\"";
            ProcessStartInfo psi;
            psi = new ProcessStartInfo("cmd.exe", befehl);
            psi.UseShellExecute = false;
            psi.CreateNoWindow = false;
            psi.WorkingDirectory = projektOrdner;
            foreach (KeyValuePair<string, string> p in Umgebung(k, port, kontext))
            {
                if (p.Value.Length == 0) psi.EnvironmentVariables.Remove(p.Key);
                else psi.EnvironmentVariables[p.Key] = p.Value;
            }
            // eingebettet: kurz die klassische Konsole erzwingen (Windows 11 nimmt sonst Windows Terminal)
            // (cmd.exe bekommt eine eigene neue Konsole; deren Fenster findet der Reiter „Terminal“ über die Konsole selbst)
            if (eingebettet) return Konsolenwahl.Starten(psi, 5000);
            return Process.Start(psi);
        }

        // Gedanken des Modells sichtbar machen: settings.json im Datenordner von Claude Code.
        //   showThinkingSummaries = true: Claude Code zeigt den Text der Gedanken (seit 2.1.89 sonst nur „Thought for …“).
        //   verbose = true: Gedanken stehen immer im Verlauf; false: eingeklappt, Strg+O klappt sie auf.
        // Andere Einträge der Datei bleiben erhalten. Ist die Datei kaputt, wird sie nicht angefasst.
        public static void GedankenEinstellen(Konfiguration k, bool immer)
        {
            try
            {
                Directory.CreateDirectory(k.ClaudeDaten);
                string datei = Path.Combine(k.ClaudeDaten, "settings.json");
                JavaScriptSerializer js = new JavaScriptSerializer();
                Dictionary<string, object> w = new Dictionary<string, object>();
                if (File.Exists(datei))
                {
                    string text = File.ReadAllText(datei, Encoding.UTF8).Trim();
                    if (text.Length > 0)
                    {
                        w = js.Deserialize<Dictionary<string, object>>(text);
                        if (w == null) return;
                    }
                }
                object alt;
                bool gleich = w.TryGetValue("showThinkingSummaries", out alt) && alt is bool && (bool)alt
                    && w.TryGetValue("verbose", out alt) && alt is bool && (bool)alt == immer;
                if (gleich) return;
                w["showThinkingSummaries"] = true;
                w["verbose"] = immer;
                File.WriteAllText(datei, JsonSchoen(js.Serialize(w)), new UTF8Encoding(false));
            }
            catch { }
        }

        // einfache Einrückung, damit die Datei im Editor lesbar bleibt
        static string JsonSchoen(string json)
        {
            StringBuilder sb = new StringBuilder();
            int tiefe = 0;
            bool inText = false;
            for (int i = 0; i < json.Length; i++)
            {
                char c = json[i];
                if (inText)
                {
                    sb.Append(c);
                    if (c == '\\' && i + 1 < json.Length) { sb.Append(json[++i]); continue; }
                    if (c == '"') inText = false;
                    continue;
                }
                switch (c)
                {
                    case '"': inText = true; sb.Append(c); break;
                    case '{': case '[': sb.Append(c).Append('\n').Append(' ', ++tiefe * 2); break;
                    case '}': case ']': sb.Append('\n').Append(' ', --tiefe * 2).Append(c); break;
                    case ',': sb.Append(c).Append('\n').Append(' ', tiefe * 2); break;
                    case ':': sb.Append(": "); break;
                    default: sb.Append(c); break;
                }
            }
            return sb.ToString() + "\n";
        }

        static KeyValuePair<string, string> Paar(string a, string b) { return new KeyValuePair<string, string>(a, b); }
    }
}

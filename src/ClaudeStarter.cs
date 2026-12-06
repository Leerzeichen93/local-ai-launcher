// ClaudeStarter.cs
// Startet Claude Code in einem eigenen Fenster mit den Einstellungen aus claude-local.cmd.
// Der Kontext folgt automatisch dem eingestellten -c (bei mehreren Plätzen geteilt).

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;

namespace ModellStarter
{
    static class ClaudeStarter
    {
        // Zugangsschlüssel für den lokalen Server ("local" bei llama-server, bei Strata ggf. der eigene Schlüssel)
        public static string Token = "local";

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
            string conhost = Path.Combine(Environment.SystemDirectory, "conhost.exe");
            if (eingebettet && File.Exists(conhost))
            {
                // eigene klassische Konsole erzwingen (nicht Windows Terminal), sonst lässt sie sich nicht einbetten
                psi = new ProcessStartInfo(conhost, "cmd.exe " + befehl);
            }
            else psi = new ProcessStartInfo("cmd.exe", befehl);
            psi.UseShellExecute = false;
            psi.CreateNoWindow = false;
            psi.WorkingDirectory = projektOrdner;
            foreach (KeyValuePair<string, string> p in Umgebung(k, port, kontext))
            {
                if (p.Value.Length == 0) psi.EnvironmentVariables.Remove(p.Key);
                else psi.EnvironmentVariables[p.Key] = p.Value;
            }
            // eingebettet: kurz die klassische Konsole erzwingen (Windows 11 nimmt sonst Windows Terminal)
            if (eingebettet && psi.FileName == conhost) return Konsolenwahl.Starten(psi, 5000);
            return Process.Start(psi);
        }

        static KeyValuePair<string, string> Paar(string a, string b) { return new KeyValuePair<string, string>(a, b); }
    }
}

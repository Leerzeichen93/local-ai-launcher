// Plattform.cs
// Alles, was unter Windows und Linux verschieden ist: Programmnamen,
// Dateien und Ordner öffnen, Terminal für Claude Code, Arbeitsspeicher.
// Unter Linux läuft der Starter mit Mono.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Text;

namespace ModellStarter
{
    static class Plattform
    {
        public static readonly bool IstLinux =
            Environment.OSVersion.Platform == PlatformID.Unix || Environment.OSVersion.Platform == PlatformID.MacOSX;

        // Programmname mit .exe unter Windows, ohne unter Linux
        public static string Exe(string name) { return IstLinux ? name : name + ".exe"; }

        public static string LlamaServer { get { return Exe("llama-server"); } }
        public static string Claude { get { return Exe("claude"); } }
        public static string Vibe { get { return Exe("vibe"); } }

        // Datei, Ordner oder Link mit dem Standardprogramm öffnen
        public static void Oeffnen(string ziel)
        {
            if (IstLinux) Starten("xdg-open", Zitat(ziel));
            else Process.Start(ziel);
        }

        public static void OrdnerOeffnen(string ordner)
        {
            if (IstLinux) Starten("xdg-open", Zitat(ordner));
            else Process.Start("explorer.exe", "\"" + ordner + "\"");
        }

        public static void TextOeffnen(string datei)
        {
            if (IstLinux) Starten("xdg-open", Zitat(datei));
            else
            {
                try { Process.Start("notepad.exe", "\"" + datei + "\""); }
                catch { Process.Start(datei); }
            }
        }

        static void Starten(string programm, string argumente)
        {
            ProcessStartInfo psi = new ProcessStartInfo(programm, argumente);
            psi.UseShellExecute = false;
            Process.Start(psi);
        }

        // Argument für die Shell in einfache Anführungszeichen setzen
        public static string Zitat(string s) { return "'" + s.Replace("'", "'\\''") + "'"; }

        // Arbeitsspeicher des Systems in Bytes (gesamt, frei); false, wenn unbekannt
        public static bool LinuxRam(out double gesamt, out double frei)
        {
            gesamt = -1; frei = -1;
            try
            {
                foreach (string z in File.ReadAllLines("/proc/meminfo"))
                {
                    string[] t = z.Split(new char[] { ' ', ':' }, StringSplitOptions.RemoveEmptyEntries);
                    if (t.Length < 2) continue;
                    if (t[0] == "MemTotal") gesamt = double.Parse(t[1]) * 1024;
                    if (t[0] == "MemAvailable") frei = double.Parse(t[1]) * 1024;
                }
            }
            catch { }
            return gesamt > 0 && frei >= 0;
        }

        // ------------------------------------------------------------ Claude Code im Terminal (Linux)

        // Schreibt ein kleines Startskript (Umgebung, Ordner, Befehl) und öffnet es im Terminal.
        public static void LinuxTerminal(string skriptOrdner, string arbeitsordner,
            List<KeyValuePair<string, string>> umgebung, string befehl)
        {
            LinuxTerminal(skriptOrdner, arbeitsordner, umgebung, befehl, "Claude Code", "claude-start.sh");
        }

        public static void LinuxTerminal(string skriptOrdner, string arbeitsordner,
            List<KeyValuePair<string, string>> umgebung, string befehl, string name, string skriptName)
        {
            Directory.CreateDirectory(skriptOrdner);
            string skript = Path.Combine(skriptOrdner, skriptName);
            StringBuilder sb = new StringBuilder();
            sb.Append("#!/bin/bash\n");
            sb.Append("# Vom Modell-Starter erzeugt, wird bei jedem Start überschrieben.\n");
            foreach (KeyValuePair<string, string> p in umgebung)
            {
                if (p.Value.Length == 0) sb.Append("unset " + p.Key + "\n");
                else sb.Append("export " + p.Key + "=" + Zitat(p.Value) + "\n");
            }
            sb.Append("cd " + Zitat(arbeitsordner) + " || exit 1\n");
            sb.Append("printf '\\033]0;" + name + " (lokal)\\007'\n");
            sb.Append(befehl + "\n");
            sb.Append("echo\necho \"" + name + " wurde beendet. Das Fenster bleibt offen.\"\nexec bash\n");
            File.WriteAllText(skript, sb.ToString(), new UTF8Encoding(false));

            TerminalStarten(skript, arbeitsordner);
        }

        // Öffnet ein Bash-Skript in einem Terminalfenster. Das erste vorhandene Terminal gewinnt
        // (Ubuntu: gnome-terminal bzw. x-terminal-emulator). Wirft FileNotFoundException ohne Terminal.
        public static void TerminalStarten(string skript, string arbeitsordner)
        {
            string aufruf = "bash " + Zitat(skript);
            string[,] terminals =
            {
                { "gnome-terminal", "-- bash " + Zitat(skript) },
                { "ptyxis", "--new-window -- bash " + Zitat(skript) },
                { "kgx", "-- bash " + Zitat(skript) },
                { "xdg-terminal-exec", "bash " + Zitat(skript) },
                { "x-terminal-emulator", "-e " + aufruf },
                { "konsole", "-e bash " + Zitat(skript) },
                { "xfce4-terminal", "-x bash " + Zitat(skript) },
                { "mate-terminal", "-x bash " + Zitat(skript) },
                { "tilix", "-e " + Zitat(aufruf) },
                { "kitty", "bash " + Zitat(skript) },
                { "alacritty", "-e bash " + Zitat(skript) },
                { "xterm", "-e bash " + Zitat(skript) },
            };
            for (int i = 0; i < terminals.GetLength(0); i++)
            {
                if (ImSuchpfad(terminals[i, 0]) == null) continue;
                ProcessStartInfo psi = new ProcessStartInfo(terminals[i, 0], terminals[i, 1]);
                psi.UseShellExecute = false;
                if (Directory.Exists(arbeitsordner)) psi.WorkingDirectory = arbeitsordner;
                Process.Start(psi);
                return;
            }
            throw new FileNotFoundException("Kein Terminalprogramm gefunden. Von Hand starten mit:\n" + aufruf);
        }

        static int terminalZaehler;

        // Führt Bash-Befehle sichtbar in einem Terminalfenster aus (Linux) und wartet auf ihr Ende.
        // Viele Terminals (gnome-terminal) kehren sofort zurück, deshalb meldet das Skript sein Ende
        // über eine Datei. Rückgabe: Exit-Code der Befehle, -1 = Zeit abgelaufen oder Fenster vorher
        // geschlossen, -2 = kein Terminal. warten=false: nur öffnen, Rückgabe 0.
        public static int ImTerminal(string titel, string befehle, string arbeitsordner, bool warten, int maxMs)
        {
            string ordner = Path.Combine(Path.GetTempPath(), "modell-starter-" + Environment.UserName);
            Directory.CreateDirectory(ordner);
            int nr = System.Threading.Interlocked.Increment(ref terminalZaehler);
            string skript = Path.Combine(ordner, "aufgabe-" + Process.GetCurrentProcess().Id + "-" + nr + ".sh");
            string fertig = skript + ".fertig";
            try { File.Delete(fertig); } catch { }
            StringBuilder sb = new StringBuilder();
            sb.Append("#!/bin/bash\n# Vom Modell-Starter erzeugt.\n");
            sb.Append("printf '\\033]0;%s\\007' " + Zitat(titel) + "\n");
            if (!string.IsNullOrEmpty(arbeitsordner)) sb.Append("cd " + Zitat(arbeitsordner) + " 2>/dev/null\n");
            sb.Append("echo " + Zitat(titel) + "\necho\n");
            sb.Append("(\n" + befehle + "\n)\n");
            sb.Append("code=$?\n");
            sb.Append("echo \"$code\" > " + Zitat(fertig) + "\n");
            sb.Append("echo\nif [ \"$code\" -eq 0 ]; then echo \"Fertig.\"; else echo \"Beendet mit Fehler $code. Bitte die Meldungen oben lesen.\"; fi\n");
            sb.Append("read -r -p \"Enter schließt dieses Fenster.\" _\n");
            sb.Append("rm -f " + Zitat(skript) + "\n");
            File.WriteAllText(skript, sb.ToString(), new UTF8Encoding(false));
            try { TerminalStarten(skript, arbeitsordner); }
            catch { return -2; }
            if (!warten) return 0;
            DateTime start = DateTime.UtcNow;
            while ((DateTime.UtcNow - start).TotalMilliseconds < maxMs)
            {
                System.Threading.Thread.Sleep(500);
                if (File.Exists(fertig))
                {
                    int code;
                    string t = "";
                    try { t = File.ReadAllText(fertig).Trim(); } catch { }
                    try { File.Delete(fertig); } catch { }
                    return int.TryParse(t, out code) ? code : 0;
                }
                // Fenster vorzeitig geschlossen? Nach kurzer Anlaufzeit nachsehen, ob das Skript noch läuft.
                if ((DateTime.UtcNow - start).TotalSeconds > 15 && !SkriptLaeuft(skript)) return -1;
            }
            return -1;
        }

        // Läuft irgendein Prozess mit diesem Skript in der Befehlszeile? (über /proc)
        static bool SkriptLaeuft(string skript)
        {
            try
            {
                foreach (string d in Directory.GetDirectories("/proc"))
                {
                    string n = Path.GetFileName(d);
                    if (n.Length == 0 || !char.IsDigit(n[0])) continue;
                    try
                    {
                        string cmd = File.ReadAllText(Path.Combine(d, "cmdline")).Replace('\0', ' ');
                        if (cmd.Contains(skript)) return true;
                    }
                    catch { }
                }
                return false;
            }
            catch { return true; }
        }

        // 64-Bit-ARM (z. B. Raspberry Pi 5, manche Notebooks)? Sonst x64.
        public static bool IstArm
        {
            get
            {
                if (!IstLinux) return false;
                string aus;
                try { return Netz.Ausgabe("uname", "-m", 5000, out aus) == 0 && aus.Trim().StartsWith("aarch64"); }
                catch { return false; }
            }
        }

        public static string ImSuchpfad(string datei)
        {
            string pfade = Environment.GetEnvironmentVariable("PATH") ?? "";
            foreach (string d in pfade.Split(Path.PathSeparator))
            {
                try
                {
                    if (d.Trim().Length == 0) continue;
                    string p = Path.Combine(Environment.ExpandEnvironmentVariables(d.Trim().Trim('"')), datei);
                    if (File.Exists(p)) return p;
                }
                catch { }
            }
            return null;
        }
    }
}

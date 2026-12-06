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
            Directory.CreateDirectory(skriptOrdner);
            string skript = Path.Combine(skriptOrdner, "claude-start.sh");
            StringBuilder sb = new StringBuilder();
            sb.Append("#!/bin/bash\n");
            sb.Append("# Vom Modell-Starter erzeugt, wird bei jedem Start überschrieben.\n");
            foreach (KeyValuePair<string, string> p in umgebung)
            {
                if (p.Value.Length == 0) sb.Append("unset " + p.Key + "\n");
                else sb.Append("export " + p.Key + "=" + Zitat(p.Value) + "\n");
            }
            sb.Append("cd " + Zitat(arbeitsordner) + " || exit 1\n");
            sb.Append("printf '\\033]0;Claude Code (lokal)\\007'\n");
            sb.Append(befehl + "\n");
            sb.Append("echo\necho \"Claude Code wurde beendet. Das Fenster bleibt offen.\"\nexec bash\n");
            File.WriteAllText(skript, sb.ToString(), new UTF8Encoding(false));

            string aufruf = "bash " + Zitat(skript);
            // Terminals in der Reihenfolge der Beliebtheit; das erste vorhandene gewinnt
            string[,] terminals =
            {
                { "x-terminal-emulator", "-e " + aufruf },
                { "gnome-terminal", "-- bash " + Zitat(skript) },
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
                psi.WorkingDirectory = arbeitsordner;
                Process.Start(psi);
                return;
            }
            throw new FileNotFoundException("Kein Terminalprogramm gefunden. Claude Code kann von Hand gestartet werden mit:\n" + aufruf);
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

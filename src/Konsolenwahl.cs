// Konsolenwahl.cs
//   Windows 11 öffnet Konsolenprogramme standardmäßig in „Windows Terminal“. Dessen Fenster gehört einem
//   fremden Prozess und lässt sich nicht in den Starter einbetten. Für den kurzen Moment des Starts stellt
//   der Starter deshalb die Einstellung „Standard-Terminalanwendung“ des Benutzers auf die klassische
//   Windows-Konsole um und setzt sie gleich danach wieder auf den alten Wert zurück.
//   Bleibt die Umstellung hängen (Absturz genau in dem Moment), stellt der nächste Start sie zurück.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using Microsoft.Win32;

namespace ModellStarter
{
    static class Konsolenwahl
    {
        const string Schluessel = @"Console\%%Startup";
        const string Klassisch = "{B23D10C0-E52E-411E-9D5B-C09FDF709C7D}";   // Windows-Konsolenhost (conhost)
        static readonly string[] Werte = { "DelegationConsole", "DelegationTerminal" };
        static readonly object sperre = new object();

        static string Merkdatei { get { return Path.Combine(Path.GetTempPath(), "modell-starter-konsole.txt"); } }

        delegate bool FensterRueckruf(IntPtr h, IntPtr p);
        [DllImport("user32.dll")] static extern bool EnumWindows(FensterRueckruf r, IntPtr p);
        [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetClassName(IntPtr h, StringBuilder name, int laenge);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetWindowText(IntPtr h, StringBuilder text, int laenge);
        [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr h);
        [DllImport("kernel32.dll", SetLastError = true)] static extern bool AttachConsole(uint pid);
        [DllImport("kernel32.dll")] static extern bool FreeConsole();
        [DllImport("kernel32.dll")] static extern IntPtr GetConsoleWindow();

        // Startet den Prozess so, dass er eine klassische Konsole bekommt. Wartet höchstens wartenMs auf deren Fenster.
        public static Process Starten(ProcessStartInfo psi, int wartenMs)
        {
            lock (sperre)
            {
                Dictionary<string, string> alt = Umstellen();
                try
                {
                    Process p = Process.Start(psi);
                    // Die Konsole liest die Einstellung beim Anlegen des Fensters: so lange umgestellt lassen
                    DateTime ende = DateTime.Now.AddMilliseconds(wartenMs);
                    while (p != null && DateTime.Now < ende)
                    {
                        Thread.Sleep(100);
                        try { if (p.HasExited) break; } catch { break; }
                        string k;
                        if (KonsolenFenster(p, out k) != IntPtr.Zero) break;
                    }
                    return p;
                }
                finally { Zuruecksetzen(alt); }
            }
        }

        // Beim Programmstart: eine hängengebliebene Umstellung zurücknehmen
        public static void Aufraeumen()
        {
            try
            {
                if (!File.Exists(Merkdatei)) return;
                Dictionary<string, string> alt = new Dictionary<string, string>();
                foreach (string z in File.ReadAllLines(Merkdatei))
                {
                    int i = z.IndexOf('=');
                    if (i > 0) alt[z.Substring(0, i)] = z.Substring(i + 1);
                }
                Zuruecksetzen(alt);
            }
            catch { }
        }

        static Dictionary<string, string> Umstellen()
        {
            Dictionary<string, string> alt = new Dictionary<string, string>();
            try
            {
                using (RegistryKey k = Registry.CurrentUser.CreateSubKey(Schluessel))
                {
                    if (k == null) return null;
                    StringBuilder merk = new StringBuilder();
                    foreach (string w in Werte)
                    {
                        object v = k.GetValue(w);
                        alt[w] = v as string;   // null = gab es nicht
                        merk.Append(w + "=" + (v as string ?? "") + "\r\n");
                    }
                    try { File.WriteAllText(Merkdatei, merk.ToString()); } catch { }
                    foreach (string w in Werte) k.SetValue(w, Klassisch, RegistryValueKind.String);
                }
                return alt;
            }
            catch { return null; }
        }

        static void Zuruecksetzen(Dictionary<string, string> alt)
        {
            if (alt == null) return;
            try
            {
                using (RegistryKey k = Registry.CurrentUser.CreateSubKey(Schluessel))
                {
                    if (k == null) return;
                    foreach (KeyValuePair<string, string> e in alt)
                    {
                        if (string.IsNullOrEmpty(e.Value)) { try { k.DeleteValue(e.Key, false); } catch { } }
                        else k.SetValue(e.Key, e.Value, RegistryValueKind.String);
                    }
                }
                try { File.Delete(Merkdatei); } catch { }
            }
            catch { }
        }

        // erstes sichtbares Fenster der Klasse, das dem Prozess gehört
        public static IntPtr FensterVon(int pid, string klasse)
        {
            IntPtr gefunden = IntPtr.Zero;
            try
            {
                EnumWindows(delegate(IntPtr h, IntPtr x)
                {
                    uint p;
                    GetWindowThreadProcessId(h, out p);
                    if (p != (uint)pid) return true;
                    StringBuilder sb = new StringBuilder(64);
                    GetClassName(h, sb, 64);
                    if (sb.ToString() == klasse) { gefunden = h; return false; }
                    return true;
                }, IntPtr.Zero);
            }
            catch { }
            return gefunden;
        }

        // Fenster der Konsole, in der der Prozess läuft. Erst über die Konsole selbst (AttachConsole + GetConsoleWindow,
        // klappt egal welcher conhost-Prozess das Fenster besitzt), dann über Fenster des Prozesses.
        // klasse = Fensterklasse des Gefundenen (ConsoleWindowClass = einbettbar; PseudoConsoleWindow = Windows Terminal)
        public static IntPtr KonsolenFenster(Process p, out string klasse)
        {
            klasse = "";
            IntPtr h = IntPtr.Zero;
            lock (sperre2)
            {
                try
                {
                    FreeConsole();
                    if (AttachConsole((uint)p.Id))
                    {
                        h = GetConsoleWindow();
                        FreeConsole();
                    }
                }
                catch { }
            }
            if (h != IntPtr.Zero) klasse = Klasse(h);
            if (h == IntPtr.Zero || klasse != "ConsoleWindowClass")
            {
                IntPtr f = FensterVon(p.Id, "ConsoleWindowClass");
                if (f != IntPtr.Zero) { h = f; klasse = "ConsoleWindowClass"; }
            }
            return klasse == "ConsoleWindowClass" ? h : IntPtr.Zero;
        }
        static readonly object sperre2 = new object();

        static string Klasse(IntPtr h)
        {
            StringBuilder sb = new StringBuilder(128);
            GetClassName(h, sb, 128);
            return sb.ToString();
        }

        // Für das Log, wenn das Einbetten nicht klappt: was hat Windows gemacht?
        public static string Diagnose(Process p)
        {
            StringBuilder d = new StringBuilder();
            try
            {
                d.Append("Windows " + Environment.OSVersion.Version);
                try
                {
                    using (RegistryKey k = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Windows NT\CurrentVersion"))
                        if (k != null) d.Append(" (Build " + k.GetValue("CurrentBuild") + ")");
                }
                catch { }
                try
                {
                    using (RegistryKey k = Registry.CurrentUser.OpenSubKey(Schluessel))
                        d.Append(", Standard-Terminal " + (k == null ? "nicht gesetzt" : (k.GetValue("DelegationTerminal") ?? "nicht gesetzt")));
                }
                catch { }
                bool weg = true; int code = 0;
                try { weg = p.HasExited; if (weg) code = p.ExitCode; } catch { }
                d.Append(", Prozess " + p.Id + (weg ? " beendet (Code " + code + ")" : " läuft"));
                string klasse = "";
                IntPtr h = IntPtr.Zero;
                if (!weg)
                {
                    lock (sperre2)
                    {
                        try { FreeConsole(); if (AttachConsole((uint)p.Id)) { h = GetConsoleWindow(); FreeConsole(); } else d.Append(", AttachConsole Fehler " + Marshal.GetLastWin32Error()); }
                        catch { }
                    }
                    if (h != IntPtr.Zero) klasse = Klasse(h);
                    d.Append(", Konsolenfenster " + (h == IntPtr.Zero ? "keins" : klasse + (IsWindowVisible(h) ? " sichtbar" : " unsichtbar")));
                }
                // neue Fenster mit „Claude“ im Titel (z. B. Windows Terminal)
                List<string> fremde = new List<string>();
                EnumWindows(delegate(IntPtr w, IntPtr x)
                {
                    if (!IsWindowVisible(w)) return true;
                    StringBuilder t = new StringBuilder(200);
                    GetWindowText(w, t, 200);
                    if (t.ToString().IndexOf("Claude", StringComparison.OrdinalIgnoreCase) < 0) return true;
                    uint pid; GetWindowThreadProcessId(w, out pid);
                    string name = "?";
                    try { name = Process.GetProcessById((int)pid).ProcessName; } catch { }
                    if (fremde.Count < 4) fremde.Add(Klasse(w) + "/" + name);
                    return true;
                }, IntPtr.Zero);
                if (fremde.Count > 0) d.Append(", Fenster mit „Claude“: " + string.Join(", ", fremde.ToArray()));
            }
            catch (Exception ex) { d.Append(", Diagnose-Fehler " + ex.Message); }
            return d.ToString();
        }

        // Gibt es ein Fenster von Windows Terminal? (für eine verständliche Meldung, wenn das Einbetten scheitert)
        public static bool WindowsTerminalOffen()
        {
            try { return Process.GetProcessesByName("WindowsTerminal").Length > 0; } catch { return false; }
        }
    }
}

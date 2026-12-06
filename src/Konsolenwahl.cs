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
                        if (FensterVon(p.Id, "ConsoleWindowClass") != IntPtr.Zero) break;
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

        // Gibt es ein Fenster von Windows Terminal? (für eine verständliche Meldung, wenn das Einbetten scheitert)
        public static bool WindowsTerminalOffen()
        {
            try { return Process.GetProcessesByName("WindowsTerminal").Length > 0; } catch { return false; }
        }
    }
}

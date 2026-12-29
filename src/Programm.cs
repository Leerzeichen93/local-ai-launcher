// Programm.cs
// Einstiegspunkt des Modell-Starters.

using System;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace ModellStarter
{
    static class Programm
    {
        [DllImport("user32.dll")]
        static extern bool SetProcessDPIAware();

        [STAThread]
        static void Main()
        {
            // Linux: Bildschirmskalierung lesen, muss vor allem anderen kommen
            LinuxAnzeige.Vorbereiten();

            // Scharfe Darstellung bei Windows-Skalierung (z. B. 150 %)
            try { SetProcessDPIAware(); } catch { }

            // falls beim letzten Claude-Start die Konsolen-Einstellung hängengeblieben ist: zurücksetzen
            if (!Plattform.IstLinux) Konsolenwahl.Aufraeumen();

            // neue sqlite3.dll vom letzten „PDF-Werkzeug installieren“ einsetzen (war da noch in Benutzung)
            try
            {
                string neu = System.IO.Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "sqlite3.dll.neu");
                if (System.IO.File.Exists(neu))
                {
                    string dll = neu.Substring(0, neu.Length - 4);
                    if (System.IO.File.Exists(dll)) System.IO.File.Delete(dll);
                    System.IO.File.Move(neu, dll);
                }
            }
            catch { }
            try { SqlDb.Laden(System.IO.Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "sqlite3.dll")); } catch { }

            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);

            Application.ThreadException += delegate(object s, System.Threading.ThreadExceptionEventArgs e)
            {
                Hinweisfenster.Show("Unerwarteter Fehler:\n\n" + e.Exception.ToString(),
                    "Modell-Starter", MessageBoxButtons.OK, MessageBoxIcon.Error);
            };

            // Farbschema vor dem Aufbau der Fenster setzen: „Wie Windows“ (Standard), hell oder dunkel
            // (der alte Eintrag design= aus 1.9 zählt nicht mehr, damit der Starter jetzt Windows folgt)
            string farbe = "system";
            try
            {
                string zustand = System.IO.Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "zustand.ini");
                System.Collections.Generic.Dictionary<string, string> w = IniDatei.Lesen(zustand);
                string d;
                if (w.TryGetValue("farbschema", out d)) farbe = d;
            }
            catch { }
            try { Farbschema.Starten(farbe); } catch { Farbschema.Setzen(false); }
            Farbschema.Beobachten();

            Application.Run(new Hauptfenster(Konfiguration.Laden()));
        }
    }
}

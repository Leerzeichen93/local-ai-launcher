// Strata.cs
// Zweite Engine neben llama.cpp: Strata (github.com/Niko1221/Strata).
//   Strata bringt eigene, abgestimmte Modellpakete mit (z. B. Qwen4-35B-A3B) und lädt sie selbst herunter.
//   Beliebige .gguf-Dateien aus dem Modellordner laufen weiter mit llama.cpp.
//   Start:   strata launch --family <Familie> --model <Paket> --port <Port> --yes --no-tui [--api-key K | --no-api-key]
//   Stopp:   strata launch --stop
//   Update:  strata update
//   Strata spricht die Schnittstellen von OpenAI und Anthropic, Claude Code verbindet sich wie bei llama-server.
// Einstellungen in strata.ini neben dem Starter.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Text;
using System.Threading;
using System.Windows.Forms;

namespace ModellStarter
{
    class StrataEinstellungen
    {
        public string Familie = "qwen", Modell = "q2_0", Weitere = "", Schluessel = "", Exe = "";
        public int Port = 8080, Kontext = 65536;
        public bool SchluesselAn;

        static string Pfad(Konfiguration k) { return Path.Combine(k.ProgrammOrdner, "strata.ini"); }

        public static StrataEinstellungen Laden(Konfiguration k)
        {
            StrataEinstellungen e = new StrataEinstellungen();
            Dictionary<string, string> w = IniDatei.Lesen(Pfad(k));
            string s; int n;
            if (w.TryGetValue("familie", out s) && s.Trim().Length > 0) e.Familie = s.Trim();
            if (w.TryGetValue("modell", out s) && s.Trim().Length > 0) e.Modell = s.Trim();
            if (w.TryGetValue("weitere", out s)) e.Weitere = s.Trim();
            if (w.TryGetValue("schluessel", out s)) e.Schluessel = s.Trim();
            if (w.TryGetValue("exe", out s)) e.Exe = s.Trim();
            if (w.TryGetValue("port", out s) && int.TryParse(s, out n) && n > 0 && n < 65536) e.Port = n;
            if (w.TryGetValue("kontext", out s) && int.TryParse(s, out n) && n >= 4096) e.Kontext = n;
            e.SchluesselAn = w.TryGetValue("schluessel_an", out s) && s == "ja";
            return e;
        }

        public void Speichern(Konfiguration k)
        {
            string p = Pfad(k);
            if (!File.Exists(p))
                File.WriteAllText(p, "# Einstellungen für Strata (zweite Engine im Modell-Starter).\r\n", new UTF8Encoding(false));
            Dictionary<string, string> w = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            w["familie"] = Familie;
            w["modell"] = Modell;
            w["port"] = Port.ToString(CultureInfo.InvariantCulture);
            w["kontext"] = Kontext.ToString(CultureInfo.InvariantCulture);
            w["schluessel_an"] = SchluesselAn ? "ja" : "nein";
            w["schluessel"] = Schluessel;
            w["weitere"] = Weitere;
            w["exe"] = Exe;
            IniDatei.Schreiben(p, w);
        }

        public string AktiverSchluessel { get { return SchluesselAn && Schluessel.Length > 0 ? Schluessel : null; } }

        public string Argumente()
        {
            string a = "launch --family " + Zitat(Familie) + " --model " + Zitat(Modell) + " --port " + Port + " --yes --no-tui";
            a += AktiverSchluessel != null ? " --api-key " + Zitat(Schluessel) : " --no-api-key";
            if (Weitere.Length > 0) a += " " + Weitere;
            return a;
        }

        // Für Anzeige und Log: Schlüssel nicht im Klartext
        public string ArgumenteAnzeige()
        {
            return AktiverSchluessel != null ? Argumente().Replace(Zitat(Schluessel), "****") : Argumente();
        }

        public string Name { get { return "Strata · " + Familie + " " + Modell; } }
        public string Pfadkennung { get { return "strata:" + Familie + ":" + Modell; } }

        public string Kurzfassung()
        {
            return "Strata, Familie " + Familie + ", Paket " + Modell + ", Port " + Port + ", Kontext " + Kontext;
        }

        static string Zitat(string s) { return s.IndexOf(' ') >= 0 ? "\"" + s + "\"" : s; }
    }

    static class Strata
    {
        public const string Projektseite = "https://github.com/Niko1221/Strata";
        public const string InstallSkript = "https://github.com/Niko1221/Strata/releases/latest/download/install.ps1";

        // strata.exe suchen: eingestellter Pfad, übliche Installationsorte, Suchpfad
        public static string ExeFinden(StrataEinstellungen e)
        {
            if (e != null && e.Exe.Length > 0 && File.Exists(e.Exe)) return e.Exe;
            string name = Plattform.IstLinux ? "strata" : "strata.exe";
            List<string> orte = new List<string>();
            string home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            if (Plattform.IstLinux)
            {
                orte.Add(Path.Combine(home, ".local/bin"));
                orte.Add(Path.Combine(home, ".strata/bin"));
                orte.Add(Path.Combine(home, ".strata"));
                orte.Add("/usr/local/bin");
                orte.Add("/opt/strata");
            }
            else
            {
                string lad = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
                string pf = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
                orte.Add(Path.Combine(lad, "Strata"));
                orte.Add(Path.Combine(lad, "Programs\\Strata"));
                orte.Add(Path.Combine(lad, "strata"));
                orte.Add(Path.Combine(pf, "Strata"));
                orte.Add(Path.Combine(home, ".strata"));
                orte.Add(Path.Combine(home, ".local\\bin"));
            }
            foreach (string o in orte)
            {
                string f = Suchen(o, name, 3);
                if (f != null) return f;
            }
            foreach (string d in (Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator))
            {
                try { string f = Path.Combine(d.Trim().Trim('"'), name); if (d.Trim().Length > 0 && File.Exists(f)) return f; } catch { }
            }
            return null;
        }

        static string Suchen(string ordner, string name, int tiefe)
        {
            try
            {
                if (!Directory.Exists(ordner)) return null;
                string f = Path.Combine(ordner, name);
                if (File.Exists(f)) return f;
                if (tiefe <= 0) return null;
                foreach (string d in Directory.GetDirectories(ordner))
                {
                    string n = Path.GetFileName(d).ToLowerInvariant();
                    if (n == "models" || n == "modelle" || n == "cache" || n == "logs" || n.StartsWith(".")) continue;
                    string r = Suchen(d, name, tiefe - 1);
                    if (r != null) return r;
                }
            }
            catch { }
            return null;
        }

        public static string Version(string exe)
        {
            if (exe == null) return null;
            foreach (string arg in new string[] { "--version", "version" })
            {
                string aus;
                int code = Netz.Ausgabe(exe, arg, 10000, out aus);
                if (code == 0 && aus.Trim().Length > 0)
                {
                    string z = aus.Trim().Split('\n')[0].Trim();
                    return z.Length > 60 ? z.Substring(0, 60) : z;
                }
            }
            return "";
        }

        // Offizielles Installationsskript in einem sichtbaren PowerShell-Fenster (wartet, bis es geschlossen ist)
        public static int Installieren()
        {
            if (Plattform.IstLinux) { Plattform.Oeffnen(Projektseite); return 0; }
            string befehl = "-NoProfile -ExecutionPolicy Bypass -Command \"$Host.UI.RawUI.WindowTitle = 'Strata installieren'; "
                + "irm -TimeoutSec 120 " + InstallSkript + " | iex; Write-Host ''; Read-Host 'Fertig. Fenster mit Enter schliessen'\"";
            return Netz.Sichtbar("powershell.exe", befehl, 60 * 60 * 1000);
        }

        public static int Aktualisieren(string exe)
        {
            if (Plattform.IstLinux) return Netz.Sichtbar("x-terminal-emulator", "-e sh -c '" + exe + " update; echo; read -p \"Enter druecken\" x'", 60 * 60 * 1000);
            return Netz.Sichtbar("cmd.exe", "/s /c \"title Strata aktualisieren && \"" + exe + "\" update & echo. & pause\"", 60 * 60 * 1000);
        }

        // Zeigt in einem eigenen Fenster, was Strata für die Auswahl laden würde (ohne zu starten)
        public static void PlanZeigen(string exe, StrataEinstellungen e)
        {
            string arg = "launch --plan --family " + e.Familie + " --model " + e.Modell;
            if (Plattform.IstLinux) { Process.Start("x-terminal-emulator", "-e sh -c '" + exe + " " + arg + "; echo; read -p \"Enter druecken\" x'"); return; }
            ProcessStartInfo psi = new ProcessStartInfo("cmd.exe", "/s /k \"title Strata: Auswahl prüfen && \"" + exe + "\" " + arg + "\"");
            psi.UseShellExecute = false;
            Process.Start(psi);
        }

        public static void Stoppen(string exe)
        {
            if (exe == null) return;
            string aus;
            Netz.Ausgabe(exe, "launch --stop", 20000, out aus);
        }
    }

    // ==================================================================== Feld im Lader (linke Karte)

    class StrataFeld : TableLayoutPanel
    {
        readonly Konfiguration konfig;
        StrataEinstellungen e;
        ComboBox familie, modell;
        NumericUpDown port, kontext;
        Schalter schluesselAn;
        TextBox schluessel, weitere;
        Label status;
        Knopf installieren, plan;
        bool laedt;
        string exe;

        public event Action Geaendert;
        public StrataEinstellungen Einstellungen { get { return e; } }
        public string Exe { get { return exe; } }

        static int S(int p) { return Design.S(p); }

        public StrataFeld(Konfiguration k)
        {
            konfig = k;
            e = StrataEinstellungen.Laden(k);
            ColumnCount = 1;
            ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            BackColor = Design.Flaeche;
            AutoScroll = true;
            Padding = new Padding(0, 0, S(6), 0);

            status = Design.Text("", 13, Design.Gedaempft, false);
            status.MaximumSize = new Size(S(310), 0);
            status.Margin = new Padding(0, 0, 0, S(8));
            Controls.Add(status);

            Controls.Add(Beschriftung("Modellfamilie"));
            familie = Auswahl("qwen", "inkling", "hy");
            Controls.Add(familie);
            Controls.Add(Beschriftung("Modellpaket"));
            modell = Auswahl("q2_0", "compact", "balanced", "ultra");
            Controls.Add(modell);
            Label h = Design.Text("Strata lädt das Paket beim ersten Start selbst herunter. Welche Namen es gibt, zeigt „Auswahl prüfen“.", 13, Design.Gedaempft, false);
            h.MaximumSize = new Size(S(310), 0);
            h.Margin = new Padding(0, S(4), 0, S(4));
            Controls.Add(h);

            Controls.Add(Beschriftung("Port"));
            port = Zahl(1024, 65535, 1);
            Controls.Add(port);
            Controls.Add(Beschriftung("Kontext für Claude Code (Tokens)"));
            kontext = Zahl(4096, 1048576, 8192);
            Controls.Add(kontext);

            schluesselAn = new Schalter("API-Schlüssel verlangen");
            schluesselAn.Margin = new Padding(0, S(12), 0, 0);
            schluesselAn.CheckedChanged += delegate { schluessel.Enabled = schluesselAn.Checked; if (schluesselAn.Checked && schluessel.Text.Trim().Length == 0) schluessel.Text = NeuerSchluessel(); Uebernehmen(); };
            Controls.Add(schluesselAn);
            schluessel = Feld();
            Controls.Add(schluessel);
            Controls.Add(Beschriftung("Weitere Parameter für strata launch"));
            weitere = Feld();
            Controls.Add(weitere);

            FlowLayoutPanel r = new FlowLayoutPanel();
            r.AutoSize = true;
            r.WrapContents = true;
            r.BackColor = Design.Flaeche;
            r.Margin = new Padding(0, S(12), 0, 0);
            installieren = new Knopf("Strata installieren", KnopfArt.Sekundaer);
            installieren.Margin = new Padding(0, 0, S(8), S(8));
            installieren.Click += delegate { InstallierenOderAktualisieren(); };
            plan = new Knopf("Auswahl prüfen", KnopfArt.Sekundaer);
            plan.Margin = new Padding(0, 0, 0, S(8));
            plan.Click += delegate
            {
                if (exe == null) { Hinweis("Strata ist noch nicht installiert."); return; }
                Uebernehmen();
                try { Strata.PlanZeigen(exe, e); } catch (Exception ex) { Hinweis(ex.Message); }
            };
            Knopf seite = new Knopf("Strata-Seite", KnopfArt.Sekundaer);
            seite.Margin = new Padding(0, 0, S(8), 0);
            seite.Click += delegate { try { Plattform.Oeffnen(Strata.Projektseite); } catch { } };
            Knopf exeWaehlen = new Knopf("strata.exe …", KnopfArt.Sekundaer);
            exeWaehlen.Click += delegate { ExeWaehlen(); };
            r.Controls.Add(installieren);
            r.Controls.Add(plan);
            r.SetFlowBreak(plan, true);
            r.Controls.Add(seite);
            r.Controls.Add(exeWaehlen);
            Controls.Add(r);

            foreach (Control c in new Control[] { familie, modell, weitere, schluessel }) c.TextChanged += delegate { Uebernehmen(); };
            port.ValueChanged += delegate { Uebernehmen(); };
            kontext.ValueChanged += delegate { Uebernehmen(); };

            Anzeigen();
            status.Text = "Sucht Strata …";
            HandleCreated += delegate { Pruefen(); };
        }

        Label Beschriftung(string t)
        {
            Label l = Design.Text(t, 13, Design.Gedaempft, false);
            l.Margin = new Padding(0, S(8), 0, S(2));
            return l;
        }

        ComboBox Auswahl(params string[] werte)
        {
            ComboBox c = new ComboBox();
            c.DropDownStyle = ComboBoxStyle.DropDown;
            c.Font = Design.Schrift(14);
            c.Items.AddRange(werte);
            c.Dock = DockStyle.Top;
            c.Margin = new Padding(0);
            return c;
        }

        NumericUpDown Zahl(int min, int max, int schritt)
        {
            NumericUpDown n = new NumericUpDown();
            n.Minimum = min; n.Maximum = max; n.Increment = schritt;
            n.Font = Design.Schrift(14);
            n.Width = S(160);
            n.Margin = new Padding(0);
            n.ThousandsSeparator = false;
            return n;
        }

        TextBox Feld()
        {
            TextBox t = new TextBox();
            t.Font = Design.Schrift(14);
            t.Dock = DockStyle.Top;
            t.Margin = new Padding(0, S(4), 0, 0);
            return t;
        }

        static string NeuerSchluessel()
        {
            return "sk-local-" + Guid.NewGuid().ToString("N").Substring(0, 20);
        }

        void Anzeigen()
        {
            laedt = true;
            familie.Text = e.Familie;
            modell.Text = e.Modell;
            port.Value = Math.Max(port.Minimum, Math.Min(port.Maximum, e.Port));
            kontext.Value = Math.Max(kontext.Minimum, Math.Min(kontext.Maximum, e.Kontext));
            schluesselAn.Checked = e.SchluesselAn;
            schluessel.Text = e.Schluessel;
            schluessel.Enabled = e.SchluesselAn;
            weitere.Text = e.Weitere;
            laedt = false;
        }

        void Uebernehmen()
        {
            if (laedt) return;
            e.Familie = familie.Text.Trim().Length > 0 ? familie.Text.Trim() : "qwen";
            e.Modell = modell.Text.Trim().Length > 0 ? modell.Text.Trim() : "q2_0";
            e.Port = (int)port.Value;
            e.Kontext = (int)kontext.Value;
            e.SchluesselAn = schluesselAn.Checked;
            e.Schluessel = schluessel.Text.Trim();
            e.Weitere = weitere.Text.Trim();
            try { e.Speichern(konfig); } catch { }
            if (Geaendert != null) Geaendert();
        }

        // Sucht strata.exe und liest die Version im Hintergrund
        public void Pruefen()
        {
            status.ForeColor = Design.Gedaempft;
            status.Text = "Sucht Strata …";
            Thread t = new Thread(delegate()
            {
                string x = Strata.ExeFinden(e);
                string v = x != null ? Strata.Version(x) : null;
                try
                {
                    BeginInvoke(new Action(delegate
                    {
                        exe = x;
                        if (x == null)
                        {
                            status.ForeColor = Design.Tinte;
                            status.Text = "Strata ist nicht installiert. „Strata installieren“ lädt es mit dem offiziellen Installationsskript.";
                            installieren.Text = "Strata installieren";
                        }
                        else
                        {
                            status.ForeColor = Design.Gedaempft;
                            status.Text = "Installiert" + (v != null && v.Length > 0 ? ": " + v : "") + "\n" + x;
                            installieren.Text = "Strata aktualisieren";
                        }
                        if (Geaendert != null) Geaendert();
                    }));
                }
                catch { }
            });
            t.IsBackground = true;
            t.Start();
        }

        void InstallierenOderAktualisieren()
        {
            bool neu = exe == null;
            if (neu && Hinweisfenster.Show(FindForm(), "Strata wird mit dem offiziellen Installationsskript von GitHub installiert. Dafür öffnet sich ein PowerShell-Fenster; "
                + "dort ggf. Fragen beantworten und das Fenster am Ende mit Enter schließen.\n\nJetzt installieren?",
                "Strata", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;
            installieren.Enabled = false;
            status.Text = neu ? "Installiert Strata (eigenes Fenster) …" : "Aktualisiert Strata (eigenes Fenster) …";
            string x = exe;
            Thread t = new Thread(delegate()
            {
                try { if (neu) Strata.Installieren(); else Strata.Aktualisieren(x); } catch { }
                try { BeginInvoke(new Action(delegate { installieren.Enabled = true; Pruefen(); })); } catch { }
            });
            t.IsBackground = true;
            t.Start();
        }

        void ExeWaehlen()
        {
            using (OpenFileDialog d = new OpenFileDialog())
            {
                d.Title = "strata.exe wählen";
                d.Filter = Plattform.IstLinux ? "strata|strata|Alle Dateien|*" : "strata.exe|strata.exe|Programme (*.exe)|*.exe";
                if (d.ShowDialog(FindForm()) != DialogResult.OK) return;
                e.Exe = d.FileName;
                try { e.Speichern(konfig); } catch { }
                Pruefen();
            }
        }

        void Hinweis(string text)
        {
            Hinweisfenster.Show(FindForm(), text, "Strata", MessageBoxButtons.OK, MessageBoxIcon.Information);
        }
    }
}

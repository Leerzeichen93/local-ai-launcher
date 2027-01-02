// Reiter „Training“: eigene Modelle mit Unsloth Studio nachtrainieren (Feintuning mit LoRA/QLoRA).
// Der Starter installiert Unsloth Studio über das offizielle Installationsskript, startet es auf
// einem freien Port (nur für diesen Rechner) und öffnet es im Browser. Das Training selbst läuft
// in der Weboberfläche von Unsloth Studio.
//
// Unsloth Studio liegt nach der Installation in %USERPROFILE%\.unsloth\studio (unter Linux ~/.unsloth/studio),
// der Befehl heißt „unsloth studio -p <Port>“, Gesundheitsprüfung: GET /api/health →
// {"status":"healthy","service":"Unsloth UI Backend",…}. Quelle: unsloth.ai/docs/new/studio/install

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Windows.Forms;

namespace ModellStarter
{
    static class UnslothStudio
    {
        public const int ErsterPort = 8888;     // wie der Starter von Unsloth selbst (8888 … 8908)
        public const int LetzterPort = 8908;
        public const string Doku = "https://unsloth.ai/docs/get-started/unsloth-studio";
        public const string Anforderungen = "https://unsloth.ai/docs/get-started/fine-tuning-for-beginners/unsloth-requirements";

        static Process prozess;      // vom Starter gestartet (Konsolenfenster bzw. Hintergrundprozess)

        // Installationsordner wie im Installationsskript: UNSLOTH_STUDIO_HOME > STUDIO_HOME > UNSLOTH_HOME\studio > ~\.unsloth\studio
        public static string Ordner()
        {
            string e = Umgebung("UNSLOTH_STUDIO_HOME") ?? Umgebung("STUDIO_HOME");
            if (e != null) return e;
            string h = Umgebung("UNSLOTH_HOME");
            if (h != null) return Path.Combine(h, "studio");
            return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".unsloth", "studio");
        }

        static string Umgebung(string name)
        {
            string w = null;
            try { w = Environment.GetEnvironmentVariable(name, EnvironmentVariableTarget.User); } catch { }
            if (string.IsNullOrEmpty(w)) w = Environment.GetEnvironmentVariable(name);
            return string.IsNullOrEmpty(w) ? null : w.Trim();
        }

        // Der Befehl „unsloth“ (null = nicht installiert)
        public static string Befehl()
        {
            string o = Ordner();
            List<string> kandidaten = new List<string>();
            if (Plattform.IstLinux)
            {
                kandidaten.Add(Path.Combine(o, "bin/unsloth"));
                kandidaten.Add(Path.Combine(o, "unsloth_studio/bin/unsloth"));
                kandidaten.Add(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".local/bin/unsloth"));
            }
            else
            {
                kandidaten.Add(Path.Combine(o, @"bin\unsloth.exe"));
                kandidaten.Add(Path.Combine(o, @"bin\unsloth.cmd"));
                kandidaten.Add(Path.Combine(o, @"unsloth_studio\Scripts\unsloth.exe"));
            }
            foreach (string k in kandidaten) if (File.Exists(k)) return k;
            return Plattform.ImSuchpfad(Plattform.IstLinux ? "unsloth" : "unsloth.exe") ?? (Plattform.IstLinux ? null : Plattform.ImSuchpfad("unsloth.cmd"));
        }

        public static bool Installiert { get { return Befehl() != null; } }

        public static bool GitDa()
        {
            string aus;
            return Netz.Ausgabe("git", "--version", 15000, out aus) == 0;
        }

        // Installieren oder aktualisieren (gleicher Befehl) in einem sichtbaren Fenster; wartet, bis es geschlossen ist.
        // Studio startet danach nicht von selbst (UNSLOTH_SKIP_AUTOSTART), das macht der Starter.
        public static int Installieren(bool gitMitInstallieren)
        {
            if (Plattform.IstLinux)
                return Plattform.ImTerminal("Unsloth Studio installieren", "curl -fsSL https://unsloth.ai/install.sh | UNSLOTH_SKIP_AUTOSTART=1 sh", null, true, 3 * 60 * 60 * 1000);
            string ps = "$env:UNSLOTH_SKIP_AUTOSTART='1'; irm https://unsloth.ai/install.ps1 | iex";
            string git = gitMitInstallieren ? "winget install --id Git.Git -e --source winget --accept-package-agreements --accept-source-agreements & " : "";
            return Netz.Sichtbar("cmd.exe", "/s /c \"title Unsloth Studio installieren & " + git
                + "powershell -NoProfile -ExecutionPolicy Bypass -Command \"" + ps + "\" & echo. & echo Fertig. Dieses Fenster kann geschlossen werden. & pause\"", 3 * 60 * 60 * 1000);
        }

        // Läuft Unsloth Studio auf diesem Port?
        public static bool Gesund(int port)
        {
            // erst ein schneller Verbindungsversuch, damit freie Ports nicht je eine Sekunde kosten
            try
            {
                using (TcpClient c = new TcpClient())
                {
                    IAsyncResult r = c.BeginConnect(IPAddress.Loopback, port, null, null);
                    if (!r.AsyncWaitHandle.WaitOne(150) || !c.Connected) return false;
                    c.EndConnect(r);
                }
            }
            catch { return false; }
            try
            {
                HttpWebRequest q = (HttpWebRequest)WebRequest.Create("http://127.0.0.1:" + port + "/api/health");
                q.Proxy = null;
                q.Timeout = 1500;
                q.ReadWriteTimeout = 1500;
                using (WebResponse a = q.GetResponse())
                using (StreamReader l = new StreamReader(a.GetResponseStream(), Encoding.UTF8))
                {
                    string t = l.ReadToEnd();
                    return t.Contains("Unsloth UI Backend") && t.Contains("healthy");
                }
            }
            catch { return false; }
        }

        // Port, auf dem Studio schon läuft (0 = keiner); bevorzugt den zuletzt bekannten
        public static int LaufenderPort(int bekannt)
        {
            if (bekannt > 0 && Gesund(bekannt)) return bekannt;
            for (int p = ErsterPort; p <= LetzterPort; p++) if (p != bekannt && Gesund(p)) return p;
            return 0;
        }

        static bool PortFrei(int port)
        {
            TcpListener l = null;
            try { l = new TcpListener(IPAddress.Loopback, port); l.Start(); return true; }
            catch { return false; }
            finally { if (l != null) try { l.Stop(); } catch { } }
        }

        public static int FreierPort()
        {
            for (int p = ErsterPort; p <= LetzterPort; p++) if (PortFrei(p)) return p;
            return 0;
        }

        public static bool VomStarterGestartet
        {
            get { try { return prozess != null && !prozess.HasExited; } catch { return false; } }
        }

        // Startet „unsloth studio -p <port>“. Windows: eigenes, minimiertes Konsolenfenster (Ausgabe sichtbar),
        // Linux: im Hintergrund, Ausgabe in logs/unsloth-studio.log
        public static void Starten(string befehl, int port, string logOrdner)
        {
            ProcessStartInfo psi;
            if (Plattform.IstLinux)
            {
                try { Directory.CreateDirectory(logOrdner); } catch { }
                string log = Path.Combine(logOrdner, "unsloth-studio.log");
                psi = new ProcessStartInfo("/bin/sh", "-c " + Plattform.Zitat("exec " + Plattform.Zitat(befehl) + " studio -p " + port + " >> " + Plattform.Zitat(log) + " 2>&1"));
                psi.UseShellExecute = false;
            }
            else
            {
                psi = new ProcessStartInfo("cmd.exe", "/s /k \"title Unsloth Studio (Port " + port + ") & \"" + befehl + "\" studio -p " + port + "\"");
                psi.UseShellExecute = true;
                psi.WindowStyle = ProcessWindowStyle.Minimized;
            }
            psi.WorkingDirectory = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            prozess = Process.Start(psi);
        }

        // Beendet das vom Starter gestartete Studio samt Unterprozessen
        public static void Beenden()
        {
            Process p = prozess;
            prozess = null;
            if (p == null) return;
            try
            {
                if (p.HasExited) return;
                if (Plattform.IstLinux) { string aus; Netz.Ausgabe("pkill", "-TERM -P " + p.Id, 5000, out aus); p.Kill(); }
                else { string aus; Netz.Ausgabe("taskkill", "/PID " + p.Id + " /T /F", 15000, out aus); }
            }
            catch { }
        }

        // Grobe Mindestwerte von Unsloth (QLoRA 4-Bit), in GB VRAM, je Modellgröße in Milliarden Parametern
        public static readonly double[,] QloraVram = {
            { 1, 2 }, { 3, 3.5 }, { 7, 5 }, { 8, 6 }, { 9, 6.5 }, { 11, 7.5 }, { 14, 8.5 }, { 27, 22 }, { 32, 26 }, { 70, 41 } };
    }

    class TrainingSeite : Panel
    {
        readonly Konfiguration konfig;
        TableLayoutPanel spalte, tabelle;
        Label status, vramText;
        Knopf installKnopf, startKnopf, oeffnenKnopf, beendenKnopf;
        Timer takt;
        int port;               // zuletzt gefundener Port (0 = läuft nicht)
        bool installiert, arbeitet, pruefLaeuft;
        double vramZuletzt = -2;

        public Func<double> VramGesamtGb;     // -1 = unbekannt
        public Func<bool> ServerLaeuft;
        public Action ServerStoppen;
        public Func<string> ModellOrdner;

        static int S(int p) { return Design.S(p); }

        public TrainingSeite(Konfiguration k)
        {
            konfig = k;
            AutoScroll = true;
            BackColor = Design.Hintergrund;
            spalte = new TableLayoutPanel();
            spalte.Dock = DockStyle.Top;
            spalte.AutoSize = true;
            spalte.ColumnCount = 1;
            spalte.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            Controls.Add(spalte);

            // ---------------- Unsloth Studio
            Karte u = NeueKarte("Modelle trainieren mit Unsloth Studio",
                "Unsloth Studio trainiert Modelle mit eigenen Daten nach (Feintuning mit LoRA/QLoRA), im Browser und ganz auf diesem Rechner. "
                + "Der Starter installiert es, startet es nur für diesen Rechner und öffnet es. Beim ersten Öffnen legt Unsloth Studio ein eigenes Passwort fest.");
            status = Design.Text("Prüft …", 14, Design.Gedaempft, false);
            status.Margin = new Padding(0, 0, 0, S(12));
            u.Inhalt.Controls.Add(status);
            FlowLayoutPanel r = Reihe();
            startKnopf = new Knopf("Starten und öffnen", KnopfArt.Primaer);
            startKnopf.Margin = new Padding(0, 0, S(8), S(6));
            startKnopf.Click += delegate { StartenUndOeffnen(); };
            oeffnenKnopf = new Knopf("Im Browser öffnen", KnopfArt.Sekundaer);
            oeffnenKnopf.Margin = new Padding(0, 0, S(8), S(6));
            oeffnenKnopf.Click += delegate { if (port > 0) try { Plattform.Oeffnen("http://127.0.0.1:" + port); } catch { } };
            beendenKnopf = new Knopf("Beenden", KnopfArt.Sekundaer);
            beendenKnopf.Margin = new Padding(0, 0, S(8), S(6));
            beendenKnopf.Click += delegate { UnslothStudio.Beenden(); status.Text = "Wird beendet …"; Pruefen(); };
            installKnopf = new Knopf("Installieren", KnopfArt.Sekundaer);
            installKnopf.Margin = new Padding(0, 0, S(8), S(6));
            installKnopf.Click += delegate { Installieren(); };
            Knopf doku = new Knopf("Anleitung", KnopfArt.Sekundaer);
            doku.Margin = new Padding(0, 0, S(8), S(6));
            doku.Click += delegate { try { Plattform.Oeffnen(UnslothStudio.Doku); } catch { } };
            new ToolTip().SetToolTip(doku, "Anleitung von Unsloth Studio im Browser (englisch)");
            r.Controls.Add(startKnopf);
            r.Controls.Add(oeffnenKnopf);
            r.Controls.Add(beendenKnopf);
            r.Controls.Add(installKnopf);
            r.Controls.Add(doku);
            u.Inhalt.Controls.Add(r);

            // ---------------- Grafikkarte
            Karte g = NeueKarte("Was auf diese Grafikkarte passt",
                "Mindestwerte von Unsloth für QLoRA (4 Bit). Beim Training muss der Grafikspeicher frei sein: Der Starter bietet an, das laufende Modell vorher anzuhalten. "
                + "Kleine Modelle (1 bis 4 Milliarden Parameter) und kurze Texte gehen am besten.");
            vramText = Design.Text("", 14, Design.Tinte, true);
            vramText.Margin = new Padding(0, 0, 0, S(8));
            g.Inhalt.Controls.Add(vramText);
            tabelle = new TableLayoutPanel();
            tabelle.AutoSize = true;
            tabelle.ColumnCount = 3;
            tabelle.BackColor = Design.Flaeche;
            tabelle.Margin = new Padding(0, 0, 0, S(4));
            g.Inhalt.Controls.Add(tabelle);

            // ---------------- Ergebnis nutzen
            Karte e = NeueKarte("Trainiertes Modell im Starter nutzen",
                "In Unsloth Studio beim Exportieren das Format GGUF wählen (z. B. Q4_K_M) und die .gguf-Datei in den Modellordner legen. "
                + "Danach erscheint sie links in der Modellliste (Knopf „Aktualisieren“) und läuft mit llama.cpp, im Chat und in Claude Code.");
            FlowLayoutPanel er = Reihe();
            Knopf mo = new Knopf("Modellordner öffnen", KnopfArt.Sekundaer);
            mo.Margin = new Padding(0, 0, S(8), 0);
            mo.Click += delegate
            {
                string o = ModellOrdner != null ? ModellOrdner() : konfig.ModelleOrdner;
                try { if (!string.IsNullOrEmpty(o) && Directory.Exists(o)) Plattform.OrdnerOeffnen(o); } catch { }
            };
            Knopf uo = new Knopf("Ordner von Unsloth Studio", KnopfArt.Sekundaer);
            uo.Click += delegate { try { string o = UnslothStudio.Ordner(); if (Directory.Exists(o)) Plattform.OrdnerOeffnen(o); } catch { } };
            new ToolTip().SetToolTip(uo, UnslothStudio.Ordner());
            er.Controls.Add(mo);
            er.Controls.Add(uo);
            e.Inhalt.Controls.Add(er);

            takt = new Timer();
            takt.Interval = 4000;
            takt.Tick += delegate { Pruefen(); };
            VisibleChanged += delegate
            {
                if (Visible) { TabelleFuellen(); Pruefen(); takt.Start(); }
                else takt.Stop();
            };
            Resize += delegate { Neuordnen(); };
            Knoepfe();
        }

        // Status im Hintergrund prüfen (installiert? läuft auf welchem Port?)
        void Pruefen()
        {
            if (pruefLaeuft) return;
            pruefLaeuft = true;
            int bekannt = port;
            System.Threading.Thread th = new System.Threading.Thread(delegate()
            {
                bool inst = UnslothStudio.Installiert;
                int p = UnslothStudio.LaufenderPort(bekannt);
                try
                {
                    BeginInvoke(new MethodInvoker(delegate
                    {
                        pruefLaeuft = false;
                        installiert = inst;
                        port = p;
                        if (!arbeitet) StatusZeigen();
                        Knoepfe();
                    }));
                }
                catch { pruefLaeuft = false; }
            });
            th.IsBackground = true;
            th.Start();
        }

        void StatusZeigen()
        {
            if (port > 0)
            {
                status.ForeColor = Design.Ok;
                status.Text = "Unsloth Studio läuft unter http://127.0.0.1:" + port
                    + (UnslothStudio.VomStarterGestartet ? (Plattform.IstLinux ? " (vom Starter gestartet)." : " (Fenster „Unsloth Studio“ in der Taskleiste).") : ".");
            }
            else if (installiert)
            {
                status.ForeColor = Design.Tinte2;
                status.Text = "Installiert, läuft gerade nicht. „Starten und öffnen“ startet es und öffnet den Browser.";
            }
            else
            {
                status.ForeColor = Design.Tinte2;
                status.Text = "Noch nicht installiert. „Installieren“ lädt Unsloth Studio über das offizielle Skript von unsloth.ai (einige GB, dauert eine Weile). "
                    + "Gebraucht werden eine NVIDIA-Grafikkarte mit aktuellem Treiber und Git.";
            }
            Neuordnen();
        }

        void Knoepfe()
        {
            bool l = port > 0;
            startKnopf.Visible = !l && installiert;
            oeffnenKnopf.Visible = l;
            beendenKnopf.Visible = l && UnslothStudio.VomStarterGestartet;
            installKnopf.Text = installiert ? "Aktualisieren" : "Installieren";
            installKnopf.Art = installiert ? KnopfArt.Sekundaer : KnopfArt.Primaer;
            installKnopf.Invalidate();
            installKnopf.Enabled = !arbeitet && !l;
            startKnopf.Enabled = !arbeitet;
            new ToolTip().SetToolTip(installKnopf, l ? "Zum Aktualisieren Unsloth Studio zuerst beenden" : "Offizielles Installationsskript von unsloth.ai in einem eigenen Fenster ausführen");
        }

        void Installieren()
        {
            if (arbeitet) return;
            bool git = true;
            if (!Plattform.IstLinux) git = UnslothStudio.GitDa();
            string text = (installiert ? "Unsloth Studio wird jetzt aktualisiert" : "Unsloth Studio wird jetzt installiert")
                + ", mit dem offiziellen Skript von unsloth.ai in einem eigenen Fenster:\n\n"
                + "•  lädt Python, PyTorch mit CUDA und Unsloth (mehrere GB, je nach Leitung 10 bis 30 Minuten)\n"
                + "•  installiert nach " + UnslothStudio.Ordner() + "\n"
                + "•  legt eine Verknüpfung „Unsloth Studio“ auf dem Desktop und im Startmenü an\n"
                + (git ? "" : "•  Git fehlt noch und wird vorher über winget installiert\n")
                + "\nWenn das Fenster „Fertig“ meldet, schließen und hier „Starten und öffnen“ drücken.\n\nJetzt " + (installiert ? "aktualisieren" : "installieren") + "?";
            if (Hinweisfenster.Show(FindForm(), text, "Unsloth Studio", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;
            arbeitet = true;
            Knoepfe();
            status.ForeColor = Design.Gedaempft;
            status.Text = (installiert ? "Aktualisiert" : "Installiert") + " Unsloth Studio (eigenes Fenster) …";
            Neuordnen();
            bool mitGit = !git;
            System.Threading.Thread th = new System.Threading.Thread(delegate()
            {
                int code = UnslothStudio.Installieren(mitGit);
                bool ok = UnslothStudio.Installiert;
                try
                {
                    BeginInvoke(new MethodInvoker(delegate
                    {
                        arbeitet = false;
                        installiert = ok;
                        if (ok) StatusZeigen();
                        else
                        {
                            status.ForeColor = Design.Schlecht;
                            status.Text = code == -2 ? "Das Installationsfenster ließ sich nicht öffnen."
                                : "Unsloth Studio wurde nicht gefunden. Bitte die Meldungen im Installationsfenster ansehen und es noch einmal versuchen.";
                            Neuordnen();
                        }
                        Knoepfe();
                        Pruefen();
                    }));
                }
                catch { }
            });
            th.IsBackground = true;
            th.Start();
        }

        // auch vom Reiter „Benchmark“ aufgerufen
        public void StartenUndOeffnen()
        {
            if (arbeitet) return;
            IntPtr fenster = Handle;      // BeginInvoke braucht das Fenster, auch wenn dieser Reiter noch nie offen war
            string befehl = UnslothStudio.Befehl();
            if (befehl == null) { installiert = false; StatusZeigen(); Knoepfe(); return; }
            if (ServerLaeuft != null && ServerLaeuft())
            {
                DialogResult a = Hinweisfenster.Show(FindForm(), "Der Modell-Server läuft noch und belegt Grafikspeicher. Fürs Training braucht Unsloth Studio den Grafikspeicher selbst.\n\n"
                    + "„Ja“: Server jetzt anhalten (empfohlen).\n„Nein“: Server weiterlaufen lassen (Training bricht dann oft mit „out of memory“ ab).",
                    "Unsloth Studio", MessageBoxButtons.YesNoCancel, MessageBoxIcon.Question);
                if (a == DialogResult.Cancel) return;
                if (a == DialogResult.Yes && ServerStoppen != null) ServerStoppen();
            }
            arbeitet = true;
            Knoepfe();
            status.ForeColor = Design.Gedaempft;
            status.Text = "Startet Unsloth Studio …";
            Neuordnen();
            string logs = konfig.LogOrdner;
            System.Threading.Thread th = new System.Threading.Thread(delegate()
            {
                string fehler = null;
                int p = UnslothStudio.LaufenderPort(0);
                if (p == 0)
                {
                    int frei = UnslothStudio.FreierPort();
                    if (frei == 0) fehler = "Kein freier Port zwischen " + UnslothStudio.ErsterPort + " und " + UnslothStudio.LetzterPort + ".";
                    else
                    {
                        try { UnslothStudio.Starten(befehl, frei, logs); }
                        catch (Exception ex) { fehler = ex.Message; }
                        // Der erste Start dauert länger (richtet sich ein), darum bis zu drei Minuten warten
                        DateTime bis = DateTime.Now.AddMinutes(3);
                        while (fehler == null && DateTime.Now < bis)
                        {
                            if (UnslothStudio.Gesund(frei)) { p = frei; break; }
                            if (!UnslothStudio.VomStarterGestartet) { fehler = "Unsloth Studio hat sich gleich wieder beendet." + (Plattform.IstLinux ? " Siehe logs/unsloth-studio.log." : ""); break; }
                            System.Threading.Thread.Sleep(1000);
                        }
                        if (fehler == null && p == 0) fehler = "Unsloth Studio antwortet nach drei Minuten noch nicht. Bitte das Fenster „Unsloth Studio“ in der Taskleiste ansehen.";
                    }
                }
                if (p > 0) { try { Plattform.Oeffnen("http://127.0.0.1:" + p); } catch { } }
                try
                {
                    BeginInvoke(new MethodInvoker(delegate
                    {
                        arbeitet = false;
                        port = p;
                        if (fehler != null) { status.ForeColor = Design.Schlecht; status.Text = fehler; Neuordnen(); }
                        else StatusZeigen();
                        Knoepfe();
                    }));
                }
                catch { }
            });
            th.IsBackground = true;
            th.Start();
        }

        void TabelleFuellen()
        {
            double vram = VramGesamtGb != null ? VramGesamtGb() : -1;
            if (Math.Abs(vram - vramZuletzt) < 0.01 && tabelle.Controls.Count > 0) return;
            vramZuletzt = vram;
            tabelle.SuspendLayout();
            tabelle.Controls.Clear();
            tabelle.RowStyles.Clear();
            vramText.Text = vram > 0 ? "Grafikspeicher dieser Karte: " + vram.ToString("0.#") + " GB" : "Grafikspeicher unbekannt (nur NVIDIA wird gemessen).";
            Kopf("Modellgröße", 0); Kopf("QLoRA mindestens", 1); Kopf(vram > 0 ? "Hier" : "", 2);
            int n = UnslothStudio.QloraVram.GetLength(0);
            for (int i = 0; i < n; i++)
            {
                double b = UnslothStudio.QloraVram[i, 0], gb = UnslothStudio.QloraVram[i, 1];
                Zelle(b.ToString("0") + " Mrd. Parameter", Design.Tinte, i + 1, 0);
                Zelle(gb.ToString("0.#") + " GB", Design.Tinte, i + 1, 1);
                if (vram > 0)
                {
                    // ~0,5 GB brauchen Windows und Anzeige selbst
                    double rest = vram - 0.5;
                    string t; Color f;
                    if (gb <= rest - 1) { t = "passt"; f = Design.Ok; }
                    else if (gb <= rest) { t = "knapp, kurze Texte"; f = Design.Warnung; }
                    else { t = "zu groß"; f = Design.Schlecht; }
                    Zelle(t, f, i + 1, 2);
                }
            }
            tabelle.ResumeLayout();
            Neuordnen();
        }

        void Kopf(string t, int spalteNr)
        {
            Label l = Design.Text(t, 13, Design.Gedaempft, true);
            l.Margin = new Padding(0, 0, S(28), S(4));
            tabelle.Controls.Add(l, spalteNr, 0);
        }

        void Zelle(string t, Color f, int zeile, int spalteNr)
        {
            Label l = Design.Text(t, 14, f, spalteNr == 2);
            l.Margin = new Padding(0, S(2), S(28), S(2));
            tabelle.Controls.Add(l, spalteNr, zeile);
        }

        Karte NeueKarte(string titel, string untertitel)
        {
            Karte k = new Karte();
            k.Anchor = AnchorStyles.Left | AnchorStyles.Right | AnchorStyles.Top;
            k.AutoSize = true;
            k.Titel(titel, untertitel);
            spalte.Controls.Add(k);
            return k;
        }

        FlowLayoutPanel Reihe()
        {
            FlowLayoutPanel r = new FlowLayoutPanel();
            r.AutoSize = true;
            r.WrapContents = true;
            r.BackColor = Design.Flaeche;
            r.Margin = new Padding(0, 0, 0, S(4));
            return r;
        }

        void Neuordnen()
        {
            // lange Texte auf Kartenbreite umbrechen
            int breite = Math.Min(Design.S(980), Math.Max(Design.S(300), ClientSize.Width - Design.S(100)));
            foreach (Control c in spalte.Controls)
            {
                Karte k = c as Karte;
                if (k == null) continue;
                foreach (Control t in k.Inhalt.Controls) if (t is Label) t.MaximumSize = new Size(breite, 0);
                if (k.Width <= 0) continue;
                k.Inhalt.PerformLayout();
                k.Height = k.GetPreferredSize(new Size(k.Width, 0)).Height;
            }
            spalte.PerformLayout();
            PerformLayout();
        }
    }
}

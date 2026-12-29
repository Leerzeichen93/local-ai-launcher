// TerminalSeite.cs
// Reiter „Terminal“: Claude Code oder Mistral Vibe läuft direkt im Starter.
//   Der Starter öffnet Claude Code in einer klassischen Windows-Konsole (conhost) und setzt deren Fenster
//   in diesen Reiter (SetParent). Mehrere Sitzungen gleichzeitig, oben als Knöpfe umschaltbar.
//   „In eigenem Fenster“ löst die Sitzung wieder heraus. Klappt das Einbetten nicht (oder unter Linux),
//   bleibt Claude Code wie bisher in einem eigenen Fenster.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Windows.Forms;

namespace ModellStarter
{
    class TerminalSitzung
    {
        public Process Prozess;
        public IntPtr Fenster;
        public Panel Behaelter;   // eigenes Unterfenster je Sitzung (mit gemischter DPI-Einstellung erzeugt)
        public int AlterStil;
        public string Titel = "";
        public string Ordner = "";   // Projektordner der Sitzung
        public Knopf Knopf;
    }

    // Behälter der eingebetteten Konsole. Ein Klick in die Konsole (fremdes Fenster) kommt bei WinForms nicht an;
    // Windows meldet ihn aber dem Elternfenster (WM_PARENTNOTIFY). Dann holt der Starter die Tastatur in die Konsole.
    class KonsolenBehaelter : Panel
    {
        public event Action Angeklickt;
        const int WM_PARENTNOTIFY = 0x0210, WM_LBUTTONDOWN = 0x0201, WM_RBUTTONDOWN = 0x0204, WM_MBUTTONDOWN = 0x0207;

        protected override void WndProc(ref Message m)
        {
            if (m.Msg == WM_PARENTNOTIFY)
            {
                int was = (int)((long)m.WParam & 0xFFFF);
                if ((was == WM_LBUTTONDOWN || was == WM_RBUTTONDOWN || was == WM_MBUTTONDOWN) && Angeklickt != null && IsHandleCreated)
                    try { BeginInvoke(Angeklickt); } catch { }
            }
            base.WndProc(ref m);
        }
    }

    class TerminalSeite : Panel
    {
        [DllImport("user32.dll", SetLastError = true)] static extern IntPtr SetParent(IntPtr kind, IntPtr eltern);
        [DllImport("user32.dll")] static extern int GetWindowLong(IntPtr h, int index);
        [DllImport("user32.dll")] static extern int SetWindowLong(IntPtr h, int index, int wert);
        [DllImport("user32.dll")] static extern bool MoveWindow(IntPtr h, int x, int y, int b, int hoehe, bool neuMalen);
        [DllImport("user32.dll")] static extern bool ShowWindow(IntPtr h, int befehl);
        [DllImport("user32.dll")] static extern bool IsWindow(IntPtr h);
        [DllImport("user32.dll")] static extern IntPtr SetFocus(IntPtr h);
        [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
        [DllImport("user32.dll")] static extern bool AttachThreadInput(uint a, uint b, bool an);
        [DllImport("kernel32.dll")] static extern uint GetCurrentThreadId();
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetClassName(IntPtr h, StringBuilder name, int laenge);
        delegate bool FensterRueckruf(IntPtr h, IntPtr p);
        [DllImport("user32.dll")] static extern bool EnumWindows(FensterRueckruf r, IntPtr p);
        [DllImport("user32.dll")] static extern bool SetWindowPos(IntPtr h, IntPtr nach, int x, int y, int b, int hoehe, uint flags);
        [DllImport("kernel32.dll", EntryPoint = "SetLastError")] static extern void FehlerZuruecksetzen(uint code);
        [DllImport("user32.dll")] static extern int SetThreadDpiHostingBehavior(int verhalten);   // ab Windows 10 1803
        [DllImport("user32.dll")] static extern IntPtr GetWindowDpiAwarenessContext(IntPtr h);
        [DllImport("user32.dll")] static extern int GetAwarenessFromDpiAwarenessContext(IntPtr c);

        const int GWL_STYLE = -16;
        const int WS_CAPTION = 0x00C00000, WS_THICKFRAME = 0x00040000, WS_SYSMENU = 0x00080000,
                  WS_MINIMIZEBOX = 0x00020000, WS_MAXIMIZEBOX = 0x00010000, WS_CHILD = 0x40000000, WS_POPUP = unchecked((int)0x80000000);

        readonly List<TerminalSitzung> sitzungen = new List<TerminalSitzung>();
        readonly FlowLayoutPanel leiste, projektLeiste;
        readonly Knopf neueSitzung, letzteSitzung;
        string fruehereFuer;          // Projekt, für das hatFruehere gilt
        bool hatFruehere;
        readonly Panel wirt;
        readonly Label leer;
        readonly Knopf ordnerOeffnen, herausloesen, beenden;
        readonly ToolTip ordnerTipp = new ToolTip();
        readonly System.Windows.Forms.Timer waechter;
        TerminalSitzung aktiv;

        static int S(int p) { return Design.S(p); }

        public bool Moeglich { get { return !Plattform.IstLinux; } }
        public int Anzahl { get { return sitzungen.Count; } }
        public event Action Geaendert;

        // Projekte (kommen von der Karte „Projekt“ im Reiter „Claude Code“)
        public Func<string> Projekt;
        public Func<List<string>> Projekte;
        public Action<string> ProjektWaehlen;
        public Action NeuesProjekt;
        public Action NeueSitzung;
        public Action LetzteSitzung;              // claude --continue im aktuellen Projekt
        public Func<string, bool> HatFruehere;    // gibt es im Projektordner schon Sitzungen?
        public Func<bool> ServerBereit;           // ohne laufenden Server nichts automatisch starten

        public TerminalSeite()
        {
            BackColor = Design.Hintergrund;
            Karte k = new Karte();
            k.Dock = DockStyle.Fill;
            k.Inhalt.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            k.Inhalt.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            k.Inhalt.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            Controls.Add(k);

            // oberste Zeile: aktuelles Projekt, die anderen Projekte, „+“ für ein neues
            projektLeiste = new FlowLayoutPanel();
            projektLeiste.AutoSize = true;
            projektLeiste.WrapContents = true;
            projektLeiste.Dock = DockStyle.Top;
            projektLeiste.BackColor = Design.Flaeche;
            projektLeiste.Margin = new Padding(0, 0, 0, S(10));
            k.Inhalt.Controls.Add(projektLeiste, 0, 0);

            TableLayoutPanel kopf = new TableLayoutPanel();
            kopf.ColumnCount = 4;
            kopf.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            kopf.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            kopf.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            kopf.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            kopf.AutoSize = true;
            kopf.Dock = DockStyle.Top;
            kopf.BackColor = Design.Flaeche;
            kopf.Margin = new Padding(0, 0, 0, S(10));
            leiste = new FlowLayoutPanel();
            leiste.AutoSize = true;
            leiste.WrapContents = true;
            leiste.BackColor = Design.Flaeche;
            leiste.Margin = new Padding(0);
            kopf.Controls.Add(leiste, 0, 0);
            // Ordner des gewählten Projekts im Explorer öffnen
            ordnerOeffnen = new Knopf("Projektordner öffnen", KnopfArt.Sekundaer);
            ordnerOeffnen.Margin = new Padding(S(8), 0, 0, 0);
            ordnerOeffnen.Click += delegate
            {
                string pr = AktuellesProjekt;
                if (pr.Length == 0) return;
                if (!Directory.Exists(pr))
                {
                    Hinweisfenster.Show(FindForm(), "Der Projektordner wurde nicht gefunden:\n" + pr, "Terminal", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    return;
                }
                try { Plattform.OrdnerOeffnen(pr); } catch { }
            };
            kopf.Controls.Add(ordnerOeffnen, 1, 0);
            herausloesen = new Knopf("In eigenem Fenster", KnopfArt.Sekundaer);
            herausloesen.Margin = new Padding(S(8), 0, S(8), 0);
            herausloesen.Click += delegate { if (aktiv != null) Herausloesen(aktiv); };
            kopf.Controls.Add(herausloesen, 2, 0);
            beenden = new Knopf("Sitzung beenden", KnopfArt.Sekundaer);
            beenden.Margin = new Padding(0);
            beenden.Click += delegate
            {
                if (aktiv == null) return;
                if (Hinweisfenster.Show(FindForm(), "Diese Sitzung beenden? Sie lässt sich später im Reiter „Claude Code“ unter „Frühere Sitzungen“ weiterführen.",
                    "Terminal", MessageBoxButtons.YesNo, MessageBoxIcon.Question) == DialogResult.Yes) Beenden(aktiv);
            };
            kopf.Controls.Add(beenden, 3, 0);
            k.Inhalt.Controls.Add(kopf, 0, 1);

            wirt = new Panel();
            wirt.Dock = DockStyle.Fill;
            wirt.BackColor = Design.NavyGedrueckt;
            wirt.Margin = new Padding(0);
            wirt.Resize += delegate { Anordnen(); };
            wirt.Click += delegate { Fokus(); };
            leer = Design.Text(Plattform.IstLinux
                ? "Doppelklick auf ein Projekt oben öffnet es in einem eigenen Terminalfenster, mit der letzten Unterhaltung, wenn es schon eine gibt. "
                + "Ältere Sitzungen führst du im Reiter „Claude Code“ weiter."
                : "Hier läuft Claude Code oder Vibe, wenn im Reiter „Claude Code“ der Schalter „Im Starter anzeigen“ an ist. "
                + "Starte dort eine neue Sitzung oder führe eine frühere weiter. Mehrere Sitzungen gleichzeitig gehen auch, oben kannst du umschalten.", 14, Design.Weiss, false);
            leer.AutoSize = false;
            leer.Size = new Size(S(720), S(90));
            leer.Location = new Point(S(24), S(24));
            leer.BackColor = Design.NavyGedrueckt;
            wirt.Controls.Add(leer);
            neueSitzung = new Knopf("Neue Sitzung starten", KnopfArt.Akzent);
            neueSitzung.Location = new Point(S(24), S(120));
            neueSitzung.Visible = !Plattform.IstLinux;
            neueSitzung.Click += delegate { if (NeueSitzung != null) NeueSitzung(); };
            wirt.Controls.Add(neueSitzung);
            // nach einem Neustart oder Update: letzte Unterhaltung des Projekts mit ganzem Verlauf weiterführen
            letzteSitzung = new Knopf("Letzte Sitzung fortsetzen", KnopfArt.Sekundaer);
            letzteSitzung.Location = new Point(S(24) + neueSitzung.Width + S(12), S(120));
            letzteSitzung.Visible = false;
            letzteSitzung.Click += delegate { if (LetzteSitzung != null) LetzteSitzung(); };
            wirt.Controls.Add(letzteSitzung);
            k.Inhalt.Controls.Add(wirt, 0, 2);

            waechter = new System.Windows.Forms.Timer();
            waechter.Interval = 1000;
            waechter.Tick += delegate { Pruefen(); };
            waechter.Start();
            VisibleChanged += delegate { if (Visible) { Anordnen(); Fokus(); } };
            KnoepfeZeigen();
        }

        // Nimmt eine gerade gestartete Konsole auf (sucht ihr Fenster im Hintergrund)
        public void Aufnehmen(Process p, string titel, string ordner, Action<string> fehlschlag)
        {
            if (p == null) return;
            Thread t = new Thread(delegate()
            {
                IntPtr h = IntPtr.Zero;
                string klasse = "";
                for (int i = 0; i < 100 && h == IntPtr.Zero; i++)
                {
                    try { if (p.HasExited) break; } catch { }
                    h = Konsolenwahl.KonsolenFenster(p, out klasse);
                    if (h == IntPtr.Zero) Thread.Sleep(100);
                }
                string diagnose = h == IntPtr.Zero ? Konsolenwahl.Diagnose(p) : "";
                try
                {
                    BeginInvoke(new Action(delegate
                    {
                        // Sitzung gehört zu einem anderen Projekt (z. B. frühere Sitzung weitergeführt): dorthin wechseln
                        if (h != IntPtr.Zero && !string.IsNullOrEmpty(ordner) && !PfadGleich(ordner, AktuellesProjekt) && ProjektWaehlen != null)
                            ProjektWaehlen(ordner);
                        string grund = h == IntPtr.Zero
                            ? (klasse == "PseudoConsoleWindow" || Konsolenwahl.WindowsTerminalOffen() ? "Windows Terminal hat die Sitzung übernommen" : "Konsolenfenster nicht gefunden")
                              + "; " + diagnose
                            : Einbetten(p, h, titel, ordner);
                        if (grund != null && fehlschlag != null)
                            fehlschlag("Die Sitzung läuft in einem eigenen Fenster (Einbetten hat nicht geklappt: " + grund + ").");
                    }));
                }
                catch { }
            });
            t.IsBackground = true;
            t.Start();
        }

        static IntPtr KonsoleSuchen(int pid)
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
                    if (sb.ToString() == "ConsoleWindowClass") { gefunden = h; return false; }
                    return true;
                }, IntPtr.Zero);
            }
            catch { }
            return gefunden;
        }

        // Liefert null bei Erfolg, sonst den Grund
        string Einbetten(Process p, IntPtr h, string titel, string ordner)
        {
            TerminalSitzung s = new TerminalSitzung();
            s.Ordner = ordner ?? "";
            s.Prozess = p;
            s.Fenster = h;
            s.Titel = titel;
            try
            {
                // Die Konsole (conhost) hat eine andere DPI-Einstellung als der Starter. Windows erlaubt SetParent
                // über solche Grenzen nur in ein Fenster, das mit „gemischter“ DPI-Einstellung erzeugt wurde.
                KonsolenBehaelter kb = new KonsolenBehaelter();
                kb.Angeklickt += delegate { Fokus(); };
                s.Behaelter = kb;
                s.Behaelter.BackColor = Design.NavyGedrueckt;
                s.Behaelter.Margin = new Padding(0);
                s.Behaelter.Bounds = new Rectangle(0, 0, wirt.ClientSize.Width, wirt.ClientSize.Height);
                s.Behaelter.Anchor = AnchorStyles.Left | AnchorStyles.Top | AnchorStyles.Right | AnchorStyles.Bottom;
                s.Behaelter.Click += delegate { Fokus(); };
                int vorher = -1;
                try { vorher = SetThreadDpiHostingBehavior(1); } catch { }   // DPI_HOSTING_BEHAVIOR_MIXED
                try
                {
                    wirt.Controls.Add(s.Behaelter);
                    IntPtr erzwingen = s.Behaelter.Handle;   // Fenster jetzt erzeugen, solange „gemischt“ gilt
                }
                finally { if (vorher >= 0) try { SetThreadDpiHostingBehavior(vorher); } catch { } }

                s.AlterStil = GetWindowLong(h, GWL_STYLE);
                int stil = (s.AlterStil & ~(WS_CAPTION | WS_THICKFRAME | WS_SYSMENU | WS_MINIMIZEBOX | WS_MAXIMIZEBOX | WS_POPUP)) | WS_CHILD;
                SetWindowLong(h, GWL_STYLE, stil);
                FehlerZuruecksetzen(0);
                if (SetParent(h, s.Behaelter.Handle) == IntPtr.Zero && Marshal.GetLastWin32Error() != 0)
                {
                    int fehler = Marshal.GetLastWin32Error();
                    SetWindowLong(h, GWL_STYLE, s.AlterStil);
                    wirt.Controls.Remove(s.Behaelter);
                    s.Behaelter.Dispose();
                    ShowWindow(h, 5);
                    return "Windows-Fehler " + fehler + (fehler == 87 ? ", DPI-Einstellungen passen nicht zusammen" : "");
                }
                sitzungen.Add(s);
                Zeigen(s);
                if (Geaendert != null) Geaendert();
                return null;
            }
            catch (Exception ex)
            {
                try { if (s.Behaelter != null) { wirt.Controls.Remove(s.Behaelter); s.Behaelter.Dispose(); } } catch { }
                return ex.Message;
            }
        }

        void Zeigen(TerminalSitzung s)
        {
            aktiv = s;
            foreach (TerminalSitzung x in sitzungen)
            {
                ShowWindow(x.Fenster, x == s ? 5 : 0);   // SW_SHOW / SW_HIDE
                if (x.Behaelter != null) x.Behaelter.Visible = x == s;
            }
            KnoepfeZeigen();
            Anordnen();
            Fokus();
        }

        void Anordnen()
        {
            leer.Visible = aktiv == null;
            neueSitzung.Visible = aktiv == null && !Plattform.IstLinux;
            // ein Projekt = eine durchgehende Unterhaltung: gibt es schon eine, steht „fortsetzen“ vorn und hervorgehoben
            bool frueher = aktiv == null && !Plattform.IstLinux && FruehereImProjekt();
            letzteSitzung.Visible = frueher;
            KnopfArt neuArt = frueher ? KnopfArt.Sekundaer : KnopfArt.Akzent, letzteArt = KnopfArt.Akzent;
            if (neueSitzung.Art != neuArt) { neueSitzung.Art = neuArt; neueSitzung.Invalidate(); }
            if (letzteSitzung.Art != letzteArt) { letzteSitzung.Art = letzteArt; letzteSitzung.Invalidate(); }
            if (frueher)
            {
                letzteSitzung.Left = S(24);
                neueSitzung.Left = letzteSitzung.Right + S(12);
            }
            else neueSitzung.Left = S(24);
            if (aktiv == null) LeerText();
            if (aktiv == null || !IsWindow(aktiv.Fenster)) return;
            if (aktiv.Behaelter != null)
            {
                aktiv.Behaelter.Bounds = new Rectangle(0, 0, wirt.ClientSize.Width, wirt.ClientSize.Height);
                aktiv.Behaelter.BringToFront();
            }
            MoveWindow(aktiv.Fenster, 0, 0, wirt.ClientSize.Width, wirt.ClientSize.Height, true);
        }

        // Tastatur in die eingebettete Konsole schicken
        public void Fokus()
        {
            if (aktiv == null || !IsWindow(aktiv.Fenster)) return;
            try
            {
                uint pid;
                uint fremd = GetWindowThreadProcessId(aktiv.Fenster, out pid);
                uint eigen = GetCurrentThreadId();
                AttachThreadInput(eigen, fremd, true);
                SetFocus(aktiv.Fenster);
                AttachThreadInput(eigen, fremd, false);
            }
            catch { }
        }

        void KnoepfeZeigen()
        {
            leiste.SuspendLayout();
            leiste.Controls.Clear();
            List<TerminalSitzung> hier = ImProjekt();
            if (hier.Count == 0)
            {
                Label l = Design.Text("Keine laufende Sitzung in diesem Projekt", 14, Design.Gedaempft, false);
                l.Margin = new Padding(0, S(12), 0, 0);
                leiste.Controls.Add(l);
            }
            for (int i = 0; i < hier.Count; i++)
            {
                TerminalSitzung s = hier[i];
                Knopf k = new Knopf(ClaudeSitzungen.Kurz(s.Titel, 28), s == aktiv ? KnopfArt.Primaer : KnopfArt.Sekundaer);
                k.Margin = new Padding(0, 0, S(8), S(4));
                k.Click += delegate { Zeigen(s); };
                s.Knopf = k;
                leiste.Controls.Add(k);
            }
            leiste.ResumeLayout();
            herausloesen.Enabled = beenden.Enabled = aktiv != null;
            ProjekteZeigen();
        }

        // ---------------------------------------------------------------- Projekte

        string AktuellesProjekt { get { return Projekt != null ? (Projekt() ?? "") : ""; } }

        static bool PfadGleich(string a, string b)
        {
            return string.Equals((a ?? "").TrimEnd('\\', '/'), (b ?? "").TrimEnd('\\', '/'), StringComparison.OrdinalIgnoreCase);
        }

        static string Name(string p)
        {
            string n = System.IO.Path.GetFileName((p ?? "").TrimEnd('\\', '/'));
            return string.IsNullOrEmpty(n) ? (p ?? "") : n;
        }

        // laufende Sitzungen des gewählten Projekts (ohne Projekt: alle)
        List<TerminalSitzung> ImProjekt()
        {
            string pr = AktuellesProjekt;
            if (pr.Length == 0) return new List<TerminalSitzung>(sitzungen);
            return sitzungen.FindAll(delegate(TerminalSitzung s) { return s.Ordner.Length == 0 || PfadGleich(s.Ordner, pr); });
        }

        int LaufendIn(string projekt)
        {
            int n = 0;
            foreach (TerminalSitzung s in sitzungen) if (PfadGleich(s.Ordner, projekt)) n++;
            return n;
        }

        bool FruehereImProjekt()
        {
            string pr = AktuellesProjekt;
            if (fruehereFuer == null || !PfadGleich(fruehereFuer, pr))
            {
                fruehereFuer = pr;
                hatFruehere = false;
                try { hatFruehere = pr.Length > 0 && HatFruehere != null && HatFruehere(pr); } catch { }
            }
            return hatFruehere;
        }

        void LeerText()
        {
            if (Plattform.IstLinux) return;
            string pr = AktuellesProjekt;
            leer.Text = (pr.Length > 0 ? "Im Projekt „" + Name(pr) + "“ läuft gerade keine Sitzung. " : "")
                + (FruehereImProjekt() ? "„Letzte Sitzung fortsetzen“ holt die letzte Unterhaltung mit ganzem Verlauf zurück (auch nach einem Neustart). " : "")
                + "Starte hier eine neue oder führe im Reiter „Claude Code“ eine frühere weiter. "
                + "Oben wechselst du das Projekt, mit „+“ legst du ein neues an.";
        }

        // anderes Projekt gewählt: dessen Sitzungen zeigen
        // Projekt oben in der Leiste gewählt: läuft dort nichts, die letzte Unterhaltung mit ganzem Verlauf weiterführen
        // (claude --continue). So ist man nach dem Wechsel gleich wieder mitten im Projekt.
        void InsProjekt()
        {
            if (Plattform.IstLinux || ImProjekt().Count > 0 || !FruehereImProjekt()) return;
            if (ServerBereit != null && !ServerBereit()) return;   // Knopf „Letzte Sitzung fortsetzen“ bleibt
            if (LetzteSitzung != null) LetzteSitzung();
        }

        // Linux: Klick wählt das Projekt, Doppelklick öffnet es im Terminalfenster. Der Doppelklick wird hier selbst
        // erkannt, weil WinForms-Knöpfe keinen melden. Die Zeit zählt ab dem Ende des ersten Klicks, denn der
        // Projektwechsel dazwischen kann dauern.
        string klickProjekt;
        DateTime klickZeit;

        void ProjektGeklickt(string pfad)
        {
            bool doppelt = klickProjekt != null && PfadGleich(klickProjekt, pfad)
                && (DateTime.UtcNow - klickZeit).TotalMilliseconds <= SystemInformation.DoubleClickTime;
            klickProjekt = null;
            if (!PfadGleich(pfad, AktuellesProjekt) && ProjektWaehlen != null) ProjektWaehlen(pfad);
            if (!doppelt)
            {
                klickProjekt = pfad;
                klickZeit = DateTime.UtcNow;
                return;
            }
            fruehereFuer = null;   // seit dem letzten Öffnen kann eine Unterhaltung dazugekommen sein
            Action oeffnen = FruehereImProjekt() ? LetzteSitzung : NeueSitzung;
            if (oeffnen != null) oeffnen();
        }

        public void ProjektGewechselt()
        {
            List<TerminalSitzung> hier = ImProjekt();
            if (aktiv != null && !hier.Contains(aktiv)) aktiv = null;
            if (aktiv == null && hier.Count > 0) aktiv = hier[hier.Count - 1];
            if (aktiv != null) { Zeigen(aktiv); return; }
            foreach (TerminalSitzung x in sitzungen)
            {
                ShowWindow(x.Fenster, 0);
                if (x.Behaelter != null) x.Behaelter.Visible = false;
            }
            KnoepfeZeigen();
            Anordnen();
        }

        // anderes Programm gewählt (Claude Code / Mistral Vibe): „Letzte Sitzung fortsetzen“ gilt je Programm
        public void ProgrammGewechselt()
        {
            fruehereFuer = null;
            Anordnen();
        }

        // gezeigte Projekte (Linux): solange es dieselben sind, bleiben die Knöpfe an ihrem Platz stehen,
        // sonst träfe der zweite Klick eines Doppelklicks ein anderes Projekt
        List<string> gezeigt = new List<string>();
        readonly List<Knopf> projektKnoepfe = new List<Knopf>();

        bool ProjekteUnveraendert(List<string> reihe, string pr)
        {
            if (!Plattform.IstLinux || projektKnoepfe.Count == 0 || reihe.Count != gezeigt.Count) return false;
            foreach (string x in reihe)
                if (!gezeigt.Exists(delegate(string g) { return PfadGleich(g, x); })) return false;
            // ein Projekt aus „Weitere …“ rückt nach vorn
            return pr.Length == 0 || gezeigt.FindIndex(delegate(string g) { return PfadGleich(g, pr); }) < projektKnoepfe.Count;
        }

        public void ProjekteZeigen()
        {
            if (projektLeiste == null) return;
            string pr = AktuellesProjekt;
            if (ordnerOeffnen != null)
            {
                ordnerOeffnen.Enabled = pr.Length > 0;
                ordnerTipp.SetToolTip(ordnerOeffnen, pr.Length > 0 ? pr : "Kein Projekt gewählt");
            }
            List<string> alle = Projekte != null ? Projekte() : new List<string>();
            List<string> reihe = new List<string>();
            if (pr.Length > 0) reihe.Add(pr);
            foreach (string x in alle) if (!PfadGleich(x, pr)) reihe.Add(x);

            if (ProjekteUnveraendert(reihe, pr))
            {
                for (int i = 0; i < projektKnoepfe.Count; i++)
                {
                    KnopfArt art = PfadGleich(gezeigt[i], pr) ? KnopfArt.Primaer : KnopfArt.Sekundaer;
                    if (projektKnoepfe[i].Art != art) { projektKnoepfe[i].Art = art; projektKnoepfe[i].Invalidate(); }
                }
                return;
            }
            gezeigt = reihe;
            projektKnoepfe.Clear();

            projektLeiste.SuspendLayout();
            foreach (Control c in projektLeiste.Controls) c.Dispose();
            projektLeiste.Controls.Clear();
            Label l = Design.Text("Projekt", 14, Design.Gedaempft, false);
            l.Margin = new Padding(0, S(12), S(10), 0);
            projektLeiste.Controls.Add(l);

            const int sichtbar = 7;   // danach „Weitere …“
            for (int i = 0; i < reihe.Count && i < sichtbar; i++)
            {
                string pfad = reihe[i];
                int n = LaufendIn(pfad);
                Knopf k = new Knopf(ClaudeSitzungen.Kurz(Name(pfad), 24) + (n > 0 ? "  · " + n : ""), i == 0 && pr.Length > 0 ? KnopfArt.Primaer : KnopfArt.Sekundaer);
                k.Margin = new Padding(0, 0, S(8), S(4));
                new ToolTip().SetToolTip(k, pfad + (n > 0 ? "\n" + n + (n == 1 ? " laufende Sitzung" : " laufende Sitzungen") : "")
                    + (Plattform.IstLinux ? "\nDoppelklick öffnet das Projekt im Terminal" : ""));
                if (Plattform.IstLinux) k.Click += delegate { ProjektGeklickt(pfad); };
                else k.Click += delegate { if (ProjektWaehlen != null && !PfadGleich(pfad, AktuellesProjekt)) { ProjektWaehlen(pfad); InsProjekt(); } };
                projektLeiste.Controls.Add(k);
                projektKnoepfe.Add(k);
            }
            if (reihe.Count > sichtbar)
            {
                Knopf weitere = new Knopf("Weitere (" + (reihe.Count - sichtbar) + ") …", KnopfArt.Sekundaer);
                weitere.Margin = new Padding(0, 0, S(8), S(4));
                ContextMenuStrip m = new ContextMenuStrip();
                m.Font = Design.Schrift(14);
                for (int i = sichtbar; i < reihe.Count; i++)
                {
                    string pfad = reihe[i];
                    ToolStripMenuItem e = new ToolStripMenuItem(Name(pfad));
                    e.ToolTipText = pfad;
                    e.Click += delegate { if (ProjektWaehlen != null) { ProjektWaehlen(pfad); InsProjekt(); } };
                    m.Items.Add(e);
                }
                weitere.Click += delegate { m.Show(weitere, new Point(0, weitere.Height)); };
                projektLeiste.Controls.Add(weitere);
            }
            Knopf plus = new Knopf("+", KnopfArt.Sekundaer);
            plus.Margin = new Padding(0, 0, 0, S(4));
            plus.Width = Math.Max(plus.Width, S(44));
            new ToolTip().SetToolTip(plus, "Neues Projekt anlegen");
            plus.Click += delegate { if (NeuesProjekt != null) NeuesProjekt(); };
            projektLeiste.Controls.Add(plus);
            projektLeiste.ResumeLayout();
        }

        void Pruefen()
        {
            bool weg = false;
            foreach (TerminalSitzung s in sitzungen.ToArray())
            {
                bool ende;
                try { ende = s.Prozess.HasExited || !IsWindow(s.Fenster); } catch { ende = true; }
                if (ende) { sitzungen.Remove(s); BehaelterWeg(s); if (aktiv == s) aktiv = null; weg = true; }
            }
            if (!weg) return;
            fruehereFuer = null;   // eine beendete Sitzung kann jetzt fortgesetzt werden
            List<TerminalSitzung> hier = ImProjekt();
            if (aktiv == null && hier.Count > 0) Zeigen(hier[hier.Count - 1]);
            else { KnoepfeZeigen(); Anordnen(); }
            if (Geaendert != null) Geaendert();
        }

        void Herausloesen(TerminalSitzung s)
        {
            try
            {
                SetParent(s.Fenster, IntPtr.Zero);
                SetWindowLong(s.Fenster, GWL_STYLE, s.AlterStil);
                SetWindowPos(s.Fenster, IntPtr.Zero, S(80), S(80), S(1100), S(700), 0x0040 | 0x0020);   // SHOWWINDOW | FRAMECHANGED
                ShowWindow(s.Fenster, 5);
            }
            catch { }
            sitzungen.Remove(s);
            BehaelterWeg(s);
            List<TerminalSitzung> hier = ImProjekt();
            aktiv = hier.Count > 0 ? hier[hier.Count - 1] : null;
            if (aktiv != null) Zeigen(aktiv); else { KnoepfeZeigen(); Anordnen(); }
            if (Geaendert != null) Geaendert();
        }

        void BehaelterWeg(TerminalSitzung s)
        {
            if (s.Behaelter == null) return;
            try { wirt.Controls.Remove(s.Behaelter); s.Behaelter.Dispose(); } catch { }
            s.Behaelter = null;
        }

        void Beenden(TerminalSitzung s)
        {
            try
            {
                string aus;
                Netz.Ausgabe("taskkill", "/PID " + s.Prozess.Id + " /T /F", 10000, out aus);
            }
            catch { }
            try { if (!s.Prozess.HasExited) s.Prozess.Kill(); } catch { }
            Pruefen();
        }

        // Update des Starters: Sitzungen nicht beenden, sondern als eigene (minimierte) Fenster freigeben.
        // Die neue Version holt sie über Wiederaufnehmen zurück; klappt das nicht, bleiben sie in der Taskleiste.
        // Liefert je Sitzung: PID|Fenster|Titel|Ordner
        public List<string> AlleUebergeben()
        {
            waechter.Stop();
            List<string> r = new List<string>();
            foreach (TerminalSitzung s in sitzungen.ToArray())
            {
                try
                {
                    if (s.Prozess.HasExited || !IsWindow(s.Fenster)) continue;
                    SetParent(s.Fenster, IntPtr.Zero);
                    SetWindowLong(s.Fenster, GWL_STYLE, s.AlterStil);
                    SetWindowPos(s.Fenster, IntPtr.Zero, S(80), S(80), S(1100), S(700), 0x0020 | 0x0004 | 0x0010);   // FRAMECHANGED | NOZORDER | NOACTIVATE
                    ShowWindow(s.Fenster, 7);   // SW_SHOWMINNOACTIVE
                    r.Add(s.Prozess.Id + "|" + s.Fenster.ToInt64() + "|" + Rein(s.Titel) + "|" + Rein(s.Ordner));
                }
                catch { }
            }
            sitzungen.Clear();
            return r;
        }

        static string Rein(string t) { return (t ?? "").Replace("|", "/").Replace("\r", " ").Replace("\n", " "); }

        // Sitzung aus der vorigen Version wieder einbetten (Eintrag aus AlleUebergeben); null bei Erfolg, sonst der Grund
        public string Wiederaufnehmen(string eintrag)
        {
            string[] t = (eintrag ?? "").Split('|');
            if (t.Length < 4) return "Eintrag unvollständig";
            int pid; long fenster;
            if (!int.TryParse(t[0], out pid) || !long.TryParse(t[1], out fenster)) return "Eintrag unvollständig";
            Process p;
            try { p = Process.GetProcessById(pid); if (p.HasExited) return "Sitzung beendet"; }
            catch { return "Sitzung beendet"; }
            IntPtr h = new IntPtr(fenster);
            if (!IsWindow(h))
            {
                // Fenster neu suchen (über die Konsole des Prozesses)
                string klasse;
                h = Konsolenwahl.KonsolenFenster(p, out klasse);
                if (h == IntPtr.Zero) return "Konsolenfenster nicht gefunden";
            }
            ShowWindow(h, 9);   // SW_RESTORE, damit die Größe wieder stimmt
            if (!waechter.Enabled) waechter.Start();
            return Einbetten(p, h, t[2], t[3]);
        }

        // Beim Schließen des Starters alle eingebetteten Sitzungen beenden
        public void AlleBeenden()
        {
            waechter.Stop();
            foreach (TerminalSitzung s in sitzungen.ToArray())
            {
                try { string aus; Netz.Ausgabe("taskkill", "/PID " + s.Prozess.Id + " /T /F", 5000, out aus); } catch { }
            }
            sitzungen.Clear();
        }
    }
}

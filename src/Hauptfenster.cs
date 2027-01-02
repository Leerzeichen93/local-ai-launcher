// Hauptfenster.cs
// Aufbau nach „Navy Präzision“: weiße Kopfzeile mit Reitern, Navy-Hero mit Modell, Status
// und Hauptaktionen, Inhalt als weiße Karten, Navy-Fußzeile mit Kommandozeile und Version.

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Text;
using System.Windows.Forms;

namespace ModellStarter
{
    class Hauptfenster : Form
    {
        public const string Version = "1.19";

        readonly Konfiguration konfig;
        readonly ServerSteuerung server = new ServerSteuerung();
        readonly SpeicherMonitor speicher = new SpeicherMonitor();
        BenchmarkSeite benchmarkSeite;
        int takt;
        readonly ConcurrentQueue<string> neueZeilen = new ConcurrentQueue<string>();
        readonly Dictionary<string, ServerEinstellungen> einstellungen = new Dictionary<string, ServerEinstellungen>(StringComparer.OrdinalIgnoreCase);
        readonly Timer taktgeber = new Timer();

        List<ModellEintrag> modelle = new List<ModellEintrag>();
        ModellEintrag aktuellesModell;
        int laufenderKontext;       // Kontext des laufenden Servers (für Claude Code)
        string laufendeKurzfassung = "", laufendeKommandozeile = "";   // für den Benchmark

        // Bedienelemente
        Reiterleiste reiter;
        Control[] seiten;
        Panel hero;
        MalText heroEyebrow, heroTitel, heroPunkt, heroStatus, heroDetail;
        Knopf knopfStart, knopfStopp, knopfWeb, knopfClaude;
        ListView modellListe;
        ComboBox engineWahl;          // llama.cpp oder Strata
        StrataFeld strataFeld;
        string zustandEngine = "llama";
        string laufendeEngine = "llama";
        bool StrataGewaehlt { get { return engineWahl != null && Wahl.Lesen(engineWahl) == "strata"; } }
        Control modellKarte, modellAbstand;
        Label modellHinweis;
        EinstellungsSeite einstellungsSeite;
        Heimnetz heimnetz;
        TextBox projektFeld;
        ProjektKarte projektKarte;
        Label infoServer, infoKontext, infoClaudeExe, infoClaudeDaten;
        RichTextBox logFeld;
        Schalter autoScroll;
        TextBox kommandozeileFeld;

        public Hauptfenster(Konfiguration k)
        {
            konfig = k;
            speicher.HerstellerSetzen(k.Grafikkarte);
            Design.Einrichten(k.ProgrammOrdner);

            LinuxAnzeige.Begleiten(this);
            Text = "Modell-Starter";
            Font = Design.Schrift(14);
            BackColor = Design.Hintergrund;
            ForeColor = Design.Tinte;
            StartPosition = FormStartPosition.CenterScreen;
            // Fenstergröße an den Bildschirm anpassen (z. B. bei 150 % Skalierung)
            Rectangle flaeche = Screen.PrimaryScreen.WorkingArea;
            MinimumSize = new Size(Math.Min(S(960), flaeche.Width), Math.Min(S(640), flaeche.Height));
            Size = new Size(Math.Min(S(1320), flaeche.Width), Math.Min(S(900), flaeche.Height));
            if (S(1320) > flaeche.Width || S(900) > flaeche.Height) WindowState = FormWindowState.Maximized;
            DoubleBuffered = true;
            try { Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch { }

            Control inhalt = BaueInhalt();
            Control fuss = BaueFuss();
            Control heroFlaeche = BaueHero();
            Control kopf = BaueKopf();
            Controls.Add(inhalt);       // zuerst: füllt den Rest
            // Leiste über der Fußzeile: was das Nachschlagewerk gerade tut (in jedem Reiter sichtbar)
            nachschlagLeiste = new NachschlagewerkLeiste();
            nachschlagLeiste.Click += delegate { SeiteZeigen(5); if (gedaechtnisSeite != null) gedaechtnisSeite.NachschlagewerkZeigen(); };
            new ToolTip().SetToolTip(nachschlagLeiste, "Klicken: zum Nachschlagewerk im Reiter Gedächtnis (Pausieren, Abbrechen, Einzelheiten)");
            Controls.Add(nachschlagLeiste);
            Controls.Add(fuss);
            Controls.Add(heroFlaeche);
            Controls.Add(kopf);

            server.ZeileEmpfangen += delegate(string z) { neueZeilen.Enqueue(z); };
            server.StatusGeaendert += delegate { if (IsHandleCreated) BeginInvoke(new Action(StatusAnzeigen)); };

            taktgeber.Interval = 150;
            taktgeber.Tick += delegate
            {
                ZeilenUebernehmen();
                StatusZeitAktualisieren();
                if (takt % 3 == 0 && gedaechtnisSeite != null && nachschlagLeiste != null)
                {
                    string nt; double na;
                    bool an = gedaechtnisSeite.NachschlagewerkTaetigkeit(out nt, out na);
                    nachschlagLeiste.Setzen(an, nt, na);
                }
                if (++takt % 7 == 0) { speicher.ProzessSetzen(server.ProzessId); benchmarkSeite.SpeicherAnzeigen(); if (einstellungsSeite != null) einstellungsSeite.SpeicherAnzeigen(); }
            };
            taktgeber.Start();

            Load += delegate { ZustandLaden(); ModelleLaden(); StatusAnzeigen(); };
            Shown += delegate
            {
                // nach einem Update: laufenden Server und Claude-Code-Sitzungen der vorigen Version übernehmen
                UebergabeUebernehmen();
                // erster Start: Grafikkarte wählen, fehlende Programme installieren; danach Pfade prüfen
                if (string.IsNullOrEmpty(konfig.Grafikkarte) || !konfig.InstallationAngeboten)
                {
                    SystemPruefen(string.IsNullOrEmpty(konfig.Grafikkarte), true);
                    konfig.InstallationAngeboten = true;
                    try { konfig.Speichern(); } catch { }
                }
                PfadePruefen();
                StarterVersionPruefen();
            };
            FormClosing += BeimSchliessen;
            // zurück aus einem anderen Programm: Tastatur wieder in die Claude-Code-Konsole, wenn der Reiter „Terminal“ offen ist
            Activated += delegate
            {
                if (terminalSeite != null && terminalSeite.Visible)
                    try { BeginInvoke(new MethodInvoker(terminalSeite.Fokus)); } catch { }
            };
        }

        static int S(int px) { return Design.S(px); }

        // ================================================================ Aufbau

        Control BaueKopf()
        {
            Panel kopf = new Panel();
            kopf.Dock = DockStyle.Top;
            kopf.Height = S(64);
            kopf.BackColor = Design.Flaeche;
            kopf.Paint += delegate(object s, PaintEventArgs e)
            {
                using (Pen p = new Pen(Design.Linie)) e.Graphics.DrawLine(p, 0, kopf.Height - 1, kopf.Width, kopf.Height - 1);
            };

            LogoKachel logo = new LogoKachel();
            logo.Location = new Point(S(32), S(13));
            Label name = Design.Text("Modell-Starter", 17, Design.Tinte, true);
            name.Location = new Point(S(82), S(20));

            reiter = new Reiterleiste("Server", "Chat", "Claude Code", "Terminal", "Werkzeuge", "Gedächtnis", "Benchmark", "Training", "Log", "Hilfe");
            reiter.Location = new Point(S(260), 0);
            reiter.Gewechselt += SeiteZeigen;

            kopf.Controls.Add(logo);
            kopf.Controls.Add(name);
            kopf.Controls.Add(reiter);
            return kopf;
        }

        Control BaueHero()
        {
            hero = new Panel();
            hero.Dock = DockStyle.Top;
            hero.Height = S(150);
            hero.BackColor = Design.Navy;
            hero.Paint += HeroMalen;
            hero.Resize += delegate { HeroAnordnen(); hero.Invalidate(); };
            SetzeDoppelpuffer(hero);

            // Texte im Hero werden direkt gemalt (keine durchsichtigen Labels, die unter Windows flackern)
            heroEyebrow = new MalText(hero, "GEWÄHLTES MODELL", Design.SchriftHalbfett(13), Design.Akzent);
            heroTitel = new MalText(hero, "Kein Modell gewählt", Design.SchriftHalbfett(28), Design.Weiss);
            heroPunkt = new MalText(hero, "●", Design.Schrift(15), Design.Gedaempft);
            heroStatus = new MalText(hero, "Aus", Design.SchriftHalbfett(15), Design.Weiss);
            heroDetail = new MalText(hero, "", Design.Schrift(15), Farbschema.NebentextAufNavy);

            knopfStart = new Knopf("Server starten", KnopfArt.Akzent);
            knopfStart.Click += delegate { ServerStarten(); };
            knopfStopp = new Knopf("Server stoppen", KnopfArt.AufNavy);
            knopfStopp.Click += delegate { server.Stoppen(); };
            knopfWeb = new Knopf("Weboberfläche öffnen", KnopfArt.AufNavy);
            knopfWeb.Click += delegate { WeboberflaecheOeffnen(); };
            knopfClaude = new Knopf(ProgrammName + " starten", KnopfArt.AufNavy);
            knopfClaude.Click += delegate { ClaudeCodeStarten(); };

            foreach (Control c in new Control[] { knopfStart, knopfStopp, knopfWeb, knopfClaude })
                hero.Controls.Add(c);
            HeroAnordnen();
            return hero;
        }

        void HeroAnordnen()
        {
            int rand = S(32);
            int y = (hero.Height - knopfStart.Height) / 2;
            int x = hero.Width - rand;
            foreach (Knopf k in new Knopf[] { knopfClaude, knopfWeb, knopfStopp, knopfStart })
            {
                x -= k.Width;
                k.Location = new Point(x, y);
                x -= S(12);
            }
            heroEyebrow.Location = new Point(rand, S(26));
            heroTitel.Location = new Point(rand - S(2), S(46));
            heroTitel.Width = Math.Max(S(200), x - rand - S(16));
            heroPunkt.Location = new Point(rand, S(98));
            heroStatus.Location = new Point(rand + S(22), S(99));
            heroDetail.Location = new Point(heroStatus.Right + S(10), S(99));
            hero.Invalidate();
        }

        // Dezentes 40-px-Raster und weicher Akzent-Schein
        void HeroMalen(object sender, PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            using (Pen p = new Pen(Color.FromArgb(10, 255, 255, 255)))
            {
                for (int x = 0; x < hero.Width; x += S(40)) g.DrawLine(p, x, 0, x, hero.Height);
                for (int y = 0; y < hero.Height; y += S(40)) g.DrawLine(p, 0, y, hero.Width, y);
            }
            Rectangle schein = new Rectangle(-S(200), -S(260), S(900), S(520));
            using (GraphicsPath pfad = new GraphicsPath())
            {
                pfad.AddEllipse(schein);
                using (PathGradientBrush b = new PathGradientBrush(pfad))
                {
                    b.CenterColor = Color.FromArgb(45, Design.Akzent);
                    b.SurroundColors = new Color[] { Color.FromArgb(0, Design.Akzent) };
                    g.FillEllipse(b, schein);
                }
            }
            WasserzeichenMalen(g);
            foreach (MalText t in new MalText[] { heroEyebrow, heroTitel, heroPunkt, heroStatus, heroDetail }) t.Malen(g);
        }

        Bitmap wasserzeichen;   // vorberechnet in passender Größe und Deckkraft

        // ACT-Logo als Wasserzeichen: Höhe 118 % des Hero, Mitte bei 70 % der Breite, Deckkraft 3,5 %
        void WasserzeichenMalen(Graphics g)
        {
            if (Design.Wasserzeichen == null) return;
            int h = (int)(hero.Height * 1.18);
            int w = (int)((double)Design.Wasserzeichen.Width / Design.Wasserzeichen.Height * h);
            if (wasserzeichen == null || wasserzeichen.Height != h)
            {
                if (wasserzeichen != null) wasserzeichen.Dispose();
                wasserzeichen = Design.Verblasst(Design.Wasserzeichen, w, h, 0.035f);
            }
            int x = (int)(hero.Width * 0.70) - w / 2;
            int y = (hero.Height - h) / 2;
            g.DrawImageUnscaled(wasserzeichen, x, y);
        }

        Control BaueInhalt()
        {
            Panel inhalt = new Panel();
            inhalt.Dock = DockStyle.Fill;
            inhalt.BackColor = Design.Hintergrund;
            inhalt.Padding = new Padding(S(24), S(24), S(24), S(8));

            // Linke Karte: Modelle
            Karte links = new Karte();
            links.Dock = DockStyle.Left;
            links.Width = S(380);
            links.Margin = new Padding(0);
            links.Inhalt.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            links.Inhalt.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            links.Inhalt.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            links.Inhalt.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            links.Inhalt.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            links.Titel("Modelle", null);

            // Engine wählen: llama.cpp (eigene .gguf-Dateien) oder Strata (eigene Modellpakete)
            TableLayoutPanel engineZeile = new TableLayoutPanel();
            engineZeile.ColumnCount = 2;
            engineZeile.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            engineZeile.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            engineZeile.AutoSize = true;
            engineZeile.Dock = DockStyle.Top;
            engineZeile.BackColor = Design.Flaeche;
            engineZeile.Margin = new Padding(0, 0, 0, S(10));
            Label engineText = Design.Text("Engine", 14, Design.Tinte, true);
            engineText.Margin = new Padding(0, S(8), S(10), 0);
            engineZeile.Controls.Add(engineText, 0, 0);
            engineWahl = Wahl.Liste(new Wahl("llama", "llama.cpp (eigene GGUF-Modelle)"), new Wahl("strata", "Strata (Modellpakete)"));
            engineWahl.Dock = DockStyle.Fill;
            engineZeile.Controls.Add(engineWahl, 1, 0);
            links.Inhalt.Controls.Add(engineZeile, 0, 1);

            modellListe = new ListView();
            modellListe.Dock = DockStyle.Fill;
            modellListe.View = View.Details;
            modellListe.HeaderStyle = ColumnHeaderStyle.None;
            modellListe.FullRowSelect = true;
            modellListe.MultiSelect = false;
            modellListe.HideSelection = false;
            modellListe.BorderStyle = BorderStyle.None;
            modellListe.BackColor = Design.Flaeche;   // leere Fläche unter den Modellen (auch im dunklen Modus)
            modellListe.OwnerDraw = true;
            modellListe.Font = Design.Schrift(14);
            modellListe.Columns.Add("Modell", S(300));
            ImageList hoehe = new ImageList();
            hoehe.ImageSize = new Size(1, S(44));       // Zeilenhöhe
            modellListe.SmallImageList = hoehe;
            modellListe.DrawItem += ModellZeileMalen;
            modellListe.DrawSubItem += delegate { };
            modellListe.SelectedIndexChanged += delegate { ModellGewaehlt(); };
            modellListe.Resize += delegate { modellListe.Columns[0].Width = modellListe.ClientSize.Width; };
            modellListe.ShowItemToolTips = true;
            strataFeld = new StrataFeld(konfig);
            strataFeld.Dock = DockStyle.Fill;
            strataFeld.Visible = false;
            strataFeld.Geaendert += delegate { if (StrataGewaehlt) EngineAnzeigen(); BenchmarkModelle(); };
            Panel listenFlaeche = new Panel();
            listenFlaeche.Dock = DockStyle.Fill;
            listenFlaeche.BackColor = Design.Flaeche;
            listenFlaeche.Margin = new Padding(0);
            listenFlaeche.Controls.Add(modellListe);
            listenFlaeche.Controls.Add(strataFeld);
            links.Inhalt.Controls.Add(listenFlaeche, 0, 2);
            engineWahl.SelectedIndexChanged += delegate { EngineAnzeigen(); ZustandSpeichern(); };

            modellHinweis = Design.Text("", 13, Design.Gedaempft, false);
            modellHinweis.MaximumSize = new Size(S(320), 0);
            modellHinweis.Margin = new Padding(0, S(10), 0, S(6));
            links.Inhalt.Controls.Add(modellHinweis, 0, 3);

            FlowLayoutPanel listenKnoepfe = new FlowLayoutPanel();
            listenKnoepfe.AutoSize = true;
            listenKnoepfe.WrapContents = true;
            listenKnoepfe.BackColor = Design.Flaeche;
            listenKnoepfe.Margin = new Padding(0);
            Knopf neuLaden = new Knopf("Liste neu laden", KnopfArt.Sekundaer);
            neuLaden.Margin = new Padding(0, 0, S(8), 0);
            neuLaden.Click += delegate { ModelleLaden(); };
            Knopf ordnerKnopf = new Knopf("Ordner …", KnopfArt.Sekundaer);
            ordnerKnopf.Margin = new Padding(0);
            ordnerKnopf.Click += delegate { OrdnerEinstellen(null); };
            Knopf pruefKnopf = new Knopf("Prüfen …", KnopfArt.Sekundaer);
            pruefKnopf.Margin = new Padding(0, S(8), S(8), 0);
            pruefKnopf.Click += delegate { SystemPruefen(false, false); };
            new ToolTip().SetToolTip(pruefKnopf, "Systemprüfung: Grafikkarte wählen und testen, ob llama.cpp, Modelle und Werkzeuge zusammenpassen");
            listenKnoepfe.Controls.Add(neuLaden);
            listenKnoepfe.Controls.Add(ordnerKnopf);
            listenKnoepfe.Controls.Add(pruefKnopf);
            updateKnopf = new Knopf("Aktualisieren …", KnopfArt.Sekundaer);
            updateKnopf.Margin = new Padding(0, S(8), 0, 0);
            updateKnopf.Click += delegate { Aktualisieren(); };
            new ToolTip().SetToolTip(updateKnopf, "Neue Versionen von llama.cpp, Claude Code und dem Modell-Starter suchen und installieren");
            listenKnoepfe.Controls.Add(updateKnopf);
            listenKnoepfe.SetFlowBreak(ordnerKnopf, true);
            links.Inhalt.Controls.Add(listenKnoepfe, 0, 4);

            Panel abstand = new Panel();
            abstand.Dock = DockStyle.Left;
            abstand.Width = S(16);

            // Rechte Seite: Reiterseiten
            Panel rechts = new Panel();
            rechts.Dock = DockStyle.Fill;
            rechts.BackColor = Design.Hintergrund;

            heimnetz = new Heimnetz(konfig);
            einstellungsSeite = new EinstellungsSeite(konfig, heimnetz);
            einstellungsSeite.Dock = DockStyle.Fill;
            einstellungsSeite.Geaendert += EinstellungenGeaendert;
            einstellungsSeite.StandardGewuenscht += StandardwerteSetzen;
            einstellungsSeite.NetzGeaendert += KommandozeileAktualisieren;
            einstellungsSeite.VramGesamtGb = delegate { return speicher.VramGesamt; };
            einstellungsSeite.RamGesamtGb = delegate { return speicher.SystemRamGesamt; };

            Control claudeSeite = BaueClaudeSeite();
            Control logSeite = BaueLogSeite();
            benchmarkSeite = new BenchmarkSeite(speicher, Path.Combine(konfig.ProgrammOrdner, "benchmarks"));
            benchmarkSeite.Status = delegate { return server.Status; };
            benchmarkSeite.ServerLaeuft = delegate { return server.Laeuft; };
            benchmarkSeite.LaufendesModell = delegate { return server.Laeuft ? (server.ModellName ?? "") : ""; };
            benchmarkSeite.Port = delegate { return server.Port; };
            benchmarkSeite.Kurzfassung = delegate { return laufendeKurzfassung; };
            benchmarkSeite.Kommandozeile = delegate { return laufendeKommandozeile; };
            benchmarkSeite.ServerStoppen = delegate { server.Stoppen(); };
            benchmarkSeite.ModellStarten = ModellAutomatischStarten;
            werkzeugSeite = new WerkzeugSeite(konfig);
            werkzeugSeite.Geaendert += delegate { ClaudeInfoAktualisieren(); };
            gedaechtnisSeite = new GedaechtnisSeite(konfig);
            gedaechtnisSeite.LaufendesModell = delegate { return server.Laeuft ? (server.ModellName ?? "") : (aktuellesModell != null ? aktuellesModell.Name : ""); };
            gedaechtnisSeite.Kontext = delegate { int p, k; ClaudeWerte(out p, out k); return k; };
            gedaechtnisSeite.BibliothekGeaendert += delegate { ClaudeInfoAktualisieren(); };
            chatSeite = new ChatSeite(konfig);
            chatSeite.Port = delegate { return server.Port; };
            chatSeite.Bereit = delegate { return server.Status == ServerStatus.Bereit; };
            chatSeite.Modell = delegate { return server.ModellName ?? ""; };
            chatSeite.Schluessel = delegate { return BenchmarkLauf.Schluessel; };
            terminalSeite = new TerminalSeite();
            terminalSeite.Projekt = delegate { return projektFeld.Text.Trim(); };
            terminalSeite.Projekte = delegate { return projektKarte.Liste(); };
            terminalSeite.ProjektWaehlen = delegate(string pfad) { projektKarte.Wechseln(pfad); };
            terminalSeite.NeuesProjekt = delegate { projektKarte.NeuesProjekt(); };
            terminalSeite.NeueSitzung = delegate { ClaudeCodeStarten(); };
            terminalSeite.ServerBereit = delegate { return server.Status == ServerStatus.Bereit; };
            terminalSeite.LetzteSitzung = delegate { ClaudeCodeStarten(null, "--continue", "Letzte Sitzung"); };
            terminalSeite.HatFruehere = delegate(string ordner)
            {
                string voll = Path.GetFullPath(ordner).TrimEnd('\\', '/');
                foreach (ClaudeSitzung z in ClaudeSitzungen.Lesen(konfig))
                    if (z.Vibe == VibeGewaehlt && !string.IsNullOrEmpty(z.Ordner) && string.Equals(Path.GetFullPath(z.Ordner).TrimEnd('\\', '/'), voll, StringComparison.OrdinalIgnoreCase)) return true;
                return false;
            };
            trainingSeite = new TrainingSeite(konfig);
            trainingSeite.VramGesamtGb = delegate { return speicher.VramGesamt; };
            trainingSeite.ServerLaeuft = delegate { return server.Laeuft; };
            trainingSeite.ServerStoppen = delegate { server.Stoppen(); };
            trainingSeite.ModellOrdner = delegate { return konfig.ModelleOrdner; };
            benchmarkSeite.UnslothStarten = trainingSeite.StartenUndOeffnen;
            seiten = new Control[] { einstellungsSeite, chatSeite, claudeSeite, terminalSeite, werkzeugSeite, gedaechtnisSeite, benchmarkSeite, trainingSeite, logSeite, new HilfeSeite() };
            foreach (Control c in seiten) { c.Dock = DockStyle.Fill; rechts.Controls.Add(c); }
            SeiteZeigen(0);

            inhalt.Controls.Add(rechts);
            inhalt.Controls.Add(abstand);
            inhalt.Controls.Add(links);
            modellKarte = links;
            modellAbstand = abstand;
            return inhalt;
        }

        void ModellZeileMalen(object sender, DrawListViewItemEventArgs e)
        {
            Graphics g = e.Graphics;
            ModellEintrag m = (ModellEintrag)e.Item.Tag;
            Rectangle r = e.Bounds;
            bool gewaehlt = e.Item.Selected;
            bool laeuft = server.Laeuft && server.ModellName == m.Name;

            using (SolidBrush b = new SolidBrush(gewaehlt ? Design.AkzentHell : Design.Flaeche)) g.FillRectangle(b, r);
            if (gewaehlt)
                using (SolidBrush b = new SolidBrush(Design.Akzent)) g.FillRectangle(b, r.X, r.Y + S(8), S(3), r.Height - S(16));
            using (Pen p = new Pen(Design.Linie)) g.DrawLine(p, r.X, r.Bottom - 1, r.Right, r.Bottom - 1);

            Font f = gewaehlt ? Design.SchriftHalbfett(14) : Design.Schrift(14);
            Size groesse = TextRenderer.MeasureText(m.GroesseText, Design.Schrift(13));
            Rectangle nameR = new Rectangle(r.X + S(12), r.Y, r.Width - groesse.Width - S(30), r.Height);
            TextRenderer.DrawText(g, m.Name, f, nameR, gewaehlt ? Design.AkzentText : Design.Tinte,
                TextFormatFlags.VerticalCenter | TextFormatFlags.Left | TextFormatFlags.EndEllipsis | TextFormatFlags.SingleLine);
            Rectangle gr = new Rectangle(r.Right - groesse.Width - S(12), r.Y, groesse.Width + S(4), r.Height);
            TextRenderer.DrawText(g, laeuft ? "läuft" : m.GroesseText, Design.Schrift(13), gr, laeuft ? Design.Ok : Design.Gedaempft,
                TextFormatFlags.VerticalCenter | TextFormatFlags.Right | TextFormatFlags.SingleLine);
            f.Dispose();
        }

        WerkzeugSeite werkzeugSeite;
        GedaechtnisSeite gedaechtnisSeite;
        NachschlagewerkLeiste nachschlagLeiste;
        TrainingSeite trainingSeite;
        ChatSeite chatSeite;
        TerminalSeite terminalSeite;
        SitzungsKarte sitzungsKarte;
        Schalter eingebettetSchalter, gedankenSchalter, projektGedaechtnisSchalter;
        ComboBox agentenWahl;         // parallele Unteragenten in Claude Code
        int laufendePlaetze = 1;      // -np des laufenden llama-servers
        Label infoFreigaben, infoWerkzeugsuche;
        ComboBox programmWahl;        // Claude Code oder Mistral Vibe
        Knopf vibeKnopf;

        Control BaueClaudeSeite()
        {
            Panel seite = new Panel();
            seite.AutoScroll = true;
            seite.BackColor = Design.Hintergrund;
            TableLayoutPanel spalte = new TableLayoutPanel();
            spalte.Dock = DockStyle.Top;
            spalte.AutoSize = true;
            spalte.ColumnCount = 1;
            spalte.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            seite.Controls.Add(spalte);

            // Projekt wählen (projektFeld bleibt unsichtbar der gespeicherte Wert, die Karte zeigt die Auswahl)
            projektFeld = new TextBox();
            projektKarte = new ProjektKarte(konfig);
            projektFeld.TextChanged += delegate
            {
                ZustandSpeichern();
                if (projektKarte.Ordner != projektFeld.Text.Trim()) projektKarte.Ordner = projektFeld.Text.Trim();
            };
            projektKarte.Gewechselt += delegate
            {
                projektFeld.Text = projektKarte.Ordner;
                if (sitzungsKarte != null) sitzungsKarte.Aktualisieren();
                if (terminalSeite != null) terminalSeite.ProjektGewechselt();
            };
            OrdnerAblageErlauben(projektKarte);
            spalte.Controls.Add(projektKarte);

            // Startwerte
            Karte werte = new Karte();
            werte.Anchor = AnchorStyles.Left | AnchorStyles.Right | AnchorStyles.Top;
            werte.AutoSize = true;
            werte.Titel("Programm und Start", "Beide arbeiten mit dem lokalen Modell im gewählten Projekt. Was sie dürfen, steht im Reiter „Werkzeuge“.");
            programmWahl = Wahl.Liste(new Wahl("claude", "Claude Code (Anthropic)"), new Wahl("vibe", "Mistral Vibe (Mistral AI)"));
            programmWahl.Width = S(420);
            Wahl.Setzen(programmWahl, "claude");
            programmWahl.SelectedIndexChanged += delegate { ZustandSpeichern(); ProgrammAnzeigen(); };
            WahlZeile(werte, "Programm", programmWahl);
            infoServer = InfoZeile(werte, "Server");
            infoKontext = InfoZeile(werte, "Kontext");
            infoFreigaben = InfoZeile(werte, "Freigaben");
            infoWerkzeugsuche = InfoZeile(werte, "Werkzeugsuche");
            infoClaudeDaten = InfoZeile(werte, "Konfiguration");
            infoClaudeExe = InfoZeile(werte, "Programmdatei");
            eingebettetSchalter = new Schalter("Im Starter anzeigen (Reiter „Terminal“) statt in eigenem Fenster");
            eingebettetSchalter.Margin = new Padding(0, S(14), 0, 0);
            eingebettetSchalter.Checked = !Plattform.IstLinux;
            eingebettetSchalter.Visible = !Plattform.IstLinux;
            eingebettetSchalter.CheckedChanged += delegate { ZustandSpeichern(); };
            werte.Inhalt.Controls.Add(eingebettetSchalter);
            // Gedanken des Modells: an = immer mitlesen (verbose), aus = eingeklappt, Strg+O klappt auf
            gedankenSchalter = new Schalter("Gedanken des Modells immer anzeigen (sonst mit Strg+O aufklappen)");
            gedankenSchalter.Margin = new Padding(0, S(10), 0, 0);
            gedankenSchalter.Checked = true;
            gedankenSchalter.CheckedChanged += delegate { ZustandSpeichern(); };
            werte.Inhalt.Controls.Add(gedankenSchalter);
            // je Projekt eine GEDAECHTNIS.md, die Claude Code mitschreibt
            projektGedaechtnisSchalter = new Schalter("Projekt-Gedächtnis: Die KI schreibt wichtige Entscheidungen in GEDAECHTNIS.md im Projektordner");
            projektGedaechtnisSchalter.Margin = new Padding(0, S(10), 0, 0);
            projektGedaechtnisSchalter.Checked = true;
            projektGedaechtnisSchalter.CheckedChanged += delegate { ZustandSpeichern(); };
            werte.Inhalt.Controls.Add(projektGedaechtnisSchalter);
            // parallele Agenten (CLAUDE_CODE_MAX_CONCURRENT_SUBAGENTS)
            agentenWahl = Wahl.Liste(new Wahl("auto", "Automatisch (so viele wie Plätze im Server, -np)"),
                new Wahl("1", "1 (einer nach dem anderen)"), new Wahl("2", "2"), new Wahl("3", "3"), new Wahl("4", "4"), new Wahl("8", "8"),
                new Wahl("0", "Keine eigene Grenze (Claude Code 20, Vibe 32)"));
            agentenWahl.Width = S(420);
            Wahl.Setzen(agentenWahl, "auto");
            agentenWahl.SelectedIndexChanged += delegate { ZustandSpeichern(); ClaudeInfoAktualisieren(); };
            new ToolTip().SetToolTip(agentenWahl, "Wie viele Unteragenten gleichzeitig arbeiten dürfen. "
                + "Jeder braucht einen eigenen Platz im Server; mehr Agenten als Plätze warten nur und lesen den Kontext neu ein.");
            WahlZeile(werte, "Parallele Agenten", agentenWahl);
            FlowLayoutPanel knoepfe = new FlowLayoutPanel();
            knoepfe.AutoSize = true;
            knoepfe.BackColor = Design.Flaeche;
            knoepfe.Margin = new Padding(0, S(16), 0, 0);
            Knopf starten = new Knopf("Neue Sitzung starten", KnopfArt.Primaer);
            starten.Margin = new Padding(0, 0, S(8), 0);
            starten.Click += delegate { ClaudeCodeStarten(); };
            knoepfe.Controls.Add(starten);
            vibeKnopf = new Knopf("Vibe installieren", KnopfArt.Sekundaer);
            vibeKnopf.Margin = new Padding(0);
            vibeKnopf.Visible = false;
            vibeKnopf.Click += delegate { VibeInstallieren(); };
            knoepfe.Controls.Add(vibeKnopf);
            werte.Inhalt.Controls.Add(knoepfe);
            spalte.Controls.Add(werte);

            // Frühere Sitzungen
            sitzungsKarte = new SitzungsKarte(konfig);
            sitzungsKarte.Projektordner = delegate { return projektFeld.Text.Trim(); };
            sitzungsKarte.Weiterfuehren += delegate(ClaudeSitzung z) { ClaudeCodeStarten(z.Ordner, "--resume " + z.Id, z.Titel, z.Vibe); };
            sitzungsKarte.LetzteFortsetzen += delegate { ClaudeCodeStarten(null, "--continue", "Letzte Sitzung"); };
            sitzungsKarte.Gewachsen += delegate
            {
                foreach (Control c in spalte.Controls)
                {
                    Karte kk = c as Karte;
                    if (kk == null || kk.Width <= 0) continue;
                    kk.Inhalt.PerformLayout();
                    kk.Height = kk.GetPreferredSize(new Size(kk.Width, 0)).Height;
                }
                spalte.PerformLayout();
            };
            spalte.Controls.Add(sitzungsKarte);

            return seite;
        }

        // Zeile mit Beschriftung links und Auswahlliste rechts
        void WahlZeile(Karte k, string name, ComboBox wahl)
        {
            TableLayoutPanel z = new TableLayoutPanel();
            z.ColumnCount = 2;
            z.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, S(180)));
            z.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            z.AutoSize = true;
            z.Dock = DockStyle.Top;
            z.BackColor = Design.Flaeche;
            z.Margin = new Padding(0, S(12), 0, S(4));
            Label l = Design.Text(name, 14, Design.Gedaempft, false);
            l.Anchor = AnchorStyles.Left;
            z.Controls.Add(l, 0, 0);
            z.Controls.Add(wahl, 1, 0);
            k.Inhalt.Controls.Add(z);
        }

        bool VibeGewaehlt { get { return programmWahl != null && Wahl.Lesen(programmWahl) == "vibe"; } }
        string ProgrammName { get { return VibeGewaehlt ? "Mistral Vibe" : "Claude Code"; } }

        // Knöpfe und Hinweise an das gewählte Programm anpassen
        void ProgrammAnzeigen()
        {
            if (knopfClaude != null)
            {
                knopfClaude.Text = ProgrammName + " starten";
                if (knopfClaude.Parent != null) knopfClaude.Parent.PerformLayout();
            }
            if (gedankenSchalter != null)
                gedankenSchalter.Text = VibeGewaehlt ? "Gedanken des Modells anzeigen" : "Gedanken des Modells immer anzeigen (sonst mit Strg+O aufklappen)";
            ClaudeInfoAktualisieren();
            if (terminalSeite != null) terminalSeite.ProgrammGewechselt();
        }

        bool vibeInstallationLaeuft;

        void VibeInstallieren()
        {
            if (vibeInstallationLaeuft) return;
            vibeInstallationLaeuft = true;
            vibeKnopf.Enabled = false;
            System.Threading.Thread th = new System.Threading.Thread(delegate()
            {
                bool ok; string meldung;
                try { ok = VibeStarter.Installieren(konfig, out meldung); }
                catch (Exception ex) { ok = false; meldung = "Mistral Vibe ließ sich nicht installieren:\n" + ex.Message; }
                try
                {
                    BeginInvoke(new Action(delegate
                    {
                        vibeInstallationLaeuft = false;
                        vibeKnopf.Enabled = true;
                        ClaudeInfoAktualisieren();
                        Meldung(meldung, ok ? MessageBoxIcon.Information : MessageBoxIcon.Warning);
                    }));
                }
                catch { }
            });
            th.IsBackground = true;
            th.Start();
        }

        Label InfoZeile(Karte k, string name)
        {
            TableLayoutPanel z = new TableLayoutPanel();
            z.ColumnCount = 2;
            z.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, S(180)));
            z.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            z.AutoSize = true;
            z.Dock = DockStyle.Top;
            z.BackColor = Design.Flaeche;
            z.Margin = new Padding(0, S(4), 0, S(4));
            z.Controls.Add(Design.Text(name, 14, Design.Gedaempft, false), 0, 0);
            Label wert = Design.Text("", 14, Design.Tinte, true);
            z.Controls.Add(wert, 1, 0);
            k.Inhalt.Controls.Add(z);
            return wert;
        }

        void OrdnerAblageErlauben(Control c)
        {
            c.AllowDrop = true;
            c.DragEnter += delegate(object s, DragEventArgs e)
            {
                e.Effect = e.Data.GetDataPresent(DataFormats.FileDrop) ? DragDropEffects.Link : DragDropEffects.None;
            };
            c.DragDrop += delegate(object s, DragEventArgs e)
            {
                string[] pfade = e.Data.GetData(DataFormats.FileDrop) as string[];
                if (pfade == null || pfade.Length == 0) return;
                string p = pfade[0];
                if (File.Exists(p)) p = Path.GetDirectoryName(p);
                projektFeld.Text = p;
            };
        }

        Control BaueLogSeite()
        {
            Karte karte = new Karte();
            karte.Margin = new Padding(0);
            karte.Inhalt.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            karte.Inhalt.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            karte.Inhalt.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            karte.Titel("Server-Log", null);

            logFeld = new RichTextBox();
            logFeld.DetectUrls = true;
            logFeld.LinkClicked += delegate(object o, LinkClickedEventArgs e) { Verweise.Oeffnen(e.LinkText); };
            logFeld.Dock = DockStyle.Fill;
            logFeld.ReadOnly = true;
            Kopiermenue.Fuer(logFeld);
            logFeld.BackColor = Design.Flaeche;
            logFeld.ForeColor = Design.Tinte;
            logFeld.Font = Design.Festbreite(13);
            logFeld.WordWrap = false;
            logFeld.DetectUrls = false;
            logFeld.BorderStyle = BorderStyle.None;
            logFeld.HideSelection = false;
            karte.Inhalt.Controls.Add(logFeld, 0, 1);

            FlowLayoutPanel knoepfe = new FlowLayoutPanel();
            knoepfe.AutoSize = true;
            knoepfe.WrapContents = false;
            knoepfe.BackColor = Design.Flaeche;
            knoepfe.Margin = new Padding(0, S(12), 0, 0);
            Knopf leeren = new Knopf("Log leeren", KnopfArt.Sekundaer);
            leeren.Click += delegate { logFeld.Clear(); };
            Knopf speichern = new Knopf("Log speichern …", KnopfArt.Sekundaer);
            speichern.Click += delegate { LogSpeichern(); };
            Knopf ordner = new Knopf("Logordner öffnen", KnopfArt.Sekundaer);
            ordner.Click += delegate
            {
                Directory.CreateDirectory(konfig.LogOrdner);
                Plattform.OrdnerOeffnen(konfig.LogOrdner);
            };
            autoScroll = new Schalter("Automatisch ans Ende scrollen");
            autoScroll.Checked = true;
            autoScroll.Margin = new Padding(S(16), S(12), 0, 0);
            knoepfe.Controls.Add(leeren);
            knoepfe.Controls.Add(speichern);
            knoepfe.Controls.Add(ordner);
            knoepfe.Controls.Add(autoScroll);
            karte.Inhalt.Controls.Add(knoepfe, 0, 2);
            return karte;
        }

        Control BaueFuss()
        {
            TableLayoutPanel fuss = new TableLayoutPanel();
            fuss.Dock = DockStyle.Bottom;
            fuss.Height = S(76);
            fuss.BackColor = Design.Navy;
            fuss.Padding = new Padding(S(32), S(14), S(32), S(14));
            fuss.ColumnCount = 4;
            fuss.RowCount = 1;
            fuss.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            fuss.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            fuss.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            fuss.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            fuss.RowStyles.Add(new RowStyle(SizeType.Percent, 100));

            Label kz = Design.Eyebrow("Kommandozeile", true);
            kz.Anchor = AnchorStyles.Left;
            kz.Margin = new Padding(0, 0, S(16), 0);
            fuss.Controls.Add(kz, 0, 0);

            Panel feldRahmen = new Panel();
            feldRahmen.Dock = DockStyle.Fill;
            feldRahmen.BackColor = Design.NavyGedrueckt;
            feldRahmen.Padding = new Padding(S(12), S(13), S(12), S(8));
            feldRahmen.Margin = new Padding(0, 0, S(12), 0);
            kommandozeileFeld = new TextBox();
            kommandozeileFeld.ReadOnly = true;
            kommandozeileFeld.BorderStyle = BorderStyle.None;
            kommandozeileFeld.BackColor = Design.NavyGedrueckt;
            kommandozeileFeld.ForeColor = Design.Weiss;
            kommandozeileFeld.Font = Design.Festbreite(13);
            kommandozeileFeld.Dock = DockStyle.Fill;
            feldRahmen.Controls.Add(kommandozeileFeld);
            fuss.Controls.Add(feldRahmen, 1, 0);

            Knopf kopieren = new Knopf("Kopieren", KnopfArt.AufNavy);
            kopieren.Margin = new Padding(0, 0, S(16), 0);
            kopieren.Anchor = AnchorStyles.Left;
            kopieren.Click += delegate { if (kommandozeileFeld.Text.Length > 0) Clipboard.SetText(kommandozeileFeld.Text); };
            fuss.Controls.Add(kopieren, 2, 0);

            // Hell/Dunkel folgt Windows; fest wählen geht im Reiter „Hilfe“ unter „Darstellung“
            Farbschema.ModusGeaendert += delegate { ZustandSpeichern(); };

            Label version = Design.Text("Version " + Version, 13, Farbschema.NebentextAufNavy, false);
            version.Anchor = AnchorStyles.Right;
            fuss.Controls.Add(version, 3, 0);
            return fuss;
        }

        static void SetzeDoppelpuffer(Control c)
        {
            typeof(Control).GetProperty("DoubleBuffered", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)
                .SetValue(c, true, null);
        }

        // F1 öffnet überall die Hilfe
        protected override bool ProcessCmdKey(ref Message msg, Keys taste)
        {
            if (taste == Keys.F1) { SeiteZeigen(9); return true; }
            return base.ProcessCmdKey(ref msg, taste);
        }

        void SeiteZeigen(int nr)
        {
            for (int i = 0; i < seiten.Length; i++) seiten[i].Visible = i == nr;
            // Im Benchmark wählt man die Modelle dort; die linke Liste macht Platz
            if (modellKarte != null) { bool liste = nr != 1 && nr != 3 && nr != 6 && nr != 7 && nr != 9; modellKarte.Visible = liste; modellAbstand.Visible = liste; }
            if (reiter != null && reiter.Gewaehlt != nr) reiter.Gewaehlt = nr;
            if (nr == 3 && terminalSeite != null) terminalSeite.ProjektGewechselt();
            if (nr == 2) { ClaudeInfoAktualisieren(); if (projektKarte != null) projektKarte.Fuellen(); if (sitzungsKarte != null) { sitzungsKarte.Aktualisieren(); } }
        }

        // ================================================================ Modelle und Einstellungen

        // Beim Start: fehlt llama-server.exe oder gibt es keine Modelle, gleich das Ordner-Fenster zeigen
        void PfadePruefen()
        {
            string fehlt = null;
            // llama-server fehlt: Systemprüfung bietet das automatische Installieren an
            if (!konfig.LlamaGefunden && !systemGeprueft) SystemPruefen(false, true);
            if (!konfig.LlamaGefunden) fehlt = Plattform.LlamaServer + " wurde nicht gefunden.";
            else if (modelle == null || modelle.Count == 0) fehlt = "Im Modellordner liegen keine .gguf-Dateien.";
            if (fehlt != null) OrdnerEinstellen(fehlt + " Bitte den Pfad wählen.");
        }

        // Systemprüfung mit Auswahl der Grafikkarte
        bool systemGeprueft;

        void SystemPruefen(bool ersterStart, bool automatisch)
        {
            systemGeprueft = true;
            using (SystemPruefFenster f = new SystemPruefFenster(konfig, speicher, ersterStart, automatisch))
                f.ShowDialog(this);
            if (string.IsNullOrEmpty(konfig.Grafikkarte))
            {
                // Fenster ohne Speichern geschlossen: automatisch merken, damit es nicht jedes Mal kommt
                konfig.Grafikkarte = "auto";
                try { konfig.Speichern(); } catch { }
                speicher.HerstellerSetzen("auto");
            }
            // es kann etwas installiert oder ein anderes llama-server gewählt worden sein
            konfig.PfadeBestimmen();
            ModelleLaden();
            ClaudeInfoAktualisieren();
            KommandozeileAktualisieren();
        }

        Knopf updateKnopf;

        // beim Start im Hintergrund: gibt es auf GitHub eine neuere Version des Starters?
        void StarterVersionPruefen()
        {
            System.Threading.Thread th = new System.Threading.Thread(delegate()
            {
                string neu;
                try { neu = StarterGitHub.Neueste(); } catch { return; }
                if (ClaudeUpdate.Vergleichen(neu, Version) <= 0) return;
                try
                {
                    BeginInvoke(new MethodInvoker(delegate
                    {
                        LogZeileAnhaengen("[Starter] Auf GitHub gibt es Version " + neu + " des Modell-Starters. Installieren über „Aktualisieren …“.");
                        updateKnopf.Text = "Aktualisieren … (" + neu + ")";
                        updateKnopf.Art = KnopfArt.Primaer;
                        updateKnopf.Invalidate();
                        updateKnopf.PerformLayout();
                    }));
                }
                catch { }
            });
            th.IsBackground = true;
            th.Start();
        }

        // Fenster "Aktualisieren": llama.cpp und Claude Code auf den neuesten Stand bringen
        void Aktualisieren()
        {
            using (UpdateFenster f = new UpdateFenster(konfig, delegate { return server.Laeuft; }, delegate { server.Stoppen(); }))
            {
                f.ShowDialog(this);
                if (f.NeustartGewuenscht)
                {
                    // neue Version wurde eingespielt: schließen, das Skript baut und startet neu.
                    // Server und Claude-Code-Sitzungen laufen weiter, die neue Version übernimmt sie.
                    Uebergeben();
                    Close();
                    return;
                }
                if (!f.Geaendert) return;
            }
            konfig.PfadeBestimmen();
            ModelleLaden();
            ClaudeInfoAktualisieren();
            KommandozeileAktualisieren();
        }

        // Ordner-Fenster öffnen; true, wenn gespeichert wurde
        bool OrdnerEinstellen(string hinweis)
        {
            using (OrdnerFenster f = new OrdnerFenster(konfig, hinweis))
            {
                bool ok = f.ShowDialog(this) == DialogResult.OK;
                if (!ok) { konfig.Eintraege.Clear(); Konfiguration neu = Konfiguration.Laden(); foreach (KeyValuePair<string, string> w in neu.Eintraege) konfig.Eintraege[w.Key] = w.Value; konfig.PfadeBestimmen(); }
                ModelleLaden();
                ClaudeInfoAktualisieren();
                KommandozeileAktualisieren();
                return ok;
            }
        }

        void ModelleLaden()
        {
            string gewaehlt = aktuellesModell != null ? aktuellesModell.Pfad : zustandModell;
            modelle = Modellliste.Lesen(konfig.ModelleOrdner);

            modellListe.BeginUpdate();
            modellListe.Items.Clear();
            foreach (ModellEintrag m in modelle)
            {
                ListViewItem item = new ListViewItem(m.Name);
                item.Tag = m;
                item.ToolTipText = m.Pfad + "  (" + m.GroesseText + ")";
                modellListe.Items.Add(item);
                if (gewaehlt != null && string.Equals(m.Pfad, gewaehlt, StringComparison.OrdinalIgnoreCase))
                    item.Selected = true;
            }
            modellListe.EndUpdate();

            if (!Directory.Exists(konfig.ModelleOrdner))
                modellHinweis.Text = "Ordner nicht gefunden: " + konfig.ModelleOrdner + ". Bitte über „Ordner …“ wählen.";
            else if (modelle.Count == 0)
                modellHinweis.Text = "Keine .gguf-Dateien in " + konfig.ModelleOrdner + ".";
            else
                modellHinweis.Text = modelle.Count + " Modelle in " + konfig.ModelleOrdner;

            if (modellListe.SelectedItems.Count == 0 && modellListe.Items.Count > 0)
                modellListe.Items[0].Selected = true;
            BenchmarkModelle();
            if (StrataGewaehlt) EngineAnzeigen();
        }

        // Benchmark-Liste: GGUF-Modelle und, wenn installiert, die gewählte Strata-Auswahl
        void BenchmarkModelle()
        {
            if (benchmarkSeite == null || modelle == null) return;
            List<ModellEintrag> l = new List<ModellEintrag>(modelle);
            if (strataFeld != null && strataFeld.Exe != null)
            {
                ModellEintrag s = new ModellEintrag();
                s.Name = strataFeld.Einstellungen.Name;
                s.Pfad = strataFeld.Einstellungen.Pfadkennung;
                l.Add(s);
            }
            benchmarkSeite.ModelleSetzen(l, StrataGewaehlt && strataFeld != null ? strataFeld.Einstellungen.Name : (aktuellesModell != null ? aktuellesModell.Name : ""));
        }

        // Engine umschalten: Liste der GGUF-Modelle oder Strata-Feld zeigen
        void EngineAnzeigen()
        {
            if (strataFeld == null) return;
            bool st = StrataGewaehlt;
            strataFeld.Visible = st;
            modellListe.Visible = !st;
            if (st)
            {
                modellHinweis.Text = "Strata startet seine eigenen Modellpakete. Die Einstellungen im Reiter „Server“ gelten nur für llama.cpp.";
                if (!server.Laeuft) heroTitel.Text = strataFeld.Einstellungen.Name;
            }
            else
            {
                if (modelle != null)
                    modellHinweis.Text = !Directory.Exists(konfig.ModelleOrdner) ? "Ordner nicht gefunden: " + konfig.ModelleOrdner + ". Bitte über „Ordner …“ wählen."
                        : modelle.Count == 0 ? "Keine .gguf-Dateien in " + konfig.ModelleOrdner + "." : modelle.Count + " Modelle in " + konfig.ModelleOrdner;
                if (!server.Laeuft && aktuellesModell != null) heroTitel.Text = aktuellesModell.Name;
            }
            KommandozeileAktualisieren();
            ClaudeInfoAktualisieren();
        }

        string ProfilPfad(ModellEintrag m)
        {
            return Path.Combine(Path.Combine(Path.Combine(konfig.ProgrammOrdner, "profile"), m.Name), "Standard.ini");
        }

        ServerEinstellungen EinstellungenFuer(ModellEintrag m)
        {
            ServerEinstellungen e;
            if (einstellungen.TryGetValue(m.Pfad, out e)) return e;
            e = ServerEinstellungen.StandardFuer(m.Name, konfig);
            string pfad = ProfilPfad(m);
            if (File.Exists(pfad)) e = ServerEinstellungen.Laden(pfad, e);
            einstellungen[m.Pfad] = e;
            return e;
        }

        void EinstellungenSpeichern()
        {
            if (aktuellesModell == null) return;
            try { EinstellungenFuer(aktuellesModell).Speichern(ProfilPfad(aktuellesModell)); }
            catch { }
        }

        void ModellGewaehlt()
        {
            if (modellListe.SelectedItems.Count == 0) return;
            ModellEintrag m = (ModellEintrag)modellListe.SelectedItems[0].Tag;
            if (m == aktuellesModell) return;
            aktuellesModell = m;
            ZustandSpeichern();

            einstellungsSeite.Anzeigen(EinstellungenFuer(m), m.Name, m.Pfad);
            benchmarkSeite.Vorschlagen(m.Name);
            if (!server.Laeuft && !StrataGewaehlt) heroTitel.Text = m.Name;
            KommandozeileAktualisieren();
            ClaudeInfoAktualisieren();
        }

        void EinstellungenGeaendert()
        {
            KommandozeileAktualisieren();
            ClaudeInfoAktualisieren();
            EinstellungenSpeichern();
        }

        void StandardwerteSetzen()
        {
            if (aktuellesModell == null) return;
            ServerEinstellungen e = ServerEinstellungen.StandardFuer(aktuellesModell.Name, konfig);
            einstellungen[aktuellesModell.Pfad] = e;
            einstellungsSeite.Anzeigen(e, aktuellesModell.Name, aktuellesModell.Pfad);
            EinstellungenGeaendert();
        }

        string Argumente()
        {
            if (aktuellesModell == null) return "";
            return EinstellungenFuer(aktuellesModell).Argumente(aktuellesModell.Pfad, heimnetz.An);
        }

        void KommandozeileAktualisieren()
        {
            if (StrataGewaehlt && strataFeld != null)
                kommandozeileFeld.Text = "\"" + (strataFeld.Exe ?? "strata") + "\" " + strataFeld.Einstellungen.ArgumenteAnzeige();
            else
                kommandozeileFeld.Text = aktuellesModell == null ? "" : "\"" + konfig.LlamaServerExe + "\" " + Argumente();
        }

        // ================================================================ Server

        void ServerStarten()
        {
            string fehler;
            ServerStartenIntern(true, out fehler);
        }

        // Für den Benchmark: Modell wählen und Server ohne Rückfragen starten
        bool ModellAutomatischStarten(ModellEintrag m, out string fehler)
        {
            if (m.Pfad != null && m.Pfad.StartsWith("strata:"))
            {
                Wahl.Setzen(engineWahl, "strata");
                return StrataStarten(false, out fehler);
            }
            if (StrataGewaehlt) Wahl.Setzen(engineWahl, "llama");
            foreach (ListViewItem item in modellListe.Items)
                if (item.Tag == m) { item.Selected = true; item.EnsureVisible(); }
            ModellGewaehlt();
            if (aktuellesModell != m) { fehler = "Modell nicht in der Liste."; return false; }
            return ServerStartenIntern(false, out fehler);
        }

        bool ServerStartenIntern(bool fragen, out string fehler)
        {
            fehler = null;
            if (server.Laeuft) { fehler = "Es läuft bereits ein Server."; return false; }
            if (StrataGewaehlt) return StrataStarten(fragen, out fehler);
            if (aktuellesModell == null) return Abbruch(fragen, "Bitte links ein Modell auswählen.", MessageBoxIcon.Information, out fehler);
            if (!File.Exists(konfig.LlamaServerExe))
            {
                if (fragen) OrdnerEinstellen(Plattform.LlamaServer + " wurde nicht gefunden. Bitte den llama.cpp-Ordner wählen.");
                if (!File.Exists(konfig.LlamaServerExe))
                    return Abbruch(false, Plattform.LlamaServer + " wurde nicht gefunden: " + konfig.LlamaServerExe, MessageBoxIcon.Error, out fehler);
            }
            if (!File.Exists(aktuellesModell.Pfad))
                return Abbruch(fragen, "Die Modelldatei gibt es nicht mehr:\n" + aktuellesModell.Pfad + "\n\nBitte „Liste neu laden“ drücken.", MessageBoxIcon.Error, out fehler);
            ServerEinstellungen e = EinstellungenFuer(aktuellesModell);
            string verboten = e.VerboteneParameter();
            if (verboten != null)
                return Abbruch(fragen, "Bitte „" + verboten + "“ aus „Weitere Parameter“ entfernen. Modell, Alias, Host und Port setzt der Starter selbst.", MessageBoxIcon.Warning, out fehler);
            verboten = heimnetz.An ? Heimnetz.VerboteneParameter(e.Weitere) : null;
            if (verboten != null)
                return Abbruch(fragen, "Der Server ist im Heimnetz freigegeben. Bitte „" + verboten + "“ aus „Weitere Parameter“ entfernen oder die Freigabe ausschalten.", MessageBoxIcon.Warning, out fehler);
            if (e.VorlageAn && !File.Exists(e.VorlagePfad))
                return Abbruch(fragen, "Die Chat-Vorlage wurde nicht gefunden:\n" + e.VorlagePfad, MessageBoxIcon.Warning, out fehler);
            if (fragen && Modellliste.BrauchtEigeneVorlage(aktuellesModell.Name) && !e.VorlageAn)
            {
                DialogResult a = Hinweisfenster.Show(this, "Dieses Modell läuft mit Claude Code nur mit der eigenen Chat-Vorlage zuverlässig "
                    + "(sonst Fehler 500 „System message must be at the beginning“).\n\nTrotzdem ohne Vorlage starten?",
                    "Modell-Starter", MessageBoxButtons.YesNo, MessageBoxIcon.Warning);
                if (a != DialogResult.Yes) { fehler = "abgebrochen"; return false; }
            }
            if (fragen)
            {
                if (!PortFreimachen(e.Port)) { fehler = "Port belegt"; return false; }
            }
            else
            {
                // eigener Server wurde gerade beendet: kurz warten, bis Windows den Port freigibt
                for (int i = 0; i < 40 && ServerSteuerung.PortBelegt(e.Port); i++) System.Threading.Thread.Sleep(250);
                if (ServerSteuerung.PortBelegt(e.Port)) { fehler = "Port " + e.Port + " ist belegt."; return false; }
            }

            try
            {
                EinstellungenSpeichern();
                laufenderKontext = e.KontextFuerClaude;
                laufendePlaetze = e.Plaetze;
                laufendeKurzfassung = e.Kurzfassung();
                laufendeKommandozeile = "\"" + konfig.LlamaServerExe + "\" " + Argumente();
                heroTitel.Text = aktuellesModell.Name;
                laufendeEngine = "llama";
                string schluessel = heimnetz.AktiverSchluessel;
                ClaudeStarter.Token = schluessel ?? "local";
                BenchmarkLauf.Schluessel = schluessel;
                server.Starten(konfig.LlamaServerExe, Argumente(), konfig.LlamaOrdner, aktuellesModell.Name, e.Port, konfig.LogOrdner,
                    "llama", null, schluessel, null);
                if (fragen) SeiteZeigen(8);
            }
            catch (Exception ex)
            {
                StatusAnzeigen();
                return Abbruch(fragen, "Der Server konnte nicht gestartet werden:\n\n" + ex.Message, MessageBoxIcon.Error, out fehler);
            }
            StatusAnzeigen();
            return true;
        }

        // Strata starten (zweite Engine)
        bool StrataStarten(bool fragen, out string fehler)
        {
            fehler = null;
            StrataEinstellungen e = strataFeld.Einstellungen;
            string exe = strataFeld.Exe ?? Strata.ExeFinden(e);
            if (exe == null)
                return Abbruch(fragen, "Strata ist nicht installiert. Links unter „Engine: Strata“ auf „Strata installieren“ drücken.", MessageBoxIcon.Information, out fehler);
            if (ServerSteuerung.PortBelegt(e.Port))
            {
                if (fragen)
                {
                    DialogResult a = Hinweisfenster.Show(this, "Port " + e.Port + " ist belegt. Vielleicht läuft noch ein Strata-Server von früher.\n\nSoll der Starter Strata beenden (strata launch --stop)?",
                        "Port belegt", MessageBoxButtons.YesNo, MessageBoxIcon.Question);
                    if (a != DialogResult.Yes) { fehler = "Port belegt"; return false; }
                    Cursor = Cursors.WaitCursor;
                    try { Strata.Stoppen(exe); } catch { }
                    Cursor = Cursors.Default;
                }
                for (int i = 0; i < 40 && ServerSteuerung.PortBelegt(e.Port); i++) System.Threading.Thread.Sleep(250);
                if (ServerSteuerung.PortBelegt(e.Port))
                    return Abbruch(fragen, "Port " + e.Port + " ist belegt. Bitte links einen anderen Port wählen.", MessageBoxIcon.Warning, out fehler);
            }
            try
            {
                laufenderKontext = e.Kontext;
                laufendeKurzfassung = e.Kurzfassung();
                laufendeKommandozeile = "\"" + exe + "\" " + e.ArgumenteAnzeige();
                laufendeEngine = "strata";
                heroTitel.Text = e.Name;
                string schluessel = e.AktiverSchluessel;
                ClaudeStarter.Token = schluessel ?? "local";
                BenchmarkLauf.Schluessel = schluessel;
                string ordner = Path.GetDirectoryName(exe);
                server.Starten(exe, e.Argumente(), ordner, e.Name, e.Port, konfig.LogOrdner, "strata",
                    "http://127.0.0.1:" + e.Port + "/v1/models", schluessel, delegate { Strata.Stoppen(exe); });
                if (fragen) SeiteZeigen(8);
            }
            catch (Exception ex)
            {
                StatusAnzeigen();
                return Abbruch(fragen, "Strata konnte nicht gestartet werden:\n\n" + ex.Message, MessageBoxIcon.Error, out fehler);
            }
            StatusAnzeigen();
            return true;
        }

        bool Abbruch(bool fragen, string text, MessageBoxIcon symbol, out string fehler)
        {
            fehler = text.Replace("\n\n", " ").Replace("\n", " ");
            if (fragen) Meldung(text, symbol);
            return false;
        }

        bool PortFreimachen(int port)
        {
            if (!ServerSteuerung.PortBelegt(port)) return true;

            Process[] alte = server.FremdeServer();
            if (alte.Length == 0)
            {
                Meldung("Port " + port + " ist belegt, aber nicht durch llama-server.\n\nEin anderes Programm benutzt ihn. "
                    + "Bitte unter „Sonstiges“ einen anderen Port wählen.", MessageBoxIcon.Warning);
                return false;
            }
            DialogResult antwort = Hinweisfenster.Show(this,
                "Port " + port + " ist belegt. Es läuft noch " + (alte.Length == 1 ? "ein llama-server" : alte.Length + " llama-server")
                + ", der nicht von diesem Starter gestartet wurde.\n\nSoll der Starter " + (alte.Length == 1 ? "ihn" : "sie") + " beenden?",
                "Port belegt", MessageBoxButtons.YesNo, MessageBoxIcon.Question);
            if (antwort != DialogResult.Yes) return false;

            foreach (Process p in alte)
            {
                try { p.Kill(); p.WaitForExit(5000); }
                catch (Exception ex)
                {
                    Meldung("Der alte Server konnte nicht beendet werden:\n" + ex.Message
                        + (Plattform.IstLinux ? "\n\nBitte in der Systemüberwachung llama-server beenden." : "\n\nBitte im Task-Manager unter „Details“ llama-server.exe beenden."), MessageBoxIcon.Error);
                    return false;
                }
            }
            for (int i = 0; i < 20 && ServerSteuerung.PortBelegt(port); i++) System.Threading.Thread.Sleep(250);
            if (ServerSteuerung.PortBelegt(port))
            {
                Meldung("Port " + port + " ist immer noch belegt. Bitte einen Moment warten und erneut starten.", MessageBoxIcon.Warning);
                return false;
            }
            return true;
        }

        void WeboberflaecheOeffnen()
        {
            if (server.Status != ServerStatus.Bereit) return;
            try { Plattform.Oeffnen("http://127.0.0.1:" + server.Port + "/"); }
            catch (Exception ex) { Meldung("Der Browser konnte nicht geöffnet werden:\n" + ex.Message, MessageBoxIcon.Error); }
        }

        void ClaudeCodeStarten()
        {
            ClaudeCodeStarten(null, "", null);
        }

        // ordnerVorgabe: Projektordner der Sitzung (null = Feld „Projektordner“); zusatz: --resume <ID> oder --continue
        void ClaudeCodeStarten(string ordnerVorgabe, string zusatz, string titel)
        {
            ClaudeCodeStarten(ordnerVorgabe, zusatz, titel, VibeGewaehlt);
        }

        // vibe: Mistral Vibe statt Claude Code (eine frühere Sitzung läuft immer in ihrem eigenen Programm weiter)
        void ClaudeCodeStarten(string ordnerVorgabe, string zusatz, string titel, bool vibe)
        {
            string programm = vibe ? "Mistral Vibe" : "Claude Code";
            if (aktuellesModell == null && !server.Laeuft) { Meldung("Bitte zuerst ein Modell wählen und den Server starten.", MessageBoxIcon.Information); return; }
            if (server.Status != ServerStatus.Bereit)
            {
                DialogResult a = Hinweisfenster.Show(this, "Der Server ist noch nicht bereit. " + programm + " kann erst arbeiten, wenn der Server läuft.\n\nTrotzdem starten?",
                    "Modell-Starter", MessageBoxButtons.YesNo, MessageBoxIcon.Question);
                if (a != DialogResult.Yes) return;
            }
            string ordner = ordnerVorgabe != null && Directory.Exists(ordnerVorgabe) ? ordnerVorgabe : projektFeld.Text.Trim();
            if (ordnerVorgabe != null && !Directory.Exists(ordnerVorgabe))
            {
                Meldung("Den Projektordner dieser Sitzung gibt es nicht mehr:\n" + ordnerVorgabe, MessageBoxIcon.Warning);
                return;
            }
            if (ordner.Length == 0) ordner = konfig.ProjekteOrdner;
            if (vibe && zusatz == "--continue" && !ClaudeSitzungen.Lesen(konfig).Exists(delegate(ClaudeSitzung z) { return z.Vibe && Netz.GleicherOrdner(z.Ordner, ordner); }))
            {
                Meldung("In diesem Projekt gibt es noch keine Unterhaltung mit Mistral Vibe. Bitte „Mistral Vibe starten“ drücken.", MessageBoxIcon.Information);
                return;
            }
            try
            {
                int port, kontext;
                ClaudeWerte(out port, out kontext);
                if (vibe && kontext > 0 && kontext < VibeStarter.KontextMindestens)
                {
                    Meldung("Der Kontext von " + kontext.ToString("N0") + " Tokens ist für Mistral Vibe zu klein. Bitte im Reiter „Server“ mindestens 32K einstellen, besser 64K oder mehr, und den Server neu starten.", MessageBoxIcon.Information);
                    return;
                }
                if (!server.Laeuft) ClaudeStarter.Token = (StrataGewaehlt ? strataFeld.Einstellungen.AktiverSchluessel : heimnetz.AktiverSchluessel) ?? "local";
                Gedaechtnis.VorStart(konfig, server.Laeuft ? server.ModellName : (StrataGewaehlt ? strataFeld.Einstellungen.Name : (aktuellesModell != null ? aktuellesModell.Name : "")), kontext);
                bool einbetten = eingebettetSchalter != null && eingebettetSchalter.Checked && terminalSeite.Moeglich;
                bool gedanken = gedankenSchalter == null || gedankenSchalter.Checked;
                Gedaechtnis.ProjektVorbereiten(ordner, projektGedaechtnisSchalter == null || projektGedaechtnisSchalter.Checked, vibe);
                Process p;
                if (vibe)
                {
                    Gedaechtnis.VorStartVibe(konfig);
                    p = VibeStarter.Starten(konfig, ordner, port, kontext, AgentenZahl(), ServerTemperatur(), gedanken, zusatz, einbetten);
                }
                else
                {
                    ClaudeStarter.GedankenEinstellen(konfig, gedanken);
                    ClaudeStarter.MaxAgenten = AgentenZahl();
                    p = ClaudeStarter.Starten(konfig, ordner, port, kontext, zusatz, einbetten);
                }
                if (einbetten && p != null)
                {
                    string name = titel ?? Path.GetFileName(ordner.TrimEnd('\\', '/'));
                    terminalSeite.Aufnehmen(p, name, ordner, delegate(string hinweis) { LogZeileAnhaengen("[Starter] " + hinweis); });
                    SeiteZeigen(3);
                }
            }
            catch (Exception ex) { Meldung(ex.Message, MessageBoxIcon.Error); }
        }

        // Eingestellte Temperatur: vom laufenden Server, sonst aus den aktuellen Einstellungen; null = nicht eingestellt
        double? ServerTemperatur()
        {
            if (server.Laeuft) return VibeStarter.TemperaturAus(laufendeKommandozeile);
            if (StrataGewaehlt || aktuellesModell == null) return null;
            ServerEinstellungen e = EinstellungenFuer(aktuellesModell);
            return e.SamplingAn ? e.Temp : (double?)null;
        }

        // Parallele Agenten: 0 = Standard des Programms; „auto“ = Plätze (-np) des llama-servers
        int AgentenZahl()
        {
            string w = agentenWahl != null ? Wahl.Lesen(agentenWahl) : "auto";
            int n;
            if (w != "auto") return int.TryParse(w, out n) ? n : 0;
            if (server.Laeuft) return server.Engine == "strata" ? 0 : Math.Max(1, laufendePlaetze);
            if (StrataGewaehlt) return 0;
            return aktuellesModell != null ? Math.Max(1, EinstellungenFuer(aktuellesModell).Plaetze) : 1;
        }

        // Port und Kontext: vom laufenden Server, sonst aus den aktuellen Einstellungen
        void ClaudeWerte(out int port, out int kontext)
        {
            if (server.Laeuft) { port = server.Port; kontext = laufenderKontext; return; }
            if (StrataGewaehlt && strataFeld != null) { port = strataFeld.Einstellungen.Port; kontext = strataFeld.Einstellungen.Kontext; return; }
            ServerEinstellungen e = aktuellesModell != null ? EinstellungenFuer(aktuellesModell) : new ServerEinstellungen();
            port = e.Port;
            kontext = e.KontextFuerClaude;
        }

        void ClaudeInfoAktualisieren()
        {
            if (infoServer == null) return;
            int port, kontext;
            ClaudeWerte(out port, out kontext);
            infoServer.Text = "http://127.0.0.1:" + port + (server.Laeuft ? "  (läuft)" : "  (noch nicht gestartet)");
            infoKontext.Text = kontext.ToString("N0") + " Tokens – folgt automatisch dem Server";
            bool vibe = VibeGewaehlt;
            if (vibe && kontext > 0 && kontext < 65536) infoKontext.Text = kontext.ToString("N0") + " Tokens – für Vibe besser ab 64K";
            infoClaudeDaten.Text = vibe ? konfig.VibeDaten : konfig.ClaudeDaten;
            infoWerkzeugsuche.Text = vibe ? "macht Vibe selbst" : "aus – verhindert Fehler 500";
            if (werkzeugSeite != null) infoFreigaben.Text = Freigaben.Laden(konfig).Kurzfassung() + "  (Reiter Werkzeuge)";
            string exe = vibe ? konfig.VibeExe : konfig.ClaudeExe;
            bool da = File.Exists(exe);
            if (vibeKnopf != null)
            {
                vibeKnopf.Visible = vibe;
                vibeKnopf.Text = da ? "Vibe aktualisieren" : "Vibe installieren";
            }
            infoClaudeExe.Text = exe + (da ? "" : "  – nicht gefunden");
            infoClaudeExe.ForeColor = da ? Design.Tinte : Design.Schlecht;
        }

        // ================================================================ Status

        void StatusAnzeigen()
        {
            Color farbe;
            string wort, detail = "";
            switch (server.Status)
            {
                case ServerStatus.Laedt:
                    farbe = Design.Warnung; wort = "Lädt"; detail = "Port " + server.Port; break;
                case ServerStatus.Bereit:
                    farbe = Design.Ok; wort = "Bereit";
                    detail = "Port " + server.Port + LadezeitText();
                    break;
                case ServerStatus.WirdBeendet:
                    farbe = Design.Warnung; wort = "Wird beendet"; break;
                case ServerStatus.Fehler:
                    farbe = Design.Schlecht; wort = "Fehler"; detail = "Server hat sich beendet, Ursache im Log"; break;
                default:
                    farbe = Design.Gedaempft; wort = "Aus"; detail = "Server nicht gestartet"; break;
            }
            heroEyebrow.Text = server.Laeuft ? "LAUFENDES MODELL" : "GEWÄHLTES MODELL";
            if (!server.Laeuft && StrataGewaehlt && strataFeld != null) heroTitel.Text = strataFeld.Einstellungen.Name;
            else if (!server.Laeuft && aktuellesModell != null) heroTitel.Text = aktuellesModell.Name;
            heroPunkt.ForeColor = farbe;
            heroStatus.Text = wort;
            heroDetail.Text = detail;
            heroDetail.Left = heroStatus.Right + S(10);

            knopfStart.Enabled = !server.Laeuft;
            knopfStopp.Enabled = server.Status == ServerStatus.Laedt || server.Status == ServerStatus.Bereit;
            knopfWeb.Enabled = server.Status == ServerStatus.Bereit;
            modellListe.Invalidate();
            ClaudeInfoAktualisieren();
        }

        void StatusZeitAktualisieren()
        {
            if (server.Status == ServerStatus.Laedt)
                heroDetail.Text = "Port " + server.Port + " · " + (int)(DateTime.Now - server.Startzeit).TotalSeconds + " s" + SpeicherText();
            else if (server.Status == ServerStatus.Bereit)
                heroDetail.Text = "Port " + server.Port + LadezeitText() + SpeicherText();
        }

        // Bei einem übernommenen Server ist die Ladezeit nicht bekannt (er lief schon vor diesem Starter)
        string LadezeitText()
        {
            if (server.Uebernommen) return " · läuft seit " + server.Startzeit.ToString("HH:mm") + " Uhr";
            return " · geladen in " + (int)(server.BereitZeit - server.Startzeit).TotalSeconds + " s";
        }

        string SpeicherText()
        {
            string t = "";
            if (speicher.ServerRam >= 0) t += " · RAM " + SpeicherMonitor.GbText(speicher.ServerRam);
            if (speicher.Vram >= 0) t += " · VRAM " + SpeicherMonitor.GbText(speicher.Vram) + " von " + SpeicherMonitor.GbText(speicher.VramGesamt);
            return t;
        }

        // ================================================================ Log

        void ZeilenUebernehmen()
        {
            if (neueZeilen.IsEmpty) return;
            int anzahl = 0;
            string zeile;
            while (anzahl < 2000 && neueZeilen.TryDequeue(out zeile)) { LogZeileAnhaengen(zeile); anzahl++; }

            if (logFeld.TextLength > 3000000)
            {
                logFeld.Select(0, logFeld.TextLength / 2);
                logFeld.SelectedText = "";
            }
            if (autoScroll.Checked)
            {
                logFeld.SelectionStart = logFeld.TextLength;
                logFeld.ScrollToCaret();
            }
        }

        void LogZeileAnhaengen(string zeile)
        {
            Color schrift = Design.Tinte;
            Color hinterg = Design.Flaeche;
            string klein = zeile.ToLowerInvariant();

            if (zeile.StartsWith("[Starter] FEHLER")) schrift = Design.Schlecht;
            else if (zeile.StartsWith("[Starter]")) schrift = Design.AkzentText;
            else if (klein.Contains("listening on")) schrift = Design.Ok;
            else if (klein.Contains("error") || klein.Contains("failed") || klein.Contains("exception")
                     || klein.Contains("out of memory") || klein.Contains("abort")) schrift = Design.Schlecht;
            else if (klein.Contains("warn")) hinterg = Design.AkzentHell;

            logFeld.SelectionStart = logFeld.TextLength;
            logFeld.SelectionLength = 0;
            logFeld.SelectionColor = schrift;
            logFeld.SelectionBackColor = hinterg;
            logFeld.AppendText(zeile + "\n");
        }

        void LogSpeichern()
        {
            using (SaveFileDialog d = new SaveFileDialog())
            {
                d.Filter = "Textdatei (*.txt)|*.txt";
                d.FileName = "log_" + DateTime.Now.ToString("yyyy-MM-dd_HH-mm") + ".txt";
                d.InitialDirectory = konfig.LogOrdner;
                if (d.ShowDialog(this) == DialogResult.OK) File.WriteAllText(d.FileName, logFeld.Text, new UTF8Encoding(false));
            }
        }

        // ================================================================ Zustand (letztes Modell, Projektordner)

        string zustandModell;
        bool zustandGeladen;

        string ZustandPfad { get { return Path.Combine(konfig.ProgrammOrdner, "zustand.ini"); } }

        void ZustandLaden()
        {
            Dictionary<string, string> w = IniDatei.Lesen(ZustandPfad);
            string s;
            projektFeld.Text = w.TryGetValue("projektordner", out s) && s.Length > 0 ? s : konfig.ProjekteOrdner;
            if (w.TryGetValue("modell", out s)) zustandModell = s;
            if (w.TryGetValue("engine", out s) && s == "strata") zustandEngine = "strata";
            if (eingebettetSchalter != null && w.TryGetValue("claude_eingebettet", out s)) eingebettetSchalter.Checked = s == "ja" && !Plattform.IstLinux;
            if (gedankenSchalter != null && w.TryGetValue("claude_gedanken", out s)) gedankenSchalter.Checked = s != "nein";
            if (projektGedaechtnisSchalter != null && w.TryGetValue("projekt_gedaechtnis", out s)) projektGedaechtnisSchalter.Checked = s != "nein";
            if (agentenWahl != null && w.TryGetValue("claude_agenten", out s)) Wahl.Setzen(agentenWahl, s);
            if (programmWahl != null && w.TryGetValue("programm", out s)) Wahl.Setzen(programmWahl, s == "vibe" ? "vibe" : "claude");
            Wahl.Setzen(engineWahl, zustandEngine);
            zustandGeladen = true;
            ProgrammAnzeigen();
            EngineAnzeigen();
        }

        void ZustandSpeichern()
        {
            if (!zustandGeladen) return;
            try
            {
                File.WriteAllText(ZustandPfad,
                    "# Wird vom Modell-Starter automatisch geschrieben.\r\n"
                    + "modell=" + (aktuellesModell != null ? aktuellesModell.Pfad : "") + "\r\n"
                    + "projektordner=" + projektFeld.Text.Trim() + "\r\n"
                    + "engine=" + (StrataGewaehlt ? "strata" : "llama") + "\r\n"
                    + "programm=" + (VibeGewaehlt ? "vibe" : "claude") + "\r\n"
                    + "claude_eingebettet=" + (eingebettetSchalter != null && eingebettetSchalter.Checked ? "ja" : "nein") + "\r\n"
                    + "claude_agenten=" + (agentenWahl != null ? Wahl.Lesen(agentenWahl) : "auto") + "\r\n"
                    + "projekt_gedaechtnis=" + (projektGedaechtnisSchalter == null || projektGedaechtnisSchalter.Checked ? "ja" : "nein") + "\r\n"
                    + "claude_gedanken=" + (gedankenSchalter == null || gedankenSchalter.Checked ? "ja" : "nein") + "\r\n"
                    + "farbschema=" + Farbschema.Modus + "\r\n",
                    new UTF8Encoding(false));
            }
            catch { }
        }

        // ================================================================ Sonstiges

        void BeimSchliessen(object sender, FormClosingEventArgs e)
        {
            if (uebergabe)
            {
                // Update: nichts beenden, nur Einstellungen sichern
                EinstellungenSpeichern();
                ZustandSpeichern();
                taktgeber.Stop();
                benchmarkSeite.Beenden();
                speicher.Dispose();
                server.Dispose();
                return;
            }
            if (terminalSeite != null && terminalSeite.Anzahl > 0)
            {
                DialogResult a2 = Hinweisfenster.Show(this, "Im Reiter „Terminal“ " + (terminalSeite.Anzahl == 1 ? "läuft noch eine Sitzung" : "laufen noch " + terminalSeite.Anzahl + " Sitzungen")
                    + ". Sie werden beendet, lassen sich aber später unter „Frühere Sitzungen“ weiterführen.\n\nTrotzdem schließen?",
                    "Modell-Starter", MessageBoxButtons.YesNo, MessageBoxIcon.Question);
                if (a2 != DialogResult.Yes) { e.Cancel = true; return; }
            }
            if (server.Laeuft)
            {
                DialogResult antwort = Hinweisfenster.Show(this, "Der Server läuft noch und wird beim Schließen beendet.\n\nTrotzdem schließen?",
                    "Modell-Starter", MessageBoxButtons.YesNo, MessageBoxIcon.Question);
                if (antwort != DialogResult.Yes) { e.Cancel = true; return; }
            }
            EinstellungenSpeichern();
            ZustandSpeichern();
            taktgeber.Stop();
            benchmarkSeite.Beenden();
            speicher.Dispose();
            if (terminalSeite != null) terminalSeite.AlleBeenden();
            server.Dispose();
        }

        // ================================================================ Update ohne Anhalten
        //   Vor dem Update schreibt der Starter in uebergabe.ini, welcher Server und welche Sitzungen laufen,
        //   und lässt sie los. Die neue Version liest die Datei beim Start, übernimmt beides und löscht sie.

        bool uebergabe;
        string UebergabePfad { get { return Path.Combine(konfig.ProgrammOrdner, "uebergabe.ini"); } }

        void Uebergeben()
        {
            uebergabe = true;
            StringBuilder sb = new StringBuilder();
            sb.Append("# Übergabe an die neue Version des Starters (wird beim nächsten Start gelesen und gelöscht)\r\n");
            sb.Append("zeit=" + DateTime.Now.ToString("o") + "\r\n");
            try
            {
                if (server.Laeuft)
                {
                    int port = server.Port;
                    string engine = server.Engine ?? "llama", name = server.ModellName ?? "";
                    DateTime start = server.Startzeit;
                    int pid = server.Loslassen();
                    sb.Append("server_engine=" + engine + "\r\n");
                    sb.Append("server_pid=" + pid + "\r\n");
                    sb.Append("server_port=" + port + "\r\n");
                    sb.Append("server_modell=" + name + "\r\n");
                    sb.Append("server_start=" + start.ToString("o") + "\r\n");
                    sb.Append("server_kontext=" + laufenderKontext + "\r\n");
                    sb.Append("server_plaetze=" + laufendePlaetze + "\r\n");
                    sb.Append("server_kurzfassung=" + laufendeKurzfassung.Replace("\r", " ").Replace("\n", " ") + "\r\n");
                    sb.Append("server_kommandozeile=" + laufendeKommandozeile.Replace("\r", " ").Replace("\n", " ") + "\r\n");
                    sb.Append("server_schluessel=" + (BenchmarkLauf.Schluessel ?? "") + "\r\n");
                }
            }
            catch { }
            try
            {
                if (terminalSeite != null)
                {
                    List<string> s = terminalSeite.AlleUebergeben();
                    for (int i = 0; i < s.Count; i++) sb.Append("sitzung" + (i + 1) + "=" + s[i] + "\r\n");
                }
            }
            catch { }
            try { File.WriteAllText(UebergabePfad, sb.ToString(), new UTF8Encoding(false)); } catch { }
        }

        void UebergabeUebernehmen()
        {
            Dictionary<string, string> w;
            try
            {
                if (!File.Exists(UebergabePfad)) return;
                w = IniDatei.Lesen(UebergabePfad);
                File.Delete(UebergabePfad);
            }
            catch { return; }
            string s;
            DateTime zeit;
            // nur frisch (sonst stammt die Datei von einem abgebrochenen Update)
            if (!w.TryGetValue("zeit", out s) || !DateTime.TryParse(s, null, System.Globalization.DateTimeStyles.RoundtripKind, out zeit)
                || (DateTime.Now - zeit).TotalMinutes > 30) return;

            int port, pid;
            if (w.TryGetValue("server_port", out s) && int.TryParse(s, out port) && port > 0 && !server.Laeuft)
            {
                if (!w.TryGetValue("server_pid", out s) || !int.TryParse(s, out pid)) pid = 0;
                string engine = w.TryGetValue("server_engine", out s) && s == "strata" ? "strata" : "llama";
                string name = w.TryGetValue("server_modell", out s) ? s : "";
                string schluessel = w.TryGetValue("server_schluessel", out s) && s.Length > 0 ? s : null;
                DateTime start;
                if (!w.TryGetValue("server_start", out s) || !DateTime.TryParse(s, null, System.Globalization.DateTimeStyles.RoundtripKind, out start)) start = DateTime.Now;
                int kontext;
                if (w.TryGetValue("server_kontext", out s) && int.TryParse(s, out kontext)) laufenderKontext = kontext;
                int plaetze;
                if (w.TryGetValue("server_plaetze", out s) && int.TryParse(s, out plaetze) && plaetze > 0) laufendePlaetze = plaetze;
                laufendeKurzfassung = w.TryGetValue("server_kurzfassung", out s) ? s : "";
                laufendeKommandozeile = w.TryGetValue("server_kommandozeile", out s) ? s : "";
                try
                {
                    if (engine == "strata")
                    {
                        string exe = strataFeld != null ? (strataFeld.Exe ?? Strata.ExeFinden(strataFeld.Einstellungen)) : null;
                        server.Uebernehmen("strata", 0, port, name, start, "http://127.0.0.1:" + port + "/v1/models", schluessel,
                            exe == null ? (Action)null : delegate { Strata.Stoppen(exe); });
                    }
                    else
                    {
                        if (pid <= 0) throw new InvalidOperationException("ohne Prozessnummer");
                        server.Uebernehmen("llama", pid, port, name, start, "http://127.0.0.1:" + port + "/health", null, null);
                    }
                    laufendeEngine = engine;
                    ClaudeStarter.Token = schluessel ?? "local";
                    BenchmarkLauf.Schluessel = schluessel;
                    heroTitel.Text = name;
                }
                catch (Exception ex)
                {
                    LogZeileAnhaengen("[Starter] Der Server der vorigen Version ließ sich nicht übernehmen (" + ex.Message + ").");
                }
                StatusAnzeigen();
            }

            if (terminalSeite == null) return;
            int zurueck = 0, fehl = 0;
            for (int i = 1; i <= 50; i++)
            {
                if (!w.TryGetValue("sitzung" + i, out s)) break;
                string grund = null;
                try { grund = terminalSeite.Wiederaufnehmen(s); } catch (Exception ex) { grund = ex.Message; }
                if (grund == null) zurueck++;
                else if (grund != "Sitzung beendet") { fehl++; LogZeileAnhaengen("[Starter] Eine Sitzung aus dem Terminal ließ sich nicht wieder einbetten (" + grund + "), sie liegt als eigenes Fenster in der Taskleiste."); }
            }
            if (zurueck > 0)
            {
                LogZeileAnhaengen("[Starter] " + (zurueck == 1 ? "Eine Sitzung im Terminal lief" : zurueck + " Sitzungen im Terminal liefen") + " während des Updates weiter und " + (zurueck == 1 ? "ist" : "sind") + " wieder im Reiter „Terminal“.");
                SeiteZeigen(3);
            }
        }

        void Meldung(string text, MessageBoxIcon symbol)
        {
            Hinweisfenster.Show(this, text, "Modell-Starter", MessageBoxButtons.OK, symbol);
        }
    }
}

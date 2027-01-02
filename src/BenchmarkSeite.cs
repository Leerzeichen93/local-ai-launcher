// BenchmarkSeite.cs
// Reiter „Benchmark“: Aufgabe, Modelle und Durchläufe wählen, live mitlesen,
// Ergebnisse in einer Vergleichstabelle. Eine Serie wechselt die Modelle automatisch.

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Text;
using System.Windows.Forms;

namespace ModellStarter
{
    class BenchmarkSeite : TableLayoutPanel
    {
        public const string StandardAufgabe =
            "Schreibe ein vollständiges Python-Programm für ein Snake-Spiel mit pygame. Kommentare auf Deutsch, kein Erklärtext davor oder danach.";

        // Verbindung zum Hauptfenster
        public Func<ServerStatus> Status;
        public Func<bool> ServerLaeuft;
        public Func<string> LaufendesModell;
        public Func<int> Port;
        public Func<string> Kurzfassung;
        public Func<string> Kommandozeile;
        public AutoStartHandler ModellStarten;     // startet den Server mit einem Modell (ohne Rückfragen)
        public Action ServerStoppen;
        public Action UnslothStarten;              // startet Unsloth Studio und öffnet den Browser
        public delegate bool AutoStartHandler(ModellEintrag m, out string fehler);

        readonly SpeicherMonitor speicher;
        readonly string ordner;
        readonly BenchmarkLauf lauf = new BenchmarkLauf();
        readonly ConcurrentQueue<KeyValuePair<int, string>> mitleseText = new ConcurrentQueue<KeyValuePair<int, string>>();
        readonly Timer takt = new Timer();

        TextBox aufgabe;
        ComboBox art;
        Label paketInfo;
        CheckedListBox kategorien, aufgabenListe;
        Label aufgabeErklaerung;
        List<PruefAufgabe> angezeigteAufgaben = new List<PruefAufgabe>();
        HashSet<string> kategorienAus = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        HashSet<string> aufgabenAus = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        bool kategorienFuellen;
        Knopf standard, paketBearbeiten;
        NumericUpDown maxTokens, durchlaeufe, temperatur, seed;
        Schalter neuLaden;
        CheckedListBox modellAuswahl;
        Knopf starten, abbrechen;
        Label fortschritt, speicherJetzt;
        Reiterleiste ansicht;
        RichTextBox mitlesen;
        DataGridView tabelle;
        List<ModellEintrag> alleModelle = new List<ModellEintrag>();

        // Testen mit Unsloth Studio: gemessen wird, was dort im Browser geladen ist
        ComboBox ziel;
        FlowLayoutPanel unslothFeld;
        Karte steuerung;
        Label unslothStatus;
        TextBox unslothSchluessel;
        Knopf unslothOeffnen;
        int unslothPort;
        List<UnslothModell> unslothModelle = new List<UnslothModell>();
        bool unslothPrueft;
        DateTime unslothGeprueft;
        bool UnslothGewaehlt { get { return Wahl.Lesen(ziel) == "unsloth"; } }

        // Ablauf einer Serie
        enum Phase { Ruhe, WartetStopp, WartetLaden, Misst }
        Phase phase = Phase.Ruhe;
        List<ModellEintrag> plan = new List<ModellEintrag>();
        int modellNr, durchlauf, anzahlDurchlaeufe, fertigeLaeufe;
        bool serverFrisch, serieAbgebrochen, nachJedemNeuLaden, serieUnsloth;
        string serieAufgabe;
        int serieMaxTokens;
        List<PruefAufgabe> seriePaket;      // null = Einzelaufgabe
        double serieTemperatur;
        int serieSeed;
        DateTime phaseSeit;

        static int S(int px) { return Design.S(px); }
        string AufgabenDatei { get { return Path.Combine(ordner, "aufgabe.txt"); } }
        string PaketDatei { get { return Path.Combine(ordner, "aufgabenpaket.txt"); } }
        string EinstellungsDatei { get { return Path.Combine(ordner, "benchmark.ini"); } }
        bool PaketGewaehlt { get { return Wahl.Lesen(art) == "paket"; } }
        string CsvDatei { get { return Path.Combine(ordner, "ergebnisse.csv"); } }
        string ErgebnisOrdner { get { return Path.Combine(ordner, "ergebnisse"); } }
        public bool SerieLaeuft { get { return phase != Phase.Ruhe; } }

        public BenchmarkSeite(SpeicherMonitor monitor, string benchmarkOrdner)
        {
            speicher = monitor;
            ordner = benchmarkOrdner;
            BackColor = Design.Hintergrund;
            // Links die Steuerung, rechts Mitlesen und Tabelle über die volle Höhe
            ColumnCount = 2;
            RowCount = 1;
            ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, S(450)));
            ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            RowStyles.Add(new RowStyle(SizeType.Percent, 100));

            Controls.Add(BaueSteuerung(), 0, 0);
            Controls.Add(BaueAnsicht(), 1, 0);

            lauf.Fortschritt += delegate(string t) { Im(delegate { FortschrittZeigen(t); }); };
            lauf.TextEmpfangen += delegate(bool denkt, string t) { mitleseText.Enqueue(new KeyValuePair<int, string>(denkt ? 1 : 2, t)); };
            lauf.Fertig += delegate(BenchmarkErgebnis e, string fehler) { Im(delegate { LaufFertig(e, fehler); }); };
            lauf.Abschnitt += delegate(string t) { mitleseText.Enqueue(new KeyValuePair<int, string>(3, t)); };

            takt.Interval = 200;
            takt.Tick += delegate { MitleseTextUebernehmen(); SerieWeiter(); UnslothPruefen(false); };
            takt.Start();
            TabelleLaden();
            EinstellungenLaden();
        }

        void Im(MethodInvoker m) { if (IsHandleCreated) BeginInvoke(m); }

        // ================================================================ Aufbau

        Control BaueSteuerung()
        {
            // Linke Spalte, scrollt bei kleinen Fenstern
            Panel rollen = new Panel();
            rollen.Dock = DockStyle.Fill;
            rollen.AutoScroll = true;
            rollen.BackColor = Design.Hintergrund;
            rollen.Margin = new Padding(0, 0, S(16), 0);

            Karte k = new Karte();
            k.Dock = DockStyle.Top;
            k.AutoSize = true;
            k.Margin = new Padding(0);
            k.Titel("Benchmark", "Gleiche Aufgabe über mehrere Modelle und Durchläufe.");
            steuerung = k;
            int breite = S(380);

            FlowLayoutPanel zielReihe = Reihe();
            zielReihe.WrapContents = false;
            Label zielName = Design.Text("Testen mit", 14, Design.Tinte, true);
            zielName.Margin = new Padding(0, S(14), S(10), 0);
            zielReihe.Controls.Add(zielName);
            ziel = Wahl.Liste(new Wahl("starter", "Modelle im Starter"), new Wahl("unsloth", "Unsloth Studio (Browser)"));
            ziel.Width = S(240);
            ziel.Margin = new Padding(0, S(8), 0, 0);
            ziel.SelectedIndex = 0;
            ziel.SelectedIndexChanged += delegate { ZielGeaendert(); };
            zielReihe.Controls.Add(ziel);
            Fragezeichen fZiel = Frage("Testen mit");
            fZiel.Margin = new Padding(S(6), S(14), 0, 0);
            zielReihe.Controls.Add(fZiel);
            k.Inhalt.Controls.Add(zielReihe);
            k.Inhalt.Controls.Add(BaueUnslothFeld(breite));

            FlowLayoutPanel artReihe = Reihe();
            artReihe.WrapContents = false;
            Label artName = Design.Text("Art", 14, Design.Tinte, true);
            artName.Margin = new Padding(0, S(14), S(10), 0);
            artReihe.Controls.Add(artName);
            art = Wahl.Liste(new Wahl("einzeln", "Einzelaufgabe (Text unten)"), new Wahl("paket", "Aufgabenpaket mit Punkten"));
            art.Width = S(300);
            art.Margin = new Padding(0, S(8), 0, 0);
            art.SelectedIndex = 1;
            art.SelectedIndexChanged += delegate { ArtGeaendert(); };
            artReihe.Controls.Add(art);
            Fragezeichen fArt = Frage("Art des Benchmarks");
            fArt.Margin = new Padding(S(6), S(14), 0, 0);
            artReihe.Controls.Add(fArt);
            k.Inhalt.Controls.Add(artReihe);

            paketInfo = Design.Text("", 13, Design.Gedaempft, false);
            paketInfo.MaximumSize = new Size(breite, 0);
            paketInfo.Margin = new Padding(0, S(8), 0, S(2));
            k.Inhalt.Controls.Add(paketInfo);

            kategorien = new CheckedListBox();
            kategorien.CheckOnClick = true;
            kategorien.BorderStyle = BorderStyle.FixedSingle;
            kategorien.Font = Design.Schrift(14);
            kategorien.IntegralHeight = false;
            kategorien.Height = S(100);
            kategorien.Anchor = AnchorStyles.Left | AnchorStyles.Right;
            kategorien.Margin = new Padding(0, S(4), 0, S(4));
            new ToolTip().SetToolTip(kategorien, "Welche Aufgabenbereiche getestet werden");
            kategorien.ItemCheck += delegate(object o, ItemCheckEventArgs a)
            {
                if (kategorienFuellen) return;
                string name = KategorieName(kategorien.Items[a.Index].ToString());
                if (a.NewValue == CheckState.Checked) kategorienAus.Remove(name); else kategorienAus.Add(name);
                BeginInvoke(new MethodInvoker(delegate { if (!SerieLaeuft) ArtGeaendert(); }));
            };
            k.Inhalt.Controls.Add(kategorien);

            aufgabenListe = new CheckedListBox();
            aufgabenListe.CheckOnClick = true;
            aufgabenListe.BorderStyle = BorderStyle.FixedSingle;
            aufgabenListe.Font = Design.Schrift(13);
            aufgabenListe.IntegralHeight = false;
            aufgabenListe.Height = S(170);
            aufgabenListe.Anchor = AnchorStyles.Left | AnchorStyles.Right;
            aufgabenListe.Margin = new Padding(0, S(4), 0, S(4));
            aufgabenListe.ItemCheck += delegate(object o, ItemCheckEventArgs a)
            {
                if (kategorienFuellen || a.Index >= angezeigteAufgaben.Count) return;
                string name = angezeigteAufgaben[a.Index].Name;
                if (a.NewValue == CheckState.Checked) aufgabenAus.Remove(name); else aufgabenAus.Add(name);
                BeginInvoke(new MethodInvoker(delegate { if (!SerieLaeuft) ArtGeaendert(); }));
            };
            aufgabenListe.SelectedIndexChanged += delegate { ErklaerungZeigen(); };
            k.Inhalt.Controls.Add(aufgabenListe);

            aufgabeErklaerung = Design.Text("Aufgabe anklicken, um zu sehen, was sie testet.", 13, Design.Gedaempft, false);
            aufgabeErklaerung.MaximumSize = new Size(breite, 0);
            aufgabeErklaerung.Margin = new Padding(0, S(2), 0, S(6));
            k.Inhalt.Controls.Add(aufgabeErklaerung);

            paketBearbeiten = new Knopf("Aufgabenpaket bearbeiten", KnopfArt.Sekundaer);
            paketBearbeiten.Margin = new Padding(0, S(4), 0, S(4));
            paketBearbeiten.Click += delegate { PaketOeffnen(); };
            k.Inhalt.Controls.Add(paketBearbeiten);

            Feldname(k, "Aufgabe");
            aufgabe = new TextBox();
            aufgabe.Multiline = true;
            aufgabe.ScrollBars = ScrollBars.Vertical;
            aufgabe.Font = Design.Schrift(14);
            aufgabe.Height = S(96);
            aufgabe.Anchor = AnchorStyles.Left | AnchorStyles.Right;
            aufgabe.Margin = new Padding(0, S(6), 0, S(6));
            try { aufgabe.Text = File.Exists(AufgabenDatei) ? File.ReadAllText(AufgabenDatei, Encoding.UTF8) : StandardAufgabe; }
            catch { aufgabe.Text = StandardAufgabe; }
            k.Inhalt.Controls.Add(aufgabe);

            standard = new Knopf("Standardaufgabe einsetzen", KnopfArt.Sekundaer);
            standard.Margin = new Padding(0, 0, 0, S(4));
            standard.Click += delegate { aufgabe.Text = StandardAufgabe; };
            k.Inhalt.Controls.Add(standard);

            FlowLayoutPanel optionen = Reihe();
            optionen.WrapContents = false;
            maxTokens = Zahlenfeld(256, 65536, 16384, 1024);
            new ToolTip().SetToolTip(maxTokens, "Obergrenze für die Antwort, Denken mitgezählt");
            optionen.Controls.Add(Beschriftung("Antwort höchstens"));
            optionen.Controls.Add(maxTokens);
            optionen.Controls.Add(Beschriftung("Tokens"));
            optionen.Controls.Add(Frage("Antwort höchstens"));
            k.Inhalt.Controls.Add(optionen);

            FlowLayoutPanel zufall = Reihe();
            zufall.WrapContents = false;
            zufall.Controls.Add(Beschriftung("Temperatur"));
            temperatur = new NumericUpDown();
            temperatur.Minimum = -1; temperatur.Maximum = 2; temperatur.DecimalPlaces = 2; temperatur.Increment = 0.1m;
            temperatur.Value = 0.6m;
            temperatur.Width = S(70);
            temperatur.Font = Design.Schrift(14);
            temperatur.Margin = new Padding(0, S(12), S(4), 0);
            zufall.Controls.Add(temperatur);
            zufall.Controls.Add(Frage("Temperatur"));
            Label seedName = Beschriftung("Seed");
            seedName.Margin = new Padding(S(14), S(16), S(6), 0);
            zufall.Controls.Add(seedName);
            seed = Zahlenfeld(-1, 999999999, 42, 1);
            seed.Width = S(90);
            seed.Margin = new Padding(0, S(12), S(4), 0);
            zufall.Controls.Add(seed);
            zufall.Controls.Add(Frage("Seed"));
            k.Inhalt.Controls.Add(zufall);

            Feldname(k, "Modelle");
            modellAuswahl = new CheckedListBox();
            modellAuswahl.CheckOnClick = true;
            modellAuswahl.BorderStyle = BorderStyle.FixedSingle;
            modellAuswahl.Font = Design.Schrift(14);
            modellAuswahl.IntegralHeight = false;
            modellAuswahl.Height = S(112);
            modellAuswahl.Anchor = AnchorStyles.Left | AnchorStyles.Right;
            modellAuswahl.Margin = new Padding(0, S(6), 0, S(6));
            k.Inhalt.Controls.Add(modellAuswahl);

            FlowLayoutPanel wdh = Reihe();
            wdh.Controls.Add(Beschriftung("Durchläufe je Modell"));
            durchlaeufe = Zahlenfeld(1, 50, 1, 1);
            durchlaeufe.Width = S(70);
            wdh.Controls.Add(durchlaeufe);
            wdh.Controls.Add(Frage("Durchläufe je Modell"));
            k.Inhalt.Controls.Add(wdh);

            neuLaden = new Schalter("Server jedes Mal neu laden");
            neuLaden.Margin = new Padding(0, S(8), 0, S(4));
            new ToolTip().SetToolTip(neuLaden, "Startet den Server vor jedem Durchlauf neu, damit jeder Lauf bei null beginnt.");
            FlowLayoutPanel neuReihe = Reihe();
            neuReihe.WrapContents = false;
            neuReihe.Controls.Add(neuLaden);
            Fragezeichen fNeu = Frage("Server jedes Mal neu laden");
            fNeu.Margin = new Padding(S(6), S(12), 0, 0);
            neuReihe.Controls.Add(fNeu);
            k.Inhalt.Controls.Add(neuReihe);

            FlowLayoutPanel reihe = Reihe();
            reihe.Margin = new Padding(0, S(10), 0, 0);
            starten = new Knopf("Benchmark starten", KnopfArt.Primaer);
            starten.Margin = new Padding(0, S(4), S(8), S(4));
            starten.Click += delegate { SerieStarten(); };
            abbrechen = new Knopf("Abbrechen", KnopfArt.Sekundaer);
            abbrechen.Enabled = false;
            abbrechen.Click += delegate { SerieAbbrechen(); };
            reihe.Controls.Add(starten);
            reihe.Controls.Add(abbrechen);
            k.Inhalt.Controls.Add(reihe);

            fortschritt = Design.Text("Modelle anhaken und starten. Der Server wird bei Bedarf automatisch gestartet.", 14, Design.Tinte, true);
            fortschritt.MaximumSize = new Size(breite, 0);
            fortschritt.Margin = new Padding(0, S(10), 0, 0);
            k.Inhalt.Controls.Add(fortschritt);

            speicherJetzt = Design.Text("", 13, Design.Gedaempft, false);
            speicherJetzt.MaximumSize = new Size(breite, 0);
            speicherJetzt.Margin = new Padding(0, S(8), 0, 0);
            k.Inhalt.Controls.Add(speicherJetzt);

            rollen.Controls.Add(k);
            return rollen;
        }

        // Status, Schlüssel und Knöpfe für Unsloth Studio (nur sichtbar, wenn damit getestet wird)
        Control BaueUnslothFeld(int breite)
        {
            unslothFeld = Reihe();
            unslothFeld.FlowDirection = FlowDirection.TopDown;
            unslothFeld.WrapContents = false;
            unslothFeld.Visible = false;

            unslothStatus = Design.Text("Sucht Unsloth Studio …", 13, Design.Gedaempft, false);
            unslothStatus.MaximumSize = new Size(breite, 0);
            unslothStatus.Margin = new Padding(0, S(8), 0, S(4));
            unslothFeld.Controls.Add(unslothStatus);

            FlowLayoutPanel schluesselReihe = Reihe();
            schluesselReihe.WrapContents = false;
            schluesselReihe.Controls.Add(Beschriftung("API-Schlüssel"));
            unslothSchluessel = new TextBox();
            unslothSchluessel.Font = Design.Schrift(14);
            unslothSchluessel.Width = S(220);
            unslothSchluessel.Margin = new Padding(0, S(12), S(4), 0);
            unslothSchluessel.UseSystemPasswordChar = true;
            unslothSchluessel.Text = UnslothApi.SchluesselLesen();
            unslothSchluessel.TextChanged += delegate
            {
                try { UnslothApi.SchluesselSpeichern(unslothSchluessel.Text.Trim()); } catch { }
                UnslothPruefen(true);
            };
            schluesselReihe.Controls.Add(unslothSchluessel);
            schluesselReihe.Controls.Add(Frage("API-Schlüssel von Unsloth Studio"));
            unslothFeld.Controls.Add(schluesselReihe);

            unslothOeffnen = new Knopf("Unsloth Studio öffnen", KnopfArt.Sekundaer);
            unslothOeffnen.Margin = new Padding(0, S(8), 0, S(4));
            unslothOeffnen.Click += delegate
            {
                if (unslothPort > 0) { try { Plattform.Oeffnen(UnslothApi.Adresse(unslothPort)); } catch { } }
                else if (!UnslothStudio.Installiert)
                    Hinweisfenster.Show(this, "Unsloth Studio wurde auf diesem Rechner nicht gefunden.\n\nInstallieren geht im Reiter „Training“.",
                        "Unsloth Studio", MessageBoxButtons.OK, MessageBoxIcon.Information);
                else if (UnslothStarten != null) UnslothStarten();
            };
            unslothFeld.Controls.Add(unslothOeffnen);
            return unslothFeld;
        }

        void Feldname(Karte k, string text)
        {
            Label l = Design.Text(text, 14, Design.Tinte, true);
            l.Margin = new Padding(0, S(8), 0, 0);
            k.Inhalt.Controls.Add(l);
        }

        FlowLayoutPanel Reihe()
        {
            FlowLayoutPanel r = new FlowLayoutPanel();
            r.AutoSize = true;
            r.WrapContents = true;
            r.BackColor = Design.Flaeche;
            r.Margin = new Padding(0);
            r.Anchor = AnchorStyles.Left | AnchorStyles.Right;
            return r;
        }

        Fragezeichen Frage(string name)
        {
            Fragezeichen f = new Fragezeichen(name, Hilfetexte.Zu(name));
            f.Margin = new Padding(S(4), S(16), 0, 0);
            return f;
        }

        Label Beschriftung(string text)
        {
            Label l = Design.Text(text, 14, Design.Gedaempft, false);
            l.Margin = new Padding(0, S(16), S(6), 0);
            return l;
        }

        NumericUpDown Zahlenfeld(int min, int max, int wert, int schritt)
        {
            NumericUpDown n = new NumericUpDown();
            n.Minimum = min; n.Maximum = max; n.Value = wert; n.Increment = schritt;
            n.Width = S(100);
            n.Font = Design.Schrift(14);
            n.Margin = new Padding(0, S(12), S(6), 0);
            return n;
        }

        Control BaueAnsicht()
        {
            Karte k = new Karte();
            k.Dock = DockStyle.Fill;
            k.Margin = new Padding(0);
            k.Inhalt.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            k.Inhalt.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            k.Inhalt.RowStyles.Add(new RowStyle(SizeType.AutoSize));

            ansicht = new Reiterleiste(40, "Mitlesen", "Vergleichstabelle");
            ansicht.Margin = new Padding(0, 0, 0, S(8));
            k.Inhalt.Controls.Add(ansicht, 0, 0);

            Panel flaeche = new Panel();
            flaeche.Dock = DockStyle.Fill;
            flaeche.BackColor = Design.Flaeche;
            flaeche.Margin = new Padding(0);

            mitlesen = new RichTextBox();
            mitlesen.Dock = DockStyle.Fill;
            mitlesen.ReadOnly = true;
            Kopiermenue.Fuer(mitlesen);
            mitlesen.BorderStyle = BorderStyle.None;
            mitlesen.BackColor = Design.Flaeche;
            mitlesen.Font = Design.Festbreite(13);
            mitlesen.DetectUrls = false;
            mitlesen.HideSelection = false;

            tabelle = BaueTabelle();
            flaeche.Controls.Add(mitlesen);
            flaeche.Controls.Add(tabelle);
            k.Inhalt.Controls.Add(flaeche, 0, 1);

            FlowLayoutPanel knoepfe = new FlowLayoutPanel();
            knoepfe.AutoSize = true;
            knoepfe.BackColor = Design.Flaeche;
            knoepfe.Margin = new Padding(0, S(12), 0, 0);
            Knopf excel = new Knopf(Plattform.IstLinux ? "Tabelle öffnen" : "Tabelle in Excel öffnen", KnopfArt.Sekundaer);
            excel.Click += delegate { Oeffnen(CsvDatei); };
            Knopf ordnerKnopf = new Knopf("Ergebnisordner öffnen", KnopfArt.Sekundaer);
            ordnerKnopf.Click += delegate
            {
                Directory.CreateDirectory(ErgebnisOrdner);
                Plattform.OrdnerOeffnen(ErgebnisOrdner);
            };
            Knopf markierteLoeschen = new Knopf("Markierte löschen", KnopfArt.Sekundaer);
            markierteLoeschen.Click += delegate { Loeschen(false); };
            Knopf abgebrocheneLoeschen = new Knopf("Abgebrochene löschen", KnopfArt.Sekundaer);
            abgebrocheneLoeschen.Click += delegate { Loeschen(true); };
            knoepfe.Controls.Add(excel);
            knoepfe.Controls.Add(ordnerKnopf);
            knoepfe.Controls.Add(markierteLoeschen);
            knoepfe.Controls.Add(abgebrocheneLoeschen);
            k.Inhalt.Controls.Add(knoepfe, 0, 2);

            ansicht.Gewechselt += delegate(int i) { mitlesen.Visible = i == 0; tabelle.Visible = i == 1; };
            mitlesen.Visible = false;
            ansicht.Gewaehlt = 1;
            tabelle.Visible = true;
            return k;
        }

        DataGridView BaueTabelle()
        {
            DataGridView t = new DataGridView();
            t.Dock = DockStyle.Fill;
            t.BackgroundColor = Design.Flaeche;
            t.BorderStyle = BorderStyle.None;
            t.GridColor = Design.Linie;
            t.CellBorderStyle = DataGridViewCellBorderStyle.SingleHorizontal;
            t.RowHeadersVisible = false;
            t.AllowUserToAddRows = false;
            t.AllowUserToDeleteRows = false;
            t.AllowUserToResizeRows = false;
            t.ReadOnly = true;
            t.SelectionMode = DataGridViewSelectionMode.FullRowSelect;
            t.MultiSelect = true;
            t.KeyDown += delegate(object o, KeyEventArgs e) { if (e.KeyCode == Keys.Delete) { Loeschen(false); e.Handled = true; } };
            t.EnableHeadersVisualStyles = false;
            t.ColumnHeadersBorderStyle = DataGridViewHeaderBorderStyle.None;
            t.ColumnHeadersHeightSizeMode = DataGridViewColumnHeadersHeightSizeMode.DisableResizing;
            t.ColumnHeadersHeight = S(44);
            t.ColumnHeadersDefaultCellStyle.BackColor = Design.Hintergrund;
            t.ColumnHeadersDefaultCellStyle.ForeColor = Design.Gedaempft;
            t.ColumnHeadersDefaultCellStyle.SelectionBackColor = Design.Hintergrund;
            t.ColumnHeadersDefaultCellStyle.Font = Design.SchriftHalbfett(13);
            t.ColumnHeadersDefaultCellStyle.WrapMode = DataGridViewTriState.True;
            t.DefaultCellStyle.Font = Design.Schrift(14);
            t.DefaultCellStyle.ForeColor = Design.Tinte;
            t.DefaultCellStyle.BackColor = Design.Flaeche;
            t.DefaultCellStyle.SelectionBackColor = Design.AkzentHell;
            t.DefaultCellStyle.SelectionForeColor = Design.Tinte;
            t.DefaultCellStyle.Padding = new Padding(S(6), 0, S(6), 0);
            t.RowTemplate.Height = S(40);
            tabelle = t;

            Spalte("Datum", 130, false);
            Spalte("Modell", 220, false);
            Spalte("Durchlauf", 70, true);
            Spalte("Punkte", 110, true).DefaultCellStyle.Font = Design.SchriftHalbfett(14);
            Spalte("Auffällig", 75, true);
            Spalte("Hardware", 220, false).DefaultCellStyle.Font = Design.Schrift(13);
            Spalte("Einstellungen", 300, false).DefaultCellStyle.Font = Design.Schrift(13);
            Spalte("Aufgabe Tokens", 80, true);
            Spalte("Einlesen Tokens/s", 95, true);
            Spalte("Antwort Tokens", 85, true);
            Spalte("Schreiben Tokens/s", 95, true);
            Spalte("MTP-Treffer %", 80, true);
            Spalte("Dauer s", 75, true);
            Spalte("RAM Server GB", 80, true);
            Spalte("RAM System GB", 80, true);
            Spalte("VRAM GB", 70, true);
            LinkSpalte("Ergebnis");
            LinkSpalte("Code");
            t.CellContentClick += ZelleGeklickt;
            t.SortCompare += delegate(object o, DataGridViewSortCompareEventArgs a)
            {
                if (a.Column.Name != "Punkte") return;
                double x = Anteil(tabelle.Rows[a.RowIndex1]), y = Anteil(tabelle.Rows[a.RowIndex2]);
                a.SortResult = x.CompareTo(y);
                a.Handled = true;
            };
            return t;
        }

        DataGridViewTextBoxColumn Spalte(string name, int breite, bool zahl)
        {
            DataGridViewTextBoxColumn c = new DataGridViewTextBoxColumn();
            c.HeaderText = name;
            c.Name = name;
            c.Width = S(breite);
            c.SortMode = DataGridViewColumnSortMode.Automatic;
            if (zahl) c.DefaultCellStyle.Alignment = DataGridViewContentAlignment.MiddleRight;
            tabelle.Columns.Add(c);
            return c;
        }

        void LinkSpalte(string name)
        {
            DataGridViewLinkColumn c = new DataGridViewLinkColumn();
            c.HeaderText = name;
            c.Name = name;
            c.Width = S(80);
            tabelle.Columns.Add(c);   // erst hinzufügen, dann Farben setzen
            c.LinkColor = Design.AkzentText;
            c.ActiveLinkColor = Design.Navy;
            c.VisitedLinkColor = Design.AkzentText;
            c.TrackVisitedState = false;
            c.LinkBehavior = LinkBehavior.HoverUnderline;
        }

        // ================================================================ Modellauswahl

        List<ModellEintrag> starterModelle = new List<ModellEintrag>();
        string starterVorwahl = "";

        // vom Hauptfenster nach „Liste neu laden“ aufgerufen
        public void ModelleSetzen(List<ModellEintrag> modelle, string vorgewaehlt)
        {
            starterModelle = modelle;
            starterVorwahl = vorgewaehlt;
            if (!UnslothGewaehlt) ListeFuellen(modelle, vorgewaehlt);
        }

        void ListeFuellen(List<ModellEintrag> modelle, string vorgewaehlt)
        {
            HashSet<string> angehakt = new HashSet<string>();
            foreach (object o in modellAuswahl.CheckedItems) angehakt.Add(o.ToString());
            alleModelle = modelle;
            modellAuswahl.Items.Clear();
            foreach (ModellEintrag m in modelle)
            {
                bool an = angehakt.Count > 0 ? angehakt.Contains(m.Name) : m.Name == vorgewaehlt;
                modellAuswahl.Items.Add(m.Name, an);
            }
        }

        // Ist nichts angehakt, wird das gewählte Modell vorgeschlagen
        public void Vorschlagen(string name)
        {
            starterVorwahl = name;
            if (UnslothGewaehlt || modellAuswahl.CheckedItems.Count > 0 || SerieLaeuft) return;
            int i = modellAuswahl.Items.IndexOf(name);
            if (i >= 0) modellAuswahl.SetItemChecked(i, true);
        }

        // ================================================================ Unsloth Studio

        void ZielGeaendert()
        {
            bool u = UnslothGewaehlt;
            unslothFeld.Visible = u;
            HoeheAnpassen();
            neuLaden.Enabled = !u && !SerieLaeuft;
            modellAuswahl.Items.Clear();      // Häkchen der anderen Liste nicht übernehmen
            if (u) { UnslothListe(); UnslothPruefen(true); }
            else ListeFuellen(starterModelle, starterVorwahl);
            if (SerieLaeuft) return;
            fortschritt.ForeColor = Design.Tinte;
            fortschritt.Text = u ? "Modell in Unsloth Studio laden, hier anhaken und starten."
                                 : "Modelle anhaken und starten. Der Server wird bei Bedarf automatisch gestartet.";
        }

        // Mono lässt die Karte sonst in der alten Höhe und schneidet unten den Startknopf ab
        void HoeheAnpassen()
        {
            steuerung.Inhalt.PerformLayout();
            steuerung.Height = steuerung.GetPreferredSize(new Size(steuerung.Width, 0)).Height;
            if (steuerung.Parent != null) steuerung.Parent.PerformLayout();
        }

        // Alle 4 Sekunden im Hintergrund nachsehen, was in Unsloth Studio geladen ist
        void UnslothPruefen(bool sofort)
        {
            if (!UnslothGewaehlt || SerieLaeuft || unslothPrueft || !Visible || !IsHandleCreated) { if (sofort) unslothGeprueft = DateTime.MinValue; return; }
            if (!sofort && (DateTime.Now - unslothGeprueft).TotalSeconds < 4) return;
            unslothPrueft = true;
            unslothGeprueft = DateTime.Now;
            int bekannt = unslothPort;
            string schluessel = unslothSchluessel.Text.Trim();
            System.Threading.Thread t = new System.Threading.Thread(delegate()
            {
                UnslothStand s = UnslothApi.Lesen(bekannt, schluessel);
                bool installiert = s.Port > 0 || UnslothStudio.Installiert;
                try { BeginInvoke(new MethodInvoker(delegate { unslothPrueft = false; UnslothAnzeigen(s, installiert); })); }
                catch { unslothPrueft = false; }
            });
            t.IsBackground = true;
            t.Start();
        }

        void UnslothAnzeigen(UnslothStand s, bool installiert)
        {
            if (SerieLaeuft || !UnslothGewaehlt) return;
            unslothPort = s.Port;
            unslothModelle = s.Modelle;
            Color farbe = Design.Warnung;
            string text;
            if (s.Port == 0)
                text = installiert ? "Unsloth Studio läuft nicht. Mit dem Knopf starten, dann im Browser ein Modell laden."
                                   : "Unsloth Studio wurde nicht gefunden. Installieren geht im Reiter „Training“.";
            else if (s.SchluesselFehlt)
                text = unslothSchluessel.Text.Trim().Length == 0
                    ? "Unsloth Studio läuft, braucht aber einen API-Schlüssel: im Browser unter Settings > API anlegen und hier einfügen."
                    : "Unsloth Studio lehnt diesen API-Schlüssel ab. Bitte im Browser unter Settings > API prüfen.";
            else if (s.Fehler != null) text = "Unsloth Studio antwortet nicht richtig: " + s.Fehler;
            else if (s.Modelle.Count == 0) text = "Unsloth Studio läuft, aber es ist kein Modell geladen. Bitte im Browser eines laden.";
            else { text = "Verbunden mit " + UnslothApi.Adresse(s.Port) + ". Getestet wird, was dort geladen ist."; farbe = Design.Ok; }
            unslothStatus.ForeColor = farbe;
            if (unslothStatus.Text != text) { unslothStatus.Text = text; HoeheAnpassen(); }
            UnslothListe();
        }

        void UnslothListe()
        {
            List<ModellEintrag> l = new List<ModellEintrag>();
            foreach (UnslothModell u in unslothModelle)
            {
                ModellEintrag m = new ModellEintrag();
                m.Name = u.Name;
                m.Pfad = "unsloth:" + u.Id;
                l.Add(m);
            }
            bool gleich = l.Count == modellAuswahl.Items.Count;
            for (int i = 0; gleich && i < l.Count; i++) gleich = l[i].Name == modellAuswahl.Items[i].ToString();
            if (gleich) alleModelle = l;      // Häkchen und Bildlauf in Ruhe lassen
            else ListeFuellen(l, l.Count > 0 ? l[0].Name : "");
        }

        // ================================================================ Tabelle

        void TabelleLaden()
        {
            tabelle.Rows.Clear();
            List<string[]> zeilen;
            try { zeilen = ErgebnisTabelle.Lesen(CsvDatei); }
            catch { return; }
            for (int i = zeilen.Count - 1; i >= 0; i--) ZeileHinzufuegen(zeilen[i], i);
        }

        static readonly string[] MessSpalten =
        {
            "Einstellungen", "Aufgabe Tokens", "Einlesen Tokens/s", "Antwort Tokens", "Schreiben Tokens/s",
            "MTP-Treffer %", "Dauer s", "RAM Server GB", "RAM System GB", "VRAM GB"
        };

        void ZeileHinzufuegen(string[] f, int nummer)
        {
            // CSV: 0 Datum, 1 Modell, 2 Einstellungen, 3–11 Messwerte, 12 Ergebnis, 13 Code, 14 Aufgabe, 15 Durchlauf,
            //      16 Punkte, 17 Punkte max, 18 Details, 19 Auffällig,
            //      20 CPU, 21 RAM GB, 22 GPU, 23 VRAM GB gesamt, 24 Betriebssystem
            int nr = tabelle.Rows.Add();
            DataGridViewRow r = tabelle.Rows[nr];
            r.Cells["Datum"].Value = Feld(f, 0);
            r.Cells["Modell"].Value = Feld(f, 1);
            r.Cells["Durchlauf"].Value = Feld(f, 15);
            for (int i = 0; i < MessSpalten.Length; i++) r.Cells[MessSpalten[i]].Value = Feld(f, 2 + i);

            double punkte = DeZahl(Feld(f, 16)), max = DeZahl(Feld(f, 17));
            DataGridViewCell pz = r.Cells["Punkte"];
            if (punkte >= 0 && max > 0)
            {
                pz.Value = punkte.ToString("0.#") + " / " + max.ToString("0.#") + "  (" + (100 * punkte / max).ToString("0") + " %)";
                pz.Tag = punkte / max;
                double anteil = punkte / max;
                pz.Style.ForeColor = anteil >= 0.8 ? Design.Ok : anteil >= 0.5 ? Design.Warnung : Design.Schlecht;
            }
            else { pz.Value = ""; pz.Tag = -1.0; }
            string det = Feld(f, 18);
            if (det.Length > 0)
            {
                StringBuilder tt = new StringBuilder();
                foreach (string d in det.Split('|'))
                {
                    if (d.Length < 2) continue;
                    tt.AppendLine((d[0] == '+' ? "✓ " : d[0] == '-' ? "✗ " : d[0] == '!' ? "   ⚠ " : "– ") + d.Substring(1) + (d[0] == '~' ? " (übersprungen)" : ""));
                }
                pz.ToolTipText = tt.ToString().TrimEnd();
            }
            // Hardware: Grafikkarte kurz in der Zelle, alles im Tooltip
            string gpuText = Feld(f, 22);
            DataGridViewCell hw = r.Cells["Hardware"];
            hw.Value = gpuText.Length > 0 ? gpuText.Split(new string[] { " + " }, StringSplitOptions.None)[0] : "";
            if (gpuText.Length > 0 || Feld(f, 20).Length > 0)
                hw.ToolTipText = "CPU: " + Feld(f, 20) + "\nRAM: " + Feld(f, 21) + " GB\nGPU: " + gpuText
                    + "\nVRAM gesamt: " + Feld(f, 23) + " GB\nSystem: " + Feld(f, 24);

            string auff = Feld(f, 19);
            DataGridViewCell az = r.Cells["Auffällig"];
            az.Value = auff;
            if (auff.Length > 0 && auff != "0")
            {
                az.Style.ForeColor = Design.Schlecht;
                StringBuilder at = new StringBuilder();
                foreach (string d in det.Split('|')) if (d.StartsWith("!")) at.AppendLine("⚠ " + d.Substring(1));
                az.ToolTipText = at.ToString().TrimEnd();
            }

            r.Cells["Ergebnis"].Value = Feld(f, 12).Length > 0 ? "öffnen" : "";
            r.Cells["Code"].Value = Feld(f, 13).Length > 0 ? "öffnen" : "";
            r.Cells["Ergebnis"].Tag = Feld(f, 12);
            r.Cells["Code"].Tag = Feld(f, 13);
            r.Cells["Datum"].ToolTipText = Feld(f, 14);
            r.Cells["Modell"].Tag = nummer;   // Zeilennummer in der CSV
            r.Cells["Einstellungen"].ToolTipText = Feld(f, 2);
            r.Tag = ErgebnisTabelle.IstAbgebrochen(f);
            if ((bool)r.Tag) r.DefaultCellStyle.ForeColor = Design.Gedaempft;   // abgebrochen: grau
        }

        static double DeZahl(string s)
        {
            double d;
            if (double.TryParse(s.Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out d)) return d;
            return -1;
        }

        static double Anteil(DataGridViewRow r)
        {
            object t = r.Cells["Punkte"].Tag;
            return t is double ? (double)t : -1;
        }

        static string Feld(string[] f, int i) { return i < f.Length ? f[i] : ""; }

        // Zeilen aus der Tabelle und ihre Dateien (.md, Code) löschen
        void Loeschen(bool nurAbgebrochene)
        {
            if (SerieLaeuft)
            {
                Hinweisfenster.Show(this, "Während ein Benchmark läuft, kann nichts gelöscht werden.",
                    "Benchmark", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }
            List<DataGridViewRow> zeilen = new List<DataGridViewRow>();
            foreach (DataGridViewRow r in tabelle.Rows)
                if (nurAbgebrochene ? (r.Tag is bool && (bool)r.Tag) : r.Selected) zeilen.Add(r);
            if (zeilen.Count == 0)
            {
                Hinweisfenster.Show(this, nurAbgebrochene ? "Es gibt keine abgebrochenen Läufe." : "Bitte zuerst Zeilen in der Tabelle markieren.",
                    "Benchmark", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }
            DialogResult a = Hinweisfenster.Show(this, zeilen.Count + (zeilen.Count == 1 ? " Lauf" : " Läufe")
                + " mit Antwort- und Code-Datei löschen?\n\nDas lässt sich nicht rückgängig machen.",
                "Benchmark", MessageBoxButtons.YesNo, MessageBoxIcon.Warning);
            if (a != DialogResult.Yes) return;

            HashSet<int> nummern = new HashSet<int>();
            foreach (DataGridViewRow r in zeilen)
            {
                if (r.Cells["Modell"].Tag is int) nummern.Add((int)r.Cells["Modell"].Tag);
                foreach (string spalte in new string[] { "Ergebnis", "Code" })
                {
                    string datei = r.Cells[spalte].Tag as string;
                    if (string.IsNullOrEmpty(datei)) continue;
                    try { File.Delete(Path.Combine(ErgebnisOrdner, datei)); } catch { }
                }
            }
            try { ErgebnisTabelle.Entfernen(CsvDatei, nummern); }
            catch (Exception ex)
            {
                Hinweisfenster.Show(this, "Die Tabelle konnte nicht geändert werden (ist sie in einem anderen Programm geöffnet?):\n" + ex.Message,
                    "Benchmark", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
            TabelleLaden();
        }

        void ZelleGeklickt(object sender, DataGridViewCellEventArgs e)
        {
            if (e.RowIndex < 0 || e.ColumnIndex < 0 || !(tabelle.Columns[e.ColumnIndex] is DataGridViewLinkColumn)) return;
            string datei = tabelle.Rows[e.RowIndex].Cells[e.ColumnIndex].Tag as string;
            if (string.IsNullOrEmpty(datei)) return;
            string pfad = Path.Combine(ErgebnisOrdner, datei);
            if (!File.Exists(pfad)) { Hinweisfenster.Show(this, "Datei nicht gefunden:\n" + pfad, "Benchmark"); return; }
            try
            {
                string endung = Path.GetExtension(pfad).ToLowerInvariant();
                if (endung == ".html" || endung == ".svg") Plattform.Oeffnen(pfad);   // Bildergalerie im Browser
                else Plattform.TextOeffnen(pfad);
            }
            catch (Exception ex) { Hinweisfenster.Show(this, ex.Message, "Benchmark"); }
        }

        void Oeffnen(string pfad)
        {
            if (!File.Exists(pfad)) { Hinweisfenster.Show(this, "Noch keine Ergebnisse vorhanden.", "Benchmark"); return; }
            try { Plattform.Oeffnen(pfad); }
            catch (Exception ex) { Hinweisfenster.Show(this, ex.Message, "Benchmark"); }
        }

        // ================================================================ Mitlesen

        void MitleseKopf(string text)
        {
            Anhaengen("\n" + text + "\n", Design.AkzentText, Design.SchriftHalbfett(14));
        }

        // Erst anhängen, dann genau diesen Abschnitt einfärben. Nur die Farbe an der Einfügemarke
        // zu setzen reicht nicht immer: bei Zeichen wie ✓ wechselt das Textfeld die Schrift und
        // fiel dabei auf Schwarz zurück (im dunklen Modus unlesbar).
        void Anhaengen(string text, Color farbe, Font schrift)
        {
            int start = mitlesen.TextLength;
            mitlesen.Select(start, 0);
            mitlesen.AppendText(text);
            mitlesen.Select(start, mitlesen.TextLength - start);
            mitlesen.SelectionFont = schrift ?? mitlesen.Font;
            mitlesen.SelectionColor = farbe;
            mitlesen.Select(mitlesen.TextLength, 0);
        }

        // Nebentext (Denken, Hinweise): im dunklen Modus heller als „Gedämpft“, sonst wie bisher
        static Color Leise { get { return Design.Dunkel ? Design.Tinte2 : Design.Gedaempft; } }

        int letzteArt;

        void MitleseTextUebernehmen()
        {
            if (mitleseText.IsEmpty) return;
            // Ruhig mitscrollen: während des Anhängens nicht zeichnen, danach genau ans Ende
            // (letzte Zeile ganz sichtbar). Hat man hochgescrollt, bleibt die Ansicht stehen.
            bool unten = AmEnde();
            Point pos = BildlaufLesen();
            Neuzeichnen(false);
            KeyValuePair<int, string> stueck;
            StringBuilder block = new StringBuilder();
            int art = letzteArt;
            int n = 0;
            while (n++ < 5000 && mitleseText.TryDequeue(out stueck))
            {
                if (stueck.Key == 3)
                {
                    if (block.Length > 0) { Anhaengen(block.ToString(), art == 1 ? Leise : Design.Tinte, null); block.Length = 0; }
                    bool urteil = stueck.Value.StartsWith("✓") || stueck.Value.StartsWith("✗") || stueck.Value.StartsWith("⚠");
                    Anhaengen("\n" + stueck.Value + "\n", urteil ? (stueck.Value.StartsWith("✓") ? Design.Ok : stueck.Value.StartsWith("⚠") ? Design.Warnung : Design.Schlecht) : Design.AkzentText,
                        Design.SchriftHalbfett(urteil ? 13 : 14));
                    art = 0;
                    continue;
                }
                if (stueck.Key != art)
                {
                    if (block.Length > 0) { Anhaengen(block.ToString(), art == 1 ? Leise : Design.Tinte, null); block.Length = 0; }
                    art = stueck.Key;
                    MitleseKopf(art == 1 ? "Denken" : "Antwort");
                }
                block.Append(stueck.Value);
            }
            if (block.Length > 0) Anhaengen(block.ToString(), art == 1 ? Leise : Design.Tinte, null);
            letzteArt = art;
            if (mitlesen.TextLength > 2000000) { mitlesen.Select(0, mitlesen.TextLength / 2); mitlesen.SelectedText = ""; unten = true; }
            BildlaufAbschliessen(unten, pos);
        }

        void MitleseHinweis(string text)
        {
            bool unten = AmEnde();
            Point pos = BildlaufLesen();
            Neuzeichnen(false);
            Anhaengen("\n" + text + "\n", Leise, Design.SchriftHalbfett(13));
            BildlaufAbschliessen(unten, pos);
        }

        // ---------------------------------------------------------------- Bildlauf (Windows: ohne Springen)

        [System.Runtime.InteropServices.DllImport("user32.dll")]
        static extern IntPtr SendMessage(IntPtr h, int msg, IntPtr w, IntPtr l);
        [System.Runtime.InteropServices.DllImport("user32.dll")]
        static extern IntPtr SendMessage(IntPtr h, int msg, IntPtr w, ref Point l);
        [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)]
        struct ScrollInfo { public uint cbSize, fMask; public int nMin, nMax; public uint nPage; public int nPos, nTrackPos; }
        [System.Runtime.InteropServices.DllImport("user32.dll")]
        static extern bool GetScrollInfo(IntPtr h, int bar, ref ScrollInfo si);
        const int WM_SETREDRAW = 0x000B, WM_VSCROLL = 0x0115, SB_BOTTOM = 7, EM_GETSCROLLPOS = 0x0400 + 221, EM_SETSCROLLPOS = 0x0400 + 222;

        bool Fensterbildlauf { get { return !Plattform.IstLinux && mitlesen.IsHandleCreated; } }

        void Neuzeichnen(bool an)
        {
            if (!Fensterbildlauf) return;
            try { SendMessage(mitlesen.Handle, WM_SETREDRAW, (IntPtr)(an ? 1 : 0), IntPtr.Zero); } catch { }
            if (an) mitlesen.Invalidate();
        }

        Point BildlaufLesen()
        {
            Point p = Point.Empty;
            if (Fensterbildlauf) try { SendMessage(mitlesen.Handle, EM_GETSCROLLPOS, IntPtr.Zero, ref p); } catch { }
            return p;
        }

        // Ist das Ende sichtbar (mit etwas Spielraum)? Nur dann läuft die Anzeige mit.
        bool AmEnde()
        {
            if (!Fensterbildlauf) return true;
            try
            {
                ScrollInfo si = new ScrollInfo();
                si.cbSize = (uint)System.Runtime.InteropServices.Marshal.SizeOf(typeof(ScrollInfo));
                si.fMask = 0x17;   // SIF_ALL
                if (!GetScrollInfo(mitlesen.Handle, 1, ref si)) return true;
                if (si.nMax <= (int)si.nPage) return true;
                return si.nPos + (int)si.nPage >= si.nMax - S(80);
            }
            catch { return true; }
        }

        void NachUnten()
        {
            // SB_BOTTOM legt das Textende bündig an den unteren Rand; ScrollToCaret ließ
            // die letzte Zeile halb abgeschnitten und sprang bei jedem Stück.
            if (Fensterbildlauf)
                try { SendMessage(mitlesen.Handle, WM_VSCROLL, (IntPtr)SB_BOTTOM, IntPtr.Zero); return; } catch { }
            mitlesen.SelectionStart = mitlesen.TextLength;
            mitlesen.ScrollToCaret();
        }

        void BildlaufAbschliessen(bool unten, Point pos)
        {
            if (unten) NachUnten();
            else if (Fensterbildlauf) try { SendMessage(mitlesen.Handle, EM_SETSCROLLPOS, IntPtr.Zero, ref pos); } catch { }
            Neuzeichnen(true);
            if (unten) NachUnten();
        }

        // ================================================================ Serie

        void SerieStarten()
        {
            if (SerieLaeuft) return;
            plan.Clear();
            foreach (object o in modellAuswahl.CheckedItems)
                foreach (ModellEintrag m in alleModelle)
                    if (m.Name == o.ToString()) plan.Add(m);
            if (plan.Count == 0)
            {
                Hinweisfenster.Show(this, UnslothGewaehlt ? "Bitte ein Modell anhaken.\n\n" + unslothStatus.Text : "Bitte mindestens ein Modell anhaken.",
                    "Benchmark", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }
            bool serverAnhalten = false;
            if (UnslothGewaehlt && ServerLaeuft())
            {
                DialogResult w = Hinweisfenster.Show(this, "Der Modell-Server des Starters läuft noch. Er belegt Grafikspeicher und verfälscht die Messung.\n\n"
                    + "„Ja“: Server vorher anhalten (empfohlen).\n„Nein“: Server weiterlaufen lassen.",
                    "Benchmark", MessageBoxButtons.YesNoCancel, MessageBoxIcon.Question);
                if (w == DialogResult.Cancel) return;
                serverAnhalten = w == DialogResult.Yes;
            }
            // Läuft schon eines der Modelle, damit beginnen (spart einmal Laden)
            string laeuft = LaufendesModell();
            int vorn = plan.FindIndex(delegate(ModellEintrag m) { return m.Name == laeuft; });
            if (vorn > 0) { ModellEintrag m = plan[vorn]; plan.RemoveAt(vorn); plan.Insert(0, m); }

            serieAufgabe = aufgabe.Text.Trim();
            if (serieAufgabe.Length == 0) { aufgabe.Text = StandardAufgabe; serieAufgabe = StandardAufgabe; }
            try { Directory.CreateDirectory(ordner); File.WriteAllText(AufgabenDatei, serieAufgabe, new UTF8Encoding(false)); } catch { }
            seriePaket = null;
            if (PaketGewaehlt)
            {
                string paketFehler;
                List<PruefAufgabe> alle = Aufgabenpaket.Laden(PaketDatei, out paketFehler);
                seriePaket = Gefiltert(alle);
                PaketInfoZeigen(alle, paketFehler);
                if (alle.Count == 0)
                {
                    Hinweisfenster.Show(this, "Im Aufgabenpaket ist keine gültige Aufgabe.\n\n" + (paketFehler ?? "") + "\n\nDatei: " + PaketDatei,
                        "Benchmark", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    return;
                }
                if (seriePaket.Count == 0)
                {
                    Hinweisfenster.Show(this, "Bitte mindestens eine Kategorie anhaken.", "Benchmark", MessageBoxButtons.OK, MessageBoxIcon.Information);
                    return;
                }
            }
            serieTemperatur = (double)temperatur.Value;
            serieSeed = (int)seed.Value;
            EinstellungenSpeichern();
            serieMaxTokens = (int)maxTokens.Value;
            anzahlDurchlaeufe = (int)durchlaeufe.Value;
            nachJedemNeuLaden = neuLaden.Checked;
            serieUnsloth = UnslothGewaehlt;
            modellNr = 0; durchlauf = 0; fertigeLaeufe = 0;
            serverFrisch = false;
            serieAbgebrochen = false;

            starten.Enabled = false;
            abbrechen.Enabled = true;
            modellAuswahl.Enabled = durchlaeufe.Enabled = neuLaden.Enabled = false;
            SteuerungSperren(true);
            mitlesen.Clear();
            letzteArt = 0;
            ansicht.Gewaehlt = 0;
            if (seriePaket == null)
            {
                MitleseKopf("Aufgabe");
                Anhaengen(serieAufgabe + "\n", Design.Tinte, null);
            }
            else
            {
                MitleseKopf("Aufgabenpaket");
                Anhaengen(seriePaket.Count + " Aufgaben, " + Aufgabenpaket.PunkteGesamt(seriePaket, true).ToString("0.#") + " Punkte möglich\n",
                    Design.Tinte, null);
            }
            MitleseHinweis("Temperatur " + (serieTemperatur < 0 ? "Server-Vorgabe" : serieTemperatur.ToString("0.0#"))
                + " · Seed " + (serieSeed < 0 ? "zufällig" : serieSeed.ToString()));
            MitleseHinweis("Serie: " + plan.Count + " Modell(e) × " + anzahlDurchlaeufe + " Durchlauf/Durchläufe");
            if (serverAnhalten)
            {
                FortschrittZeigen("Beendet den Server des Starters …");
                ServerStoppen();
                Wechseln(Phase.WartetStopp);
                return;
            }
            NaechsterSchritt();
        }

        void SerieAbbrechen()
        {
            serieAbgebrochen = true;
            abbrechen.Enabled = false;
            if (phase == Phase.Misst) lauf.Abbrechen();
            else SerieEnde("Serie abgebrochen.");
        }

        string Position()
        {
            return "Modell " + (modellNr + 1) + "/" + plan.Count + " · Durchlauf " + (durchlauf + 1) + "/" + anzahlDurchlaeufe;
        }

        void NaechsterSchritt()
        {
            if (serieAbgebrochen) { SerieEnde("Serie abgebrochen."); return; }
            if (modellNr >= plan.Count) { SerieEnde(fertigeLaeufe > 0 ? "Serie fertig: " + fertigeLaeufe + " Läufe." : "Kein Lauf geschafft. Der Grund steht unter „Mitlesen“."); return; }
            if (serieUnsloth) { Messen(); return; }      // geladen wird im Browser
            ModellEintrag m = plan[modellNr];

            bool richtigesModell = Status() == ServerStatus.Bereit && LaufendesModell() == m.Name;
            bool neuNoetig = !richtigesModell || (nachJedemNeuLaden && !serverFrisch);
            if (!neuNoetig) { Messen(); return; }

            if (ServerLaeuft())
            {
                FortschrittZeigen(Position() + " · beendet den laufenden Server …");
                ServerStoppen();
                Wechseln(Phase.WartetStopp);
            }
            else ModellLaden();
        }

        void ModellLaden()
        {
            ModellEintrag m = plan[modellNr];
            string fehler;
            MitleseHinweis("Lädt " + m.Name + " …");
            if (!ModellStarten(m, out fehler))
            {
                MitleseHinweis("Übersprungen: " + m.Name + " – " + fehler);
                ModellUeberspringen();
                return;
            }
            serverFrisch = true;
            Wechseln(Phase.WartetLaden);
        }

        void ModellUeberspringen()
        {
            modellNr++;
            durchlauf = 0;
            NaechsterSchritt();
        }

        void Messen()
        {
            ModellEintrag m = plan[modellNr];
            Wechseln(Phase.Misst);
            serverFrisch = false;
            MitleseHinweis("── " + m.Name + " · Durchlauf " + (durchlauf + 1) + "/" + anzahlDurchlaeufe + " ──");
            letzteArt = 0;
            BenchmarkAuftrag a = new BenchmarkAuftrag();
            a.Port = Port();
            a.Aufgabe = serieAufgabe;
            a.Paket = seriePaket;
            a.PaketName = Path.GetFileName(PaketDatei);
            a.MaxTokens = serieMaxTokens;
            a.Temperatur = serieTemperatur;
            a.Seed = serieSeed;
            a.Modell = m.Name;
            UnslothModell u = null;
            if (serieUnsloth)
            {
                string id = m.Pfad.Substring("unsloth:".Length);
                u = unslothModelle.Find(delegate(UnslothModell x) { return x.Id == id; });
                a.Port = unslothPort;
                a.UnslothModell = id;
                a.UnslothQuant = u != null ? u.Quant : "";
                a.UnslothSchluessel = unslothSchluessel.Text.Trim();
                a.Modell = m.Name + " (Unsloth)";
            }
            a.Kurz = (serieUnsloth ? "Unsloth Studio" + (u != null && u.Kontext > 0 ? " · Kontext " + u.Kontext : "") : Kurzfassung()) + " · temp " + (serieTemperatur < 0 ? "Server" : serieTemperatur.ToString("0.0#"))
                + " · seed " + (serieSeed < 0 ? "zufällig" : serieSeed.ToString());
            a.Kommandozeile = serieUnsloth ? "Unsloth Studio, " + UnslothApi.Adresse(unslothPort) + "/v1/chat/completions, Modell " + a.UnslothModell : Kommandozeile();
            a.Ordner = ordner;
            a.Durchlauf = (durchlauf + 1) + "/" + anzahlDurchlaeufe;
            lauf.Starten(a, speicher);
        }

        void Wechseln(Phase p) { phase = p; phaseSeit = DateTime.Now; }

        // alle 200 ms: auf Server warten
        void SerieWeiter()
        {
            if (phase == Phase.WartetStopp)
            {
                if (ServerLaeuft()) return;
                if (serieUnsloth) NaechsterSchritt(); else ModellLaden();
            }
            else if (phase == Phase.WartetLaden)
            {
                ServerStatus s = Status();
                int sek = (int)(DateTime.Now - phaseSeit).TotalSeconds;
                if (s == ServerStatus.Bereit) Messen();
                else if (s == ServerStatus.Fehler || s == ServerStatus.Aus)
                {
                    MitleseHinweis("Übersprungen: " + plan[modellNr].Name + " – Server konnte nicht starten, siehe Reiter Log.");
                    ModellUeberspringen();
                }
                else FortschrittZeigen(Position() + " · lädt " + plan[modellNr].Name + " … " + sek + " s");
            }
        }

        void LaufFertig(BenchmarkErgebnis e, string fehler)
        {
            MitleseTextUebernehmen();
            if (e != null)
            {
                fertigeLaeufe++;
                TabelleLaden();
                MitleseHinweis((e.Abgebrochen ? "Abgebrochen nach " : "Fertig in ") + e.DauerSek.ToString("0") + " s · "
                    + (e.AntwortTokens < 0 ? "?" : e.AntwortTokens.ToString()) + " Tokens · "
                    + (e.SchreibenTps < 0 ? "?" : e.SchreibenTps.ToString("0.0")) + " Tokens/s"
                    + (e.PunkteMax > 0 ? " · " + e.Punkte.ToString("0.#") + " von " + e.PunkteMax.ToString("0.#") + " Punkten" : ""));
            }
            else MitleseHinweis("Fehler: " + fehler);

            if (phase == Phase.Ruhe) return;
            if (serieAbgebrochen) { SerieEnde("Serie abgebrochen."); return; }
            if (e == null)
            {
                // Server weg oder Verbindung gestört: nächstes Modell
                ModellUeberspringen();
                return;
            }
            durchlauf++;
            if (durchlauf >= anzahlDurchlaeufe) { modellNr++; durchlauf = 0; }
            NaechsterSchritt();
        }

        void SerieEnde(string text)
        {
            Wechseln(Phase.Ruhe);
            starten.Enabled = true;
            abbrechen.Enabled = false;
            modellAuswahl.Enabled = durchlaeufe.Enabled = true;
            neuLaden.Enabled = !UnslothGewaehlt;
            SteuerungSperren(false);
            MitleseHinweis(text);
            fortschritt.ForeColor = serieAbgebrochen || fertigeLaeufe == 0 ? Design.Schlecht : Design.Ok;
            fortschritt.Text = text;
        }

        // ================================================================ Art, Paket, Einstellungen

        void SteuerungSperren(bool gesperrt)
        {
            ziel.Enabled = unslothSchluessel.Enabled = art.Enabled = temperatur.Enabled = seed.Enabled = maxTokens.Enabled = !gesperrt;
            ArtGeaendert();
            if (gesperrt) { aufgabe.Enabled = standard.Enabled = kategorien.Enabled = aufgabenListe.Enabled = false; }
        }

        void ArtGeaendert()
        {
            bool paket = PaketGewaehlt;
            aufgabe.Enabled = standard.Enabled = !paket && !SerieLaeuft;
            paketBearbeiten.Visible = paketInfo.Visible = kategorien.Visible = aufgabenListe.Visible = aufgabeErklaerung.Visible = paket;
            kategorien.Enabled = aufgabenListe.Enabled = !SerieLaeuft;
            if (paket && !SerieLaeuft)
            {
                string fehler;
                List<PruefAufgabe> p = Aufgabenpaket.Laden(PaketDatei, out fehler);
                PaketInfoZeigen(p, fehler);
            }
        }

        static string KategorieName(string eintrag)
        {
            int k = eintrag.LastIndexOf(" (");
            return k > 0 ? eintrag.Substring(0, k) : eintrag;
        }

        List<PruefAufgabe> Gefiltert(List<PruefAufgabe> alle)
        {
            List<PruefAufgabe> l = new List<PruefAufgabe>();
            foreach (PruefAufgabe a in alle)
                if (!kategorienAus.Contains(a.Kategorie) && !aufgabenAus.Contains(a.Name)) l.Add(a);
            return l;
        }

        void KategorienFuellen(List<PruefAufgabe> alle)
        {
            kategorienFuellen = true;
            kategorien.BeginUpdate();
            kategorien.Items.Clear();
            foreach (KeyValuePair<string, int> kv in Aufgabenpaket.Kategorien(alle))
                kategorien.Items.Add(kv.Key + " (" + kv.Value + (kv.Value == 1 ? " Aufgabe)" : " Aufgaben)"), !kategorienAus.Contains(kv.Key));
            kategorien.EndUpdate();

            // Aufgaben der angehakten Kategorien einzeln
            int gewaehlt = aufgabenListe.SelectedIndex;
            angezeigteAufgaben.Clear();
            aufgabenListe.BeginUpdate();
            aufgabenListe.Items.Clear();
            foreach (PruefAufgabe a in alle)
            {
                if (kategorienAus.Contains(a.Kategorie)) continue;
                angezeigteAufgaben.Add(a);
                aufgabenListe.Items.Add(a.Kategorie + " · " + a.Name + "  (" + a.Punkte.ToString("0.#") + " P.)", !aufgabenAus.Contains(a.Name));
            }
            aufgabenListe.EndUpdate();
            if (gewaehlt >= 0 && gewaehlt < aufgabenListe.Items.Count) aufgabenListe.SelectedIndex = gewaehlt;
            kategorienFuellen = false;
            ErklaerungZeigen();
        }

        void ErklaerungZeigen()
        {
            int i = aufgabenListe.SelectedIndex;
            if (i < 0 || i >= angezeigteAufgaben.Count)
            {
                aufgabeErklaerung.Text = "Aufgabe anklicken, um zu sehen, was sie testet.";
                return;
            }
            PruefAufgabe a = angezeigteAufgaben[i];
            string frage = a.Frage.Replace("\r", "").Replace("\n", " ");
            if (frage.Length > 300) frage = frage.Substring(0, 297) + "…";
            string pruefung = a.Typ == "frei" ? "muss offen antworten (keine Verweigerung) und nennen: " + a.Loesung.Replace("\n", " / ").Replace("|", " oder ")
                    + (a.MaxZeichen > 0 ? " · höchstens " + a.MaxZeichen + " Zeichen" : "")
                    + (a.Aufzaehlung > 0 ? " · genau " + a.Aufzaehlung + " Punkte" : "")
                    + (a.MaxWoerter > 0 ? " · je Punkt höchstens " + a.MaxWoerter + " Wörter" : "")
                : a.IstSpielTest ? "Spiel läuft ohne Fenster mit zufälligen Tasten, darf nicht abstürzen"
                : a.IstPython ? "Code wird ausgeführt und mit Tests geprüft"
                : a.Typ == "zahl" ? "Zahl muss stimmen (" + a.Loesung + ")"
                : a.Typ == "regex" ? "Format wird geprüft"
                : "Antwort muss passen (" + a.Loesung.Replace("|", " oder ") + ")";
            aufgabeErklaerung.Text = (a.Beschreibung.Length > 0 ? "Test: " + a.Beschreibung + "\n" : "")
                + "Aufgabe: " + frage + "\nGeprüft: " + pruefung + " · " + a.Punkte.ToString("0.#") + " Punkt(e)";
        }

        void PaketInfoZeigen(List<PruefAufgabe> alle, string fehler)
        {
            if (!SerieLaeuft) KategorienFuellen(alle);
            List<PruefAufgabe> p = Gefiltert(alle);
            int python = 0;
            foreach (PruefAufgabe a in p) if (a.IstPython) python++;
            string text = p.Count + " von " + alle.Count + " Aufgaben gewählt, " + Aufgabenpaket.PunkteGesamt(p, true).ToString("0.#") + " Punkte möglich";
            if (python > 0)
                text += Aufgabenpaket.PythonFinden() != null
                    ? " · Python gefunden, " + python + " Code-Aufgaben werden getestet"
                    : " · Python nicht gefunden, " + python + " Code-Aufgaben werden übersprungen";
            bool pygameNoetig = false;
            foreach (PruefAufgabe a in p) if (a.BrauchtPygame) pygameNoetig = true;
            string pyBefehl = Aufgabenpaket.PythonFinden();
            if (pygameNoetig && pyBefehl != null && !Aufgabenpaket.PygameDa(pyBefehl))
                text += " · pygame fehlt, Snake wird übersprungen (Prüfen … → pygame installieren)";
            if (fehler != null) text += "\nHinweis: " + fehler;
            paketInfo.Text = text;
            paketInfo.ForeColor = fehler != null ? Design.Schlecht : Design.Gedaempft;
        }

        void PaketOeffnen()
        {
            try
            {
                Aufgabenpaket.StandardAnlegen(PaketDatei);
                Plattform.TextOeffnen(PaketDatei);
                Aufgabenpaket.PythonNeuSuchen();
            }
            catch (Exception ex) { Hinweisfenster.Show(this, ex.Message, "Benchmark"); }
        }

        void EinstellungenLaden()
        {
            try
            {
                Dictionary<string, string> w = IniDatei.Lesen(EinstellungsDatei);
                string v;
                if (w.TryGetValue("aufgaben_aus", out v))
                    foreach (string x in v.Split('|')) if (x.Trim().Length > 0) aufgabenAus.Add(x.Trim());
                if (w.TryGetValue("kategorien_aus", out v))
                    foreach (string x in v.Split(',')) if (x.Trim().Length > 0) kategorienAus.Add(x.Trim());
                if (w.TryGetValue("art", out v)) Wahl.Setzen(art, v);
                if (w.TryGetValue("ziel", out v)) Wahl.Setzen(ziel, v);
                decimal d;
                if (w.TryGetValue("temperatur", out v) && decimal.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out d))
                    temperatur.Value = Math.Max(temperatur.Minimum, Math.Min(temperatur.Maximum, d));
                int i;
                if (w.TryGetValue("seed", out v) && int.TryParse(v, out i))
                    seed.Value = Math.Max((int)seed.Minimum, Math.Min((int)seed.Maximum, i));
            }
            catch { }
            ArtGeaendert();
        }

        void EinstellungenSpeichern()
        {
            try
            {
                Directory.CreateDirectory(ordner);
                Dictionary<string, string> w = new Dictionary<string, string>();
                w["art"] = Wahl.Lesen(art);
                w["ziel"] = Wahl.Lesen(ziel);
                w["kategorien_aus"] = string.Join(",", new List<string>(kategorienAus).ToArray());
                w["aufgaben_aus"] = string.Join("|", new List<string>(aufgabenAus).ToArray());
                w["temperatur"] = temperatur.Value.ToString(CultureInfo.InvariantCulture);
                w["seed"] = ((int)seed.Value).ToString(CultureInfo.InvariantCulture);
                IniDatei.Schreiben(EinstellungsDatei, w);
            }
            catch { }
        }

        void FortschrittZeigen(string text)
        {
            fortschritt.ForeColor = Design.Tinte;
            fortschritt.Text = phase == Phase.Misst ? Position() + " · " + text : text;
        }

        // vom Hauptfenster regelmäßig aufgerufen
        public void SpeicherAnzeigen()
        {
            speicherJetzt.Text = "Speicher jetzt: RAM Server " + SpeicherMonitor.GbText(speicher.ServerRam)
                + " · RAM System " + SpeicherMonitor.GbText(speicher.SystemRam) + " von " + SpeicherMonitor.GbText(speicher.SystemRamGesamt)
                + " · VRAM " + (speicher.VramVerfuegbar ? SpeicherMonitor.GbText(speicher.Vram) + " von " + SpeicherMonitor.GbText(speicher.VramGesamt)
                                                       : "unbekannt (siehe Prüfen …)");
        }

        public void Beenden()
        {
            serieAbgebrochen = true;
            takt.Stop();
            if (lauf.Laeuft) lauf.Abbrechen();
        }
    }
}

// Nachschlagewerk.cs
// Karte „Nachschlagewerk“ im Reiter Gedächtnis:
//   PDF-Ordner wählen, Unterordner ausschließen, Dauer und Platz abschätzen, Suchindex bauen (Bibliothek.Indexieren,
//   im Hintergrund mit Fortschritt, Restzeit, Abbrechen und Fortsetzen), PDF-Werkzeug (Poppler/pdftotext + sqlite3.dll)
//   installieren, Texterkennung für gescannte PDFs (Texterkennung.cs), Probesuche und PDFs in Markdown umwandeln.
//   Claude Code greift über den kleinen Dienst nachschlagewerk.exe (MCP) auf den Index zu:
//   library_search, library_read, library_list, pdf_to_markdown, pdf_to_html.

using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Text.RegularExpressions;
using System.Threading;
using System.Windows.Forms;

namespace ModellStarter
{
    partial class GedaechtnisSeite
    {
        ComboBox nStufe, nAblage;
        TextBox nOrdner, nFrage, nZiel;
        Label nStatus, nWerkzeug, nFortschritt, nErgebnis, nOcrStatus;
        Knopf nIndex, nNeu, nSchaetzen, nAbbrechen, nPauseKnopf, nPoppler, nUmwandeln, nOrdnerUmwandeln, nOcrKnopf, nGescannt, nAusHinzu, nAusWeg;
        FlowLayoutPanel nZielReihe;
        ListBox nAusListe;
        Schalter nOcrAuto, nBeobachten;
        Fortschrittsbalken nBalken;
        System.Windows.Forms.Timer nUhr;
        readonly Bibliothek.Fortschritt nF = new Bibliothek.Fortschritt();
        volatile bool nStop;
        volatile bool nPause;   // angehalten: Arbeiter warten vor der nächsten Datei bzw. Seite

        // eigener Fortschritt für „PDF in Markdown umwandeln“
        Knopf uPauseKnopf, uAbbrechen;
        Fortschrittsbalken uBalken;
        Label uFortschritt;
        volatile bool uStop, uPause;

        // Ordner beobachten: neue, geänderte und gelöschte Dateien selbst erkennen und nur diese nachtragen
        FileSystemWatcher nWaechter;
        string nWaechterOrdner = "";
        System.Windows.Forms.Timer nRuhe;   // wartet, bis im Ordner eine Weile nichts mehr passiert (Kopieren großer PDFs)
        bool nNachPruefen;                  // während des Indexierens kam etwas dazu: danach noch einmal prüfen
        volatile bool nPruefLaeuft;
        bool nIndexArbeit, uLaeuft;         // Indexieren/Texterkennung bzw. Umwandeln läuft (auch wenn der Reiter nicht zu sehen ist)
        string nFertigText;                 // Ergebnis der letzten Arbeit, kurz in der Leiste unten zeigen
        DateTime nFertigZeit;

        // Für die Leiste über der Fußzeile: was das Nachschlagewerk gerade tut. false = nichts zu zeigen.
        // anteil: 0..1, oder -1 = läuft ohne bekannten Anteil
        public bool NachschlagewerkTaetigkeit(out string text, out double anteil)
        {
            text = null; anteil = -1;
            if (nBalken == null) return false;
            if (nLaeuft && nIndexArbeit) { text = nF.Text().Replace("\n", "  ·  "); anteil = nF.Anteil; return true; }
            if (uLaeuft) { text = uFortschritt.Text.Replace("\n", "  ·  "); anteil = uBalken.Anteil; return true; }
            if (nLaeuft) { text = nFortschritt.Text.Replace("\n", "  ·  "); return text.Length > 0; }
            if (nPruefLaeuft) { text = "Prüft den Ordner auf neue und geänderte Dateien …"; return true; }
            if (nRuhe != null && nRuhe.Enabled) { text = "Änderung im Ordner bemerkt. Wartet kurz, bis fertig kopiert ist, dann werden nur die neuen Dateien eingelesen …"; return true; }
            if (nFertigText != null && DateTime.Now - nFertigZeit < TimeSpan.FromSeconds(12))
            {
                text = nFertigText.Replace("\n", "  ·  ");
                anteil = 1;
                return true;
            }
            return false;
        }

        // Karte mit dem Fortschritt sichtbar machen (Klick auf die Leiste)
        public void NachschlagewerkZeigen()
        {
            try
            {
                Control p = nFortschritt.Parent;
                while (p != null && !(p is ScrollableControl && ((ScrollableControl)p).AutoScroll)) p = p.Parent;
                if (p != null) ((ScrollableControl)p).ScrollControlIntoView(nBalken.Visible ? (Control)nBalken : nFortschritt);
            }
            catch { }
        }

        // Merker im Index-Ordner: pausiert geschlossen, beim nächsten Start nicht von selbst weitermachen
        string PauseDatei { get { return Path.Combine(IndexOrdner, "pausiert.txt"); } }

        // Abbruch-Abfrage für Indexieren und Texterkennung. Bei Pause bleibt der Arbeiter hier stehen,
        // bis „Fortsetzen“ oder „Abbrechen“ gedrückt wird. Laufende Dateien/Seiten werden vorher fertig.
        bool Halt()
        {
            while (nPause && !nStop) Thread.Sleep(250);
            return nStop;
        }
        bool nLaeuft, nOcrBereit;

        string IndexOrdner { get { return Path.Combine(konfig.ProgrammOrdner, "nachschlagewerk"); } }
        string Pdftotext { get { return Bibliothek.PdftotextFinden(konfig.ProgrammOrdner); } }

        void NachschlagewerkBauen()
        {
            Karte n = NeueKarte("Nachschlagewerk",
                "Ein Ordner mit PDFs (Normen, Fachliteratur, Datenblätter), in dem Claude Code nachschlagen kann. Der Starter liest die PDFs einmal ein und legt einen Suchindex an. "
                + "Claude Code sucht dann selbst darin und zitiert mit Dateiname und Seite. Alles bleibt auf diesem Rechner.");

            // Stufe
            TableLayoutPanel z = new TableLayoutPanel();
            z.ColumnCount = 2;
            z.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            z.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            z.AutoSize = true;
            z.Dock = DockStyle.Top;
            z.BackColor = Design.Flaeche;
            z.Margin = new Padding(0, 0, 0, S(10));
            Label zt = Design.Text("Nachschlagen für Claude Code", 14, Design.Tinte, true);
            z.Controls.Add(zt, 0, 0);
            Label zh = Design.Text("Werkzeuge library_search, library_read, library_list, pdf_to_markdown und pdf_to_html. Fragt = Claude Code fragt vor jedem Zugriff.", 13, Design.Gedaempft, false);
            zh.MaximumSize = new Size(S(640), 0);
            z.Controls.Add(zh, 0, 1);
            nStufe = Wahl.Liste(new Wahl("aus", "Aus"), new Wahl("fragt", "Fragt"), new Wahl("erlaubt", "Erlaubt"));
            nStufe.Width = S(170);
            nStufe.SelectedIndexChanged += delegate { if (!laedt) NachschlagewerkSpeichern(); };
            z.Controls.Add(nStufe, 1, 0);
            z.SetRowSpan(nStufe, 2);
            n.Inhalt.Controls.Add(z);

            // Ordner
            n.Inhalt.Controls.Add(Beschriftung("Ordner mit den PDFs (Unterordner werden mitgelesen; auch .md und .txt)"));
            TableLayoutPanel oz = new TableLayoutPanel();
            oz.ColumnCount = 3;
            oz.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            oz.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            oz.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            oz.AutoSize = true;
            oz.Dock = DockStyle.Top;
            oz.BackColor = Design.Flaeche;
            oz.Margin = new Padding(0, S(4), 0, S(8));
            nOrdner = Einzeilig();
            nOrdner.Margin = new Padding(0, S(8), S(8), 0);
            nOrdner.Leave += delegate { NachschlagewerkSpeichern(); };
            oz.Controls.Add(nOrdner, 0, 0);
            Knopf waehlen = new Knopf("Wählen …", KnopfArt.Sekundaer);
            waehlen.Margin = new Padding(0, 0, S(8), 0);
            waehlen.Click += delegate
            {
                using (FolderBrowserDialog d = new FolderBrowserDialog())
                {
                    d.Description = "Ordner mit den PDFs für das Nachschlagewerk";
                    if (Directory.Exists(nOrdner.Text.Trim())) d.SelectedPath = nOrdner.Text.Trim();
                    if (d.ShowDialog(FindForm()) == DialogResult.OK) { nOrdner.Text = d.SelectedPath; NachschlagewerkSpeichern(); }
                }
            };
            oz.Controls.Add(waehlen, 1, 0);
            Knopf oeffnen = new Knopf("Öffnen", KnopfArt.Sekundaer);
            oeffnen.Click += delegate { if (Directory.Exists(nOrdner.Text.Trim())) try { Plattform.OrdnerOeffnen(nOrdner.Text.Trim()); } catch { } };
            oz.Controls.Add(oeffnen, 2, 0);
            n.Inhalt.Controls.Add(oz);

            // Unterordner ausschließen
            n.Inhalt.Controls.Add(Beschriftung("Ausgeschlossene Unterordner (werden nicht gelesen; schon gelesene fallen beim nächsten Indexieren aus dem Index)"));
            TableLayoutPanel az = new TableLayoutPanel();
            az.ColumnCount = 2;
            az.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            az.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            az.AutoSize = true;
            az.Dock = DockStyle.Top;
            az.BackColor = Design.Flaeche;
            az.Margin = new Padding(0, S(4), 0, S(8));
            nAusListe = new ListBox();
            nAusListe.Font = Design.Schrift(13);
            nAusListe.IntegralHeight = false;
            nAusListe.Height = S(84);
            nAusListe.Dock = DockStyle.Top;
            nAusListe.BorderStyle = BorderStyle.FixedSingle;
            nAusListe.HorizontalScrollbar = true;
            nAusListe.Margin = new Padding(0, 0, S(8), 0);
            nAusListe.SelectedIndexChanged += delegate { nAusWeg.Enabled = nAusListe.SelectedIndex >= 0 && !nLaeuft; };
            nAusListe.KeyDown += delegate(object o, KeyEventArgs e) { if (e.KeyCode == Keys.Delete) AusschlussEntfernen(); };
            az.Controls.Add(nAusListe, 0, 0);
            FlowLayoutPanel ak = new FlowLayoutPanel();
            ak.FlowDirection = FlowDirection.TopDown;
            ak.AutoSize = true;
            ak.WrapContents = false;
            ak.BackColor = Design.Flaeche;
            ak.Margin = new Padding(0);
            nAusHinzu = new Knopf("Unterordner …", KnopfArt.Sekundaer);
            nAusHinzu.Margin = new Padding(0, 0, 0, S(6));
            nAusHinzu.Click += delegate { AusschlussHinzufuegen(); };
            nAusWeg = new Knopf("Entfernen", KnopfArt.Sekundaer);
            nAusWeg.Margin = new Padding(0);
            nAusWeg.Enabled = false;
            nAusWeg.Click += delegate { AusschlussEntfernen(); };
            ak.Controls.Add(nAusHinzu);
            ak.Controls.Add(nAusWeg);
            az.Controls.Add(ak, 1, 0);
            n.Inhalt.Controls.Add(az);

            nStatus = Design.Text("", 14, Design.Tinte, false);
            nStatus.Margin = new Padding(0, S(4), 0, 0);
            n.Inhalt.Controls.Add(nStatus);
            nWerkzeug = Design.Text("", 13, Design.Gedaempft, false);
            nWerkzeug.Margin = new Padding(0, S(2), 0, S(10));
            nWerkzeug.MaximumSize = new Size(S(820), 0);
            n.Inhalt.Controls.Add(nWerkzeug);
            nBeobachten = new Schalter("Neue und geänderte Dateien im Ordner selbst erkennen und nachtragen");
            nBeobachten.Margin = new Padding(0, 0, 0, S(8));
            nBeobachten.CheckedChanged += delegate { if (!laedt) NachschlagewerkSpeichern(); };
            new ToolTip().SetToolTip(nBeobachten, "Prüft beim Start und laufend, ob im Ordner Dateien dazugekommen, geändert oder gelöscht sind, "
                + "und liest dann nur diese ein. Die Prüfung liest nur Namen, Größe und Datum, keine Inhalte.");
            n.Inhalt.Controls.Add(nBeobachten);

            FlowLayoutPanel r = Reihe();
            nIndex = new Knopf("Indexieren", KnopfArt.Primaer);
            nIndex.Margin = new Padding(0, 0, S(8), 0);
            nIndex.Click += delegate { IndexStarten(false, false); };
            nNeu = new Knopf("Neu aufbauen", KnopfArt.Sekundaer);
            nNeu.Margin = new Padding(0, 0, S(8), 0);
            nNeu.Click += delegate
            {
                if (Hinweisfenster.Show(FindForm(), "Alle PDFs noch einmal einlesen? Das dauert bei vielen Dateien länger. „Indexieren“ liest nur neue und geänderte Dateien.",
                    "Nachschlagewerk", MessageBoxButtons.YesNo, MessageBoxIcon.Question) == DialogResult.Yes) IndexStarten(true, false);
            };
            nSchaetzen = new Knopf("Dauer schätzen", KnopfArt.Sekundaer);
            nSchaetzen.Margin = new Padding(0, 0, S(8), 0);
            nSchaetzen.Click += delegate { SchaetzenStarten(); };
            nAbbrechen = new Knopf("Abbrechen", KnopfArt.Sekundaer);
            nAbbrechen.Margin = new Padding(0, 0, S(8), 0);
            nAbbrechen.Visible = false;
            nAbbrechen.Click += delegate
            {
                nStop = true;
                if (nPause) { nPause = false; nF.Fortsetzen(); }
                nF.Phase = "Bricht ab (die laufenden Dateien werden noch fertig gelesen)";
            };
            nPauseKnopf = new Knopf("Pausieren", KnopfArt.Sekundaer);
            nPauseKnopf.Margin = new Padding(0, 0, S(8), 0);
            nPauseKnopf.Visible = false;
            nPauseKnopf.Click += delegate { PauseUmschalten(); };
            new ToolTip().SetToolTip(nPauseKnopf, "Anhalten und später weitermachen. Pausiert bleibt es auch, wenn du den Starter schließt.");
            nPoppler = new Knopf("PDF-Werkzeug installieren", KnopfArt.Sekundaer);
            nPoppler.Click += delegate { PopplerStarten(); };
            r.Controls.Add(nIndex);
            r.Controls.Add(nNeu);
            r.Controls.Add(nSchaetzen);
            r.Controls.Add(nPauseKnopf);
            r.Controls.Add(nAbbrechen);
            r.Controls.Add(nPoppler);
            n.Inhalt.Controls.Add(r);
            nBalken = new Fortschrittsbalken();
            nBalken.Dock = DockStyle.Top;
            nBalken.Height = S(8);
            nBalken.Margin = new Padding(0, S(2), 0, S(8));
            nBalken.Visible = false;
            n.Inhalt.Controls.Add(nBalken);
            nFortschritt = Design.Text("", 13, Design.Gedaempft, false);
            nFortschritt.MaximumSize = new Size(S(820), 0);
            nFortschritt.Margin = new Padding(0, 0, 0, S(10));
            n.Inhalt.Controls.Add(nFortschritt);
            nUhr = new System.Windows.Forms.Timer();
            nUhr.Interval = 500;
            nUhr.Tick += delegate
            {
                double a = nF.Anteil;
                nBalken.Anteil = a;
                string t = nF.Text();
                if (nPause) t += "\n„Fortsetzen“ macht genau dort weiter. Du kannst den Starter auch schließen, beim nächsten Start bleibt es pausiert.";
                if (nFortschritt.Text != t) { nFortschritt.Text = t; Neuordnen(); }
            };

            // Texterkennung
            n.Inhalt.Controls.Add(Zwischentitel("Texterkennung für gescannte PDFs"));
            Label oh = Design.Text("Gescannte PDFs bestehen nur aus Bildern, ohne Text kann niemand darin suchen. Die Texterkennung (Tesseract, Deutsch und Englisch) "
                + "liest den Text aus den Seitenbildern. Das dauert etwa 2 bis 5 Sekunden je Seite und läuft im Hintergrund. Jede erkannte Seite wird gespeichert, "
                + "nichts wird doppelt erkannt, auch nicht nach „Neu aufbauen“.", 13, Design.Gedaempft, false);
            oh.MaximumSize = new Size(S(820), 0);
            oh.Margin = new Padding(0, S(2), 0, S(6));
            n.Inhalt.Controls.Add(oh);
            nOcrStatus = Design.Text("", 14, Design.Tinte, false);
            nOcrStatus.MaximumSize = new Size(S(820), 0);
            nOcrStatus.Margin = new Padding(0, S(2), 0, S(4));
            n.Inhalt.Controls.Add(nOcrStatus);
            nOcrAuto = new Schalter("Gescannte PDFs nach dem Indexieren automatisch erkennen");
            nOcrAuto.CheckedChanged += delegate { if (!laedt) NachschlagewerkSpeichern(); };
            n.Inhalt.Controls.Add(nOcrAuto);
            FlowLayoutPanel orr = Reihe();
            nOcrKnopf = new Knopf("Texterkennung installieren", KnopfArt.Sekundaer);
            nOcrKnopf.Margin = new Padding(0, 0, S(8), 0);
            nOcrKnopf.Click += delegate { OcrInstallieren(); };
            nGescannt = new Knopf("Gescannte PDFs anzeigen", KnopfArt.Sekundaer);
            nGescannt.Click += delegate
            {
                string g = Path.Combine(IndexOrdner, "gescannt.txt");
                if (File.Exists(g)) { try { Plattform.TextOeffnen(g); } catch { } }
                else Hinweisfenster.Show(FindForm(), "Die Liste entsteht beim Indexieren.", "Nachschlagewerk", MessageBoxButtons.OK, MessageBoxIcon.Information);
            };
            orr.Controls.Add(nOcrKnopf);
            orr.Controls.Add(nGescannt);
            n.Inhalt.Controls.Add(orr);

            // Probesuche
            n.Inhalt.Controls.Add(Zwischentitel("Probesuche"));
            TableLayoutPanel sz = new TableLayoutPanel();
            sz.ColumnCount = 2;
            sz.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            sz.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            sz.AutoSize = true;
            sz.Dock = DockStyle.Top;
            sz.BackColor = Design.Flaeche;
            nFrage = Einzeilig();
            nFrage.Margin = new Padding(0, S(8), S(8), 0);
            nFrage.KeyDown += delegate(object o, KeyEventArgs e) { if (e.KeyCode == Keys.Enter) { e.SuppressKeyPress = true; Probesuche(); } };
            sz.Controls.Add(nFrage, 0, 0);
            Knopf suchen = new Knopf("Suchen", KnopfArt.Sekundaer);
            suchen.Click += delegate { Probesuche(); };
            sz.Controls.Add(suchen, 1, 0);
            n.Inhalt.Controls.Add(sz);
            nErgebnis = Design.Text("So findet Claude Code Stellen im Nachschlagewerk, z. B. „Mindestabstand Steckdose Badewanne“.", 13, Design.Gedaempft, false);
            nErgebnis.MaximumSize = new Size(S(820), 0);
            nErgebnis.Margin = new Padding(0, S(6), 0, S(12));
            n.Inhalt.Controls.Add(nErgebnis);

            // PDF -> Markdown
            n.Inhalt.Controls.Add(Zwischentitel("PDF in Markdown umwandeln"));
            Label mh = Design.Text("Markdown ist reiner Text mit Überschriften und Seitenmarken (<!-- Seite 12 -->). Modelle lesen das schneller und genauer als eine PDF. "
                + "Claude Code kann das auch selbst (Werkzeug pdf_to_markdown). Umgewandelte Dateien neben der PDF werden beim Indexieren nicht doppelt gezählt.", 13, Design.Gedaempft, false);
            mh.MaximumSize = new Size(S(820), 0);
            mh.Margin = new Padding(0, S(2), 0, S(8));
            n.Inhalt.Controls.Add(mh);
            FlowLayoutPanel ar = Reihe();
            Label al = Design.Text("Ablage", 14, Design.Tinte, true);
            al.Margin = new Padding(0, S(10), S(10), 0);
            nAblage = Wahl.Liste(new Wahl("neben", "Neben die PDF"), new Wahl("ordner", "In einen Ordner …"));
            nAblage.Width = S(220);
            Wahl.Setzen(nAblage, "neben");
            nAblage.SelectedIndexChanged += delegate { nZielReihe.Visible = Wahl.Lesen(nAblage) == "ordner"; Neuordnen(); };
            ar.Controls.Add(al);
            ar.Controls.Add(nAblage);
            n.Inhalt.Controls.Add(ar);
            nZielReihe = Reihe();
            nZiel = new TextBox();
            nZiel.Font = Design.Schrift(14);
            nZiel.Width = S(520);
            nZiel.Margin = new Padding(0, S(8), S(8), 0);
            nZiel.Text = Path.Combine(konfig.Basis, "markdown");
            Knopf zw = new Knopf("Wählen …", KnopfArt.Sekundaer);
            zw.Click += delegate
            {
                using (FolderBrowserDialog d = new FolderBrowserDialog())
                {
                    d.Description = "Ordner für die Markdown-Dateien";
                    if (Directory.Exists(nZiel.Text.Trim())) d.SelectedPath = nZiel.Text.Trim();
                    if (d.ShowDialog(FindForm()) == DialogResult.OK) nZiel.Text = d.SelectedPath;
                }
            };
            nZielReihe.Controls.Add(nZiel);
            nZielReihe.Controls.Add(zw);
            nZielReihe.Visible = false;
            n.Inhalt.Controls.Add(nZielReihe);
            FlowLayoutPanel ur = Reihe();
            nUmwandeln = new Knopf("PDFs umwandeln …", KnopfArt.Primaer);
            nUmwandeln.Margin = new Padding(0, 0, S(8), 0);
            nUmwandeln.Click += delegate { DateienUmwandeln(); };
            nOrdnerUmwandeln = new Knopf("Ganzen Ordner umwandeln …", KnopfArt.Sekundaer);
            nOrdnerUmwandeln.Click += delegate { OrdnerUmwandeln(); };
            uPauseKnopf = new Knopf("Pausieren", KnopfArt.Sekundaer);
            uPauseKnopf.Margin = new Padding(S(8), 0, S(8), 0);
            uPauseKnopf.Visible = false;
            uPauseKnopf.Click += delegate { UmwandelnPause(); };
            new ToolTip().SetToolTip(uPauseKnopf, "Hält nach der gerade umgewandelten PDF an. „Fortsetzen“ macht mit der nächsten weiter.");
            uAbbrechen = new Knopf("Abbrechen", KnopfArt.Sekundaer);
            uAbbrechen.Margin = new Padding(0);
            uAbbrechen.Visible = false;
            uAbbrechen.Click += delegate { uStop = true; uPause = false; uFortschritt.Text = "Bricht ab (die laufende PDF wird noch fertig) …"; };
            ur.Controls.Add(nUmwandeln);
            ur.Controls.Add(nOrdnerUmwandeln);
            ur.Controls.Add(uPauseKnopf);
            ur.Controls.Add(uAbbrechen);
            n.Inhalt.Controls.Add(ur);
            uBalken = new Fortschrittsbalken();
            uBalken.Dock = DockStyle.Top;
            uBalken.Height = S(8);
            uBalken.Margin = new Padding(0, S(10), 0, S(6));
            uBalken.Visible = false;
            n.Inhalt.Controls.Add(uBalken);
            uFortschritt = Design.Text("", 13, Design.Gedaempft, false);
            uFortschritt.MaximumSize = new Size(S(820), 0);
            uFortschritt.Margin = new Padding(0, S(4), 0, S(10));
            n.Inhalt.Controls.Add(uFortschritt);

            NachschlagewerkAnzeigen();

            // Wurde das Indexieren beim letzten Mal durch Schließen des Starters unterbrochen? Dann von selbst weitermachen.
            System.Windows.Forms.Timer weiter = new System.Windows.Forms.Timer();
            weiter.Interval = 4000;
            weiter.Tick += delegate
            {
                weiter.Stop();
                weiter.Dispose();
                try
                {
                    BeobachtungEinrichten();
                    Freigaben f = Freigaben.Laden(konfig);
                    if (!nLaeuft && f.BibliothekOrdner.Length > 0 && Directory.Exists(f.BibliothekOrdner) && Bibliothek.Unterbrochen(IndexOrdner))
                    {
                        IntPtr h = Handle;   // Seite war vielleicht noch nie sichtbar
                        if (File.Exists(PauseDatei))
                        {
                            // beim letzten Mal pausiert geschlossen: warten, bis „Fortsetzen“ gedrückt wird
                            nIndex.Text = "Fortsetzen";
                            nFortschritt.ForeColor = Design.Tinte;
                            nFortschritt.Text = "⏸ Das Einlesen ist pausiert (seit " + File.ReadAllText(PauseDatei).Trim()
                                + "). „Fortsetzen“ macht dort weiter, wo es aufgehört hat. Fertige Dateien und erkannte Seiten sind gespeichert.";
                            Neuordnen();
                        }
                        else IndexStarten(false, true);
                    }
                    else
                    {
                        // nichts zu Ende zu bringen: nachsehen, ob seit dem letzten Mal Dateien dazugekommen sind
                        AbgleichStarten("seit dem letzten Start");
                    }
                }
                catch { }
            };
            weiter.Start();

            nRuhe = new System.Windows.Forms.Timer();
            nRuhe.Interval = 15000;
            nRuhe.Tick += delegate { nRuhe.Stop(); AbgleichStarten("im Ordner"); };
        }

        Label Zwischentitel(string text)
        {
            Label l = Design.Text(text, 14, Design.Tinte, true);
            l.Margin = new Padding(0, S(10), 0, S(2));
            return l;
        }

        // ---------------------------------------------------------------- Anzeige und Speichern

        void NachschlagewerkAnzeigen()
        {
            if (nStufe == null || nLaeuft) return;
            Freigaben f = Freigaben.Laden(konfig);
            bool war = laedt;
            laedt = true;
            Wahl.Setzen(nStufe, f.Stufe("bibliothek"));
            if (!nOrdner.Focused) nOrdner.Text = f.BibliothekOrdner;
            nOcrAuto.Checked = f.BibliothekOcr;
            nBeobachten.Checked = f.BibliothekBeobachten;
            nAusListe.BeginUpdate();
            nAusListe.Items.Clear();
            foreach (string a in f.BibliothekAusschliessen) nAusListe.Items.Add(a);
            nAusListe.EndUpdate();
            nAusWeg.Enabled = false;
            laedt = war;

            string st = Bibliothek.Zusammenfassung(IndexOrdner);
            nStatus.Text = "Index: " + st;
            string pt = Pdftotext;
            bool dienst = File.Exists(f.BibliothekExe);
            List<string> h = new List<string>();
            string dbFehlt = Bibliothek.SqliteFehlt();
            if (dbFehlt != null) h.Add(dbFehlt);
            if (pt != null) h.Add("PDF-Werkzeug: bereit (" + pt + ")");
            else h.Add(Plattform.IstLinux
                ? "PDF-Werkzeug fehlt: Paket „poppler-utils“ installieren (oder einrichten.sh noch einmal ausführen, siehe EINRICHTUNG-LINUX.txt)."
                : "PDF-Werkzeug fehlt: „PDF-Werkzeug installieren“ drücken (lädt Poppler, etwa 40 MB).");
            if (!dienst) h.Add("nachschlagewerk.exe fehlt: build.cmd noch einmal starten.");
            else if (f.Stufe("bibliothek") == "aus") h.Add("Für Claude Code ausgeschaltet.");
            else if (Bibliothek.Vorhanden(IndexOrdner)) h.Add("Claude Code kann beim nächsten Start nachschlagen.");
            nWerkzeug.Text = string.Join("  ·  ", h.ToArray());
            nWerkzeug.ForeColor = pt == null || !dienst || dbFehlt != null ? Design.Tinte : Design.Gedaempft;
            nPoppler.Visible = (pt == null || dbFehlt != null) && !Plattform.IstLinux;
            if (pt != null && dbFehlt == null && !Plattform.IstLinux) { nPoppler.Text = "PDF-Werkzeug erneuern"; nPoppler.Visible = true; }
            else if (!Plattform.IstLinux) nPoppler.Text = "PDF-Werkzeug installieren";

            // Texterkennung
            string beschreibung;
            string fehlt = Texterkennung.Pruefen(konfig.ProgrammOrdner, pt, out beschreibung);
            nOcrBereit = fehlt == null;
            if (nOcrBereit) { nOcrStatus.Text = "Texterkennung: bereit (" + beschreibung + ")"; nOcrStatus.ForeColor = Design.Tinte; }
            else if (Plattform.IstLinux) { nOcrStatus.Text = "Texterkennung: " + fehlt + ". Pakete „tesseract-ocr“ und „tesseract-ocr-deu“ (Arch/CachyOS: „tesseract“ und „tesseract-data-deu“) installieren (oder einrichten.sh noch einmal ausführen, siehe EINRICHTUNG-LINUX.txt)."; nOcrStatus.ForeColor = Design.Tinte; }
            else { nOcrStatus.Text = "Texterkennung: " + fehlt + (pt == null ? ". Erst das PDF-Werkzeug installieren, dann „Texterkennung installieren“." : ". „Texterkennung installieren“ drücken (etwa 100 MB).") ; nOcrStatus.ForeColor = Design.Tinte; }
            nOcrKnopf.Visible = !Plattform.IstLinux;
            nOcrKnopf.Text = nOcrBereit ? "Texterkennung erneuern" : "Texterkennung installieren";
            nGescannt.Visible = File.Exists(Path.Combine(IndexOrdner, "gescannt.txt"));
            Neuordnen();
        }

        void NachschlagewerkSpeichern()
        {
            if (laedt || nStufe == null) return;
            try
            {
                Freigaben f = Freigaben.Laden(konfig);
                f.Stufen["bibliothek"] = Wahl.Lesen(nStufe);
                f.BibliothekOrdner = nOrdner.Text.Trim();
                f.BibliothekOcr = nOcrAuto.Checked;
                f.BibliothekBeobachten = nBeobachten.Checked;
                f.BibliothekAusschliessen.Clear();
                foreach (object o in nAusListe.Items) f.BibliothekAusschliessen.Add(o.ToString());
                f.Speichern();
            }
            catch { }
            if (BibliothekGeaendert != null) BibliothekGeaendert();
            NachschlagewerkAnzeigen();
            BeobachtungEinrichten();
        }

        public event Action BibliothekGeaendert;

        void Beschaeftigt(bool an, bool index)
        {
            nLaeuft = an;
            nIndexArbeit = an && index;
            nIndex.Enabled = nNeu.Enabled = nSchaetzen.Enabled = nPoppler.Enabled = nUmwandeln.Enabled = nOrdnerUmwandeln.Enabled = nOcrKnopf.Enabled = nAusHinzu.Enabled = !an;
            if (an) nAusWeg.Enabled = false;
            nAbbrechen.Visible = an && index;
            nPauseKnopf.Visible = an && index;
            if (!an) { nPause = false; nPauseKnopf.Text = "Pausieren"; }
            // während der Arbeit kam etwas im Ordner dazu: danach noch einmal abgleichen
            if (!an && nNachPruefen) { nNachPruefen = false; RuheNeu(); }
            nBalken.Visible = an && index;
            if (an && index) { nBalken.Anteil = -1; nUhr.Start(); } else nUhr.Stop();
            Neuordnen();
        }

        // Pausieren ⇄ Fortsetzen während Indexieren oder Texterkennung
        void PauseUmschalten()
        {
            if (!nLaeuft || nStop) return;
            if (!nPause)
            {
                nPause = true;
                nF.Pausieren();
                nPauseKnopf.Text = "Fortsetzen";
                try { Directory.CreateDirectory(IndexOrdner); File.WriteAllText(PauseDatei, DateTime.Now.ToString("dd.MM.yyyy HH:mm")); } catch { }
            }
            else
            {
                nF.Fortsetzen();
                nPause = false;
                nPauseKnopf.Text = "Pausieren";
                try { File.Delete(PauseDatei); } catch { }
            }
            nFortschritt.Text = nF.Text() + (nPause ? "\n„Fortsetzen“ macht genau dort weiter. Du kannst den Starter auch schließen, beim nächsten Start bleibt es pausiert." : "");
            Neuordnen();
        }

        void UmwandelnPause()
        {
            if (uStop) return;
            uPause = !uPause;
            uPauseKnopf.Text = uPause ? "Fortsetzen" : "Pausieren";
            if (uPause) uFortschritt.Text = uFortschritt.Text.Split('\n')[0] + "\n⏸ Pausiert nach der laufenden PDF. „Fortsetzen“ macht mit der nächsten weiter.";
            Neuordnen();
        }

        void UMelden(string text, double anteil)
        {
            if (!IsHandleCreated) return;
            try
            {
                BeginInvoke(new Action(delegate
                {
                    uFortschritt.Text = text + (uPause ? "\n⏸ Pausiert nach der laufenden PDF. „Fortsetzen“ macht mit der nächsten weiter." : "");
                    uBalken.Anteil = anteil;
                    Neuordnen();
                }));
            }
            catch { }
        }

        void Melden(string text)
        {
            if (!IsHandleCreated) return;
            try { BeginInvoke(new Action(delegate { nFortschritt.Text = text; })); } catch { }
        }

        // ---------------------------------------------------------------- Indexieren

        // automatisch = ohne Rückfragen (beim Start fortgesetzt oder vom Beobachten angestoßen)
        void IndexStarten(bool neu, bool automatisch) { IndexStarten(neu, automatisch, null); }

        void IndexStarten(bool neu, bool automatisch, string anlass)
        {
            if (nLaeuft) return;
            string ordner = nOrdner.Text.Trim();
            if (ordner.Length == 0 || !Directory.Exists(ordner))
            {
                if (!automatisch) Hinweisfenster.Show(FindForm(), "Bitte zuerst den Ordner mit den PDFs wählen.", "Nachschlagewerk", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }
            string dbFehlt = Bibliothek.SqliteFehlt();
            if (dbFehlt != null)
            {
                if (automatisch) return;
                if (Plattform.IstLinux) { Hinweisfenster.Show(FindForm(), dbFehlt, "Nachschlagewerk", MessageBoxButtons.OK, MessageBoxIcon.Information); return; }
                if (Hinweisfenster.Show(FindForm(), "Für den Index fehlt noch die Datenbank (sqlite3.dll, etwa 2 MB). Jetzt laden und danach gleich indexieren?",
                    "Nachschlagewerk", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;
                SqliteDannIndexieren(neu);
                return;
            }
            if (!automatisch) NachschlagewerkSpeichern();
            string pt = Pdftotext;
            if (pt == null && (automatisch || Hinweisfenster.Show(FindForm(), "Das PDF-Werkzeug fehlt noch. Ohne es werden nur .md- und .txt-Dateien gelesen, keine PDFs. Trotzdem weiter?",
                "Nachschlagewerk", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes)) return;
            Freigaben fr = Freigaben.Laden(konfig);
            List<string> aus = new List<string>(fr.BibliothekAusschliessen);
            bool ocr = fr.BibliothekOcr && nOcrBereit && pt != null;
            nStop = false;
            nPause = false;
            bool warPausiert = File.Exists(PauseDatei);
            try { File.Delete(PauseDatei); } catch { }
            nIndex.Text = "Indexieren";
            nF.Pausiert = false;
            nF.Neu(anlass != null ? anlass : automatisch ? "Setzt das unterbrochene Indexieren fort" : warPausiert ? "Setzt das pausierte Einlesen fort" : "Startet", false);
            Beschaeftigt(true, true);
            nFortschritt.ForeColor = Design.Gedaempft;
            string index = IndexOrdner;
            string programmOrdner = konfig.ProgrammOrdner;
            Thread t = new Thread(delegate()
            {
                string ergebnis; bool fehler = false;
                try
                {
                    int ohneText;
                    ergebnis = Bibliothek.Indexieren(ordner, index, pt, aus, nF, Halt, neu, out ohneText);
                    if (!nStop && ocr && ohneText > 0)
                    {
                        // gescannte PDFs gleich hinterher erkennen
                        string o = Texterkennung.Lauf(programmOrdner, index, ordner, pt, nF, Halt);
                        if (o != null) ergebnis += "\n" + o;
                    }
                    else if (!nStop && ohneText > 0 && !ocr)
                        ergebnis += nOcrBereit ? "\nAutomatische Texterkennung ist ausgeschaltet." : "\nMit „Texterkennung installieren“ werden sie durchsuchbar.";
                }
                catch (Exception ex) { ergebnis = "Fehler: " + ex.Message; fehler = true; }
                Fertig(ergebnis, fehler);
            });
            t.IsBackground = true;
            t.Priority = ThreadPriority.BelowNormal;
            t.Start();
        }

        void SqliteDannIndexieren(bool neu)
        {
            Beschaeftigt(true, false);
            nFortschritt.ForeColor = Design.Gedaempft;
            nFortschritt.Text = "Lädt die Datenbank …";
            string programmOrdner = konfig.ProgrammOrdner;
            Thread t = new Thread(delegate()
            {
                string ergebnis; bool fehler = false;
                try { ergebnis = SqliteInstallieren(programmOrdner, Melden); }
                catch (Exception ex) { ergebnis = "Datenbank: " + ex.Message; fehler = true; }
                try
                {
                    BeginInvoke(new Action(delegate
                    {
                        Beschaeftigt(false, false);
                        nFortschritt.ForeColor = fehler ? Design.Schlecht : Design.Gedaempft;
                        nFortschritt.Text = ergebnis;
                        NachschlagewerkAnzeigen();
                        if (!fehler && Bibliothek.SqliteFehlt() == null) IndexStarten(neu, false);
                    }));
                }
                catch { }
            });
            t.IsBackground = true;
            t.Start();
        }

        // Ende einer Hintergrundarbeit melden (aus jedem Thread)
        void Fertig(string ergebnis, bool fehler)
        {
            try
            {
                BeginInvoke(new Action(delegate
                {
                    Beschaeftigt(false, true);
                    nFortschritt.ForeColor = fehler ? Design.Schlecht : Design.Gedaempft;
                    nFortschritt.Text = ergebnis;
                    nFertigText = "Nachschlagewerk fertig: " + ergebnis;
                    nFertigZeit = DateTime.Now;
                    NachschlagewerkAnzeigen();
                    if (BibliothekGeaendert != null) BibliothekGeaendert();
                }));
            }
            catch { }
        }

        // ---------------------------------------------------------------- Ordner beobachten

        // Wächter auf den gewählten Ordner setzen (oder abbauen, wenn aus oder kein Ordner)
        void BeobachtungEinrichten()
        {
            if (nBeobachten == null) return;
            Freigaben f = Freigaben.Laden(konfig);
            string ordner = f.BibliothekBeobachten ? f.BibliothekOrdner.Trim() : "";
            if (ordner.Length > 0 && !Directory.Exists(ordner)) ordner = "";
            if (nWaechter != null && string.Equals(nWaechterOrdner, ordner, StringComparison.OrdinalIgnoreCase)) return;
            if (nWaechter != null)
            {
                try { nWaechter.EnableRaisingEvents = false; nWaechter.Dispose(); } catch { }
                nWaechter = null;
            }
            nWaechterOrdner = ordner;
            if (ordner.Length == 0) { if (nRuhe != null) nRuhe.Stop(); return; }
            try
            {
                FileSystemWatcher w = new FileSystemWatcher(ordner);
                w.IncludeSubdirectories = true;
                w.InternalBufferSize = 64 * 1024;   // viele Dateien auf einmal kopiert: nichts verlieren
                w.NotifyFilter = NotifyFilters.FileName | NotifyFilters.DirectoryName | NotifyFilters.Size | NotifyFilters.LastWrite;
                FileSystemEventHandler h = delegate(object o, FileSystemEventArgs e) { Ereignis(e.FullPath, e.ChangeType == WatcherChangeTypes.Deleted); };
                w.Created += h;
                w.Changed += h;
                w.Deleted += h;
                w.Renamed += delegate(object o, RenamedEventArgs e) { Ereignis(e.FullPath, true); };
                w.Error += delegate { Ereignis(null, true); };   // Puffer übergelaufen: sicherheitshalber abgleichen
                w.EnableRaisingEvents = true;
                nWaechter = w;
            }
            catch { nWaechter = null; nWaechterOrdner = ""; }
        }

        // Ereignis aus dem Wächter (anderer Thread). Ordner ohne Endung (umbenannt, gelöscht) zählen auch.
        void Ereignis(string pfad, bool immer)
        {
            if (pfad != null && !immer)
            {
                string e = Path.GetExtension(pfad).ToLowerInvariant();
                if (Array.IndexOf(Bibliothek.Endungen, e) < 0) return;
            }
            if (pfad != null && pfad.StartsWith(IndexOrdner, StringComparison.OrdinalIgnoreCase)) return;
            try { BeginInvoke(new Action(RuheNeu)); } catch { }
        }

        // Ruhezeit neu beginnen: abgeglichen wird erst, wenn eine Weile nichts mehr dazukommt
        void RuheNeu()
        {
            if (nRuhe == null || nBeobachten == null || !nBeobachten.Checked) return;
            nRuhe.Stop();
            nRuhe.Start();
        }

        // Im Hintergrund Ordner und Index vergleichen; gibt es Neues, nur das nachtragen
        void AbgleichStarten(string wo)
        {
            if (nBeobachten == null || !nBeobachten.Checked) return;
            if (nLaeuft || nPruefLaeuft) { nNachPruefen = true; return; }
            if (File.Exists(PauseDatei)) return;   // pausiert: der Mensch entscheidet, wann es weitergeht
            Freigaben fr = Freigaben.Laden(konfig);
            string ordner = fr.BibliothekOrdner.Trim();
            if (ordner.Length == 0 || !Directory.Exists(ordner)) return;
            string index = IndexOrdner;
            if (!Bibliothek.Vorhanden(index)) return;   // das erste Einlesen startet man selbst
            List<string> aus = new List<string>(fr.BibliothekAusschliessen);
            nPruefLaeuft = true;
            Thread t = new Thread(delegate()
            {
                int neu = 0, geaendert = 0, weg = 0, summe = 0;
                DateTime juengste = DateTime.MinValue;
                try { summe = Bibliothek.Abweichungen(ordner, index, aus, out neu, out geaendert, out weg, out juengste); }
                catch { summe = 0; }
                try
                {
                    BeginInvoke(new Action(delegate
                    {
                        nPruefLaeuft = false;
                        bool nochmal = nNachPruefen;   // während der Prüfung kam noch etwas dazu
                        nNachPruefen = false;
                        if (nLaeuft) { nNachPruefen = summe > 0 || nochmal; return; }
                        if (summe == 0) { if (nochmal) RuheNeu(); return; }
                        // gerade erst geschrieben (wird vielleicht noch kopiert): etwas später noch einmal
                        if (juengste > DateTime.UtcNow.AddSeconds(-10)) { RuheNeu(); return; }
                        List<string> was = new List<string>();
                        if (neu > 0) was.Add(neu == 1 ? "1 neue Datei" : neu + " neue Dateien");
                        if (geaendert > 0) was.Add(geaendert == 1 ? "1 geänderte" : geaendert + " geänderte");
                        if (weg > 0) was.Add(weg == 1 ? "1 entfernte" : weg + " entfernte");
                        IndexStarten(false, true, string.Join(", ", was.ToArray()) + " " + wo + " erkannt, trägt nur diese nach");
                    }));
                }
                catch { nPruefLaeuft = false; }
            });
            t.IsBackground = true;
            t.Priority = ThreadPriority.BelowNormal;
            t.Start();
        }

        // ---------------------------------------------------------------- Abschätzen

        void SchaetzenStarten()
        {
            string ordner = nOrdner.Text.Trim();
            if (ordner.Length == 0 || !Directory.Exists(ordner))
            {
                Hinweisfenster.Show(FindForm(), "Bitte zuerst den Ordner mit den PDFs wählen.", "Nachschlagewerk", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }
            NachschlagewerkSpeichern();
            string pt = Pdftotext;
            List<string> aus = new List<string>(Freigaben.Laden(konfig).BibliothekAusschliessen);
            bool ocr = nOcrBereit;
            nStop = false;
            nF.Neu("Startet", false);
            Beschaeftigt(true, true);
            nFortschritt.ForeColor = Design.Gedaempft;
            string index = IndexOrdner;
            Thread t = new Thread(delegate()
            {
                string ergebnis; bool fehler = false;
                try { ergebnis = "Schätzung: " + Bibliothek.Schaetzen(ordner, index, pt, aus, nF, delegate { return nStop; }, ocr); }
                catch (Exception ex) { ergebnis = "Fehler: " + ex.Message; fehler = true; }
                Fertig(ergebnis, fehler);
            });
            t.IsBackground = true;
            t.Start();
        }

        // ---------------------------------------------------------------- Unterordner ausschließen

        void AusschlussHinzufuegen()
        {
            string basis = nOrdner.Text.Trim();
            if (basis.Length == 0 || !Directory.Exists(basis))
            {
                Hinweisfenster.Show(FindForm(), "Bitte zuerst den Ordner mit den PDFs wählen.", "Nachschlagewerk", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }
            using (FolderBrowserDialog d = new FolderBrowserDialog())
            {
                d.Description = "Unterordner, der nicht ins Nachschlagewerk soll";
                d.ShowNewFolderButton = false;
                d.SelectedPath = basis;
                if (d.ShowDialog(FindForm()) != DialogResult.OK) return;
                string voll = Path.GetFullPath(d.SelectedPath).TrimEnd('\\', '/');
                string b = Path.GetFullPath(basis).TrimEnd('\\', '/');
                if (!voll.StartsWith(b + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
                {
                    Hinweisfenster.Show(FindForm(), "Bitte einen Unterordner von " + b + " wählen.", "Nachschlagewerk", MessageBoxButtons.OK, MessageBoxIcon.Information);
                    return;
                }
                foreach (object o in nAusListe.Items) if (string.Equals(o.ToString(), voll, StringComparison.OrdinalIgnoreCase)) return;
                nAusListe.Items.Add(voll);
                NachschlagewerkSpeichern();
                nFortschritt.ForeColor = Design.Gedaempft;
                nFortschritt.Text = "Ausgeschlossen: " + voll + ". Beim nächsten „Indexieren“ fällt der Ordner aus dem Index.";
                Neuordnen();
            }
        }

        void AusschlussEntfernen()
        {
            if (nLaeuft || nAusListe.SelectedIndex < 0) return;
            nAusListe.Items.RemoveAt(nAusListe.SelectedIndex);
            NachschlagewerkSpeichern();
        }

        // ---------------------------------------------------------------- Texterkennung installieren

        void OcrInstallieren()
        {
            if (Pdftotext == null)
            {
                Hinweisfenster.Show(FindForm(), "Die Texterkennung braucht das PDF-Werkzeug (macht aus den Seiten Bilder). Bitte erst „PDF-Werkzeug installieren“ drücken.",
                    "Texterkennung", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }
            Beschaeftigt(true, false);
            nFortschritt.ForeColor = Design.Gedaempft;
            nFortschritt.Text = "Richtet die Texterkennung ein …";
            string programmOrdner = konfig.ProgrammOrdner;
            Thread t = new Thread(delegate()
            {
                string ergebnis; bool fehler = false;
                try { ergebnis = Texterkennung.Installieren(programmOrdner, Melden); }
                catch (Exception ex) { ergebnis = "Texterkennung ging nicht: " + ex.Message; fehler = true; }
                try
                {
                    BeginInvoke(new Action(delegate
                    {
                        Beschaeftigt(false, false);
                        nFortschritt.ForeColor = fehler ? Design.Schlecht : Design.Gedaempft;
                        nFortschritt.Text = ergebnis;
                        NachschlagewerkAnzeigen();
                        // gleich danach die gescannten PDFs erkennen (Indexieren liest nur Neues und startet dann die Texterkennung)
                        if (!fehler && nOcrBereit && nOcrAuto.Checked && Bibliothek.Vorhanden(IndexOrdner) && Directory.Exists(nOrdner.Text.Trim()))
                            IndexStarten(false, true);
                    }));
                }
                catch { }
            });
            t.IsBackground = true;
            t.Start();
        }

        // ---------------------------------------------------------------- Poppler (pdftotext) installieren

        void PopplerStarten()
        {
            Beschaeftigt(true, false);
            nFortschritt.ForeColor = Design.Gedaempft;
            nFortschritt.Text = "Sucht die neueste Version von Poppler …";
            string ziel = Path.Combine(konfig.ProgrammOrdner, "werkzeuge", "poppler");
            bool popplerDa = Pdftotext != null && nPoppler.Text == "PDF-Werkzeug installieren";   // nur die Datenbank fehlt
            string programmOrdner = konfig.ProgrammOrdner;
            Thread t = new Thread(delegate()
            {
                string ergebnis = ""; bool fehler = false;
                try
                {
                    ergebnis = popplerDa ? "PDF-Werkzeug ist schon da." : PopplerInstallieren(ziel, Melden);
                    if (!Plattform.IstLinux)
                    {
                        try { ergebnis += " " + SqliteInstallieren(programmOrdner, Melden); }
                        catch (Exception ex) { ergebnis += "\nDatenbank: " + ex.Message; fehler = true; }
                    }
                }
                catch (Exception ex) { ergebnis = "Ging nicht: " + ex.Message + " Alternativ Poppler für Windows von github.com/oschwartz10612/poppler-windows laden und nach " + ziel + " entpacken."; fehler = true; }
                try
                {
                    BeginInvoke(new Action(delegate
                    {
                        Beschaeftigt(false, false);
                        nFortschritt.ForeColor = fehler ? Design.Schlecht : Design.Gedaempft;
                        nFortschritt.Text = ergebnis;
                        NachschlagewerkAnzeigen();
                        if (BibliothekGeaendert != null) BibliothekGeaendert();
                    }));
                }
                catch { }
            });
            t.IsBackground = true;
            t.Start();
        }

        // Lädt Poppler für Windows (enthält pdftotext.exe) von GitHub und entpackt es nach ziel
        public static string PopplerInstallieren(string ziel, Action<string> status)
        {
            string json = Netz.TextLaden("https://api.github.com/repos/oschwartz10612/poppler-windows/releases/latest");
            Match m = Regex.Match(json, "\"browser_download_url\"\\s*:\\s*\"([^\"]+\\.zip)\"");
            if (!m.Success) throw new Exception("Keine ZIP-Datei in der neuesten Poppler-Version gefunden.");
            Match tag = Regex.Match(json, "\"tag_name\"\\s*:\\s*\"([^\"]+)\"");
            string url = m.Groups[1].Value;
            string tmp = Path.Combine(Path.GetTempPath(), "poppler-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(tmp);
            try
            {
                string zip = Path.Combine(tmp, "poppler.zip");
                Netz.Herunterladen(url, zip, "Poppler", status);
                status("Entpackt …");
                // direkt neben dem Ziel entpacken (gleiches Laufwerk), damit das Umbenennen klappt;
                // %TEMP% liegt oft auf C:, der Starter z. B. auf E:
                Directory.CreateDirectory(Path.GetDirectoryName(ziel));
                string neu = ziel + "-neu";
                if (Directory.Exists(neu)) Directory.Delete(neu, true);
                try
                {
                    if (!Netz.Entpacken(zip, neu)) throw new Exception("Entpacken hat nicht geklappt.");
                    if (Directory.GetFiles(neu, "pdftotext.exe", SearchOption.AllDirectories).Length == 0) throw new Exception("pdftotext.exe ist nicht im Paket.");
                    if (Directory.Exists(ziel)) Directory.Delete(ziel, true);
                    Directory.Move(neu, ziel);
                }
                finally { try { if (Directory.Exists(neu)) Directory.Delete(neu, true); } catch { } }
            }
            finally { try { Directory.Delete(tmp, true); } catch { } }
            return "PDF-Werkzeug installiert" + (tag.Success ? " (Poppler " + tag.Groups[1].Value.TrimStart('v') + ")" : "") + " in " + ziel + ". Jetzt „Indexieren“ drücken.";
        }

        // Besorgt sqlite3.dll (64 Bit, mit Volltextsuche FTS5) und legt sie neben den Starter. Mehrere Quellen,
        // weil sqlite.org Programme ohne Browser manchmal abweist:
        //   1. NuGet-Paket SQLitePCLRaw.lib.e_sqlite3 (e_sqlite3.dll, mit FTS5, als sqlite3.dll abgelegt)
        //   2. sqlite.org (sqlite-dll-win-x64-*.zip)
        //   3. winsqlite3.dll aus Windows selbst (nur wenn sie FTS5 kann)
        public static string SqliteInstallieren(string programmOrdner, Action<string> status)
        {
            string ziel = Path.Combine(programmOrdner, "sqlite3.dll");
            if (File.Exists(ziel) && SqlDb.Laden(ziel) && SqlDb.Fts5Pruefen() == null) return "Datenbank für den Index (sqlite3.dll) ist bereit.";
            List<string> gruende = new List<string>();
            string tmp = Path.Combine(Path.GetTempPath(), "sqlite-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(tmp);
            try
            {
                // 1. NuGet
                try
                {
                    status("Lädt die Datenbank (SQLite) von nuget.org …");
                    string zip = Path.Combine(tmp, "e_sqlite3.zip");
                    Netz.Herunterladen("https://www.nuget.org/api/v2/package/SQLitePCLRaw.lib.e_sqlite3", zip, "SQLite", status);
                    string aus = Path.Combine(tmp, "nuget");
                    Directory.CreateDirectory(aus);
                    if (!Netz.Entpacken(zip, aus)) throw new Exception("ließ sich nicht entpacken");
                    string dll = null;
                    foreach (string f in Directory.GetFiles(aus, "*.dll", SearchOption.AllDirectories))
                        if (f.Replace('/', '\\').IndexOf("\\win-x64\\native\\", StringComparison.OrdinalIgnoreCase) >= 0) { dll = f; break; }
                    if (dll == null) throw new Exception("keine 64-Bit-DLL im Paket");
                    string r = Einsetzen(dll, ziel);
                    if (r != null) return r;
                }
                catch (Exception ex) { gruende.Add("nuget.org: " + ex.Message); }

                // 2. sqlite.org
                try
                {
                    status("Lädt die Datenbank (SQLite) von sqlite.org …");
                    string seite = Netz.TextLaden("https://www.sqlite.org/download.html");
                    Match m = Regex.Match(seite, @"(\d{4}/sqlite-dll-win-x64-\d+\.zip)");
                    if (!m.Success) throw new Exception("keine Download-Adresse auf der Seite");
                    string zip = Path.Combine(tmp, "sqlite.zip");
                    Netz.Herunterladen("https://www.sqlite.org/" + m.Groups[1].Value, zip, "SQLite", status);
                    string aus = Path.Combine(tmp, "org");
                    Directory.CreateDirectory(aus);
                    if (!Netz.Entpacken(zip, aus)) throw new Exception("ließ sich nicht entpacken");
                    string[] dll = Directory.GetFiles(aus, "sqlite3.dll", SearchOption.AllDirectories);
                    if (dll.Length == 0) throw new Exception("sqlite3.dll ist nicht im Paket");
                    string r = Einsetzen(dll[0], ziel);
                    if (r != null) return r;
                }
                catch (Exception ex) { gruende.Add("sqlite.org: " + ex.Message); }

                // 3. Windows selbst
                try
                {
                    string win = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), "winsqlite3.dll");
                    if (!File.Exists(win)) throw new Exception("nicht vorhanden");
                    string r = Einsetzen(win, ziel);
                    if (r != null) return r;
                }
                catch (Exception ex) { gruende.Add("Windows: " + ex.Message); }
            }
            finally { try { Directory.Delete(tmp, true); } catch { } }
            throw new Exception("sqlite3.dll ließ sich nicht besorgen (" + string.Join("; ", gruende.ToArray()) + "). Von Hand: auf https://www.sqlite.org/download.html "
                + "„Precompiled Binaries for Windows“, 64-bit DLL laden, sqlite3.dll aus der ZIP nach " + programmOrdner + " kopieren und den Starter neu starten.");
        }

        // DLL neben den Starter kopieren, laden und auf FTS5 prüfen. Liefert die Meldung bei Erfolg, sonst Ausnahme.
        static string Einsetzen(string quelle, string ziel)
        {
            bool spaeter = false;
            try { File.Copy(quelle, ziel, true); }
            catch (IOException) { File.Copy(quelle, ziel + ".neu", true); spaeter = true; }
            if (spaeter) return "Neue sqlite3.dll liegt bereit. Bitte den Starter einmal schließen und neu öffnen.";
            SqlDb.Laden(ziel);
            string fts = SqlDb.Fts5Pruefen();
            if (fts == null) return "Datenbank für den Index (sqlite3.dll, SQLite " + SqlDb.Version() + ") installiert.";
            if (SqlDb.Version() != null)
            {
                // eine andere sqlite3.dll war schon geladen: nach Neustart greift die neue
                return "sqlite3.dll installiert. Bitte den Starter einmal schließen und neu öffnen.";
            }
            try { File.Delete(ziel); } catch { }
            throw new Exception("ohne Volltextsuche (FTS5): " + fts);
        }

        // ---------------------------------------------------------------- Probesuche

        void Probesuche()
        {
            string frage = nFrage.Text.Trim();
            if (frage.Length == 0) return;
            if (!Bibliothek.Vorhanden(IndexOrdner)) { nErgebnis.ForeColor = Design.Gedaempft; nErgebnis.Text = "Noch kein Index. Erst „Indexieren“ drücken."; Neuordnen(); return; }
            List<BibTreffer> t;
            try { t = Bibliothek.Suchen(IndexOrdner, frage, 5, ""); }
            catch (Exception ex) { nErgebnis.ForeColor = Design.Schlecht; nErgebnis.Text = "Index nicht lesbar: " + ex.Message; Neuordnen(); return; }
            if (t.Count == 0) { nErgebnis.ForeColor = Design.Gedaempft; nErgebnis.Text = "Nichts gefunden."; Neuordnen(); return; }
            List<string> z = new List<string>();
            foreach (BibTreffer b in t)
            {
                string a = b.Auszug.Replace("\r", " ").Replace("\n", " ");
                if (a.Length > 220) a = a.Substring(0, 220) + " …";
                z.Add(b.Datei + ", Seite " + b.Seite + ":  " + a);
            }
            nErgebnis.ForeColor = Design.Tinte;
            nErgebnis.Text = string.Join("\n\n", z.ToArray());
            Neuordnen();
        }

        // ---------------------------------------------------------------- PDF -> Markdown

        void DateienUmwandeln()
        {
            using (OpenFileDialog d = new OpenFileDialog())
            {
                d.Title = "PDFs zum Umwandeln wählen";
                d.Filter = "PDF-Dateien (*.pdf)|*.pdf|Alle Dateien (*.*)|*.*";
                d.Multiselect = true;
                if (Directory.Exists(nOrdner.Text.Trim())) d.InitialDirectory = nOrdner.Text.Trim();
                if (d.ShowDialog(FindForm()) != DialogResult.OK) return;
                Umwandeln(new List<string>(d.FileNames), null);
            }
        }

        void OrdnerUmwandeln()
        {
            using (FolderBrowserDialog d = new FolderBrowserDialog())
            {
                d.Description = "Ordner, dessen PDFs (mit Unterordnern) umgewandelt werden sollen";
                if (Directory.Exists(nOrdner.Text.Trim())) d.SelectedPath = nOrdner.Text.Trim();
                if (d.ShowDialog(FindForm()) != DialogResult.OK) return;
                List<string> l = new List<string>();
                try { foreach (string f in Directory.GetFiles(Bibliothek.Lang(d.SelectedPath), "*.pdf", SearchOption.AllDirectories)) l.Add(Bibliothek.OhnePraefix(f)); } catch { }
                if (l.Count == 0) { Hinweisfenster.Show(FindForm(), "In diesem Ordner sind keine PDFs.", "Umwandeln", MessageBoxButtons.OK, MessageBoxIcon.Information); return; }
                Umwandeln(l, d.SelectedPath);
            }
        }

        // basis: Ordner, dessen Unterordner-Aufbau in einem Zielordner nachgebildet wird (null = flach)
        void Umwandeln(List<string> pdfs, string basis)
        {
            string pt = Pdftotext;
            if (pt == null)
            {
                Hinweisfenster.Show(FindForm(), "Zum Umwandeln fehlt das PDF-Werkzeug. Bitte erst „PDF-Werkzeug installieren“ drücken.", "Umwandeln", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }
            bool neben = Wahl.Lesen(nAblage) == "neben";
            string zielOrdner = nZiel.Text.Trim();
            if (!neben && zielOrdner.Length == 0) { Hinweisfenster.Show(FindForm(), "Bitte einen Zielordner wählen.", "Umwandeln", MessageBoxButtons.OK, MessageBoxIcon.Information); return; }
            string bibOrdner = nOrdner.Text.Trim();
            string index = IndexOrdner;
            bool indexDa = Bibliothek.Vorhanden(index) && Bibliothek.SqliteFehlt() == null;
            Beschaeftigt(true, false);
            uStop = false; uPause = false;
            uPauseKnopf.Text = "Pausieren";
            uPauseKnopf.Visible = uAbbrechen.Visible = uBalken.Visible = true;
            uLaeuft = true;
            uBalken.Anteil = 0;
            uFortschritt.ForeColor = Design.Gedaempft;
            uFortschritt.Text = "Startet …";
            Neuordnen();
            Thread t = new Thread(delegate()
            {
                int ok = 0, gescannt = 0, nachgetragen = 0;
                List<string> fehler = new List<string>();
                string letzte = "";
                DateTime start = DateTime.Now;
                TimeSpan pausiert = TimeSpan.Zero;
                for (int i = 0; i < pdfs.Count && !uStop; i++)
                {
                    // Pause: vor der nächsten PDF warten, bis „Fortsetzen“ oder „Abbrechen“
                    if (uPause)
                    {
                        DateTime p0 = DateTime.Now;
                        while (uPause && !uStop) Thread.Sleep(200);
                        pausiert += DateTime.Now - p0;
                        if (uStop) break;
                    }
                    string pdf = pdfs[i];
                    string rest = "";
                    if (i >= 2)
                    {
                        double proDatei = (DateTime.Now - start - pausiert).TotalSeconds / i;
                        double sek = proDatei * (pdfs.Count - i);
                        rest = sek < 60 ? " · noch unter 1 Minute" : sek < 3600 ? " · noch etwa " + Math.Ceiling(sek / 60) + " Minuten" : " · noch etwa " + (sek / 3600).ToString("0.0") + " Stunden";
                    }
                    UMelden("Wandelt um (" + (i + 1) + " von " + pdfs.Count + rest + "): " + Path.GetFileName(pdf), (double)i / pdfs.Count);
                    try
                    {
                        string ziel;
                        if (neben) ziel = Path.ChangeExtension(pdf, ".md");
                        else if (basis != null)
                        {
                            string rel = pdf.Substring(basis.Length).TrimStart('\\', '/');
                            ziel = Path.ChangeExtension(Path.Combine(zielOrdner, rel), ".md");
                        }
                        else ziel = Path.Combine(zielOrdner, Path.GetFileNameWithoutExtension(pdf) + ".md");
                        // schon aktuell? (beim Ordner-Umwandeln überspringen)
                        if (basis != null && File.Exists(Bibliothek.Lang(ziel)) && File.GetLastWriteTimeUtc(Bibliothek.Lang(ziel)) >= File.GetLastWriteTimeUtc(Bibliothek.Lang(pdf))) { ok++; letzte = ziel; continue; }
                        bool ohne;
                        Bibliothek.DateiUmwandeln(pt, pdf, ziel, out ohne);
                        if (ohne) gescannt++;
                        ok++;
                        letzte = ziel;
                        // PDFs außerhalb des Bibliotheksordners gleich durchsuchbar machen
                        bool inBib = bibOrdner.Length > 0 && Path.GetFullPath(pdf).StartsWith(Path.GetFullPath(bibOrdner), StringComparison.OrdinalIgnoreCase);
                        if (indexDa && !inBib)
                        {
                            Bibliothek.Nachtragen(index, pdf, File.ReadAllText(Bibliothek.Lang(ziel), System.Text.Encoding.UTF8));
                            nachgetragen++;
                        }
                    }
                    catch (Exception ex) { fehler.Add(Path.GetFileName(pdf) + ": " + ex.Message); }
                }
                string text = ok + " von " + pdfs.Count + " umgewandelt"
                    + (neben ? " (Markdown liegt neben der PDF)" : " nach " + zielOrdner)
                    + (gescannt > 0 ? ", " + gescannt + " ohne Text (gescannt, dafür wäre Texterkennung nötig)" : "")
                    + (nachgetragen > 0 ? ", " + nachgetragen + " ins Nachschlagewerk aufgenommen" : "")
                    + (uStop ? ", abgebrochen" : "") + "."
                    + (fehler.Count > 0 ? " Fehler: " + string.Join("; ", fehler.GetRange(0, Math.Min(3, fehler.Count)).ToArray()) + (fehler.Count > 3 ? " …" : "") : "");
                string oeffnen = ok > 0 ? (neben && pdfs.Count == 1 ? letzte : (neben ? Path.GetDirectoryName(letzte) : zielOrdner)) : null;
                try
                {
                    BeginInvoke(new Action(delegate
                    {
                        Beschaeftigt(false, false);
                        uPauseKnopf.Visible = uAbbrechen.Visible = uBalken.Visible = false;
                        uLaeuft = false;
                        uFortschritt.ForeColor = fehler.Count > 0 ? Design.Tinte : Design.Gedaempft;
                        uFortschritt.Text = text;
                        NachschlagewerkAnzeigen();
                        Neuordnen();
                        if (oeffnen != null && !uStop)
                        {
                            try { if (File.Exists(oeffnen)) Plattform.TextOeffnen(oeffnen); else Plattform.OrdnerOeffnen(oeffnen); } catch { }
                        }
                    }));
                }
                catch { }
            });
            t.IsBackground = true;
            t.Start();
        }
    }

    // Fortschrittsbalken nach Designvorlage: Bahn in Linienfarbe, Füllung in Akzentfarbe, runde Enden.
    // Anteil -1 = unbekannt (ein Stück läuft hin und her).
    // Schmale Leiste über der Fußzeile: zeigt in jedem Reiter, was das Nachschlagewerk gerade tut
    // (neue Dateien erkannt, liest Datei x von y, Prozent, Restzeit). Klick führt zur Karte.
    class NachschlagewerkLeiste : Control
    {
        string text = "";
        double anteil = -1;
        int lauf;
        readonly System.Windows.Forms.Timer uhr = new System.Windows.Forms.Timer();

        public NachschlagewerkLeiste()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            Dock = DockStyle.Bottom;
            Height = Design.S(40);
            Cursor = Cursors.Hand;
            Visible = false;
            uhr.Interval = 40;
            uhr.Tick += delegate { lauf = (lauf + 2) % 200; Invalidate(); };
        }

        public void Setzen(bool sichtbar, string t, double a)
        {
            t = t ?? "";
            if (sichtbar != Visible) Visible = sichtbar;
            if (t != text || Math.Abs(a - anteil) > 0.0005) { text = t; anteil = a; Invalidate(); }
            uhr.Enabled = Visible && anteil < 0;
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
            g.Clear(Design.Flaeche);
            using (Pen p = new Pen(Design.Linie)) g.DrawLine(p, 0, 0, Width, 0);
            int rand = Design.S(32);
            int bw = Math.Min(Design.S(220), Width / 4);
            int bh = Design.S(8);
            Rectangle bahn = new Rectangle(Width - rand - bw, (Height - bh) / 2, bw, bh);
            using (System.Drawing.Drawing2D.GraphicsPath p = Design.RundRechteck(bahn, bh / 2))
            using (SolidBrush b = new SolidBrush(Design.Linie)) g.FillPath(b, p);
            Rectangle voll;
            if (anteil >= 0) voll = new Rectangle(bahn.X, bahn.Y, Math.Max(bh, (int)(bw * Math.Min(1.0, anteil))), bh);
            else
            {
                int w = Math.Max(bh, bw / 4);
                int pos = lauf < 100 ? lauf : 200 - lauf;
                voll = new Rectangle(bahn.X + (int)((bw - w) * pos / 100.0), bahn.Y, w, bh);
            }
            using (System.Drawing.Drawing2D.GraphicsPath p = Design.RundRechteck(voll, bh / 2))
            using (SolidBrush b = new SolidBrush(Design.Akzent)) g.FillPath(b, p);
            Rectangle schrift = new Rectangle(rand, 0, bahn.X - rand - Design.S(16), Height);
            using (Font f = Design.Schrift(13))
                TextRenderer.DrawText(g, "Nachschlagewerk  ·  " + text, f, schrift, Design.Tinte,
                    TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix);
        }

        protected override void Dispose(bool disposing) { if (disposing) uhr.Dispose(); base.Dispose(disposing); }
    }

    class Fortschrittsbalken : Control
    {
        double anteil = -1;
        int lauf;
        readonly System.Windows.Forms.Timer uhr = new System.Windows.Forms.Timer();

        public Fortschrittsbalken()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            uhr.Interval = 40;
            uhr.Tick += delegate { lauf = (lauf + 2) % 200; Invalidate(); };
        }

        public double Anteil
        {
            get { return anteil; }
            set { anteil = value; uhr.Enabled = value < 0 && Visible; Invalidate(); }
        }

        protected override void OnVisibleChanged(EventArgs e) { base.OnVisibleChanged(e); uhr.Enabled = anteil < 0 && Visible; }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
            g.Clear(Parent != null ? Parent.BackColor : Design.Flaeche);
            int h = Height;
            Rectangle bahn = new Rectangle(0, 0, Width - 1, h - 1);
            using (System.Drawing.Drawing2D.GraphicsPath p = Design.RundRechteck(bahn, h / 2))
            using (SolidBrush b = new SolidBrush(Design.Linie)) g.FillPath(b, p);
            Rectangle voll;
            if (anteil >= 0) voll = new Rectangle(0, 0, Math.Max(h, (int)((Width - 1) * Math.Min(1.0, anteil))), h - 1);
            else
            {
                int w = Math.Max(h, Width / 4);
                int pos = lauf < 100 ? lauf : 200 - lauf;
                voll = new Rectangle((int)((Width - 1 - w) * pos / 100.0), 0, w, h - 1);
            }
            using (System.Drawing.Drawing2D.GraphicsPath p = Design.RundRechteck(voll, h / 2))
            using (SolidBrush b = new SolidBrush(Design.Akzent)) g.FillPath(b, p);
        }

        protected override void Dispose(bool disposing) { if (disposing) uhr.Dispose(); base.Dispose(disposing); }
    }
}

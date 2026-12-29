// OrdnerFenster.cs
// Fenster "Ordner und Programme": zeigt, wo der Starter llama-server.exe,
// die Modelle und Claude Code gefunden hat, und lässt jeden Pfad von Hand
// wählen. "Automatisch" lässt den Starter wieder selbst suchen.
// Gespeichert wird in starter.ini (relativ zum Starter, wenn möglich).

using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Windows.Forms;

namespace ModellStarter
{
    class OrdnerFenster : Form
    {
        class Zeile
        {
            public string Schluessel, Name, Hilfe;
            public bool IstDatei;          // Datei statt Ordner wählen
            public string PruefDatei;      // muss im Ordner liegen (oder null)
            public bool Auto;
            public TextBox Feld;
            public Label Status;
        }

        readonly Konfiguration konfig;
        readonly List<Zeile> zeilen = new List<Zeile>();
        bool laedt;

        static int S(int p) { return Design.S(p); }

        public OrdnerFenster(Konfiguration k, string hinweis)
        {
            konfig = k;
            LinuxAnzeige.Begleiten(this);
            Text = "Ordner und Programme";
            Font = Design.Schrift(14);
            BackColor = Design.Flaeche;
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false;
            MinimizeBox = false;
            ShowInTaskbar = false;
            StartPosition = FormStartPosition.CenterParent;
            try { Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch { }

            TableLayoutPanel t = new TableLayoutPanel();
            t.ColumnCount = 1;
            t.AutoSize = true;
            t.AutoSizeMode = AutoSizeMode.GrowAndShrink;
            t.Padding = new Padding(S(28), S(24), S(28), S(20));
            t.BackColor = Design.Flaeche;

            t.Controls.Add(Design.Text("Ordner und Programme", 22, Design.Tinte, true));
            Label erkl = Design.Text("Der Starter sucht alles selbst, ausgehend von seinem Ordner " + k.ProgrammOrdner
                + ". Findet er etwas nicht, wähle den Pfad hier aus.", 13, Design.Gedaempft, false);
            erkl.MaximumSize = new Size(S(760), 0);
            erkl.Margin = new Padding(0, S(4), 0, S(8));
            t.Controls.Add(erkl);
            if (!string.IsNullOrEmpty(hinweis))
            {
                Label h = Design.Text(hinweis, 14, Design.Schlecht, true);
                h.MaximumSize = new Size(S(760), 0);
                h.Margin = new Padding(0, 0, 0, S(8));
                t.Controls.Add(h);
            }

            Neu(t, "llama_ordner", "llama.cpp-Ordner", "Ordner mit " + Plattform.LlamaServer, false, Plattform.LlamaServer);
            Neu(t, "modelle_ordner", "Modelle", "Ordner mit den .gguf-Dateien (Unterordner werden mitgelesen)", false, null);
            Neu(t, "claude_exe", "Claude Code", Plattform.IstLinux ? "Programm claude" : "claude.exe (oder claude.cmd)", true, null);
            Neu(t, "vorlagen_ordner", "Chat-Vorlagen", "Ordner mit chat_template.jinja (nur für einzelne Modelle nötig)", false, null);
            Neu(t, "claude_daten", "Claude-Daten", "Eigener Einstellungsordner für Claude Code im lokalen Betrieb", false, null);
            Neu(t, "vibe_exe", "Mistral Vibe", "Programm " + Plattform.Vibe + " (nur nötig, wenn du Vibe statt Claude Code nutzt)", true, null);
            Neu(t, "vibe_daten", "Vibe-Daten", "Eigener Einstellungsordner für Mistral Vibe im lokalen Betrieb", false, null);
            Neu(t, "projekte_ordner", "Projekte", "Standard-Arbeitsordner für Claude Code und Vibe", false, null);

            FlowLayoutPanel knoepfe = new FlowLayoutPanel();
            knoepfe.AutoSize = true;
            knoepfe.BackColor = Design.Flaeche;
            knoepfe.Margin = new Padding(0, S(16), 0, 0);
            Knopf speichern = new Knopf("Speichern", KnopfArt.Primaer);
            speichern.Click += delegate { Speichern(); };
            Knopf alleAuto = new Knopf("Alles automatisch", KnopfArt.Sekundaer);
            alleAuto.Click += delegate { foreach (Zeile z in zeilen) z.Auto = true; Aktualisieren(); };
            Knopf abbrechen = new Knopf("Abbrechen", KnopfArt.Sekundaer);
            abbrechen.Click += delegate { DialogResult = DialogResult.Cancel; Close(); };
            knoepfe.Controls.Add(speichern);
            knoepfe.Controls.Add(alleAuto);
            knoepfe.Controls.Add(abbrechen);
            t.Controls.Add(knoepfe);

            Controls.Add(t);
            AutoSize = true;
            AutoSizeMode = AutoSizeMode.GrowAndShrink;
            CancelButton = abbrechen;

            foreach (Zeile z in zeilen) z.Auto = Konfiguration.IstAuto(konfig.Eintraege[z.Schluessel]);
            Aktualisieren();
        }

        void Neu(TableLayoutPanel t, string schluessel, string name, string hilfe, bool datei, string pruef)
        {
            Zeile z = new Zeile();
            z.Schluessel = schluessel; z.Name = name; z.Hilfe = hilfe; z.IstDatei = datei; z.PruefDatei = pruef;

            TableLayoutPanel r = new TableLayoutPanel();
            r.ColumnCount = 4;
            r.RowCount = 2;
            r.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, S(150)));
            r.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, S(420)));
            r.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            r.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            r.AutoSize = true;
            r.BackColor = Design.Flaeche;
            r.Margin = new Padding(0, S(6), 0, S(2));

            Label n = Design.Text(name, 14, Design.Tinte, true);
            n.Margin = new Padding(0, S(12), S(8), 0);
            r.Controls.Add(n, 0, 0);

            z.Feld = new TextBox();
            z.Feld.Font = Design.Schrift(14);
            z.Feld.Width = S(410);
            z.Feld.Margin = new Padding(0, S(10), S(8), 0);
            z.Feld.TextChanged += delegate { if (!laedt) { z.Auto = false; StatusSetzen(z); } };
            r.Controls.Add(z.Feld, 1, 0);

            Knopf waehlen = new Knopf("Wählen …", KnopfArt.Sekundaer);
            waehlen.Click += delegate { Waehlen(z); };
            r.Controls.Add(waehlen, 2, 0);
            Knopf auto = new Knopf("Automatisch", KnopfArt.Sekundaer);
            auto.Click += delegate { z.Auto = true; Aktualisieren(); };
            r.Controls.Add(auto, 3, 0);

            z.Status = Design.Text("", 13, Design.Gedaempft, false);
            z.Status.Margin = new Padding(0, 0, 0, 0);
            r.Controls.Add(z.Status, 1, 1);
            r.SetColumnSpan(z.Status, 3);

            t.Controls.Add(r);
            zeilen.Add(z);
        }

        // Felder neu füllen: automatische Zeilen zeigen, was die Suche findet
        void Aktualisieren()
        {
            foreach (Zeile z in zeilen) konfig.Eintraege[z.Schluessel] = z.Auto ? "auto" : konfig.FuerIni(z.Feld.Text);
            konfig.PfadeBestimmen();
            laedt = true;
            foreach (Zeile z in zeilen) { z.Feld.Text = Aktuell(z); StatusSetzen(z); }
            laedt = false;
        }

        string Aktuell(Zeile z)
        {
            switch (z.Schluessel)
            {
                case "llama_ordner": return konfig.LlamaOrdner;
                case "modelle_ordner": return konfig.ModelleOrdner;
                case "vorlagen_ordner": return konfig.VorlagenOrdner;
                case "claude_exe": return konfig.ClaudeExe;
                case "claude_daten": return konfig.ClaudeDaten;
                case "vibe_exe": return konfig.VibeExe;
                case "vibe_daten": return konfig.VibeDaten;
                default: return konfig.ProjekteOrdner;
            }
        }

        void StatusSetzen(Zeile z)
        {
            string p = konfig.Absolut(z.Feld.Text);
            bool ok;
            string text;
            if (z.IstDatei) { ok = File.Exists(p); text = ok ? "gefunden" : "nicht gefunden"; }
            else if (z.PruefDatei != null) { ok = File.Exists(Path.Combine(p, z.PruefDatei)); text = ok ? z.PruefDatei + " gefunden" : z.PruefDatei + " nicht gefunden"; }
            else if (z.Schluessel == "modelle_ordner")
            {
                int n = 0;
                try { n = Modellliste.Lesen(p).Count; } catch { }
                ok = n > 0;
                text = !Directory.Exists(p) ? "Ordner nicht gefunden" : n + (n == 1 ? " Modell gefunden" : " Modelle gefunden");
            }
            else
            {
                // Daten- und Projektordner legt der Starter bei Bedarf selbst an
                ok = true;
                text = Directory.Exists(p) ? "vorhanden" : "wird bei Bedarf angelegt";
            }
            z.Status.Text = (z.Auto ? "Automatisch · " : "Von Hand · ") + text + " – " + z.Hilfe;
            z.Status.ForeColor = ok ? Design.Gedaempft : Design.Schlecht;
        }

        void Waehlen(Zeile z)
        {
            string jetzt = konfig.Absolut(z.Feld.Text);
            if (z.IstDatei)
            {
                using (OpenFileDialog d = new OpenFileDialog())
                {
                    d.Title = z.Name + " wählen";
                    d.Filter = Plattform.IstLinux ? "Alle Dateien|*"
                        : z.Schluessel == "vibe_exe" ? "Mistral Vibe (vibe.exe)|vibe.exe|Programme (*.exe, *.cmd)|*.exe;*.cmd"
                        : "Claude Code (claude.exe, claude.cmd)|claude.exe;claude.cmd|Programme (*.exe, *.cmd)|*.exe;*.cmd";
                    if (File.Exists(jetzt)) { d.InitialDirectory = Path.GetDirectoryName(jetzt); d.FileName = Path.GetFileName(jetzt); }
                    if (d.ShowDialog(this) != DialogResult.OK) return;
                    z.Auto = false;
                    laedt = true; z.Feld.Text = d.FileName; laedt = false;
                }
            }
            else
            {
                using (FolderBrowserDialog d = new FolderBrowserDialog())
                {
                    d.Description = z.Name + ": " + z.Hilfe;
                    d.ShowNewFolderButton = true;
                    if (Directory.Exists(jetzt)) d.SelectedPath = jetzt;
                    if (d.ShowDialog(this) != DialogResult.OK) return;
                    z.Auto = false;
                    laedt = true; z.Feld.Text = d.SelectedPath; laedt = false;
                }
            }
            StatusSetzen(z);
        }

        void Speichern()
        {
            foreach (Zeile z in zeilen)
                konfig.Eintraege[z.Schluessel] = z.Auto ? "auto" : konfig.FuerIni(konfig.Absolut(z.Feld.Text));
            konfig.PfadeBestimmen();
            try { konfig.Speichern(); }
            catch (Exception ex)
            {
                Hinweisfenster.Show(this, "starter.ini konnte nicht gespeichert werden:\n" + ex.Message, Text,
                    MessageBoxButtons.OK, MessageBoxIcon.Error);
                return;
            }
            DialogResult = DialogResult.OK;
            Close();
        }
    }
}

// Projekte.cs
//   Karte „Projekt“ im Reiter „Claude Code“: Projekte auswählen und wechseln (wie bei Claude im Browser).
//   Ein Projekt ist ein Ordner, in dem Claude Code arbeitet. In der Liste stehen
//     - die Unterordner des Projekte-Ordners (starter.ini projekte_ordner),
//     - Ordner, in denen schon Claude-Code-Sitzungen liefen,
//     - Ordner, die über „Ordner hinzufügen …“ oder per Ziehen dazukamen.
//   Eigene Einträge und ausgeblendete stehen in projekte.ini im Starter-Ordner.

using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Text;
using System.Windows.Forms;

namespace ModellStarter
{
    class ProjektKarte : Karte
    {
        readonly Konfiguration konfig;
        readonly ComboBox wahl;
        readonly Label info;
        bool fuellt;
        string ordner = "";
        List<ClaudeSitzung> sitzungen = new List<ClaudeSitzung>();

        public event Action Gewechselt;   // anderes Projekt gewählt

        static int S(int p) { return Design.S(p); }

        string IniPfad { get { return Path.Combine(konfig.ProgrammOrdner, "projekte.ini"); } }

        public ProjektKarte(Konfiguration k)
        {
            konfig = k;
            Anchor = AnchorStyles.Left | AnchorStyles.Right | AnchorStyles.Top;
            AutoSize = true;
            Titel("Projekt", "Woran Claude Code arbeitet. Jedes Projekt ist ein eigener Ordner mit eigenen Sitzungen. "
                + "Wechseln geht jederzeit, laufende Sitzungen im Reiter „Terminal“ bleiben offen. Du kannst einen Ordner auch einfach auf diese Karte ziehen.");

            wahl = new ComboBox();
            wahl.DropDownStyle = ComboBoxStyle.DropDownList;
            wahl.FlatStyle = FlatStyle.Flat;
            wahl.Font = Design.Schrift(14);
            wahl.Width = S(480);
            wahl.MaxDropDownItems = 20;
            Wahl.SelbstMalen(wahl);
            wahl.Margin = new Padding(0, S(12), 0, 0);
            wahl.SelectedIndexChanged += delegate
            {
                if (fuellt) return;
                Wahl w = wahl.SelectedItem as Wahl;
                if (w == null || PfadGleich(w.Wert, ordner)) return;
                ordner = w.Wert;
                InfoZeigen();
                if (Gewechselt != null) Gewechselt();
            };
            Inhalt.Controls.Add(wahl);

            info = Design.Text("", 13, Design.Gedaempft, false);
            info.Margin = new Padding(0, S(6), 0, 0);
            info.MaximumSize = new Size(S(900), 0);
            Inhalt.Controls.Add(info);

            FlowLayoutPanel reihe = new FlowLayoutPanel();
            reihe.AutoSize = true;
            reihe.WrapContents = true;
            reihe.BackColor = Design.Flaeche;
            reihe.Margin = new Padding(0, S(10), 0, 0);
            Knopf neu = new Knopf("Neues Projekt …", KnopfArt.Sekundaer);
            neu.Margin = new Padding(0, 0, S(8), S(4));
            neu.Click += delegate { NeuesProjekt(); };
            Knopf hinzu = new Knopf("Ordner hinzufügen …", KnopfArt.Sekundaer);
            hinzu.Margin = new Padding(0, 0, S(8), S(4));
            hinzu.Click += delegate { OrdnerHinzufuegen(); };
            Knopf oeffnen = new Knopf(Plattform.IstLinux ? "Ordner öffnen" : "Im Explorer öffnen", KnopfArt.Sekundaer);
            oeffnen.Margin = new Padding(0, 0, S(8), S(4));
            oeffnen.Click += delegate { if (Directory.Exists(ordner)) Plattform.OrdnerOeffnen(ordner); };
            Knopf weg = new Knopf("Aus Liste nehmen", KnopfArt.Sekundaer);
            weg.Margin = new Padding(0, 0, 0, S(4));
            weg.Click += delegate { AusListeNehmen(); };
            new ToolTip().SetToolTip(weg, "Nimmt das Projekt nur aus dieser Liste. Der Ordner und seine Dateien bleiben.");
            reihe.Controls.Add(neu);
            reihe.Controls.Add(hinzu);
            reihe.Controls.Add(oeffnen);
            Knopf export = new Knopf("Als ZIP exportieren …", KnopfArt.Sekundaer);
            export.Margin = new Padding(S(16), 0, S(8), S(4));
            export.Click += delegate { Exportieren(); };
            new ToolTip().SetToolTip(export, "Packt den Projektordner und die Claude-Code-Sitzungen des Projekts in eine ZIP-Datei, zum Mitnehmen auf einen anderen PC.");
            Knopf import = new Knopf("ZIP importieren …", KnopfArt.Sekundaer);
            import.Margin = new Padding(0, 0, 0, S(4));
            import.Click += delegate { Importieren(); };
            new ToolTip().SetToolTip(import, "Holt ein exportiertes Projekt mit seinen Sitzungen herein. Danach geht es mit „Letzte Sitzung fortsetzen“ weiter, wo du auf dem anderen PC aufgehört hast.");
            reihe.Controls.Add(weg);
            reihe.Controls.Add(export);
            reihe.Controls.Add(import);
            umzugKnoepfe = new Knopf[] { export, import };
            Inhalt.Controls.Add(reihe);
        }

        // ---------------------------------------------------------------- Export und Import (ProjektUmzug.cs)

        Knopf[] umzugKnoepfe;
        bool umzugLaeuft;

        void Umzug(string titel, Func<Action<string>, string> arbeit, Action<string> danach)
        {
            if (umzugLaeuft) return;
            umzugLaeuft = true;
            foreach (Knopf k in umzugKnoepfe) k.Enabled = false;
            Cursor = Cursors.WaitCursor;
            Action<string> status = delegate(string t)
            {
                try { BeginInvoke(new Action(delegate { info.Text = t; })); } catch { }
            };
            status(titel + " …");
            System.Threading.Thread th = new System.Threading.Thread(delegate()
            {
                string ergebnis = null, fehler = null;
                try { ergebnis = arbeit(status); }
                catch (Exception ex) { fehler = ex.Message; }
                try
                {
                    BeginInvoke(new Action(delegate
                    {
                        umzugLaeuft = false;
                        foreach (Knopf k in umzugKnoepfe) k.Enabled = true;
                        Cursor = Cursors.Default;
                        InfoZeigen();
                        if (fehler != null)
                            Hinweisfenster.Show(FindForm(), titel + " ging nicht:\n" + fehler, titel, MessageBoxButtons.OK, MessageBoxIcon.Warning);
                        else if (danach != null) danach(ergebnis);
                    }));
                }
                catch { }
            });
            th.IsBackground = true;
            th.Start();
        }

        void Exportieren()
        {
            if (ordner.Length == 0 || !Directory.Exists(ordner))
            {
                Hinweisfenster.Show(FindForm(), "Bitte zuerst ein Projekt wählen, dessen Ordner vorhanden ist.", "Projekt exportieren", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }
            string quelle = ordner;
            using (SaveFileDialog d = new SaveFileDialog())
            {
                d.Title = "Projekt „" + Name(quelle) + "“ exportieren";
                d.Filter = "ZIP-Datei (*.zip)|*.zip";
                d.FileName = Name(quelle) + "-" + DateTime.Now.ToString("yyyy-MM-dd") + ".zip";
                d.InitialDirectory = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
                d.OverwritePrompt = true;
                if (d.ShowDialog(FindForm()) != DialogResult.OK) return;
                string zip = d.FileName;
                Umzug("Projekt exportieren", delegate(Action<string> st) { return ProjektUmzug.Exportieren(konfig, quelle, zip, st); },
                    delegate(string t)
                    {
                        Hinweisfenster.Show(FindForm(), t + "\n\nAuf dem anderen PC: Reiter „Claude Code“, Karte „Projekt“, „ZIP importieren …“.\n"
                            + "Tipp: Claude Code im Projekt vorher beenden, sonst fehlt die letzte Antwort.", "Projekt exportieren", MessageBoxButtons.OK, MessageBoxIcon.Information);
                    });
            }
        }

        void Importieren()
        {
            string zip;
            using (OpenFileDialog d = new OpenFileDialog())
            {
                d.Title = "Exportiertes Projekt importieren";
                d.Filter = "ZIP-Datei (*.zip)|*.zip|Alle Dateien (*.*)|*.*";
                if (d.ShowDialog(FindForm()) != DialogResult.OK) return;
                zip = d.FileName;
            }
            ImportInfo info2;
            try { info2 = ProjektUmzug.Ansehen(zip); }
            catch (Exception ex) { Hinweisfenster.Show(FindForm(), "Die Datei lässt sich nicht importieren:\n" + ex.Message, "Projekt importieren", MessageBoxButtons.OK, MessageBoxIcon.Warning); return; }

            // Ziel: gleicher Ordner wie auf dem anderen PC, wenn es ihn hier gibt; sonst im Projekte-Ordner
            string ziel = info2.AlterPfad.Length > 0 && Directory.Exists(info2.AlterPfad) ? info2.AlterPfad : Path.Combine(konfig.ProjekteOrdner, info2.Name);
            string kopf = "„" + info2.Name + "“" + (info2.Exportiert.Length > 0 ? ", exportiert " + info2.Exportiert : "")
                + ", " + (info2.Sitzungen == 1 ? "1 Sitzung" : info2.Sitzungen + " Sitzungen") + ".\n\n";
            if (Directory.Exists(ziel) && Directory.GetFileSystemEntries(ziel).Length > 0)
            {
                DialogResult r = Hinweisfenster.Show(FindForm(), kopf + "Den Ordner gibt es hier schon:\n" + ziel + "\n\n"
                    + "Ja: abgleichen. Dateien und Sitzungen aus dem ZIP ersetzen ältere Stände hier, neuere hier bleiben.\n"
                    + "Nein: einen anderen Ordner wählen.", "Projekt importieren", MessageBoxButtons.YesNoCancel, MessageBoxIcon.Question);
                if (r == DialogResult.Cancel) return;
                if (r == DialogResult.No)
                {
                    using (FolderBrowserDialog f = new FolderBrowserDialog())
                    {
                        f.Description = "Ordner für das Projekt „" + info2.Name + "“ (am besten ein neuer, leerer Ordner)";
                        f.SelectedPath = konfig.ProjekteOrdner;
                        f.ShowNewFolderButton = true;
                        if (f.ShowDialog(FindForm()) != DialogResult.OK) return;
                        ziel = f.SelectedPath;
                    }
                }
            }
            else if (Hinweisfenster.Show(FindForm(), kopf + "Importieren nach\n" + ziel + " ?", "Projekt importieren", MessageBoxButtons.OKCancel, MessageBoxIcon.Question) != DialogResult.OK) return;

            string zielOrdner = ziel;
            Umzug("Projekt importieren", delegate(Action<string> st) { return ProjektUmzug.Importieren(konfig, zip, zielOrdner, st); },
                delegate(string t)
                {
                    Einblenden(zielOrdner);
                    Merken(zielOrdner);
                    Wechseln(zielOrdner);
                    Hinweisfenster.Show(FindForm(), t + "\n\nIm Reiter „Terminal“ geht es mit „Letzte Sitzung fortsetzen“ weiter.", "Projekt importieren", MessageBoxButtons.OK, MessageBoxIcon.Information);
                });
        }

        // aktueller Projektordner; Setzen nimmt ihn in die Liste auf und wählt ihn
        public string Ordner
        {
            get { return ordner; }
            set
            {
                string v = (value ?? "").Trim();
                if (PfadGleich(v, ordner) && wahl.Items.Count > 0) return;
                ordner = v;
                if (v.Length > 0 && !InListe(v)) Merken(v);
                Fuellen();
            }
        }

        // alle Projekte in der Reihenfolge der Auswahlliste (zuletzt benutzte zuerst)
        public List<string> Liste()
        {
            if (wahl.Items.Count == 0) Fuellen();
            List<string> l = new List<string>();
            foreach (object o in wahl.Items) l.Add(((Wahl)o).Wert);
            return l;
        }

        // Liste neu aufbauen (z. B. nach neuen Sitzungen)
        public void Fuellen()
        {
            try { sitzungen = ClaudeSitzungen.Lesen(konfig); } catch { sitzungen = new List<ClaudeSitzung>(); }
            Dictionary<string, string> ini = Ini();
            List<string> ausgeblendet = Teile(ini, "ausgeblendet");

            // Ordner sammeln, mit letzter Aktivität
            Dictionary<string, DateTime> zuletzt = new Dictionary<string, DateTime>(StringComparer.OrdinalIgnoreCase);
            List<string> reihenfolge = new List<string>();
            Action<string, DateTime> dazu = delegate(string p, DateTime z)
            {
                if (string.IsNullOrEmpty(p)) return;
                p = p.TrimEnd('\\', '/');
                if (p.Length == 0) return;
                if (ausgeblendet.Exists(delegate(string a) { return PfadGleich(a, p); }) && !PfadGleich(p, ordner)) return;
                DateTime alt;
                if (zuletzt.TryGetValue(p, out alt)) { if (z > alt) zuletzt[p] = z; return; }
                zuletzt[p] = z;
                reihenfolge.Add(p);
            };
            foreach (ClaudeSitzung s in sitzungen) if (Directory.Exists(s.Ordner)) dazu(s.Ordner, s.Zeit);
            foreach (string p in Teile(ini, "liste")) if (Directory.Exists(p)) dazu(p, DateTime.MinValue);
            try
            {
                if (Directory.Exists(konfig.ProjekteOrdner))
                    foreach (string d in Directory.GetDirectories(konfig.ProjekteOrdner))
                    {
                        string n = Path.GetFileName(d);
                        if (n.StartsWith(".")) continue;
                        dazu(d, DateTime.MinValue);
                    }
            }
            catch { }
            if (ordner.Length > 0) dazu(ordner, DateTime.MinValue);

            // zuerst die zuletzt benutzten, dann alphabetisch
            reihenfolge.Sort(delegate(string a, string b)
            {
                int c = zuletzt[b].CompareTo(zuletzt[a]);
                return c != 0 ? c : string.Compare(Name(a), Name(b), StringComparison.CurrentCultureIgnoreCase);
            });

            // gleiche Namen unterscheidbar machen
            Dictionary<string, int> namen = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            foreach (string p in reihenfolge) { int n; namen.TryGetValue(Name(p), out n); namen[Name(p)] = n + 1; }

            fuellt = true;
            wahl.BeginUpdate();
            wahl.Items.Clear();
            Wahl gewaehlt = null;
            foreach (string p in reihenfolge)
            {
                string anzeige = Name(p);
                if (namen[anzeige] > 1) anzeige += "  (" + Kurz(Path.GetDirectoryName(p) ?? p, 40) + ")";
                if (PfadGleich(p, konfig.ProjekteOrdner)) anzeige = Name(p) + "  (Projekte-Ordner selbst)";
                Wahl w = new Wahl(p, anzeige);
                wahl.Items.Add(w);
                if (PfadGleich(p, ordner)) gewaehlt = w;
            }
            if (gewaehlt != null) wahl.SelectedItem = gewaehlt;
            wahl.EndUpdate();
            fuellt = false;
            InfoZeigen();
        }

        void InfoZeigen()
        {
            if (ordner.Length == 0) { info.Text = "Noch kein Projekt gewählt."; return; }
            int anzahl = 0; DateTime z = DateTime.MinValue;
            foreach (ClaudeSitzung s in sitzungen)
                if (PfadGleich(s.Ordner, ordner)) { anzahl++; if (s.Zeit > z) z = s.Zeit; }
            StringBuilder t = new StringBuilder(ordner);
            if (!Directory.Exists(ordner)) t.Append("  · Ordner fehlt");
            t.Append("  · " + (anzahl == 0 ? "noch keine Sitzung" : anzahl == 1 ? "1 Sitzung" : anzahl + " Sitzungen"));
            if (anzahl > 0) t.Append(", zuletzt " + z.ToString("dd.MM.yyyy HH:mm"));
            info.Text = t.ToString();
        }

        public void NeuesProjekt()
        {
            string name = Eingabe.Fragen(FindForm(), "Neues Projekt", "Name des Projekts (wird ein Ordner in " + Kurz(konfig.ProjekteOrdner, 40) + "):", "", "Anlegen");
            if (name == null) return;
            name = name.Trim();
            if (name.Length == 0) return;
            if (name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 || name == "." || name == "..")
            {
                Hinweisfenster.Show(FindForm(), "Der Name darf diese Zeichen nicht enthalten: \\ / : * ? \" < > |", "Neues Projekt", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }
            string p = Path.Combine(konfig.ProjekteOrdner, name);
            try { Directory.CreateDirectory(p); }
            catch (Exception ex)
            {
                Hinweisfenster.Show(FindForm(), "Der Ordner ließ sich nicht anlegen:\n" + p + "\n\n" + ex.Message, "Neues Projekt", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }
            Einblenden(p);
            Wechseln(p);
        }

        void OrdnerHinzufuegen()
        {
            using (FolderBrowserDialog d = new FolderBrowserDialog())
            {
                d.Description = "Ordner als Projekt hinzufügen";
                d.SelectedPath = Directory.Exists(ordner) ? ordner : konfig.ProjekteOrdner;
                if (d.ShowDialog(FindForm()) != DialogResult.OK) return;
                Einblenden(d.SelectedPath);
                Merken(d.SelectedPath);
                Wechseln(d.SelectedPath);
            }
        }

        void AusListeNehmen()
        {
            if (ordner.Length == 0) return;
            if (Hinweisfenster.Show(FindForm(), "„" + Name(ordner) + "“ aus der Projektliste nehmen?\n\nDer Ordner und seine Dateien bleiben, frühere Sitzungen auch. "
                + "Über „Ordner hinzufügen …“ kommt das Projekt jederzeit zurück.", "Projekt", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;
            Dictionary<string, string> ini = Ini();
            List<string> liste = Teile(ini, "liste"), aus = Teile(ini, "ausgeblendet");
            string weg = ordner;
            liste.RemoveAll(delegate(string a) { return PfadGleich(a, weg); });
            if (!aus.Exists(delegate(string a) { return PfadGleich(a, weg); })) aus.Add(weg);
            ini["liste"] = string.Join("|", liste.ToArray());
            ini["ausgeblendet"] = string.Join("|", aus.ToArray());
            Speichern(ini);
            ordner = "";
            Fuellen();
            // nächstes Projekt wählen
            string naechstes = wahl.Items.Count > 0 ? ((Wahl)wahl.Items[0]).Wert : konfig.ProjekteOrdner;
            Wechseln(naechstes);
        }

        public void Wechseln(string p)
        {
            ordner = p.TrimEnd('\\', '/');
            Fuellen();
            if (Gewechselt != null) Gewechselt();
        }

        // ---------------------------------------------------------------- projekte.ini

        bool InListe(string p)
        {
            foreach (object o in wahl.Items) if (PfadGleich(((Wahl)o).Wert, p)) return true;
            return false;
        }

        void Merken(string p)
        {
            Dictionary<string, string> ini = Ini();
            List<string> liste = Teile(ini, "liste");
            if (liste.Exists(delegate(string a) { return PfadGleich(a, p); })) return;
            // Unterordner des Projekte-Ordners erscheinen ohnehin
            if (PfadGleich(Path.GetDirectoryName(p.TrimEnd('\\', '/')) ?? "", konfig.ProjekteOrdner)) return;
            liste.Add(p.TrimEnd('\\', '/'));
            ini["liste"] = string.Join("|", liste.ToArray());
            Speichern(ini);
        }

        void Einblenden(string p)
        {
            Dictionary<string, string> ini = Ini();
            List<string> aus = Teile(ini, "ausgeblendet");
            if (aus.RemoveAll(delegate(string a) { return PfadGleich(a, p); }) == 0) return;
            ini["ausgeblendet"] = string.Join("|", aus.ToArray());
            Speichern(ini);
        }

        Dictionary<string, string> Ini()
        {
            try { return IniDatei.Lesen(IniPfad); } catch { return new Dictionary<string, string>(); }
        }

        void Speichern(Dictionary<string, string> ini)
        {
            try
            {
                if (!File.Exists(IniPfad))
                    File.WriteAllText(IniPfad, "# Projektliste des Modell-Starters (liste = eigene Ordner, ausgeblendet = aus der Liste genommen; getrennt mit |)\r\n", new UTF8Encoding(false));
                IniDatei.Schreiben(IniPfad, ini);
            }
            catch { }
        }

        static List<string> Teile(Dictionary<string, string> ini, string schluessel)
        {
            List<string> l = new List<string>();
            string s;
            if (ini.TryGetValue(schluessel, out s))
                foreach (string t in s.Split('|')) if (t.Trim().Length > 0) l.Add(t.Trim());
            return l;
        }

        // ---------------------------------------------------------------- Hilfen

        static string Name(string p)
        {
            string n = Path.GetFileName(p.TrimEnd('\\', '/'));
            return string.IsNullOrEmpty(n) ? p : n;
        }

        static string Kurz(string s, int n) { return s.Length > n ? "…" + s.Substring(s.Length - n + 1) : s; }

        static bool PfadGleich(string a, string b)
        {
            return string.Equals((a ?? "").TrimEnd('\\', '/'), (b ?? "").TrimEnd('\\', '/'), StringComparison.OrdinalIgnoreCase);
        }
    }
}

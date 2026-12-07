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
            reihe.Controls.Add(weg);
            Inhalt.Controls.Add(reihe);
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

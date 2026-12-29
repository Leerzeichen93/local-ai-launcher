// ClaudeSitzungen.cs
// Frühere Sitzungen von Claude Code finden und weiterführen.
//   Claude Code speichert jede Sitzung als Datei <Claude-Daten>\projects\<Projektpfad>\<Sitzungs-ID>.jsonl
//   (hier ist <Claude-Daten> der Ordner claude-daten des Starters, CLAUDE_CONFIG_DIR).
//   Weiterführen: claude --resume <Sitzungs-ID> im Projektordner der Sitzung.
//   Die Sitzung bleibt auch nach dem Beenden von Modell, Server oder Starter erhalten.

using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Text;
using System.Web.Script.Serialization;
using System.Windows.Forms;

namespace ModellStarter
{
    class ClaudeSitzung
    {
        public string Id = "", Datei = "", Ordner = "", Titel = "", ErsteFrage = "";
        public DateTime Zeit;
        public int Fragen;
        public bool Vibe;      // Sitzung von Mistral Vibe (VibeStarter.cs), Datei ist dann ihr Ordner
    }

    static class ClaudeSitzungen
    {
        public static string Wurzel(Konfiguration k) { return Path.Combine(k.ClaudeDaten, "projects"); }

        static string NamenDatei(Konfiguration k) { return Path.Combine(k.ClaudeDaten, "sitzungsnamen.ini"); }

        // Eigene Namen, die im Starter vergeben wurden (Sitzungs-ID = Name)
        public static Dictionary<string, string> Namen(Konfiguration k)
        {
            try { return IniDatei.Lesen(NamenDatei(k)); } catch { return new Dictionary<string, string>(); }
        }

        public static void NameSetzen(Konfiguration k, string id, string name)
        {
            Dictionary<string, string> n = Namen(k);
            if (name.Trim().Length == 0) n.Remove(id); else n[id] = name.Trim().Replace("\r", " ").Replace("\n", " ");
            if (!File.Exists(NamenDatei(k)))
            {
                Directory.CreateDirectory(k.ClaudeDaten);
                File.WriteAllText(NamenDatei(k), "# Namen der Claude-Code-Sitzungen (vom Modell-Starter)\r\n", new UTF8Encoding(false));
            }
            IniDatei.Schreiben(NamenDatei(k), n);
        }

        // Alle Sitzungen von Claude Code und Mistral Vibe, neueste zuerst
        public static List<ClaudeSitzung> Lesen(Konfiguration k)
        {
            List<ClaudeSitzung> l = new List<ClaudeSitzung>();
            string w = Wurzel(k);
            Dictionary<string, string> namen = Namen(k);
            foreach (ClaudeSitzung v in VibeSitzungen.Lesen(k))
            {
                string n;
                if (namen.TryGetValue(v.Id, out n) && n.Length > 0) v.Titel = n;
                l.Add(v);
            }
            foreach (string d in Directory.Exists(w) ? Directory.GetDirectories(w) : new string[0])
            {
                string[] dateien;
                try { dateien = Directory.GetFiles(d, "*.jsonl"); } catch { continue; }
                foreach (string f in dateien)
                {
                    ClaudeSitzung s = Lesen(f);
                    if (s == null || s.Fragen == 0) continue;
                    string n;
                    if (namen.TryGetValue(s.Id, out n) && n.Length > 0) s.Titel = n;
                    l.Add(s);
                }
            }
            l.Sort(delegate(ClaudeSitzung a, ClaudeSitzung b) { return b.Zeit.CompareTo(a.Zeit); });
            return l;
        }

        static ClaudeSitzung Lesen(string datei)
        {
            ClaudeSitzung s = new ClaudeSitzung();
            s.Datei = datei;
            s.Id = Path.GetFileNameWithoutExtension(datei);
            try { s.Zeit = File.GetLastWriteTime(datei); } catch { }
            JavaScriptSerializer json = new JavaScriptSerializer();
            json.MaxJsonLength = int.MaxValue;
            string zusammenfassung = null, eigenerTitel = null;
            try
            {
                using (FileStream fs = new FileStream(datei, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                using (StreamReader r = new StreamReader(fs, Encoding.UTF8))
                {
                    string zeile;
                    while ((zeile = r.ReadLine()) != null)
                    {
                        // nur Zeilen ansehen, die etwas Brauchbares enthalten (schneller bei großen Dateien)
                        bool user = zeile.Contains("\"user\"");
                        bool titel = zeile.Contains("\"summary\"") || zeile.Contains("\"customTitle\"") || zeile.Contains("\"custom-title\"");
                        if (!user && !titel && s.Ordner.Length > 0) continue;
                        Dictionary<string, object> d;
                        try { d = json.DeserializeObject(zeile) as Dictionary<string, object>; } catch { continue; }
                        if (d == null) continue;
                        object o;
                        if (s.Ordner.Length == 0 && d.TryGetValue("cwd", out o) && o is string) s.Ordner = (string)o;
                        string typ = d.TryGetValue("type", out o) ? o as string : null;
                        if (typ == "summary" && d.TryGetValue("summary", out o) && o is string) zusammenfassung = (string)o;
                        if (d.TryGetValue("customTitle", out o) && o is string && ((string)o).Length > 0) eigenerTitel = (string)o;
                        if (typ != "user") continue;
                        if (d.TryGetValue("isMeta", out o) && o is bool && (bool)o) continue;
                        if (d.TryGetValue("isSidechain", out o) && o is bool && (bool)o) continue;
                        string text = NachrichtText(d);
                        if (text == null) continue;   // Werkzeug-Ergebnisse usw.
                        text = text.Trim();
                        if (text.Length == 0 || text.StartsWith("<")) continue;   // Befehle, Systemhinweise
                        s.Fragen++;
                        if (s.ErsteFrage.Length == 0) s.ErsteFrage = text;
                    }
                }
            }
            catch { return null; }
            s.Titel = eigenerTitel ?? zusammenfassung ?? Kurz(s.ErsteFrage, 90);
            if (s.Titel.Length == 0) s.Titel = "(ohne Titel)";
            return s;
        }

        static string NachrichtText(Dictionary<string, object> d)
        {
            object o;
            Dictionary<string, object> m = d.TryGetValue("message", out o) ? o as Dictionary<string, object> : null;
            if (m == null || !m.TryGetValue("content", out o)) return null;
            if (o is string) return (string)o;
            object[] teile = o as object[];
            if (teile == null) { System.Collections.ArrayList al = o as System.Collections.ArrayList; if (al != null) teile = al.ToArray(); }
            if (teile == null) return null;
            StringBuilder sb = new StringBuilder();
            foreach (object t in teile)
            {
                Dictionary<string, object> td = t as Dictionary<string, object>;
                if (td == null) continue;
                object typ, tx;
                if (td.TryGetValue("type", out typ) && "tool_result".Equals(typ)) return null;
                if (td.TryGetValue("type", out typ) && "text".Equals(typ) && td.TryGetValue("text", out tx) && tx is string) sb.Append((string)tx).Append(' ');
            }
            return sb.Length > 0 ? sb.ToString() : null;
        }

        public static string Kurz(string t, int max)
        {
            t = (t ?? "").Replace("\r", " ").Replace("\n", " ").Trim();
            while (t.Contains("  ")) t = t.Replace("  ", " ");
            return t.Length > max ? t.Substring(0, max).TrimEnd() + " …" : t;
        }

        // Sitzung löschen: Datei in den Papierkorb-Ordner des Starters verschieben (rückholbar)
        public static void Loeschen(Konfiguration k, ClaudeSitzung s)
        {
            string ziel = Path.Combine(s.Vibe ? k.VibeDaten : k.ClaudeDaten, "sitzungen-geloescht");
            Directory.CreateDirectory(ziel);
            if (s.Vibe)
            {
                Directory.Move(s.Datei, Path.Combine(ziel, s.Id + "__" + DateTime.Now.ToString("yyyyMMdd-HHmmss")));
                return;
            }
            string z = Path.Combine(ziel, Path.GetFileName(Path.GetDirectoryName(s.Datei)) + "__" + Path.GetFileName(s.Datei));
            if (File.Exists(z)) File.Delete(z);
            File.Move(s.Datei, z);
        }

        public static string ZeitText(DateTime t)
        {
            DateTime heute = DateTime.Today;
            if (t.Date == heute) return "heute " + t.ToString("HH:mm", CultureInfo.InvariantCulture);
            if (t.Date == heute.AddDays(-1)) return "gestern " + t.ToString("HH:mm", CultureInfo.InvariantCulture);
            return t.ToString("dd.MM.yyyy HH:mm", CultureInfo.InvariantCulture);
        }
    }

    // ==================================================================== Karte „Frühere Sitzungen“ im Reiter Claude Code

    class SitzungsKarte : Karte
    {
        readonly Konfiguration konfig;
        readonly TableLayoutPanel liste;
        readonly TextBox suche;
        readonly Schalter nurProjekt;
        readonly Label hinweis;
        int anzahl = 12;

        public Func<string> Projektordner;
        public event Action<ClaudeSitzung> Weiterfuehren;
        public event Action LetzteFortsetzen;
        public event Action Gewachsen;

        static int S(int p) { return Design.S(p); }

        public SitzungsKarte(Konfiguration k)
        {
            konfig = k;
            Anchor = AnchorStyles.Left | AnchorStyles.Right | AnchorStyles.Top;
            AutoSize = true;
            Titel("Frühere Sitzungen", "Hier machst du mit einer alten Unterhaltung weiter, auch nach einem Neustart von Modell oder Starter. Claude Code oder Vibe bekommt den ganzen bisherigen Verlauf wieder mit.");

            FlowLayoutPanel r = new FlowLayoutPanel();
            r.AutoSize = true;
            r.WrapContents = true;
            r.BackColor = Design.Flaeche;
            r.Margin = new Padding(0, 0, 0, S(10));
            Knopf letzte = new Knopf("Letzte im Projekt fortsetzen", KnopfArt.Primaer);
            letzte.Margin = new Padding(0, 0, S(8), 0);
            letzte.Click += delegate { if (LetzteFortsetzen != null) LetzteFortsetzen(); };
            Knopf neu = new Knopf("Liste neu laden", KnopfArt.Sekundaer);
            neu.Margin = new Padding(0, 0, S(16), 0);
            neu.Click += delegate { Aktualisieren(); };
            suche = new TextBox();
            suche.Font = Design.Schrift(14);
            suche.Width = S(220);
            suche.Margin = new Padding(0, S(9), S(12), 0);
            suche.TextChanged += delegate { Aktualisieren(); };
            nurProjekt = new Schalter("Nur dieses Projekt");
            nurProjekt.Checked = true;
            nurProjekt.Margin = new Padding(0, S(8), 0, 0);
            nurProjekt.CheckedChanged += delegate { Aktualisieren(); };
            Label sl = Design.Text("Suchen", 14, Design.Gedaempft, false);
            sl.Margin = new Padding(0, S(11), S(6), 0);
            r.Controls.Add(letzte);
            r.Controls.Add(neu);
            r.Controls.Add(sl);
            r.Controls.Add(suche);
            r.Controls.Add(nurProjekt);
            Inhalt.Controls.Add(r);

            liste = new TableLayoutPanel();
            liste.ColumnCount = 1;
            liste.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            liste.AutoSize = true;
            liste.Dock = DockStyle.Top;
            liste.BackColor = Design.Flaeche;
            Inhalt.Controls.Add(liste);
            hinweis = Design.Text("", 13, Design.Gedaempft, false);
            hinweis.Margin = new Padding(0, S(6), 0, 0);
            hinweis.Cursor = Cursors.Hand;
            hinweis.Click += delegate { anzahl += 20; Aktualisieren(); };
            Inhalt.Controls.Add(hinweis);
        }

        public void Aktualisieren()
        {
            List<ClaudeSitzung> alle;
            try { alle = ClaudeSitzungen.Lesen(konfig); } catch { alle = new List<ClaudeSitzung>(); }
            string pf = Projektordner != null ? (Projektordner() ?? "").TrimEnd('\\', '/') : "";
            string such = suche.Text.Trim();
            List<ClaudeSitzung> l = alle.FindAll(delegate(ClaudeSitzung s)
            {
                if (nurProjekt.Checked && !string.Equals(s.Ordner.TrimEnd('\\', '/'), pf, StringComparison.OrdinalIgnoreCase)) return false;
                if (such.Length > 0 && s.Titel.IndexOf(such, StringComparison.OrdinalIgnoreCase) < 0
                    && s.ErsteFrage.IndexOf(such, StringComparison.OrdinalIgnoreCase) < 0
                    && s.Ordner.IndexOf(such, StringComparison.OrdinalIgnoreCase) < 0) return false;
                return true;
            });

            liste.SuspendLayout();
            foreach (Control c in liste.Controls) c.Dispose();
            liste.Controls.Clear();
            if (l.Count == 0)
                liste.Controls.Add(Design.Text(alle.Count == 0 ? "Noch keine Sitzungen. Sie erscheinen hier, sobald Claude Code oder Vibe einmal mit dem Starter gearbeitet hat." : "Keine Sitzung passt.", 14, Design.Gedaempft, false));
            for (int i = 0; i < l.Count && i < anzahl; i++) liste.Controls.Add(Zeile(l[i]));
            liste.ResumeLayout();
            hinweis.Text = l.Count > anzahl ? (l.Count - anzahl) + " ältere Sitzungen. Hier klicken für mehr." : (l.Count > 0 ? l.Count + " Sitzungen" : "");
            if (Gewachsen != null) Gewachsen();
        }

        // Text in einer Zeile, zu lang = „…“
        static void EineZeile(Label l, int hoehe)
        {
            l.AutoSize = false;
            l.MaximumSize = Size.Empty;
            l.AutoEllipsis = true;
            l.Dock = DockStyle.Fill;
            l.Height = S(hoehe);
        }

        Control Zeile(ClaudeSitzung s)
        {
            ClaudeSitzung diese = s;
            TableLayoutPanel z = new TableLayoutPanel();
            z.ColumnCount = 4;
            z.RowCount = 2;
            z.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            z.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            z.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            z.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            z.AutoSize = true;
            z.Dock = DockStyle.Top;
            z.BackColor = Design.Flaeche;
            z.Margin = new Padding(0, S(4), 0, S(10));
            Label t = Design.Text(ClaudeSitzungen.Kurz(s.Titel, 70), 14, Design.Tinte, true);
            EineZeile(t, 24);
            z.Controls.Add(t, 0, 0);
            string ort = s.Ordner.Length > 50 ? "…" + s.Ordner.Substring(s.Ordner.Length - 49) : s.Ordner;
            Label u = Design.Text(ClaudeSitzungen.ZeitText(s.Zeit) + "  ·  " + (s.Vibe ? "Mistral Vibe" : "Claude Code  ·  " + s.Fragen + (s.Fragen == 1 ? " Frage" : " Fragen")) + "  ·  " + ort, 13, Design.Gedaempft, false);
            EineZeile(u, 20);
            z.Controls.Add(u, 0, 1);
            Knopf w = new Knopf("Weiterführen", KnopfArt.Sekundaer);
            w.Margin = new Padding(S(8), 0, S(8), 0);
            w.Click += delegate { if (Weiterfuehren != null) Weiterfuehren(diese); };
            z.Controls.Add(w, 1, 0);
            z.SetRowSpan(w, 2);
            Knopf n = new Knopf("Umbenennen", KnopfArt.Sekundaer);
            n.Margin = new Padding(0, 0, S(8), 0);
            n.Click += delegate
            {
                string neu = Eingabe.Fragen(FindForm(), "Sitzung umbenennen", "Name der Sitzung (nur für die Liste im Starter):", diese.Titel);
                if (neu == null) return;
                try { ClaudeSitzungen.NameSetzen(konfig, diese.Id, neu); } catch { }
                Aktualisieren();
            };
            z.Controls.Add(n, 2, 0);
            z.SetRowSpan(n, 2);
            Knopf x = new Knopf("Löschen", KnopfArt.Sekundaer);
            x.Click += delegate
            {
                if (Hinweisfenster.Show(FindForm(), "Sitzung „" + ClaudeSitzungen.Kurz(diese.Titel, 60) + "“ löschen?\n\nSie wird in den Ordner " + (diese.Vibe ? "vibe-daten" : "claude-daten") + Path.DirectorySeparatorChar + "sitzungen-geloescht verschoben und lässt sich von dort zurückholen.",
                    "Frühere Sitzungen", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;
                try { ClaudeSitzungen.Loeschen(konfig, diese); }
                catch (Exception ex) { Hinweisfenster.Show(FindForm(), "Ging nicht (läuft die Sitzung noch?): " + ex.Message, "Frühere Sitzungen", MessageBoxButtons.OK, MessageBoxIcon.Warning); }
                Aktualisieren();
            };
            z.Controls.Add(x, 3, 0);
            z.SetRowSpan(x, 2);
            return z;
        }
    }

    // Kleines Eingabefenster (Name eingeben)
    static class Eingabe
    {
        public static string Fragen(IWin32Window besitzer, string titel, string frage, string vorgabe)
        {
            return Fragen(besitzer, titel, frage, vorgabe, "Speichern");
        }

        public static string Fragen(IWin32Window besitzer, string titel, string frage, string vorgabe, string knopf)
        {
            using (Form f = new Form())
            {
                LinuxAnzeige.Begleiten(f);
                f.Text = titel;
                f.FormBorderStyle = FormBorderStyle.FixedDialog;
                f.MinimizeBox = f.MaximizeBox = false;
                f.StartPosition = FormStartPosition.CenterParent;
                f.BackColor = Design.Flaeche;
                f.Font = Design.Schrift(14);
                f.ClientSize = new Size(Design.S(520), Design.S(170));
                Label l = Design.Text(frage, 14, Design.Tinte, false);
                l.Location = new Point(Design.S(20), Design.S(18));
                TextBox t = new TextBox();
                t.Font = Design.Schrift(14);
                t.Text = vorgabe ?? "";
                t.SetBounds(Design.S(20), Design.S(50), Design.S(480), Design.S(30));
                Knopf ok = new Knopf(knopf, KnopfArt.Primaer);
                ok.Location = new Point(Design.S(20), Design.S(100));
                ok.Click += delegate { f.DialogResult = DialogResult.OK; };
                Knopf ab = new Knopf("Abbrechen", KnopfArt.Sekundaer);
                ab.Location = new Point(Design.S(170), Design.S(100));
                ab.Click += delegate { f.DialogResult = DialogResult.Cancel; };
                f.Controls.Add(l); f.Controls.Add(t); f.Controls.Add(ok); f.Controls.Add(ab);
                f.AcceptButton = ok; f.CancelButton = ab;
                return f.ShowDialog(besitzer) == DialogResult.OK ? t.Text : null;
            }
        }
    }
}

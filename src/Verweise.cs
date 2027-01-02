// Verweise.cs
// Anklickbare Links in allen Texten des Starters:
//   Webadressen (https://…, github.com/…) öffnen den Browser,
//   Ordner- und Dateipfade (C:\…\starter, werkzeuge\poppler, /home/…) öffnen den Explorer bzw. Dateimanager.
//   VerweisText: Beschriftung, die Links selbst erkennt (Design.Text liefert immer eine).
//   Hinweisfenster.Show: wie MessageBox.Show; enthält der Text Links, erscheint ein eigenes Fenster mit Links.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Media;
using System.Text.RegularExpressions;
using System.Windows.Forms;

namespace ModellStarter
{
    static class Verweise
    {
        // Ordner, gegen die kurze Pfade wie „werkzeuge\poppler“ aufgelöst werden (Starter-Ordner, Ordner darüber)
        public static readonly List<string> Grundordner = new List<string>();

        static readonly Regex Muster = new Regex(
            @"(?<url>(?:https?://|www\.)[^\s""“”„<>]+|\b(?:[a-z0-9-]+\.)+(?:com|org|net|de|io|ai|dev|app)(?:/[^\s""“”„<>]*)?)"
            + @"|(?<win>\b[A-Za-z]:\\(?:[^\\/:*?""<>|\r\n“”„]+?\\)*[^\\/:*?""<>|\r\n\s“”„]*)"
            + @"|(?<unix>(?<![\w.])/(?:tmp|home|usr|opt|mnt|root|etc|var|media)/[^\s""“”„<>]*)"
            + @"|(?<rel>(?<![\w.:\\/-])[A-Za-z][\w.-]*(?:\\[\w.-]+)+)",
            RegexOptions.Compiled | RegexOptions.IgnoreCase);

        public class Treffer { public int Start, Laenge; public string Ziel; }

        public static List<Treffer> Finden(string text)
        {
            List<Treffer> l = new List<Treffer>();
            if (string.IsNullOrEmpty(text)) return l;
            foreach (Match m in Muster.Matches(text))
            {
                string t = m.Value;
                // Satzzeichen am Ende gehören nicht dazu
                while (t.Length > 0 && ".,;:!?)“”\"'’…".IndexOf(t[t.Length - 1]) >= 0) t = t.Substring(0, t.Length - 1);
                if (t.Length < 4) continue;
                string ziel = null;
                if (m.Groups["url"].Success)
                {
                    if (t.EndsWith("/")) { }
                    ziel = t.StartsWith("http", StringComparison.OrdinalIgnoreCase) ? t : "https://" + t;
                }
                else if (m.Groups["win"].Success || m.Groups["unix"].Success)
                {
                    if (t.EndsWith(":\\") && t.Length <= 3) continue;
                    ziel = t;
                }
                else if (m.Groups["rel"].Success)
                {
                    ziel = Aufloesen(t);
                    if (ziel == null) continue;   // nur verlinken, was es (fast) gibt
                }
                if (ziel == null) continue;
                Treffer x = new Treffer();
                x.Start = m.Index; x.Laenge = t.Length; x.Ziel = ziel;
                l.Add(x);
            }
            return l;
        }

        static string Aufloesen(string rel)
        {
            string r = rel.Replace('\\', Path.DirectorySeparatorChar);
            foreach (string g in Grundordner)
            {
                try
                {
                    string p = Path.Combine(g, r);
                    if (File.Exists(p) || Directory.Exists(p) || Directory.Exists(Path.GetDirectoryName(p))) return p;
                }
                catch { }
            }
            return null;
        }

        // Link öffnen: Webadresse im Browser, Datei im Explorer markiert, Ordner im Explorer;
        // fehlt der Ordner, den nächsten vorhandenen darüber
        public static void Oeffnen(string ziel)
        {
            try
            {
                if (ziel.StartsWith("http", StringComparison.OrdinalIgnoreCase)) { Plattform.Oeffnen(ziel); return; }
                if (Directory.Exists(ziel)) { Plattform.OrdnerOeffnen(ziel); return; }
                if (File.Exists(ziel))
                {
                    if (Plattform.IstLinux) Plattform.OrdnerOeffnen(Path.GetDirectoryName(ziel));
                    else Process.Start("explorer.exe", "/select,\"" + ziel + "\"");
                    return;
                }
                string d = ziel;
                while (!string.IsNullOrEmpty(d) && !Directory.Exists(d)) d = Path.GetDirectoryName(d);
                if (!string.IsNullOrEmpty(d)) Plattform.OrdnerOeffnen(d);
            }
            catch { }
        }
    }

    // Beschriftung mit automatisch erkannten Links
    // Rechtsklick-Menü zum Kopieren für Textfelder und Beschriftungen
    static class Kopiermenue
    {
        // Lese-Felder (Chat, Log, Mitlesen): Kopieren, Alles markieren, Alles kopieren; Strg+C geht ohnehin
        public static void Fuer(TextBoxBase feld)
        {
            ContextMenuStrip m = new ContextMenuStrip();
            ToolStripMenuItem kopieren = new ToolStripMenuItem("Kopieren", null, delegate
            {
                if (feld.SelectionLength > 0) feld.Copy(); else Setzen(feld.Text);
            });
            kopieren.ShortcutKeyDisplayString = "Strg+C";
            m.Items.Add(kopieren);
            m.Items.Add(new ToolStripMenuItem("Alles kopieren", null, delegate { Setzen(feld.Text); }));
            ToolStripMenuItem alles = new ToolStripMenuItem("Alles markieren", null, delegate { feld.Focus(); feld.SelectAll(); });
            alles.ShortcutKeyDisplayString = "Strg+A";
            m.Items.Add(alles);
            m.Opening += delegate { kopieren.Text = feld.SelectionLength > 0 ? "Markierung kopieren" : "Text kopieren"; };
            feld.ContextMenuStrip = m;
            feld.KeyDown += delegate(object o, KeyEventArgs e) { if (e.Control && e.KeyCode == Keys.A) { feld.SelectAll(); e.SuppressKeyPress = true; } };
        }

        public static void Setzen(string text)
        {
            if (string.IsNullOrEmpty(text)) return;
            try { Clipboard.SetText(text.Replace("\r\n", "\n").Replace("\n", Environment.NewLine)); } catch { }
        }

        // ein gemeinsames Menü für alle Beschriftungen (Meldungen, Fehler, Hinweise)
        static ContextMenuStrip beschriftung;
        public static ContextMenuStrip Beschriftung
        {
            get
            {
                if (beschriftung == null)
                {
                    beschriftung = new ContextMenuStrip();
                    beschriftung.Items.Add(new ToolStripMenuItem("Text kopieren", null, delegate
                    {
                        Control c = beschriftung.SourceControl;
                        if (c != null) Setzen(c.Text);
                    }));
                }
                return beschriftung;
            }
        }
    }

    // Merkt sich die berechneten Größen einer Beschriftung. Mono fragt beim Anordnen einer Seite dutzende Male
    // nach und misst den Text sonst jedes Mal neu; lange Seiten blieben dadurch sekundenlang leer.
    class TextMasse
    {
        readonly Dictionary<Size, Size> bekannt = new Dictionary<Size, Size>();
        string text; Font schrift; Size grenze; Padding rand;

        public bool Bekannt(Label l, Size vorschlag, out Size groesse)
        {
            if (l.Text != text || l.Font != schrift || l.MaximumSize != grenze || l.Padding != rand)
            {
                text = l.Text; schrift = l.Font; grenze = l.MaximumSize; rand = l.Padding;
                bekannt.Clear();
            }
            return bekannt.TryGetValue(vorschlag, out groesse);
        }

        public void Merken(Size vorschlag, Size groesse)
        {
            if (bekannt.Count > 50) bekannt.Clear();
            bekannt[vorschlag] = groesse;
        }
    }

    // Lange Beschriftung ohne Links (nur Linux, siehe Design.Text)
    class LangerText : Label
    {
        readonly TextMasse masse = new TextMasse();
        public override Size GetPreferredSize(Size vorschlag)
        {
            Size s;
            if (!Plattform.IstLinux) return base.GetPreferredSize(vorschlag);
            if (!masse.Bekannt(this, vorschlag, out s)) masse.Merken(vorschlag, s = base.GetPreferredSize(vorschlag));
            return s;
        }
    }

    class VerweisText : LinkLabel
    {
        readonly TextMasse masse = new TextMasse();
        public override Size GetPreferredSize(Size vorschlag)
        {
            Size s;
            if (!Plattform.IstLinux) return base.GetPreferredSize(vorschlag);
            if (!masse.Bekannt(this, vorschlag, out s)) masse.Merken(vorschlag, s = base.GetPreferredSize(vorschlag));
            return s;
        }

        public VerweisText()
        {
            ContextMenuStrip = Kopiermenue.Beschriftung;
            LinkBehavior = LinkBehavior.AlwaysUnderline;
            LinkClicked += delegate(object o, LinkLabelLinkClickedEventArgs e)
            {
                string z = e.Link.LinkData as string;
                if (z != null) Verweise.Oeffnen(z);
            };
        }

        protected override void OnTextChanged(EventArgs e)
        {
            base.OnTextChanged(e);
            LinksSetzen();
        }

        protected override void SetBoundsCore(int x, int y, int width, int height, BoundsSpecified specified)
        {
            // Mono vermisst den Text auch dann neu, wenn sich gar nichts ändert
            if (Plattform.IstLinux && IsHandleCreated && x == Left && y == Top && width == Width && height == Height) return;
            base.SetBoundsCore(x, y, width, height, specified);
        }

        protected override void OnForeColorChanged(EventArgs e)
        {
            base.OnForeColorChanged(e);
            Farben();
        }

        void Farben()
        {
            // auf Navy (heller Text) die Akzentfarbe, auf Weiß die dunklere Akzent-Textfarbe
            bool hell = ForeColor.GetBrightness() > 0.7f;
            LinkColor = VisitedLinkColor = hell ? Design.Akzent : Design.AkzentText;
            ActiveLinkColor = hell ? Design.Weiss : Design.Navy;
        }

        void LinksSetzen()
        {
            Links.Clear();
            List<Verweise.Treffer> t = Verweise.Finden(Text);
            foreach (Verweise.Treffer x in t)
            {
                try { Links.Add(x.Start, x.Laenge, x.Ziel); } catch { }
            }
            Farben();
        }
    }

    // Ersatz für MessageBox.Show: ohne Links das normale Windows-Fenster, mit Links ein eigenes mit anklickbaren Verweisen
    static class Hinweisfenster
    {
        public static DialogResult Show(string text) { return Show(null, text, "Modell-Starter", MessageBoxButtons.OK, MessageBoxIcon.None); }
        public static DialogResult Show(string text, string titel) { return Show(null, text, titel, MessageBoxButtons.OK, MessageBoxIcon.None); }
        public static DialogResult Show(string text, string titel, MessageBoxButtons k) { return Show(null, text, titel, k, MessageBoxIcon.None); }
        public static DialogResult Show(string text, string titel, MessageBoxButtons k, MessageBoxIcon s) { return Show(null, text, titel, k, s); }
        public static DialogResult Show(IWin32Window b, string text) { return Show(b, text, "Modell-Starter", MessageBoxButtons.OK, MessageBoxIcon.None); }
        public static DialogResult Show(IWin32Window b, string text, string titel) { return Show(b, text, titel, MessageBoxButtons.OK, MessageBoxIcon.None); }
        public static DialogResult Show(IWin32Window b, string text, string titel, MessageBoxButtons k) { return Show(b, text, titel, k, MessageBoxIcon.None); }

        public static DialogResult Show(IWin32Window besitzer, string text, string titel, MessageBoxButtons knoepfe, MessageBoxIcon symbol)
        {
            // Linux: immer das eigene Fenster (Monos Meldungsfenster hat englische Knöpfe und passt nicht ins Design)
            if (Verweise.Finden(text).Count == 0 && !Plattform.IstLinux)
                return besitzer != null ? MessageBox.Show(besitzer, text, titel, knoepfe, symbol) : MessageBox.Show(text, titel, knoepfe, symbol);

            using (Form f = new Form())
            {
                LinuxAnzeige.Begleiten(f);
                f.Text = titel;
                f.FormBorderStyle = FormBorderStyle.FixedDialog;
                f.MinimizeBox = f.MaximizeBox = false;
                f.ShowInTaskbar = besitzer == null;
                f.StartPosition = besitzer != null ? FormStartPosition.CenterParent : FormStartPosition.CenterScreen;
                f.BackColor = Design.Flaeche;
                f.AutoSize = true;
                f.AutoSizeMode = AutoSizeMode.GrowAndShrink;
                f.Padding = new Padding(Design.S(20));
                f.KeyPreview = true;

                TableLayoutPanel t = new TableLayoutPanel();
                t.AutoSize = true;
                t.ColumnCount = 2;
                t.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
                t.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
                t.BackColor = Design.Flaeche;
                Icon ic = Symbol(symbol);
                if (ic != null)
                {
                    PictureBox p = new PictureBox();
                    p.Image = ic.ToBitmap();
                    p.SizeMode = PictureBoxSizeMode.AutoSize;
                    p.Margin = new Padding(0, 0, Design.S(14), 0);
                    t.Controls.Add(p, 0, 0);
                }
                VerweisText l = new VerweisText();
                l.AutoSize = true;
                l.MaximumSize = new Size(Design.S(560), 0);
                l.Font = Design.Schrift(14);
                l.ForeColor = Design.Tinte;
                l.Text = text;
                l.Margin = new Padding(0, Design.S(4), 0, Design.S(18));
                t.Controls.Add(l, 1, 0);

                FlowLayoutPanel r = new FlowLayoutPanel();
                r.AutoSize = true;
                r.FlowDirection = FlowDirection.RightToLeft;
                r.Dock = DockStyle.Fill;
                r.BackColor = Design.Flaeche;
                r.Margin = new Padding(0);
                List<KeyValuePair<string, DialogResult>> k = Knoepfe(knoepfe);
                Knopf erster = null;
                for (int i = k.Count - 1; i >= 0; i--)
                {
                    Knopf b = new Knopf(k[i].Key, i == 0 ? KnopfArt.Primaer : KnopfArt.Sekundaer);
                    b.DialogResult = k[i].Value;
                    b.Margin = new Padding(Design.S(8), 0, 0, 0);
                    r.Controls.Add(b);
                    if (i == 0) erster = b;
                }
                t.Controls.Add(r, 0, 1);
                t.SetColumnSpan(r, 2);
                f.Controls.Add(t);
                f.AcceptButton = erster;
                DialogResult abbruch = k[k.Count - 1].Value;
                if (k.Count > 1 || abbruch == DialogResult.OK)
                {
                    Button c = new Button(); c.DialogResult = abbruch; c.Size = new Size(0, 0); c.TabStop = false;
                    f.Controls.Add(c); f.CancelButton = c;
                }
                // Strg+C kopiert den Text wie bei Windows-Meldungen
                f.KeyDown += delegate(object o, KeyEventArgs e) { if (e.Control && e.KeyCode == Keys.C) try { Clipboard.SetText(titel + "\r\n\r\n" + text); } catch { } };
                f.Shown += delegate { if (erster != null) erster.Focus(); Ton(symbol); };
                return besitzer != null ? f.ShowDialog(besitzer) : f.ShowDialog();
            }
        }

        static List<KeyValuePair<string, DialogResult>> Knoepfe(MessageBoxButtons k)
        {
            List<KeyValuePair<string, DialogResult>> l = new List<KeyValuePair<string, DialogResult>>();
            switch (k)
            {
                case MessageBoxButtons.OKCancel: l.Add(P("OK", DialogResult.OK)); l.Add(P("Abbrechen", DialogResult.Cancel)); break;
                case MessageBoxButtons.YesNo: l.Add(P("Ja", DialogResult.Yes)); l.Add(P("Nein", DialogResult.No)); break;
                case MessageBoxButtons.YesNoCancel: l.Add(P("Ja", DialogResult.Yes)); l.Add(P("Nein", DialogResult.No)); l.Add(P("Abbrechen", DialogResult.Cancel)); break;
                case MessageBoxButtons.RetryCancel: l.Add(P("Wiederholen", DialogResult.Retry)); l.Add(P("Abbrechen", DialogResult.Cancel)); break;
                case MessageBoxButtons.AbortRetryIgnore: l.Add(P("Abbrechen", DialogResult.Abort)); l.Add(P("Wiederholen", DialogResult.Retry)); l.Add(P("Ignorieren", DialogResult.Ignore)); break;
                default: l.Add(P("OK", DialogResult.OK)); break;
            }
            return l;
        }

        static KeyValuePair<string, DialogResult> P(string a, DialogResult b) { return new KeyValuePair<string, DialogResult>(a, b); }

        static Icon Symbol(MessageBoxIcon s)
        {
            switch (s)
            {
                case MessageBoxIcon.Error: return SystemIcons.Error;
                case MessageBoxIcon.Warning: return SystemIcons.Warning;
                case MessageBoxIcon.Information: return SystemIcons.Information;
                case MessageBoxIcon.Question: return SystemIcons.Question;
                default: return null;
            }
        }

        static void Ton(MessageBoxIcon s)
        {
            // Mono bleibt ohne nutzbares Tongerät in einer Endlosschleife hängen und lastet je Hinweis einen Prozessorkern aus
            if (Plattform.IstLinux) return;
            try
            {
                if (s == MessageBoxIcon.Error) SystemSounds.Hand.Play();
                else if (s == MessageBoxIcon.Warning) SystemSounds.Exclamation.Play();
                else if (s == MessageBoxIcon.Question) SystemSounds.Question.Play();
                else if (s == MessageBoxIcon.Information) SystemSounds.Asterisk.Play();
            }
            catch { }
        }
    }
}

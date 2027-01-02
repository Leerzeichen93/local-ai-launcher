// Farbschema.cs
//   Hell (Standard, Designvorlage „Navy Präzision“) und Dunkel.
//   Der Dunkel-Modus nimmt dieselben Farbtöne: Navy-Flächen statt Weiß, helle Schrift, Akzent bleibt.
//   Umschalten geht sofort: alle offenen Fenster werden umgefärbt (Steuerelemente, Tabellen, Text in
//   Chat und Log). Gemalte Bausteine lesen ihre Farben ohnehin beim Malen aus Design.
//   Standard ist „Wie Windows“: der Starter folgt der Windows-Einstellung „App-Modus“ (hell/dunkel),
//   auch während er läuft. Fest hell oder dunkel lässt sich im Reiter „Hilfe“ unter „Darstellung“ wählen.

using System;
using System.Collections.Generic;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Windows.Forms;

namespace ModellStarter
{
    static class Farbschema
    {
        // Akzent-Knöpfe im Dunkel-Modus (fest, unabhängig vom Schema)
        public static readonly Color AkzentHover = ColorTranslator.FromHtml("#6cc9de");
        public static readonly Color AkzentDruck = ColorTranslator.FromHtml("#1d7f96");
        // heller Nebentext auf Navy (Hero, Fußzeile); bewusst nicht in der Palette, damit er beim Umschalten bleibt
        public static readonly Color NebentextAufNavy = ColorTranslator.FromHtml("#d4dbe4");

        class Palette
        {
            public Color Hintergrund, Flaeche, Feld, Linie, Linie2, Tinte, Tinte2, Gedaempft, AkzentText, AkzentHell, AkzentLinie, Ok, Warnung, Schlecht;
        }

        static Palette Neu(string hg, string fl, string fe, string li, string li2, string ti, string ti2, string ge, string at, string ah, string al, string ok, string wa, string sc)
        {
            Palette p = new Palette();
            p.Hintergrund = F(hg); p.Flaeche = F(fl); p.Feld = F(fe); p.Linie = F(li); p.Linie2 = F(li2);
            p.Tinte = F(ti); p.Tinte2 = F(ti2); p.Gedaempft = F(ge); p.AkzentText = F(at); p.AkzentHell = F(ah); p.AkzentLinie = F(al);
            p.Ok = F(ok); p.Warnung = F(wa); p.Schlecht = F(sc);
            return p;
        }
        static Color F(string hex) { return ColorTranslator.FromHtml(hex); }

        static readonly Palette Hell = Neu("#f5f8fc", "#ffffff", "#ffffff", "#e8ecf1", "#d5dce5", "#20242b", "#3e4652", "#5c6675",
                                           "#1d7f96", "#eaf6f9", "#bfe3ec", "#18a558", "#f2a900", "#d93f3f");
        static readonly Palette Dunkel = Neu("#06131b", "#0d1f2b", "#122a39", "#1c3446", "#2a475b", "#e6edf3", "#c3cfd9", "#8d9eac",
                                             "#6cc9de", "#123746", "#22566a", "#35c47a", "#f2b733", "#f06464");

        static Palette Jetzt()
        {
            Palette p = new Palette();
            p.Hintergrund = Design.Hintergrund; p.Flaeche = Design.Flaeche; p.Feld = Design.Feld; p.Linie = Design.Linie; p.Linie2 = Design.Linie2;
            p.Tinte = Design.Tinte; p.Tinte2 = Design.Tinte2; p.Gedaempft = Design.Gedaempft; p.AkzentText = Design.AkzentText;
            p.AkzentHell = Design.AkzentHell; p.AkzentLinie = Design.AkzentLinie; p.Ok = Design.Ok; p.Warnung = Design.Warnung; p.Schlecht = Design.Schlecht;
            return p;
        }

        static void Anwenden(Palette p)
        {
            Design.Hintergrund = p.Hintergrund; Design.Flaeche = p.Flaeche; Design.Feld = p.Feld; Design.Linie = p.Linie; Design.Linie2 = p.Linie2;
            Design.Tinte = p.Tinte; Design.Tinte2 = p.Tinte2; Design.Gedaempft = p.Gedaempft; Design.AkzentText = p.AkzentText;
            Design.AkzentHell = p.AkzentHell; Design.AkzentLinie = p.AkzentLinie; Design.Ok = p.Ok; Design.Warnung = p.Warnung; Design.Schlecht = p.Schlecht;
        }

        // ---------------------------------------------------------------- Modus: system, hell, dunkel

        public static string Modus = "system";
        public static event EventHandler ModusGeaendert;

        // zustand.ini: farbschema=system|hell|dunkel (fehlt der Eintrag: system)
        public static string ModusAusText(string s)
        {
            return s == "hell" || s == "dunkel" ? s : "system";
        }

        // Windows-Einstellung „Standard-App-Modus“: AppsUseLightTheme = 0 heißt dunkel
        public static bool SystemDunkel()
        {
            if (Plattform.IstLinux) return LinuxDunkel();
            try
            {
                using (Microsoft.Win32.RegistryKey r = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(
                    @"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize"))
                {
                    object v = r == null ? null : r.GetValue("AppsUseLightTheme");
                    return v is int && (int)v == 0;
                }
            }
            catch { return false; }
        }

        // Linux (GNOME/Ubuntu): „Erscheinungsbild > Dunkel“ steht in color-scheme, ältere Systeme nur im Themennamen.
        // KDE Plasma (CachyOS) meldet Hell/Dunkel über das Desktop-Portal: 1 = dunkel, 2 = hell, 0 = keine Angabe
        static bool LinuxDunkel()
        {
            try
            {
                string aus;
                if (Netz.Ausgabe("gsettings", "get org.gnome.desktop.interface color-scheme", 3000, out aus) == 0 && aus.Contains("dark")) return true;
                if (Netz.Ausgabe("gsettings", "get org.gnome.desktop.interface gtk-theme", 3000, out aus) == 0 && aus.ToLowerInvariant().Contains("dark")) return true;
                if (Netz.Ausgabe("gdbus", "call --session --dest org.freedesktop.portal.Desktop --object-path /org/freedesktop/portal/desktop"
                    + " --method org.freedesktop.portal.Settings.Read org.freedesktop.appearance color-scheme", 3000, out aus) == 0 && aus.Contains("uint32 1")) return true;
            }
            catch { }
            return false;
        }

        static bool SollDunkel(string modus)
        {
            return modus == "dunkel" || (modus == "system" && SystemDunkel());
        }

        // Beim Programmstart, bevor Fenster gebaut werden
        public static void Starten(string modus)
        {
            Modus = ModusAusText(modus);
            Setzen(SollDunkel(Modus));
            if (Plattform.IstLinux) return;
            // Windows meldet geänderte Einstellungen; bei „Wie Windows“ sofort mitziehen
            Microsoft.Win32.SystemEvents.UserPreferenceChanged += delegate(object s, Microsoft.Win32.UserPreferenceChangedEventArgs e)
            {
                if (Modus != "system") return;
                if (e.Category != Microsoft.Win32.UserPreferenceCategory.General && e.Category != Microsoft.Win32.UserPreferenceCategory.VisualStyle
                    && e.Category != Microsoft.Win32.UserPreferenceCategory.Color) return;
                Form f = Application.OpenForms.Count > 0 ? Application.OpenForms[0] : null;
                if (f == null || !f.IsHandleCreated) return;
                try { f.BeginInvoke((MethodInvoker)delegate { if (Modus == "system") Umschalten(SystemDunkel()); }); } catch { }
            };
        }

        // Auswahl im Reiter „Hilfe“
        public static void ModusWaehlen(string modus)
        {
            Modus = ModusAusText(modus);
            Umschalten(SollDunkel(Modus));
            if (ModusGeaendert != null) ModusGeaendert(null, EventArgs.Empty);
        }

        public static void Setzen(bool dunkel)
        {
            Design.Dunkel = dunkel;
            Anwenden(dunkel ? Dunkel : Hell);
            LinuxAnzeige.Farben();
        }

        // ---------------------------------------------------------------- Umschalten zur Laufzeit

        public static void Umschalten(bool dunkel)
        {
            if (dunkel == Design.Dunkel) return;
            Palette alt = Jetzt();
            Setzen(dunkel);
            Palette neu = Jetzt();
            Dictionary<int, Color> hinten = new Dictionary<int, Color>(), vorne = new Dictionary<int, Color>();
            Paare(alt, neu, hinten, true);
            Paare(alt, neu, vorne, false);
            foreach (Form f in Application.OpenForms)
            {
                f.SuspendLayout();
                Umfaerben(f, hinten, vorne);
                f.ResumeLayout();
                Titelleiste(f);
                f.Invalidate(true);
            }
        }

        // alt → neu. Hintergrund: Weiß ist Fläche. Schrift: Weiß bleibt Weiß (Text auf Navy).
        static void Paare(Palette a, Palette n, Dictionary<int, Color> m, bool hinten)
        {
            Action<Color, Color> p = delegate(Color x, Color y) { int k = x.ToArgb(); if (!m.ContainsKey(k)) m[k] = y; };
            if (hinten) { p(a.Flaeche, n.Flaeche); p(a.Feld, n.Feld); p(a.Hintergrund, n.Hintergrund); p(a.AkzentHell, n.AkzentHell); p(a.Linie, n.Linie); p(a.Linie2, n.Linie2); p(a.AkzentLinie, n.AkzentLinie); }
            p(a.Tinte, n.Tinte); p(a.Tinte2, n.Tinte2); p(a.Gedaempft, n.Gedaempft); p(a.AkzentText, n.AkzentText);
            p(a.Ok, n.Ok); p(a.Warnung, n.Warnung); p(a.Schlecht, n.Schlecht);
            if (!hinten) { p(a.Linie2, n.Linie2); p(a.Linie, n.Linie); }
        }

        static Color Tausch(Color c, Dictionary<int, Color> m)
        {
            Color n;
            return c.A == 255 && m.TryGetValue(c.ToArgb(), out n) ? n : c;
        }

        static void Umfaerben(Control c, Dictionary<int, Color> hinten, Dictionary<int, Color> vorne)
        {
            try
            {
                if (c.BackColor.A == 255) c.BackColor = Tausch(c.BackColor, hinten);
                c.ForeColor = Tausch(c.ForeColor, vorne);
                RichTextBox r = c as RichTextBox;
                if (r != null) RtfUmfaerben(r, hinten, vorne);
                DataGridView t = c as DataGridView;
                if (t != null) TabelleUmfaerben(t, hinten, vorne);
                Eingabe(c);
            }
            catch { }
            foreach (Control k in c.Controls) Umfaerben(k, hinten, vorne);
            ContextMenuStrip cm = c.ContextMenuStrip;
            if (cm != null) MenueFaerben(cm);
        }

        static void TabelleUmfaerben(DataGridView t, Dictionary<int, Color> h, Dictionary<int, Color> v)
        {
            t.BackgroundColor = Tausch(t.BackgroundColor, h);
            t.GridColor = Tausch(t.GridColor, h);
            foreach (DataGridViewCellStyle s in new DataGridViewCellStyle[] { t.DefaultCellStyle, t.ColumnHeadersDefaultCellStyle, t.AlternatingRowsDefaultCellStyle, t.RowsDefaultCellStyle })
            {
                if (s.BackColor.A == 255) s.BackColor = Tausch(s.BackColor, h);
                if (s.SelectionBackColor.A == 255) s.SelectionBackColor = Tausch(s.SelectionBackColor, h);
                s.ForeColor = Tausch(s.ForeColor, v);
                s.SelectionForeColor = Tausch(s.SelectionForeColor, v);
            }
            foreach (DataGridViewRow z in t.Rows)
                foreach (DataGridViewCell zelle in z.Cells)
                    if (zelle.HasStyle)
                    {
                        if (zelle.Style.BackColor.A == 255) zelle.Style.BackColor = Tausch(zelle.Style.BackColor, h);
                        zelle.Style.ForeColor = Tausch(zelle.Style.ForeColor, v);
                    }
        }

        // Farbtabelle im RTF austauschen: Schrift- und Hintergrundfarben bleiben an ihren Stellen
        static void RtfUmfaerben(RichTextBox r, Dictionary<int, Color> h, Dictionary<int, Color> v)
        {
            string rtf = r.Rtf;
            Match m = Regex.Match(rtf, @"\{\\colortbl[^}]*\}");
            if (!m.Success) return;
            string neu = Regex.Replace(m.Value, @"\\red(\d+)\\green(\d+)\\blue(\d+)", delegate(Match x)
            {
                Color c = Color.FromArgb(int.Parse(x.Groups[1].Value), int.Parse(x.Groups[2].Value), int.Parse(x.Groups[3].Value));
                Color n;
                if (!v.TryGetValue(c.ToArgb(), out n) && !h.TryGetValue(c.ToArgb(), out n)) return x.Value;
                return "\\red" + n.R + "\\green" + n.G + "\\blue" + n.B;
            });
            if (neu == m.Value) return;
            int start = r.SelectionStart, laenge = r.SelectionLength;
            bool nurLesen = r.ReadOnly;
            r.Rtf = rtf.Substring(0, m.Index) + neu + rtf.Substring(m.Index + m.Length);
            try { r.Select(start, laenge); } catch { }
            r.ReadOnly = nurLesen;
        }

        // Eingabefelder: im Dunkel-Modus dunkle Felder mit heller Schrift
        static void Eingabe(Control c)
        {
            if (!(c is TextBoxBase || c is ComboBox || c is ListBox || c is NumericUpDown || c is UpDownBase || c is ListView || c is TreeView)) return;
            if (c is RichTextBox) return;   // Chat und Log haben eigene Farben
            Color b = c.BackColor;
            bool hell = b == SystemColors.Window || b.ToArgb() == Color.White.ToArgb() || b.ToArgb() == Design.Feld.ToArgb()
                || b.ToArgb() == Design.Flaeche.ToArgb() || b.ToArgb() == Hell.Feld.ToArgb() || b.ToArgb() == Dunkel.Feld.ToArgb()
                || b.ToArgb() == Hell.Hintergrund.ToArgb() || b.ToArgb() == Dunkel.Hintergrund.ToArgb() || b == SystemColors.Control;
            if (!hell) return;   // z. B. Kommandozeile auf Navy
            // Listen auf Karten (z. B. Modellliste) bekommen die Kartenfarbe, damit die leere Fläche darunter nicht weiß bleibt
            if (c is ListView || c is TreeView) c.BackColor = Design.Dunkel ? Design.Flaeche : SystemColors.Window;
            else c.BackColor = Design.Dunkel ? Design.Feld : SystemColors.Window;
            c.ForeColor = Design.Tinte;
        }

        static void MenueFaerben(ToolStrip m)
        {
            if (!Design.Dunkel) { m.RenderMode = ToolStripRenderMode.ManagerRenderMode; m.BackColor = SystemColors.Control; m.ForeColor = SystemColors.ControlText; return; }
            m.RenderMode = ToolStripRenderMode.Professional;
            m.Renderer = new ToolStripProfessionalRenderer(new DunkleMenueFarben());
            m.BackColor = Design.Flaeche;
            m.ForeColor = Design.Tinte;
            foreach (ToolStripItem i in m.Items) { i.BackColor = Design.Flaeche; i.ForeColor = Design.Tinte; }
        }

        class DunkleMenueFarben : ProfessionalColorTable
        {
            public override Color ToolStripDropDownBackground { get { return Design.Flaeche; } }
            public override Color MenuItemSelected { get { return Design.AkzentHell; } }
            public override Color MenuItemBorder { get { return Design.AkzentLinie; } }
            public override Color MenuBorder { get { return Design.Linie2; } }
            public override Color ImageMarginGradientBegin { get { return Design.Flaeche; } }
            public override Color ImageMarginGradientMiddle { get { return Design.Flaeche; } }
            public override Color ImageMarginGradientEnd { get { return Design.Flaeche; } }
            public override Color SeparatorDark { get { return Design.Linie2; } }
            public override Color SeparatorLight { get { return Design.Linie; } }
        }

        // ---------------------------------------------------------------- neue Fenster und Steuerelemente

        static readonly HashSet<Form> erledigt = new HashSet<Form>();
        static bool beobachtet;

        // Achtet auf neu geöffnete Fenster (Dialoge) und neue Steuerelemente: Eingabefelder, Menüs, Titelleiste
        public static void Beobachten()
        {
            if (beobachtet) return;
            beobachtet = true;
            Application.Idle += delegate
            {
                foreach (Form f in Application.OpenForms)
                {
                    if (erledigt.Contains(f)) continue;
                    erledigt.Add(f);
                    Form fx = f;
                    fx.FormClosed += delegate { erledigt.Remove(fx); };
                    Verfolgen(fx);
                    Titelleiste(fx);
                }
            };
        }

        static void Verfolgen(Control c)
        {
            if (Design.Dunkel) { Eingabe(c); if (c.ContextMenuStrip != null) MenueFaerben(c.ContextMenuStrip); }
            c.ControlAdded += delegate(object s, ControlEventArgs e) { Verfolgen(e.Control); };
            foreach (Control k in c.Controls) Verfolgen(k);
        }

        [DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(IntPtr h, int attr, ref int wert, int groesse);

        // dunkle Titelleiste (Windows 10 ab 20H1 / Windows 11)
        static void Titelleiste(Form f)
        {
            if (Plattform.IstLinux) return;
            try
            {
                if (!f.IsHandleCreated) return;
                int an = Design.Dunkel ? 1 : 0;
                if (DwmSetWindowAttribute(f.Handle, 20, ref an, 4) != 0) DwmSetWindowAttribute(f.Handle, 19, ref an, 4);
                // Windows zeichnet die Titelleiste erst nach einer Größenänderung neu
                if (f.WindowState == FormWindowState.Normal) { f.Width += 1; f.Width -= 1; }
            }
            catch { }
        }
    }
}

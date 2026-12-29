// LinuxAnzeige.cs
// Gleicht drei Schwächen von Mono unter Linux aus (unter Windows tut diese Datei nichts):
//   1. Schriftgröße: Mono zeichnet Schriften immer wie bei 100 % Skalierung, meldet aber die
//      Skalierung des Systems. Fenster und Abstände wurden dadurch groß, die Schrift blieb klein.
//      Hier wird die Skalierung selbst gelesen und Mono auf 100 % festgelegt; Design.cs vergrößert dann beides.
//   2. Schwarze Felder: Neue und wieder aufgedeckte Fensterteile sind schwarz, bis das Programm sie malt.
//      Jeder Fensterteil bekommt deshalb seine Hintergrundfarbe, die füllt der X-Server sofort.
//   3. Beige Bedienelemente: Monos eingebaute Farben durch die der Oberfläche ersetzen.

using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace ModellStarter
{
    static class LinuxAnzeige
    {
        [DllImport("libX11")] static extern IntPtr XOpenDisplay(IntPtr name);
        [DllImport("libX11")] static extern int XCloseDisplay(IntPtr display);
        [DllImport("libX11")] static extern IntPtr XGetDefault(IntPtr display, string programm, string option);
        [DllImport("libX11")] static extern int XSetWindowBackground(IntPtr display, IntPtr fenster, IntPtr farbe);
        [DllImport("libc")] static extern int setenv(string name, string wert, int ersetzen);
        [DllImport("libc")] static extern int unsetenv(string name);

        // Skalierung des Bildschirms: 1 = 100 %, 2 = 200 %
        public static float Skalierung = 1f;

        // ---------------------------------------------------------------- 1. Schriftgröße

        // Ganz am Anfang aufrufen, bevor irgendetwas gezeichnet oder gemessen wird
        public static void Vorbereiten()
        {
            if (!Plattform.IstLinux) return;
            try { Skalierung = SkalierungLesen(); } catch { }
            if (Skalierung == 1f) return;
            // libgdiplus liest Xft.dpi genau einmal. Für diesen Moment gilt 96 dpi (100 %), danach wieder
            // die Einstellung des Systems, damit Terminal und Browser sie nicht erben.
            const string Name = "XENVIRONMENT";
            string vorher = Environment.GetEnvironmentVariable(Name);
            string datei = null;
            try
            {
                datei = Path.GetTempFileName();
                File.WriteAllText(datei, "Xft.dpi: 96\n");
                setenv(Name, datei, 1);
                using (Bitmap b = new Bitmap(1, 1))
                using (Graphics g = Graphics.FromImage(b))
                using (Font f = new Font(FontFamily.GenericSansSerif, 10)) { float hoehe = g.DpiX + f.GetHeight(g); }
            }
            catch { }
            finally
            {
                try { if (vorher == null) unsetenv(Name); else setenv(Name, vorher, 1); } catch { }
                try { if (datei != null) File.Delete(datei); } catch { }
            }
        }

        static float SkalierungLesen()
        {
            IntPtr d = XOpenDisplay(IntPtr.Zero);
            if (d == IntPtr.Zero) return 1f;
            try
            {
                string wert = Marshal.PtrToStringAnsi(XGetDefault(d, "Xft", "dpi"));
                float dpi;
                if (!float.TryParse(wert, NumberStyles.Float, CultureInfo.InvariantCulture, out dpi) || dpi <= 0) return 1f;
                return Math.Max(1f, Math.Min(4f, dpi / 96f));
            }
            finally { XCloseDisplay(d); }
        }

        // ---------------------------------------------------------------- 2. Schwarze Felder

        static MethodInfo hwndSuchen;
        static FieldInfo hwndGanz, hwndInnen, xAnzeige;
        static bool gesucht;

        // Fenster samt allen jetzigen und späteren Bedienelementen begleiten
        public static void Begleiten(Control c)
        {
            if (!Plattform.IstLinux) return;
            c.HandleCreated += delegate { Hintergrund(c); };
            c.BackColorChanged += delegate { Hintergrund(c); };
            c.ParentChanged += delegate { Hintergrund(c); };
            c.ControlAdded += delegate(object s, ControlEventArgs e) { Begleiten(e.Control); };
            Hintergrund(c);
            foreach (Control k in c.Controls) Begleiten(k);
            if (c is ComboBox)
            {
                c.Paint += PfeilMalen;
                Hoehe(c, delegate { return c.Font.Height + 8; });
            }
            if (c is TrackBar) c.Paint += ReglerMalen;
            TextBox t = c as TextBox;
            if (t != null && !t.Multiline && t.BorderStyle != BorderStyle.None) Hoehe(t, delegate { return t.PreferredHeight; });
            NumericUpDown n = c as NumericUpDown;
            if (n != null) Hoehe(n, delegate { return n.PreferredHeight; });
        }

        // Mono behält in noch nicht gezeigten Reitern die Höhe der kleinen Grundschrift: passende Höhe setzen
        static void Hoehe(Control c, Func<int> soll)
        {
            // auch als Mindesthöhe, sonst rechnen die Tabellen beim Anordnen mit der alten Höhe
            MethodInvoker setzen = delegate { int h = soll(); c.MinimumSize = new Size(c.MinimumSize.Width, h); c.Height = h; };
            setzen();
            c.FontChanged += delegate { setzen(); };
        }

        // Monos Auswahlpfeil ist fest 16 Pixel breit und bei 200 % kaum zu sehen: größeren Pfeil darübermalen
        static void PfeilMalen(object s, PaintEventArgs e)
        {
            ComboBox c = (ComboBox)s;
            // im Feld zum Eintippen liegt links davon das Textfeld, dort ist nur die schmale Fläche frei
            int b = c.DropDownStyle == ComboBoxStyle.DropDownList ? Design.S(24) : 16;
            Rectangle r = new Rectangle(c.Width - b - 1, 1, b, c.Height - 2);
            using (SolidBrush f = new SolidBrush(c.BackColor)) e.Graphics.FillRectangle(f, r);
            int w = Math.Min(Design.S(5), b / 2 - 2), x = r.X + b / 2, y = r.Y + r.Height / 2;
            e.Graphics.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
            using (Pen p = new Pen(c.Enabled ? Design.Tinte2 : Design.Linie2, Math.Max(1.5f, 1.5f * Skalierung)))
                e.Graphics.DrawLines(p, new Point[] { new Point(x - w, y - w / 2), new Point(x, y + w / 2), new Point(x + w, y - w / 2) });
            using (Pen p = new Pen(Design.Linie2)) e.Graphics.DrawRectangle(p, 0, 0, c.Width - 1, c.Height - 1);
        }

        // Schieberegler mit Linie und rundem Griff im Stil der Oberfläche
        static void ReglerMalen(object s, PaintEventArgs e)
        {
            TrackBar t = (TrackBar)s;
            Graphics g = e.Graphics;
            g.Clear(t.BackColor);
            g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
            // Mono rechnet beim Ziehen mit einer Bahn von 13 bis Breite - 14 (Griffmitte)
            int d = Math.Min(Math.Min(Design.S(14), 26), t.Height - 2), y = t.Height / 2, bahn = Math.Max(1, t.Width - 27);
            float anteil = t.Maximum > t.Minimum ? (t.Value - t.Minimum) / (float)(t.Maximum - t.Minimum) : 0;
            int x = 13 + (int)(bahn * anteil);
            Color voll = t.Enabled ? Design.Akzent : Design.Linie2;
            using (Pen p = new Pen(Design.Linie2, Design.S(3))) g.DrawLine(p, 13, y, t.Width - 14, y);
            using (Pen p = new Pen(voll, Design.S(3))) g.DrawLine(p, 13, y, x, y);
            using (SolidBrush b = new SolidBrush(voll)) g.FillEllipse(b, x - d / 2, y - d / 2, d, d);
        }

        static void Hintergrund(Control c)
        {
            if (!c.IsHandleCreated) return;
            try
            {
                if (!gesucht)
                {
                    gesucht = true;
                    Assembly a = typeof(Form).Assembly;
                    const BindingFlags alle = BindingFlags.Static | BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
                    Type h = a.GetType("System.Windows.Forms.Hwnd"), x = a.GetType("System.Windows.Forms.XplatUIX11");
                    hwndGanz = h.GetField("whole_window", alle);
                    hwndInnen = h.GetField("client_window", alle);
                    xAnzeige = x.GetField("DisplayHandle", alle);
                    hwndSuchen = h.GetMethod("ObjectFromHandle", alle, null, new Type[] { typeof(IntPtr) }, null);
                }
                if (hwndSuchen == null || hwndGanz == null || hwndInnen == null || xAnzeige == null) return;
                object hwnd = hwndSuchen.Invoke(null, new object[] { c.Handle });
                IntPtr anzeige = (IntPtr)xAnzeige.GetValue(null);
                if (hwnd == null || anzeige == IntPtr.Zero) return;
                IntPtr farbe = new IntPtr((long)(uint)Sichtbar(c).ToArgb());
                IntPtr ganz = (IntPtr)hwndGanz.GetValue(hwnd), innen = (IntPtr)hwndInnen.GetValue(hwnd);
                if (ganz != IntPtr.Zero) XSetWindowBackground(anzeige, ganz, farbe);
                if (innen != IntPtr.Zero && innen != ganz) XSetWindowBackground(anzeige, innen, farbe);
            }
            catch { }
        }

        // Farbe, die an dieser Stelle zu sehen ist (durchsichtige Elemente zeigen die ihres Untergrunds)
        static Color Sichtbar(Control c)
        {
            for (; c != null; c = c.Parent)
                if (c.BackColor.A == 255 && !(c is Knopf)) return c.BackColor;
            return Design.Flaeche;
        }

        // ---------------------------------------------------------------- 3. Farben und Grundschrift

        // Monos Systemfarben an das Farbschema anpassen (Auswahlpfeile, Zahlenfelder, Bildlaufleisten)
        public static void Farben()
        {
            if (!Plattform.IstLinux) return;
            Setzen("ColorControl", Design.Linie);
            Setzen("ColorControlText", Design.Tinte);
            Setzen("ColorControlLight", Design.Linie2);
            Setzen("ColorControlLightLight", Design.Flaeche);
            Setzen("ColorControlDark", Design.Linie2);
            Setzen("ColorControlDarkDark", Design.Gedaempft);
            Setzen("ColorScrollBar", Design.Hintergrund);
            Setzen("ColorGrayText", Design.Gedaempft);
            Setzen("ColorHighlight", Design.AkzentText);
            Setzen("ColorHighlightText", Design.Dunkel ? Design.Hintergrund : Design.Weiss);
            Setzen("ColorInfo", Design.Flaeche);
            Setzen("ColorInfoText", Design.Tinte);
            Setzen("ColorMenu", Design.Flaeche);
            Setzen("ColorMenuText", Design.Tinte);
        }

        // Schrift für alles ohne eigene Angabe, z. B. Kurzhinweise
        public static void Grundschrift(Font f)
        {
            if (!Plattform.IstLinux) return;
            try
            {
                object thema = Thema();
                for (Type t = thema.GetType(); t != null; t = t.BaseType)
                {
                    FieldInfo feld = t.GetField("default_font", BindingFlags.Instance | BindingFlags.NonPublic);
                    if (feld != null) { feld.SetValue(thema, f); return; }
                }
            }
            catch { }
        }

        static object Thema()
        {
            return typeof(Form).Assembly.GetType("System.Windows.Forms.ThemeEngine")
                .GetProperty("Current", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic).GetValue(null, null);
        }

        static void Setzen(string eigenschaft, Color farbe)
        {
            try
            {
                object thema = Thema();
                PropertyInfo p = thema.GetType().GetProperty(eigenschaft, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
                if (p != null && p.CanWrite) p.SetValue(thema, farbe, null);
            }
            catch { }
        }
    }
}

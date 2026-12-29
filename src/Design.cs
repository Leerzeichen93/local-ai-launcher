// Design.cs
// Designvorlage „Navy Präzision“: Farben, Schrift (Inter, mitgeliefert), Maße.
// Neue Farben oder Schriften bitte nicht hier erfinden, sondern nur diese Werte benutzen.

using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace ModellStarter
{
    static class Design
    {
        // Farben
        public static Color Navy = Farbe("#0a2a3c");
        public static Color NavyHover = Farbe("#14405a");
        public static Color NavyGedrueckt = Farbe("#061c29");
        public static Color Akzent = Farbe("#3bacc6");
        public static Color AkzentText = Farbe("#1d7f96");
        public static Color AkzentHell = Farbe("#eaf6f9");
        public static Color AkzentLinie = Farbe("#bfe3ec");
        public static Color Tinte = Farbe("#20242b");
        public static Color Tinte2 = Farbe("#3e4652");
        public static Color Gedaempft = Farbe("#5c6675");
        public static Color Linie = Farbe("#e8ecf1");
        public static Color Linie2 = Farbe("#d5dce5");
        public static Color Weiss = Farbe("#ffffff");
        public static Color Hintergrund = Farbe("#f5f8fc");
        public static Color Ok = Farbe("#18a558");
        public static Color Warnung = Farbe("#f2a900");
        public static Color Schlecht = Farbe("#d93f3f");
        public static Color Info = Farbe("#2e7cf6");
        public static Color Flaeche = Farbe("#ffffff");   // Karten, Kopfzeile, Fenster (im Dunkel-Modus dunkel)
        public static Color Feld = Farbe("#ffffff");      // Eingabefelder
        public static bool Dunkel;                         // Dunkel-Modus an (Farbschema.cs)

        // Radien und Abstände (in Pixeln bei 100 %)
        public const int RadiusBedien = 12;
        public const int RadiusKarte = 20;
        public const int KnopfHoehe = 44;

        // Firmenlogo ACT (Ordner „bilder“); fehlt es, gilt die Kachel mit drei Strichen
        public static Image AppSymbol, Wasserzeichen;

        static float skalierung = 1f;
        static float schriftFaktor = 1f;   // nur Linux; Windows rechnet Schriftgrößen selbst um
        static FontFamily normal, halbfett;
        static readonly PrivateFontCollection eigeneSchriften = new PrivateFontCollection();

        [DllImport("gdi32.dll")]
        static extern IntPtr AddFontMemResourceEx(IntPtr daten, uint laenge, IntPtr reserviert, ref uint anzahl);
        static readonly List<IntPtr> schriftSpeicher = new List<IntPtr>();   // bleibt bis Programmende reserviert

        public static void Einrichten(string programmOrdner)
        {
            if (Plattform.IstLinux) skalierung = schriftFaktor = LinuxAnzeige.Skalierung;   // Mono vergrößert Schriften nicht selbst
            else using (Graphics g = Graphics.FromHwnd(IntPtr.Zero)) skalierung = g.DpiX / 96f;
            Verweise.Grundordner.Clear();
            Verweise.Grundordner.Add(programmOrdner);
            try { Verweise.Grundordner.Add(Path.GetDirectoryName(programmOrdner.TrimEnd('\\', '/'))); } catch { }

            AppSymbol = BildLaden(Path.Combine(programmOrdner, "bilder", "act-app-symbol.png"));
            Wasserzeichen = BildLaden(Path.Combine(programmOrdner, "bilder", "act-wasserzeichen.png"));

            // Inter aus dem Ordner „schrift“ laden, nur für dieses Programm (keine Installation)
            string ordner = Path.Combine(programmOrdner, "schrift");
            foreach (string datei in new string[] { "Inter-Regular.ttf", "Inter-SemiBold.ttf" })
            {
                string pfad = Path.Combine(ordner, datei);
                if (!File.Exists(pfad)) continue;
                // Unter Linux (Mono) sind private Schriften nicht nutzbar; starter.sh legt Inter in ~/.local/share/fonts
                if (Plattform.IstLinux) continue;
                // Aus dem Speicher laden, damit die Datei nicht gesperrt bleibt (sonst scheitert das Aktualisieren)
                try
                {
                    byte[] daten = File.ReadAllBytes(pfad);
                    IntPtr p = Marshal.AllocCoTaskMem(daten.Length);
                    Marshal.Copy(daten, 0, p, daten.Length);
                    schriftSpeicher.Add(p);
                    uint anzahl = 0;
                    try { AddFontMemResourceEx(p, (uint)daten.Length, IntPtr.Zero, ref anzahl); } catch { }   // für TextRenderer (GDI)
                    eigeneSchriften.AddMemoryFont(p, daten.Length);                                         // für GDI+
                }
                catch { }
            }
            foreach (FontFamily f in eigeneSchriften.Families)
            {
                if (f.Name == "Inter") normal = f;
                if (f.Name == "Inter SemiBold") halbfett = f;
            }
            if (Plattform.IstLinux)
            {
                if (normal == null) normal = Familie("Inter") ?? Familie("DejaVu Sans") ?? FontFamily.GenericSansSerif;
                if (halbfett == null) halbfett = Familie("Inter SemiBold") ?? normal;
            }
            if (normal == null) normal = Familie("Segoe UI");
            if (halbfett == null) halbfett = Familie("Segoe UI Semibold") ?? normal;
            LinuxAnzeige.Grundschrift(Schrift(13));
        }

        static Image BildLaden(string pfad)
        {
            pfad = pfad.Replace('\\', Path.DirectorySeparatorChar);
            try
            {
                if (!File.Exists(pfad)) return null;
                // Kopie im Speicher, damit die Datei nicht gesperrt bleibt
                using (Image roh = Image.FromFile(pfad)) return new Bitmap(roh);
            }
            catch { return null; }
        }

        // Bild mit geringer Deckkraft (für das Wasserzeichen)
        public static Bitmap Verblasst(Image bild, int breite, int hoehe, float deckkraft)
        {
            Bitmap b = new Bitmap(breite, hoehe, System.Drawing.Imaging.PixelFormat.Format32bppPArgb);
            using (Graphics g = Graphics.FromImage(b))
            using (System.Drawing.Imaging.ImageAttributes a = new System.Drawing.Imaging.ImageAttributes())
            {
                System.Drawing.Imaging.ColorMatrix m = new System.Drawing.Imaging.ColorMatrix();
                m.Matrix33 = deckkraft;
                a.SetColorMatrix(m);
                g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                g.DrawImage(bild, new Rectangle(0, 0, breite, hoehe), 0, 0, bild.Width, bild.Height, GraphicsUnit.Pixel, a);
            }
            return b;
        }

        static FontFamily Familie(string name)
        {
            try { return new FontFamily(name); } catch { return null; }
        }

        // Pixelwert an die Bildschirmskalierung anpassen
        public static int S(int pixel) { return (int)Math.Round(pixel * skalierung); }

        // Schriftgrößen werden in Pixeln angegeben wie in der Designvorlage
        static float Punkte(float pixel) { return pixel * 0.75f * schriftFaktor; }
        public static Font Schrift(float pixel) { return new Font(normal, Punkte(pixel), FontStyle.Regular); }
        public static Font SchriftHalbfett(float pixel)
        {
            if (halbfett == normal) return new Font(normal, Punkte(pixel), FontStyle.Bold);
            return new Font(halbfett, Punkte(pixel), FontStyle.Regular);
        }
        public static Font Festbreite(float pixel) { return new Font("Consolas", Punkte(pixel), FontStyle.Regular); }

        public static GraphicsPath RundRechteck(Rectangle r, int radius)
        {
            GraphicsPath p = new GraphicsPath();
            int d = Math.Min(radius * 2, Math.Min(r.Width, r.Height));
            if (d <= 1) { p.AddRectangle(r); return p; }
            p.AddArc(r.X, r.Y, d, d, 180, 90);
            p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
            p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
            p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
            p.CloseFigure();
            return p;
        }

        public static Label Text(string text, float pixel, Color farbe, bool halbfett)
        {
            // VerweisText erkennt Webadressen und Ordnerpfade als Links. Mono vermisst solche Beschriftungen bei jeder
            // Größenänderung Zeichen für Zeichen neu; für lange feste Texte ohne Links reicht dort die einfache.
            Label l;
            if (Plattform.IstLinux && text.Length >= 80 && Verweise.Finden(text).Count == 0)
            {
                l = new LangerText();
                l.UseMnemonic = false;
                l.ContextMenuStrip = Kopiermenue.Beschriftung;
            }
            else l = new VerweisText();
            l.AutoSize = true;
            l.Font = halbfett ? SchriftHalbfett(pixel) : Schrift(pixel);
            l.ForeColor = farbe;
            l.BackColor = Color.Transparent;
            l.Margin = new Padding(0);
            l.Text = text;
            return l;
        }

        // Eyebrow: 13 px, halbfett, Großbuchstaben, in Akzentfarbe
        public static Label Eyebrow(string text, bool aufNavy)
        {
            Label l = Text(text.ToUpperInvariant(), 13, aufNavy ? Akzent : AkzentText, true);
            return l;
        }

        static Color Farbe(string hex) { return ColorTranslator.FromHtml(hex); }
    }
}

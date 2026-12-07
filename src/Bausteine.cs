// Bausteine.cs
// Eigene Bedienelemente im Design „Navy Präzision“:
// Knopf, Karte, Schalter, Reiterleiste, Zahlenregler, Logo-Kachel und Auswahlliste.

using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace ModellStarter
{
    enum KnopfArt { Primaer, Akzent, Sekundaer, AufNavy }

    // Abgerundeter Knopf, 44 px hoch
    class Knopf : Button
    {
        public KnopfArt Art;
        bool ueber, gedrueckt;

        public Knopf(string text, KnopfArt art)
        {
            Text = text;
            Art = art;
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer, true);
            FlatStyle = FlatStyle.Flat;
            Font = Design.SchriftHalbfett(14);
            Height = Design.S(Design.KnopfHoehe);
            Margin = new Padding(Design.S(4), Design.S(4), Design.S(4), Design.S(4));
            Cursor = Cursors.Hand;
            AutoSize = false;
            UseVisualStyleBackColor = false;
            FlatAppearance.BorderSize = 0;
            Width = GetPreferredSize(Size.Empty).Width;
        }

        public override Size GetPreferredSize(Size vorschlag)
        {
            Size t = TextRenderer.MeasureText(Text, Font);
            return new Size(t.Width + Design.S(40), Design.S(Design.KnopfHoehe));
        }

        Color Untergrund()
        {
            for (Control c = Parent; c != null; c = c.Parent)
                if (c.BackColor.A == 255) return c.BackColor;
            return Design.Flaeche;
        }

        protected override void OnPaintBackground(PaintEventArgs e) { }

        protected override void OnTextChanged(EventArgs e) { base.OnTextChanged(e); Width = GetPreferredSize(Size.Empty).Width; }
        protected override void OnMouseEnter(EventArgs e) { ueber = true; Invalidate(); base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { ueber = false; gedrueckt = false; Invalidate(); base.OnMouseLeave(e); }
        protected override void OnMouseDown(MouseEventArgs e) { gedrueckt = true; Invalidate(); base.OnMouseDown(e); }
        protected override void OnMouseUp(MouseEventArgs e) { gedrueckt = false; Invalidate(); base.OnMouseUp(e); }
        protected override void OnEnabledChanged(EventArgs e) { Invalidate(); base.OnEnabledChanged(e); }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            // Ecken in der Farbe des Untergrunds malen (keine Durchsichtigkeit: die flackert unter Windows)
            Color hinter = Untergrund();
            g.Clear(hinter);

            Color fuellung, schrift, rand;
            switch (Art)
            {
                case KnopfArt.Primaer:
                    if (Design.Dunkel && hinter != Design.Navy)
                    {
                        // im Dunkel-Modus verschwände Navy auf den dunklen Karten: Akzent mit Navy-Schrift
                        fuellung = gedrueckt ? Farbschema.AkzentDruck : ueber ? Farbschema.AkzentHover : Design.Akzent;
                        schrift = Design.Navy; rand = fuellung;
                        break;
                    }
                    fuellung = gedrueckt ? Design.NavyGedrueckt : ueber ? Design.NavyHover : Design.Navy;
                    schrift = Design.Weiss; rand = fuellung;
                    break;
                case KnopfArt.Akzent:
                    fuellung = Design.Dunkel ? (gedrueckt ? Farbschema.AkzentDruck : ueber ? Farbschema.AkzentHover : Design.Akzent)
                        : (gedrueckt ? Design.AkzentText : ueber ? Design.AkzentLinie : Design.Akzent);
                    schrift = Design.Navy; rand = fuellung;
                    break;
                case KnopfArt.AufNavy:
                    fuellung = gedrueckt ? Design.NavyGedrueckt : ueber ? Design.NavyHover : hinter;
                    schrift = Design.Weiss; rand = Color.FromArgb(150, 255, 255, 255);
                    break;
                default:
                    fuellung = gedrueckt ? Design.Linie : ueber ? Design.AkzentHell : Design.Flaeche;
                    schrift = Design.Tinte; rand = Design.Linie2;
                    break;
            }
            if (!Enabled)
            {
                if (Art == KnopfArt.AufNavy || hinter == Design.Navy) { fuellung = hinter; schrift = Color.FromArgb(110, 255, 255, 255); rand = Color.FromArgb(60, 255, 255, 255); }
                else { fuellung = Design.Linie; schrift = Design.Gedaempft; rand = Design.Linie; }
            }

            Rectangle r = new Rectangle(0, 0, Width - 1, Height - 1);
            using (GraphicsPath p = Design.RundRechteck(r, Design.S(Design.RadiusBedien)))
            {
                using (SolidBrush b = new SolidBrush(fuellung)) g.FillPath(b, p);
                using (Pen pen = new Pen(rand, 1)) g.DrawPath(pen, p);
            }
            if (Focused && ShowFocusCues)
            {
                Rectangle f = new Rectangle(1, 1, Width - 3, Height - 3);
                using (GraphicsPath p = Design.RundRechteck(f, Design.S(Design.RadiusBedien)))
                using (Pen pen = new Pen(Design.Akzent, 2)) g.DrawPath(pen, p);
            }
            TextRenderer.DrawText(g, Text, Font, ClientRectangle, schrift,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine);
        }
    }

    // Text, der direkt auf eine gemalte Fläche gezeichnet wird (z. B. den Hero)
    class MalText
    {
        readonly Control ziel;
        string text;
        Color farbe;
        public Font Font;
        public Point Location;
        public int Width;          // 0 = so breit wie der Text
        public int Height;

        public MalText(Control ziel, string text, Font font, Color farbe)
        {
            this.ziel = ziel; this.text = text; Font = font; this.farbe = farbe;
        }

        public string Text { get { return text; } set { if (value == text) return; text = value; ziel.Invalidate(); } }
        public Color ForeColor { get { return farbe; } set { if (value == farbe) return; farbe = value; ziel.Invalidate(); } }
        public int Left { get { return Location.X; } set { Location = new Point(value, Location.Y); ziel.Invalidate(); } }
        public int Right { get { return Location.X + Groesse().Width; } }

        Size Groesse()
        {
            Size t = TextRenderer.MeasureText(text.Length > 0 ? text : " ", Font, Size.Empty, TextFormatFlags.NoPadding);
            return new Size(Width > 0 ? Width : t.Width, Math.Max(Height, t.Height));
        }

        public void Malen(Graphics g)
        {
            if (text.Length == 0) return;
            Rectangle r = new Rectangle(Location, Groesse());
            TextRenderer.DrawText(g, text, Font, r, farbe,
                TextFormatFlags.Left | TextFormatFlags.Top | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPadding);
        }
    }

    // Weiße Karte mit 20 px Radius und weichem Schatten. Inhalt kommt in „Inhalt“.
    class Karte : Panel
    {
        public readonly TableLayoutPanel Inhalt = new TableLayoutPanel();

        public Karte()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw | ControlStyles.UserPaint, true);
            BackColor = Design.Hintergrund;
            int innen = Design.S(24);
            Padding = new Padding(innen, innen - Design.S(4), innen, innen);
            Margin = new Padding(0, 0, 0, Design.S(16));

            Inhalt.Dock = DockStyle.Fill;
            Inhalt.BackColor = Design.Flaeche;
            Inhalt.ColumnCount = 1;
            Inhalt.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            Controls.Add(Inhalt);
        }

        // Höhe passend zum Inhalt (für Karten in einer Spalte)
        public override Size GetPreferredSize(Size vorschlag)
        {
            int breite = vorschlag.Width > 0 ? vorschlag.Width : Width;
            Size innen = Inhalt.GetPreferredSize(new Size(breite - Padding.Horizontal, 0));
            return new Size(breite, innen.Height + Padding.Vertical);
        }

        protected override void OnPaintBackground(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(Parent != null ? Parent.BackColor : Design.Hintergrund);
            int rad = Design.S(Design.RadiusKarte);
            int s = Design.S(3);

            // Schatten: 0 1px 2px und 0 6px 20px in Navy, sehr schwach
            for (int i = 0; i < 4; i++)
            {
                Rectangle sr = new Rectangle(s - i + 1, s + i + 1, Width - 2 * s + 2 * i - 2, Height - 2 * s - 2);
                using (GraphicsPath p = Design.RundRechteck(sr, rad + i))
                using (SolidBrush b = new SolidBrush(Color.FromArgb(5, 10, 42, 60))) g.FillPath(b, p);
            }
            Rectangle r = new Rectangle(s, s, Width - 2 * s - 1, Height - 2 * s - 2);
            using (GraphicsPath p = Design.RundRechteck(r, rad))
            {
                using (SolidBrush b = new SolidBrush(Design.Flaeche)) g.FillPath(b, p);
                using (Pen pen = new Pen(Design.Linie, 1)) g.DrawPath(pen, p);
            }
        }

        public void Titel(string text, string untertitel)
        {
            Label t = Design.Text(text, 17, Design.Tinte, true);
            t.Margin = new Padding(0, Design.S(4), 0, Design.S(untertitel == null ? 12 : 2));
            Inhalt.Controls.Add(t);
            if (untertitel != null)
            {
                Label u = Design.Text(untertitel, 13, Design.Gedaempft, false);
                u.Margin = new Padding(0, 0, 0, Design.S(12));
                Inhalt.Controls.Add(u);
            }
        }
    }

    // Ein-/Aus-Schalter (statt Häkchen): an = Akzentfarbe
    class Schalter : CheckBox
    {
        public Schalter(string text)
        {
            Text = text;
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer, true);
            Font = Design.Schrift(14);
            ForeColor = Design.Tinte;
            AutoSize = false;
            Cursor = Cursors.Hand;
            Margin = new Padding(0, Design.S(6), Design.S(12), Design.S(6));
            Size = GetPreferredSize(Size.Empty);
        }

        public override Size GetPreferredSize(Size vorschlag)
        {
            Size t = Text.Length > 0 ? TextRenderer.MeasureText(Text, Font) : Size.Empty;
            return new Size(Design.S(40) + (t.Width > 0 ? Design.S(10) + t.Width : 0), Math.Max(Design.S(26), t.Height));
        }

        protected override void OnTextChanged(EventArgs e) { base.OnTextChanged(e); Size = GetPreferredSize(Size.Empty); }
        protected override void OnCheckedChanged(EventArgs e) { Invalidate(); base.OnCheckedChanged(e); }
        protected override void OnEnabledChanged(EventArgs e) { Invalidate(); base.OnEnabledChanged(e); }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(Parent != null ? Parent.BackColor : Design.Flaeche);

            int h = Design.S(22), w = Design.S(40);
            int y = (Height - h) / 2;
            Rectangle bahn = new Rectangle(0, y, w, h);
            Color farbe = !Enabled ? Design.Linie : Checked ? Design.Akzent : Design.Linie2;
            using (GraphicsPath p = Design.RundRechteck(bahn, h / 2))
            using (SolidBrush b = new SolidBrush(farbe)) g.FillPath(b, p);

            int k = h - Design.S(6);
            int kx = Checked ? w - k - Design.S(3) : Design.S(3);
            using (SolidBrush b = new SolidBrush(Design.Weiss)) g.FillEllipse(b, kx, y + Design.S(3), k, k);

            if (Text.Length > 0)
            {
                Rectangle tr = new Rectangle(w + Design.S(10), 0, Width - w - Design.S(10), Height);
                TextRenderer.DrawText(g, Text, Font, tr, Enabled ? Design.Tinte : Design.Gedaempft,
                    TextFormatFlags.VerticalCenter | TextFormatFlags.Left | TextFormatFlags.SingleLine);
            }
            if (Focused && ShowFocusCues)
                using (Pen pen = new Pen(Design.Akzent, 1)) g.DrawRectangle(pen, 0, 0, Width - 1, Height - 1);
        }
    }

    // Reiter als Text mit 2 px Unterstrich in Akzentfarbe
    class Reiterleiste : Control
    {
        readonly string[] namen;
        Rectangle[] flaechen;
        int gewaehlt, ueber = -1;
        public event Action<int> Gewechselt;

        readonly int hoehe;

        public Reiterleiste(params string[] reiter) : this(64, reiter) { }

        public Reiterleiste(int hoehePx, params string[] reiter)
        {
            namen = reiter;
            hoehe = Design.S(hoehePx);
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            Font = Design.SchriftHalbfett(15);
            Cursor = Cursors.Hand;
            BerechneFlaechen();
        }

        public int Gewaehlt
        {
            get { return gewaehlt; }
            set { if (value == gewaehlt) return; gewaehlt = value; Invalidate(); if (Gewechselt != null) Gewechselt(value); }
        }

        void BerechneFlaechen()
        {
            flaechen = new Rectangle[namen.Length];
            int x = 0;
            for (int i = 0; i < namen.Length; i++)
            {
                int w = TextRenderer.MeasureText(namen[i], Font).Width + Design.S(24);
                flaechen[i] = new Rectangle(x, 0, w, hoehe);
                x += w + Design.S(8);
            }
            Size = new Size(x, hoehe);
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            int neu = -1;
            for (int i = 0; i < flaechen.Length; i++) if (flaechen[i].Contains(e.Location)) neu = i;
            if (neu != ueber) { ueber = neu; Invalidate(); }
        }
        protected override void OnMouseLeave(EventArgs e) { ueber = -1; Invalidate(); }
        protected override void OnMouseClick(MouseEventArgs e)
        {
            for (int i = 0; i < flaechen.Length; i++) if (flaechen[i].Contains(e.Location)) Gewaehlt = i;
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.Clear(Parent != null ? Parent.BackColor : Design.Flaeche);
            for (int i = 0; i < namen.Length; i++)
            {
                Color farbe = i == gewaehlt ? Design.Tinte : i == ueber ? Design.Tinte2 : Design.Gedaempft;
                TextRenderer.DrawText(g, namen[i], Font, flaechen[i], farbe,
                    TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine);
                if (i == gewaehlt)
                    using (SolidBrush b = new SolidBrush(Design.Akzent))
                        g.FillRectangle(b, flaechen[i].X + Design.S(12), Height - Design.S(2), flaechen[i].Width - Design.S(24), Design.S(2));
            }
        }
    }

    // Schieberegler mit Eingabefeld daneben (auch für Kommazahlen)
    class ZahlRegler : FlowLayoutPanel
    {
        readonly TrackBar regler = new TrackBar();
        readonly NumericUpDown feld = new NumericUpDown();
        readonly int faktor;
        bool intern;
        public event Action Geaendert;

        public ZahlRegler(decimal min, decimal max, int nachkomma, decimal schritt)
        {
            AutoSize = true;
            WrapContents = false;
            BackColor = Design.Flaeche;
            Margin = new Padding(0, Design.S(2), 0, Design.S(2));
            faktor = (int)Math.Pow(10, nachkomma);

            regler.Minimum = (int)(min * faktor);
            regler.Maximum = (int)(max * faktor);
            regler.SmallChange = Math.Max(1, (int)(schritt * faktor));
            regler.LargeChange = regler.SmallChange * 5;
            regler.TickStyle = TickStyle.None;
            regler.AutoSize = false;
            regler.Size = new Size(Design.S(260), Design.S(32));
            regler.BackColor = Design.Flaeche;
            regler.Margin = new Padding(0);

            feld.Minimum = min;
            feld.Maximum = max;
            feld.DecimalPlaces = nachkomma;
            feld.Increment = schritt;
            feld.Width = Design.S(110);
            feld.Font = Design.Schrift(14);
            feld.Margin = new Padding(Design.S(8), Design.S(2), 0, 0);
            feld.TextAlign = HorizontalAlignment.Left;

            regler.ValueChanged += delegate
            {
                if (intern) return;
                intern = true;
                // auf Schrittweite runden
                decimal w = (decimal)regler.Value / faktor;
                w = Math.Round(w / schritt) * schritt;
                feld.Value = Math.Max(min, Math.Min(max, w));
                intern = false;
                if (Geaendert != null) Geaendert();
            };
            feld.ValueChanged += delegate
            {
                if (intern) return;
                intern = true;
                regler.Value = Math.Max(regler.Minimum, Math.Min(regler.Maximum, (int)(feld.Value * faktor)));
                intern = false;
                if (Geaendert != null) Geaendert();
            };

            Controls.Add(regler);
            Controls.Add(feld);
        }

        public decimal Wert
        {
            get { return feld.Value; }
            set
            {
                intern = true;
                feld.Value = Math.Max(feld.Minimum, Math.Min(feld.Maximum, value));
                regler.Value = Math.Max(regler.Minimum, Math.Min(regler.Maximum, (int)(feld.Value * faktor)));
                intern = false;
            }
        }

        // Höchstwert ändern (z. B. Schichtzahl des Modells); der Wert bleibt, soweit er passt
        public void Hoechstwert(decimal max)
        {
            if (max <= feld.Minimum || max == feld.Maximum) return;
            decimal w = feld.Value;
            intern = true;
            feld.Maximum = max;
            regler.Maximum = (int)(max * faktor);
            feld.Value = Math.Min(w, max);
            regler.Value = Math.Max(regler.Minimum, Math.Min(regler.Maximum, (int)(feld.Value * faktor)));
            intern = false;
        }

        protected override void OnEnabledChanged(EventArgs e)
        {
            base.OnEnabledChanged(e);
            regler.Enabled = Enabled;
            feld.Enabled = Enabled;
        }
    }

    // App-Symbol in der Kopfzeile: ACT-Logo (38 px). Ohne Logodatei die Kachel mit drei Strichen.
    class LogoKachel : Control
    {
        public LogoKachel()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer, true);
            Size = new Size(Design.S(38), Design.S(38));
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(Parent != null ? Parent.BackColor : Design.Flaeche);
            if (Design.AppSymbol != null)
            {
                g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                g.DrawImage(Design.AppSymbol, new Rectangle(0, 0, Width, Height));
                return;
            }
            using (GraphicsPath p = Design.RundRechteck(new Rectangle(0, 0, Width - 1, Height - 1), Design.S(10)))
            using (SolidBrush b = new SolidBrush(Design.Navy)) g.FillPath(b, p);

            int x = Design.S(9), w = Width - Design.S(18), h = Design.S(3);
            int[] ys = { Design.S(11), Design.S(17), Design.S(23) };
            for (int i = 0; i < 3; i++)
                using (SolidBrush b = new SolidBrush(i == 2 ? Design.Akzent : Design.Weiss))
                    g.FillRectangle(b, x, ys[i], i == 1 ? w - Design.S(6) : w, h);
        }
    }

    // Eintrag für Auswahllisten: Wert für die Kommandozeile, Text für die Anzeige
    class Wahl
    {
        public string Wert;
        public string Anzeige;
        public Wahl(string wert, string anzeige) { Wert = wert; Anzeige = anzeige; }
        public override string ToString() { return Anzeige; }

        public static ComboBox Liste(params Wahl[] eintraege)
        {
            ComboBox c = new ComboBox();
            c.DropDownStyle = ComboBoxStyle.DropDownList;
            c.FlatStyle = FlatStyle.Flat;
            c.Font = Design.Schrift(14);
            c.Width = Design.S(340);
            c.Margin = new Padding(0, Design.S(4), 0, Design.S(4));
            c.Items.AddRange(eintraege);
            SelbstMalen(c);
            return c;
        }

        // Auswahllisten selbst malen: Windows zeichnet das Feld einer DropDownList sonst oft weiß,
        // auch im dunklen Modus. Farben kommen beim Malen aus Design, passen also nach dem Umschalten.
        public static void SelbstMalen(ComboBox c)
        {
            c.DrawMode = DrawMode.OwnerDrawFixed;
            c.ItemHeight = Math.Max(c.ItemHeight, c.Font.Height + Design.S(4));
            c.DrawItem += delegate(object s, DrawItemEventArgs e)
            {
                bool markiert = (e.State & DrawItemState.Selected) != 0 && (e.State & DrawItemState.ComboBoxEdit) == 0;
                Color hg = markiert ? Design.AkzentHell : (Design.Dunkel ? Design.Feld : SystemColors.Window);
                using (SolidBrush b = new SolidBrush(hg)) e.Graphics.FillRectangle(b, e.Bounds);
                if (e.Index >= 0)
                {
                    string t = c.GetItemText(c.Items[e.Index]);
                    TextRenderer.DrawText(e.Graphics, t, c.Font, new Rectangle(e.Bounds.X + Design.S(3), e.Bounds.Y, e.Bounds.Width - Design.S(3), e.Bounds.Height),
                        Design.Tinte, TextFormatFlags.VerticalCenter | TextFormatFlags.Left | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
                }
            };
        }

        public static void Setzen(ComboBox c, string wert)
        {
            for (int i = 0; i < c.Items.Count; i++)
                if (((Wahl)c.Items[i]).Wert == wert) { c.SelectedIndex = i; return; }
            if (c.Items.Count > 0) c.SelectedIndex = 0;
        }

        public static string Lesen(ComboBox c)
        {
            Wahl w = c.SelectedItem as Wahl;
            return w != null ? w.Wert : "";
        }
    }
}

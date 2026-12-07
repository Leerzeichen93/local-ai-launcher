// ChatSeite.cs
// Reiter „Chat“: Chatfenster direkt im Starter, mit gespeicherten Unterhaltungen wie bei claude.ai.
//   Jeder Chat liegt als Datei chats\<ID>.json neben dem Starter. Links die Liste, rechts der Verlauf.
//   Weitermachen geht jederzeit, auch nach Neustart von Modell oder Starter: der ganze bisherige Verlauf
//   wird mit jeder Frage wieder an den laufenden Server geschickt (llama.cpp oder Strata).

using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Net;
using System.Text;
using System.Threading;
using System.Web.Script.Serialization;
using System.Windows.Forms;

namespace ModellStarter
{
    class ChatNachricht
    {
        public string Rolle = "user", Text = "", Denken = "", Modell = "", Statistik = "";
        public DateTime Zeit = DateTime.Now;
    }

    class Chat
    {
        public string Id = "", Titel = "Neuer Chat";
        public DateTime Erstellt = DateTime.Now, Geaendert = DateTime.Now;
        public readonly List<ChatNachricht> Nachrichten = new List<ChatNachricht>();
        public string Datei = "";
        public override string ToString() { return Titel; }
    }

    static class ChatSpeicher
    {
        public static string Ordner(Konfiguration k) { return Path.Combine(k.ProgrammOrdner, "chats"); }

        static string ZeitText(DateTime t) { return t.ToString("o", CultureInfo.InvariantCulture); }
        static DateTime ZeitLesen(object o)
        {
            DateTime t;
            return o is string && DateTime.TryParse((string)o, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out t) ? t : DateTime.Now;
        }

        public static List<Chat> Alle(Konfiguration k)
        {
            List<Chat> l = new List<Chat>();
            string o = Ordner(k);
            if (!Directory.Exists(o)) return l;
            foreach (string f in Directory.GetFiles(o, "*.json"))
            {
                try { l.Add(Laden(f)); } catch { }
            }
            l.Sort(delegate(Chat a, Chat b) { return b.Geaendert.CompareTo(a.Geaendert); });
            return l;
        }

        public static Chat Laden(string datei)
        {
            JavaScriptSerializer json = new JavaScriptSerializer();
            json.MaxJsonLength = int.MaxValue;
            Dictionary<string, object> d = (Dictionary<string, object>)json.DeserializeObject(File.ReadAllText(datei, Encoding.UTF8));
            Chat c = new Chat();
            c.Datei = datei;
            object o;
            c.Id = d.TryGetValue("id", out o) && o is string ? (string)o : Path.GetFileNameWithoutExtension(datei);
            if (d.TryGetValue("titel", out o) && o is string) c.Titel = (string)o;
            if (d.TryGetValue("erstellt", out o)) c.Erstellt = ZeitLesen(o);
            if (d.TryGetValue("geaendert", out o)) c.Geaendert = ZeitLesen(o);
            object[] n = d.TryGetValue("nachrichten", out o) ? o as object[] : null;
            if (n != null)
                foreach (object x in n)
                {
                    Dictionary<string, object> m = x as Dictionary<string, object>;
                    if (m == null) continue;
                    ChatNachricht cn = new ChatNachricht();
                    if (m.TryGetValue("rolle", out o) && o is string) cn.Rolle = (string)o;
                    if (m.TryGetValue("text", out o) && o is string) cn.Text = (string)o;
                    if (m.TryGetValue("denken", out o) && o is string) cn.Denken = (string)o;
                    if (m.TryGetValue("modell", out o) && o is string) cn.Modell = (string)o;
                    if (m.TryGetValue("statistik", out o) && o is string) cn.Statistik = (string)o;
                    if (m.TryGetValue("zeit", out o)) cn.Zeit = ZeitLesen(o);
                    c.Nachrichten.Add(cn);
                }
            return c;
        }

        public static void Speichern(Konfiguration k, Chat c)
        {
            Directory.CreateDirectory(Ordner(k));
            if (c.Id.Length == 0) c.Id = DateTime.Now.ToString("yyyy-MM-dd_HH-mm-ss", CultureInfo.InvariantCulture) + "_" + Guid.NewGuid().ToString("N").Substring(0, 6);
            if (c.Datei.Length == 0) c.Datei = Path.Combine(Ordner(k), c.Id + ".json");
            List<object> n = new List<object>();
            foreach (ChatNachricht m in c.Nachrichten)
            {
                Dictionary<string, object> d = new Dictionary<string, object>();
                d["rolle"] = m.Rolle; d["text"] = m.Text; d["zeit"] = ZeitText(m.Zeit);
                if (m.Denken.Length > 0) d["denken"] = m.Denken;
                if (m.Modell.Length > 0) d["modell"] = m.Modell;
                if (m.Statistik.Length > 0) d["statistik"] = m.Statistik;
                n.Add(d);
            }
            Dictionary<string, object> w = new Dictionary<string, object>();
            w["id"] = c.Id; w["titel"] = c.Titel; w["erstellt"] = ZeitText(c.Erstellt); w["geaendert"] = ZeitText(c.Geaendert);
            w["nachrichten"] = n.ToArray();
            JavaScriptSerializer json = new JavaScriptSerializer();
            json.MaxJsonLength = int.MaxValue;
            string tmp = c.Datei + ".tmp";
            File.WriteAllText(tmp, json.Serialize(w), new UTF8Encoding(false));
            if (File.Exists(c.Datei)) File.Delete(c.Datei);
            File.Move(tmp, c.Datei);
        }

        // Löschen = in chats\geloescht verschieben (rückholbar)
        public static void Loeschen(Konfiguration k, Chat c)
        {
            if (c.Datei.Length == 0 || !File.Exists(c.Datei)) return;
            string z = Path.Combine(Ordner(k), "geloescht");
            Directory.CreateDirectory(z);
            string ziel = Path.Combine(z, Path.GetFileName(c.Datei));
            if (File.Exists(ziel)) File.Delete(ziel);
            File.Move(c.Datei, ziel);
        }
    }

    class ChatSeite : Panel
    {
        [System.Runtime.InteropServices.DllImport("user32.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
        static extern IntPtr SendMessage(IntPtr h, int msg, IntPtr w, string l);
        [System.Runtime.InteropServices.DllImport("user32.dll")]
        static extern IntPtr SendMessage(IntPtr h, int msg, IntPtr w, IntPtr l);
        [System.Runtime.InteropServices.DllImport("user32.dll")]
        static extern IntPtr SendMessage(IntPtr h, int msg, IntPtr w, ref Point l);
        [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)]
        struct ScrollInfo { public uint cbSize, fMask; public int nMin, nMax; public uint nPage; public int nPos, nTrackPos; }
        [System.Runtime.InteropServices.DllImport("user32.dll")]
        static extern bool GetScrollInfo(IntPtr h, int bar, ref ScrollInfo si);
        const int WM_SETREDRAW = 0x000B, WM_VSCROLL = 0x0115, SB_BOTTOM = 7, EM_GETSCROLLPOS = 0x0400 + 221, EM_SETSCROLLPOS = 0x0400 + 222;

        readonly Konfiguration konfig;
        readonly ListBox liste;
        readonly TextBox suche, eingabe;
        readonly RichTextBox verlauf;
        readonly Label titel, info;
        readonly Knopf senden, stopp;
        readonly Schalter gedaechtnisMit;
        readonly System.Windows.Forms.Timer takt;
        List<Chat> alle = new List<Chat>();
        Chat chat;

        // laufende Antwort
        volatile bool laeuft, abbrechen;
        HttpWebRequest anfrage;
        readonly object sperre = new object();
        readonly StringBuilder neuText = new StringBuilder(), neuDenken = new StringBuilder();
        string fertigFehler;
        bool fertig;
        ChatNachricht antwort;

        // Anzeige: klappbare Gedanken
        class Klappe { public int Start, Laenge; public ChatNachricht Nachricht; }
        readonly List<Klappe> klappen = new List<Klappe>();
        readonly Dictionary<ChatNachricht, bool> offen = new Dictionary<ChatNachricht, bool>();
        readonly HashSet<ChatNachricht> vonHand = new HashSet<ChatNachricht>();   // selbst auf-/zugeklappt: nicht mehr automatisch
        // laufende Antwort: vollständiger Rohtext, angezeigter Stand
        readonly StringBuilder liveRoh = new StringBuilder(), liveDenken = new StringBuilder();
        int liveStart, gezeigtDenken, gezeigtText;
        bool gezeigtOffen;
        DateTime letzteKopfzeile;

        // Leistung der laufenden Antwort (vom Lese-Thread gefüllt, unter sperre)
        Label leistung;
        DateTime gesendet, ersteAusgabe, letzteAusgabe;
        int stuecke, kontextGroesse;
        double tokS = -1, promptTokS = -1;
        long tokAusgabe = -1, tokPrompt = -1, tokCache = -1;

        public Func<int> Port;
        public Func<bool> Bereit;
        public Func<string> Modell;
        public Func<string> Schluessel;

        static int S(int p) { return Design.S(p); }

        public ChatSeite(Konfiguration k)
        {
            konfig = k;
            BackColor = Design.Hintergrund;

            // ---------------- links: Liste der Chats
            Karte links = new Karte();
            links.Dock = DockStyle.Left;
            links.Width = S(320);
            links.Inhalt.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            links.Inhalt.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            links.Inhalt.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            links.Inhalt.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            links.Inhalt.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            links.Titel("Chats", null);
            Knopf neu = new Knopf("Neuer Chat", KnopfArt.Primaer);
            neu.Margin = new Padding(0, 0, 0, S(10));
            neu.Click += delegate { NeuerChat(); };
            links.Inhalt.Controls.Add(neu, 0, 1);
            suche = new TextBox();
            suche.Font = Design.Schrift(14);
            suche.Dock = DockStyle.Top;
            suche.Margin = new Padding(0, 0, 0, S(8));
            suche.TextChanged += delegate { ListeFuellen(); };
            suche.HandleCreated += delegate { if (!Plattform.IstLinux) try { SendMessage(suche.Handle, 0x1501, (IntPtr)1, "Chats durchsuchen"); } catch { } };
            links.Inhalt.Controls.Add(suche, 0, 2);
            liste = new ListBox();
            liste.Dock = DockStyle.Fill;
            liste.BorderStyle = BorderStyle.None;
            liste.DrawMode = DrawMode.OwnerDrawFixed;
            liste.ItemHeight = S(52);
            liste.IntegralHeight = false;
            liste.DrawItem += ZeileMalen;
            liste.SelectedIndexChanged += delegate { Chat c = liste.SelectedItem as Chat; if (c != null && c != chat) Oeffnen(c); };
            links.Inhalt.Controls.Add(liste, 0, 3);
            FlowLayoutPanel lk = new FlowLayoutPanel();
            lk.AutoSize = true;
            lk.WrapContents = true;
            lk.BackColor = Design.Flaeche;
            lk.Margin = new Padding(0, S(10), 0, 0);
            Knopf umbenennen = new Knopf("Umbenennen", KnopfArt.Sekundaer);
            umbenennen.Margin = new Padding(0, 0, S(8), 0);
            umbenennen.Click += delegate { Umbenennen(); };
            Knopf loeschen = new Knopf("Löschen", KnopfArt.Sekundaer);
            loeschen.Click += delegate { Loeschen(); };
            lk.Controls.Add(umbenennen);
            lk.Controls.Add(loeschen);
            links.Inhalt.Controls.Add(lk, 0, 4);

            Panel abstand = new Panel();
            abstand.Dock = DockStyle.Left;
            abstand.Width = S(16);

            // ---------------- rechts: Verlauf und Eingabe
            Karte rechts = new Karte();
            rechts.Dock = DockStyle.Fill;
            rechts.Inhalt.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            rechts.Inhalt.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            rechts.Inhalt.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            rechts.Inhalt.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            titel = Design.Text("Neuer Chat", 17, Design.Tinte, true);
            titel.Margin = new Padding(0, S(4), 0, S(2));
            rechts.Inhalt.Controls.Add(titel, 0, 0);
            info = Design.Text("", 13, Design.Gedaempft, false);
            info.Margin = new Padding(0, 0, 0, S(10));
            rechts.Inhalt.Controls.Add(info, 0, 1);
            verlauf = new RichTextBox();
            verlauf.Dock = DockStyle.Fill;
            verlauf.ReadOnly = true;
            Kopiermenue.Fuer(verlauf);
            verlauf.BorderStyle = BorderStyle.None;
            verlauf.BackColor = Design.Flaeche;
            verlauf.Font = Design.Schrift(15);
            verlauf.DetectUrls = true;
            verlauf.LinkClicked += delegate(object o, LinkClickedEventArgs e) { try { Plattform.Oeffnen(e.LinkText); } catch { } };
            verlauf.MouseUp += delegate(object o, MouseEventArgs e)
            {
                if (e.Button != MouseButtons.Left || verlauf.SelectionLength > 0) return;
                Klappe kl = KlappeBei(e.Location);
                if (kl != null) Umklappen(kl.Nachricht);
            };
            verlauf.MouseMove += delegate(object o, MouseEventArgs e)
            {
                Cursor c = KlappeBei(e.Location) != null ? Cursors.Hand : Cursors.IBeam;
                if (verlauf.Cursor != c) verlauf.Cursor = c;
            };
            rechts.Inhalt.Controls.Add(verlauf, 0, 2);

            TableLayoutPanel unten = new TableLayoutPanel();
            unten.ColumnCount = 2;
            unten.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            unten.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            unten.RowCount = 2;
            unten.AutoSize = true;
            unten.Dock = DockStyle.Fill;
            unten.BackColor = Design.Flaeche;
            unten.Margin = new Padding(0, S(12), 0, 0);
            eingabe = new TextBox();
            eingabe.Multiline = true;
            eingabe.AcceptsReturn = true;
            eingabe.ScrollBars = ScrollBars.Vertical;
            eingabe.Font = Design.Schrift(15);
            eingabe.Height = S(96);
            eingabe.Dock = DockStyle.Fill;
            eingabe.BorderStyle = BorderStyle.FixedSingle;
            eingabe.Margin = new Padding(0, 0, S(10), 0);
            eingabe.KeyDown += delegate(object o, KeyEventArgs e)
            {
                if (e.KeyCode == Keys.Enter && !e.Shift) { e.SuppressKeyPress = true; Senden(); }
            };
            unten.Controls.Add(eingabe, 0, 0);
            FlowLayoutPanel kn = new FlowLayoutPanel();
            kn.FlowDirection = FlowDirection.TopDown;
            kn.AutoSize = true;
            kn.BackColor = Design.Flaeche;
            kn.Margin = new Padding(0);
            senden = new Knopf("Senden", KnopfArt.Primaer);
            senden.Margin = new Padding(0, 0, 0, S(8));
            senden.Click += delegate { Senden(); };
            stopp = new Knopf("Stopp", KnopfArt.Sekundaer);
            stopp.Margin = new Padding(0);
            stopp.Enabled = false;
            stopp.Click += delegate { Abbrechen(); };
            kn.Controls.Add(senden);
            kn.Controls.Add(stopp);
            unten.Controls.Add(kn, 1, 0);
            gedaechtnisMit = new Schalter("Gedächtnis mitschicken (Text aus dem Reiter „Gedächtnis“)");
            gedaechtnisMit.Margin = new Padding(0, S(8), 0, 0);
            gedaechtnisMit.Checked = false;
            unten.Controls.Add(gedaechtnisMit, 0, 1);
            Label tipp = Design.Text("Enter sendet, Umschalt+Enter neue Zeile", 13, Design.Gedaempft, false);
            tipp.Margin = new Padding(0, S(12), 0, 0);
            unten.Controls.Add(tipp, 1, 1);
            leistung = Design.Text("", 13, Design.Gedaempft, false);
            leistung.Margin = new Padding(0, S(8), 0, 0);
            leistung.AutoSize = true;
            unten.Controls.Add(leistung, 0, 2);
            unten.SetColumnSpan(leistung, 2);
            unten.RowCount = 3;
            rechts.Inhalt.Controls.Add(unten, 0, 3);

            Controls.Add(rechts);
            Controls.Add(abstand);
            Controls.Add(links);

            takt = new System.Windows.Forms.Timer();
            takt.Interval = 60;
            takt.Tick += delegate { Uebernehmen(); };

            VisibleChanged += delegate { if (Visible) { if (alle.Count == 0 || chat == null) Laden(); InfoZeigen(); eingabe.Focus(); } };
        }

        // ---------------------------------------------------------------- Liste

        void Laden()
        {
            try { alle = ChatSpeicher.Alle(konfig); } catch { alle = new List<Chat>(); }
            ListeFuellen();
            if (chat == null)
            {
                if (alle.Count > 0) Oeffnen(alle[0]); else NeuerChat();
            }
        }

        void ListeFuellen()
        {
            string s = suche.Text.Trim();
            liste.BeginUpdate();
            liste.Items.Clear();
            foreach (Chat c in alle)
            {
                if (s.Length > 0 && c.Titel.IndexOf(s, StringComparison.OrdinalIgnoreCase) < 0 && !Enthaelt(c, s)) continue;
                liste.Items.Add(c);
            }
            if (chat != null && liste.Items.Contains(chat)) liste.SelectedItem = chat;
            liste.EndUpdate();
        }

        static bool Enthaelt(Chat c, string s)
        {
            foreach (ChatNachricht m in c.Nachrichten) if (m.Text.IndexOf(s, StringComparison.OrdinalIgnoreCase) >= 0) return true;
            return false;
        }

        void ZeileMalen(object sender, DrawItemEventArgs e)
        {
            if (e.Index < 0) return;
            Chat c = (Chat)liste.Items[e.Index];
            bool gewaehlt = (e.State & DrawItemState.Selected) != 0;
            using (SolidBrush b = new SolidBrush(gewaehlt ? Design.AkzentHell : Design.Flaeche)) e.Graphics.FillRectangle(b, e.Bounds);
            Rectangle t = new Rectangle(e.Bounds.X + S(10), e.Bounds.Y + S(6), e.Bounds.Width - S(16), S(22));
            using (Font f = Design.SchriftHalbfett(14))
                TextRenderer.DrawText(e.Graphics, c.Titel, f, t, Design.Tinte, TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix | TextFormatFlags.Left);
            Rectangle u = new Rectangle(t.X, t.Bottom, t.Width, S(20));
            int n = 0; foreach (ChatNachricht m in c.Nachrichten) if (m.Rolle == "user") n++;
            using (Font f = Design.Schrift(13))
                TextRenderer.DrawText(e.Graphics, ClaudeSitzungen.ZeitText(c.Geaendert) + " · " + n + (n == 1 ? " Frage" : " Fragen"), f, u, Design.Gedaempft, TextFormatFlags.EndEllipsis | TextFormatFlags.Left);
            using (Pen p = new Pen(Design.Linie)) e.Graphics.DrawLine(p, e.Bounds.Left, e.Bounds.Bottom - 1, e.Bounds.Right, e.Bounds.Bottom - 1);
        }

        void NeuerChat()
        {
            if (laeuft) return;
            // leeren, ungespeicherten Chat wiederverwenden
            if (chat != null && chat.Nachrichten.Count == 0 && chat.Datei.Length == 0) { eingabe.Focus(); return; }
            chat = new Chat();
            liste.ClearSelected();
            Zeichnen();
            eingabe.Focus();
        }

        void Oeffnen(Chat c)
        {
            if (laeuft) { if (liste.SelectedItem != chat) liste.SelectedItem = chat; return; }
            chat = c;
            Zeichnen();
            eingabe.Focus();
        }

        void Umbenennen()
        {
            if (chat == null || laeuft) return;
            string n = Eingabe.Fragen(FindForm(), "Chat umbenennen", "Name des Chats:", chat.Titel);
            if (n == null || n.Trim().Length == 0) return;
            chat.Titel = n.Trim();
            Speichern();
            ListeFuellen();
            titel.Text = chat.Titel;
        }

        void Loeschen()
        {
            if (chat == null || laeuft) return;
            if (Hinweisfenster.Show(FindForm(), "Chat „" + chat.Titel + "“ löschen?\n\nEr wird in den Ordner chats\\geloescht verschoben.", "Chats",
                MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;
            try { ChatSpeicher.Loeschen(konfig, chat); } catch { }
            alle.Remove(chat);
            chat = null;
            ListeFuellen();
            if (alle.Count > 0) Oeffnen(alle[0]); else NeuerChat();
        }

        void Speichern()
        {
            if (chat == null || chat.Nachrichten.Count == 0) return;
            try { ChatSpeicher.Speichern(konfig, chat); }
            catch (Exception ex) { info.Text = "Nicht gespeichert: " + ex.Message; }
        }

        // ---------------------------------------------------------------- Anzeige

        void InfoZeigen()
        {
            bool bereit = Bereit != null && Bereit();
            string m = Modell != null ? Modell() : "";
            info.ForeColor = Design.Gedaempft;
            info.Text = bereit ? "Antwortet: " + m + " (Port " + Port() + ")" : "Server aus: links ein Modell wählen und oben „Server starten“. Der Chat bleibt gespeichert.";
        }

        void Zeichnen() { Zeichnen(false); }

        // ganzer Verlauf neu; halten = Bildlaufposition behalten (beim Auf-/Zuklappen)
        void Zeichnen(bool halten)
        {
            titel.Text = chat != null ? chat.Titel : "Neuer Chat";
            Point pos = BildlaufLesen();
            Neuzeichnen(false);
            verlauf.Clear();
            klappen.Clear();
            if (chat == null || chat.Nachrichten.Count == 0)
            {
                Anhaengen("Stell eine Frage. Der Chat wird automatisch gespeichert und erscheint links in der Liste. "
                    + "Du kannst ihn später jederzeit weiterführen, auch mit einem anderen Modell.\n", Design.Gedaempft, Design.Schrift(15));
            }
            else foreach (ChatNachricht m in chat.Nachrichten) NachrichtZeichnen(m, false);
            if (laeuft && antwort != null) { liveStart = verlauf.TextLength; LiveZeichnen(); }
            if (halten) BildlaufSetzen(pos);
            else NachUnten();
            Neuzeichnen(true);
            if (!halten) NachUnten();
            InfoZeigen();
        }

        bool IstOffen(ChatNachricht m) { bool o; return offen.TryGetValue(m, out o) && o; }

        static int Woerter(string t)
        {
            int n = 0; bool imWort = false;
            foreach (char c in t) { bool w = !char.IsWhiteSpace(c); if (w && !imWort) n++; imWort = w; }
            return n;
        }

        // Kopfzeile der Gedanken (klickbar)
        void GedankenKopf(ChatNachricht m, bool denktNoch)
        {
            bool o = IstOffen(m);
            string t = denktNoch
                ? (o ? "▼ Denkt …" : "▶ Denkt … (" + Woerter(m.Denken) + " Wörter, zum Anzeigen klicken)")
                : (o ? "▼ Gedanken ausblenden" : "▶ Gedanken anzeigen (" + Woerter(m.Denken) + " Wörter)");
            Klappe k = new Klappe();
            k.Start = verlauf.TextLength; k.Laenge = t.Length; k.Nachricht = m;
            klappen.Add(k);
            Anhaengen(t + "\n", Design.AkzentText, Design.SchriftHalbfett(13));
        }

        void NachrichtZeichnen(ChatNachricht m) { NachrichtZeichnen(m, false); }

        // live = laufende Antwort: ohne Abschluss, damit weiterer Text direkt angehängt werden kann
        void NachrichtZeichnen(ChatNachricht m, bool live)
        {
            bool du = m.Rolle == "user";
            Kopf(du ? "Du" : (m.Modell.Length > 0 ? m.Modell : "Modell"), du ? Design.Tinte : Design.AkzentText, m.Zeit);
            if (m.Denken.Length > 0)
            {
                bool denktNoch = live && m.Text.Length == 0;
                GedankenKopf(m, denktNoch);
                if (IstOffen(m)) Anhaengen(m.Denken.Trim('\n') + (denktNoch ? "" : "\n\n"), Design.Gedaempft, Design.Schrift(13));
            }
            Inhalt(m.Text, !live);
            if (!live && m.Statistik.Length > 0) Anhaengen(m.Statistik + "\n", Design.Gedaempft, Design.Schrift(12));
            if (!live) Anhaengen("\n", Design.Tinte, Design.Schrift(10));
        }

        void Kopf(string wer, Color farbe, DateTime zeit)
        {
            Anhaengen(wer, farbe, Design.SchriftHalbfett(15));
            Anhaengen("   " + ClaudeSitzungen.ZeitText(zeit) + "\n", Design.Gedaempft, Design.Schrift(13));
        }

        // Text mit Codeblöcken (```) in Festbreitenschrift
        void Inhalt(string text) { Inhalt(text, true); }

        void Inhalt(string text, bool abschliessen)
        {
            string[] teile = text.Replace("\r\n", "\n").Split(new string[] { "```" }, StringSplitOptions.None);
            for (int i = 0; i < teile.Length; i++)
            {
                if (i % 2 == 1)
                {
                    string code = teile[i];
                    int nl = code.IndexOf('\n');
                    if (nl >= 0 && nl < 20 && code.Substring(0, nl).Trim().IndexOf(' ') < 0) code = code.Substring(nl + 1);   // Sprachangabe weglassen
                    else if (nl < 0 && !abschliessen) code = "";   // Sprachangabe kommt gerade erst
                    Anhaengen(abschliessen || i < teile.Length - 1 ? code.TrimEnd('\n') + "\n" : code, Design.Tinte2, Design.Festbreite(14));
                }
                else Anhaengen(teile[i], Design.Tinte, Design.Schrift(15));
            }
            if (abschliessen && !text.EndsWith("\n")) Anhaengen("\n", Design.Tinte, Design.Schrift(15));
        }

        void Anhaengen(string text, Color farbe, Font schrift)
        {
            if (text.Length == 0) return;
            verlauf.SelectionStart = verlauf.TextLength;
            verlauf.SelectionLength = 0;
            verlauf.SelectionColor = farbe;
            verlauf.SelectionFont = schrift;
            verlauf.AppendText(text);
        }

        // ---------------------------------------------------------------- Bildlauf (Windows: ohne Flackern)

        void Neuzeichnen(bool an)
        {
            if (Plattform.IstLinux || !verlauf.IsHandleCreated) return;
            try { SendMessage(verlauf.Handle, WM_SETREDRAW, (IntPtr)(an ? 1 : 0), IntPtr.Zero); } catch { }
            if (an) verlauf.Invalidate();
        }

        Point BildlaufLesen()
        {
            Point p = Point.Empty;
            if (!Plattform.IstLinux && verlauf.IsHandleCreated) try { SendMessage(verlauf.Handle, EM_GETSCROLLPOS, IntPtr.Zero, ref p); } catch { }
            return p;
        }

        void BildlaufSetzen(Point p)
        {
            if (!Plattform.IstLinux && verlauf.IsHandleCreated) try { SendMessage(verlauf.Handle, EM_SETSCROLLPOS, IntPtr.Zero, ref p); } catch { }
        }

        // Ist das Ende sichtbar? Nur dann läuft die Anzeige beim Schreiben mit.
        bool AmEnde()
        {
            if (Plattform.IstLinux || !verlauf.IsHandleCreated) return true;
            try
            {
                ScrollInfo si = new ScrollInfo();
                si.cbSize = (uint)System.Runtime.InteropServices.Marshal.SizeOf(typeof(ScrollInfo));
                si.fMask = 0x17;   // SIF_ALL
                if (!GetScrollInfo(verlauf.Handle, 1, ref si)) return true;
                if (si.nMax <= (int)si.nPage) return true;                       // passt ganz hinein
                return si.nPos + (int)si.nPage >= si.nMax - S(80);               // ganz unten (etwas Spielraum)
            }
            catch { return true; }
        }

        void NachUnten()
        {
            if (!Plattform.IstLinux && verlauf.IsHandleCreated)
            {
                try { SendMessage(verlauf.Handle, WM_VSCROLL, (IntPtr)SB_BOTTOM, IntPtr.Zero); return; } catch { }
            }
            verlauf.SelectionStart = verlauf.TextLength;
            verlauf.ScrollToCaret();
        }

        Klappe KlappeBei(Point p)
        {
            if (klappen.Count == 0) return null;
            int i;
            try { i = verlauf.GetCharIndexFromPosition(p); } catch { return null; }
            foreach (Klappe k in klappen)
                if (i >= k.Start && i <= k.Start + k.Laenge)
                {
                    // nur wenn der Mauszeiger wirklich auf der Zeile steht (nicht rechts daneben im Leeren)
                    try { Point a = verlauf.GetPositionFromCharIndex(k.Start); if (p.Y < a.Y || p.Y > a.Y + S(24)) return null; } catch { }
                    return k;
                }
            return null;
        }

        void Umklappen(ChatNachricht m)
        {
            offen[m] = !IstOffen(m);
            vonHand.Add(m);
            if (laeuft && m == antwort)
            {
                bool unten = AmEnde();
                Neuzeichnen(false);
                LiveZeichnen();
                Neuzeichnen(true);
                if (unten) NachUnten();
            }
            else Zeichnen(true);
            verlauf.SelectionLength = 0;
        }

        // laufende Antwort ab liveStart neu aufbauen
        void LiveZeichnen()
        {
            if (verlauf.TextLength > liveStart)
            {
                verlauf.SelectionStart = liveStart;
                verlauf.SelectionLength = verlauf.TextLength - liveStart;
                verlauf.SelectedText = "";
            }
            klappen.RemoveAll(delegate(Klappe k) { return k.Start >= liveStart; });
            NachrichtZeichnen(antwort, true);
            gezeigtDenken = antwort.Denken.Length;
            gezeigtText = antwort.Text.Length;
            gezeigtOffen = IstOffen(antwort);
            letzteKopfzeile = DateTime.Now;
        }

        // ---------------------------------------------------------------- Senden

        void Senden()
        {
            if (laeuft) return;
            string frage = eingabe.Text.Trim();
            if (frage.Length == 0) return;
            if (Bereit == null || !Bereit())
            {
                info.ForeColor = Design.Schlecht;
                info.Text = "Der Server läuft nicht. Links ein Modell wählen und oben „Server starten“, dann noch einmal senden.";
                return;
            }
            if (chat == null) chat = new Chat();
            bool erste = chat.Nachrichten.Count == 0;
            ChatNachricht f = new ChatNachricht();
            f.Rolle = "user"; f.Text = frage;
            chat.Nachrichten.Add(f);
            if (erste) { chat.Titel = ClaudeSitzungen.Kurz(frage, 60); chat.Erstellt = DateTime.Now; }
            chat.Geaendert = DateTime.Now;
            Speichern();
            if (!alle.Contains(chat)) alle.Insert(0, chat);
            else { alle.Remove(chat); alle.Insert(0, chat); }
            ListeFuellen();
            eingabe.Clear();
            if (erste) Zeichnen(); else NachrichtZeichnen(f);

            antwort = new ChatNachricht();
            antwort.Rolle = "assistant";
            antwort.Modell = Modell != null ? Modell() : "";
            offen[antwort] = true;   // Gedanken während des Denkens sichtbar, beim ersten Antworttext klappen sie zu
            liveRoh.Length = 0; liveDenken.Length = 0;
            liveStart = verlauf.TextLength;
            LiveZeichnen();
            NachUnten();

            // Verlauf für den Server
            List<object> nachrichten = new List<object>();
            if (gedaechtnisMit.Checked)
            {
                string g = null;
                try { g = Gedaechtnis.Lesen(konfig); } catch { }
                if (!string.IsNullOrEmpty(g)) nachrichten.Add(Nachricht("system", g));
            }
            foreach (ChatNachricht m in chat.Nachrichten) nachrichten.Add(Nachricht(m.Rolle, m.Text));
            int port = Port();
            string schluessel = Schluessel != null ? Schluessel() : null;

            lock (sperre)
            {
                gesendet = DateTime.Now; ersteAusgabe = DateTime.MinValue; letzteAusgabe = DateTime.MinValue;
                stuecke = 0; tokS = -1; promptTokS = -1; tokAusgabe = -1; tokPrompt = -1; tokCache = -1;
            }
            leistung.Text = "";
            laeuft = true; abbrechen = false; fertig = false; fertigFehler = null;
            senden.Enabled = false; stopp.Enabled = true;
            info.ForeColor = Design.Gedaempft;
            info.Text = "Liest die Frage ein …";
            takt.Start();
            Thread t = new Thread(delegate() { Anfragen(port, schluessel, nachrichten); });
            t.IsBackground = true;
            t.Start();
        }

        static Dictionary<string, object> Nachricht(string rolle, string text)
        {
            Dictionary<string, object> d = new Dictionary<string, object>();
            d["role"] = rolle; d["content"] = text;
            return d;
        }

        void Anfragen(int port, string schluessel, List<object> nachrichten)
        {
            string fehler = null;
            try
            {
                JavaScriptSerializer json = new JavaScriptSerializer();
                json.MaxJsonLength = int.MaxValue;
                Dictionary<string, object> k = new Dictionary<string, object>();
                k["model"] = "local";
                k["messages"] = nachrichten.ToArray();
                k["stream"] = true;
                Dictionary<string, object> so = new Dictionary<string, object>();
                so["include_usage"] = true;
                k["stream_options"] = so;
                kontextGroesse = KontextLesen(port, schluessel);   // je Anfrage: das Modell kann gewechselt haben
                byte[] daten = Encoding.UTF8.GetBytes(json.Serialize(k));
                HttpWebRequest r = (HttpWebRequest)WebRequest.Create("http://127.0.0.1:" + port + "/v1/chat/completions");
                r.Method = "POST";
                r.ContentType = "application/json";
                r.Proxy = null;
                r.Timeout = Timeout.Infinite;
                r.ReadWriteTimeout = 30 * 60 * 1000;
                if (!string.IsNullOrEmpty(schluessel)) r.Headers["Authorization"] = "Bearer " + schluessel;
                r.ContentLength = daten.Length;
                anfrage = r;
                using (Stream s = r.GetRequestStream()) s.Write(daten, 0, daten.Length);
                using (WebResponse w = r.GetResponse())
                using (StreamReader leser = new StreamReader(w.GetResponseStream(), Encoding.UTF8))
                {
                    string zeile;
                    while (!abbrechen && (zeile = leser.ReadLine()) != null)
                    {
                        if (!zeile.StartsWith("data:")) continue;
                        string inhalt = zeile.Substring(5).Trim();
                        if (inhalt == "[DONE]") break;
                        Dictionary<string, object> st = json.DeserializeObject(inhalt) as Dictionary<string, object>;
                        object[] wahl = st != null && st.ContainsKey("choices") ? st["choices"] as object[] : null;
                        LeistungLesen(st);
                        if (wahl == null || wahl.Length == 0) continue;
                        Dictionary<string, object> c0 = wahl[0] as Dictionary<string, object>;
                        Dictionary<string, object> delta = c0 != null && c0.ContainsKey("delta") ? c0["delta"] as Dictionary<string, object> : null;
                        if (delta == null) continue;
                        object t;
                        lock (sperre)
                        {
                            bool etwas = false;
                            if (delta.TryGetValue("reasoning_content", out t) && t is string && ((string)t).Length > 0) { neuDenken.Append((string)t); etwas = true; }
                            if (delta.TryGetValue("content", out t) && t is string && ((string)t).Length > 0) { neuText.Append((string)t); etwas = true; }
                            if (etwas)
                            {
                                stuecke++;   // ein Stück im Stream ist fast immer ein Token
                                letzteAusgabe = DateTime.Now;
                                if (ersteAusgabe == DateTime.MinValue) ersteAusgabe = letzteAusgabe;
                            }
                        }
                    }
                }
            }
            catch (WebException ex)
            {
                if (!abbrechen)
                {
                    fehler = "Keine Antwort vom Server: " + ex.Message;
                    try
                    {
                        if (ex.Response != null)
                            using (StreamReader sr = new StreamReader(ex.Response.GetResponseStream())) { string x = sr.ReadToEnd(); if (x.Length > 0) fehler += " – " + ClaudeSitzungen.Kurz(x, 300); }
                    }
                    catch { }
                }
            }
            catch (Exception ex) { fehler = "Fehler: " + ex.Message; }
            anfrage = null;
            lock (sperre) { fertig = true; fertigFehler = fehler; }
        }

        // Neue Stücke der Antwort in die Anzeige übernehmen (alle 60 ms)
        void Uebernehmen()
        {
            string t, d; bool ende; string fehler;
            lock (sperre)
            {
                t = neuText.ToString(); neuText.Length = 0;
                d = neuDenken.ToString(); neuDenken.Length = 0;
                ende = fertig; fehler = fertigFehler;
            }
            liveDenken.Append(d);
            liveRoh.Append(t);
            if (d.Length > 0 || t.Length > 0)
            {
                // Gedanken kommen entweder getrennt (reasoning_content) oder als <think> … </think> am Anfang des Textes
                string roh = liveRoh.ToString(), denken = liveDenken.ToString(), text = roh;
                string vorne = roh.TrimStart();
                if (vorne.StartsWith("<think>"))
                {
                    int e = vorne.IndexOf("</think>", StringComparison.Ordinal);
                    string innen = e < 0 ? vorne.Substring(7) : vorne.Substring(7, e - 7);
                    denken = (denken.Length > 0 ? denken + "\n" : "") + innen.Trim('\n');
                    text = e < 0 ? "" : vorne.Substring(e + 8).TrimStart('\n', '\r', ' ');
                }
                else if ("<think>".StartsWith(vorne)) text = "";   // Anfang des Tags noch unvollständig
                antwort.Denken = denken;
                antwort.Text = text;
                Anzeigen(ende);
                info.Text = text.Length > 0 ? "Schreibt …" : "Denkt …";
            }
            if (!ende) { string lt = LeistungText(false); if (leistung.Text != lt) leistung.Text = lt; return; }

            takt.Stop();
            laeuft = false;
            leistung.Text = LeistungText(true);
            antwort.Statistik = leistung.Text;
            senden.Enabled = true; stopp.Enabled = false;
            if (antwort.Text.Length > 0 || antwort.Denken.Length > 0)
            {
                if (abbrechen) antwort.Text += "\n[abgebrochen]";
                if (!vonHand.Contains(antwort)) offen[antwort] = false;
                chat.Nachrichten.Add(antwort);
                chat.Geaendert = DateTime.Now;
                Speichern();
                ListeFuellen();
                // fertige Antwort an Ort und Stelle abschließen (ohne alles neu aufzubauen)
                bool unten = AmEnde();
                Neuzeichnen(false);
                if (verlauf.TextLength > liveStart)
                {
                    verlauf.SelectionStart = liveStart;
                    verlauf.SelectionLength = verlauf.TextLength - liveStart;
                    verlauf.SelectedText = "";
                }
                klappen.RemoveAll(delegate(Klappe k) { return k.Start >= liveStart; });
                NachrichtZeichnen(antwort, false);
                Neuzeichnen(true);
                if (unten) NachUnten();
                InfoZeigen();
            }
            else
            {
                if (fehler != null && chat.Nachrichten.Count > 0 && chat.Nachrichten[chat.Nachrichten.Count - 1].Rolle == "user")
                {
                    // keine Antwort: Frage zurück ins Eingabefeld, damit sie noch einmal gesendet werden kann
                    ChatNachricht f = chat.Nachrichten[chat.Nachrichten.Count - 1];
                    chat.Nachrichten.RemoveAt(chat.Nachrichten.Count - 1);
                    eingabe.Text = f.Text;
                    if (chat.Nachrichten.Count > 0) Speichern();
                    else { try { ChatSpeicher.Loeschen(konfig, chat); } catch { } alle.Remove(chat); chat.Datei = ""; ListeFuellen(); }
                }
                Zeichnen();
            }
            if (fehler != null) { info.ForeColor = Design.Schlecht; info.Text = fehler; }
            eingabe.Focus();
        }

        // laufende Antwort fortschreiben: Neues nur anhängen, wenn das geht; sonst den Teil der Antwort neu aufbauen
        void Anzeigen(bool ende)
        {
            bool unten = AmEnde();
            bool o = IstOffen(antwort);
            // erster Antworttext: Gedanken zuklappen (außer man hat selbst geklickt)
            if (antwort.Text.Length > 0 && gezeigtText == 0 && antwort.Denken.Length > 0 && !vonHand.Contains(antwort) && o) { offen[antwort] = false; o = false; }
            string neuD = antwort.Denken.Length >= gezeigtDenken ? antwort.Denken.Substring(gezeigtDenken) : null;
            string neuT = antwort.Text.Length >= gezeigtText ? antwort.Text.Substring(gezeigtText) : null;
            bool struktur = neuD == null || neuT == null || o != gezeigtOffen
                || (gezeigtDenken == 0 && antwort.Denken.Length > 0)          // Kopfzeile der Gedanken kommt dazu
                || (gezeigtText == 0 && antwort.Text.Length > 0 && antwort.Denken.Length > 0)   // vom Denken zum Schreiben
                || (neuT.Length > 0 && neuD.Length > 0)
                || neuT.IndexOf('`') >= 0 || (gezeigtText > 0 && antwort.Text[gezeigtText - 1] == '`');
            if (!struktur && neuD.Length > 0 && antwort.Text.Length == 0)
            {
                if (o) { Anhaengen(neuD, Design.Gedaempft, Design.Schrift(13)); gezeigtDenken = antwort.Denken.Length; }
                else if ((DateTime.Now - letzteKopfzeile).TotalMilliseconds > 1000) struktur = true;   // Wortzahl in der Kopfzeile etwa jede Sekunde
            }
            else if (!struktur && neuT.Length > 0)
            {
                Anhaengen(neuT, Design.Tinte, Design.Schrift(15));
                gezeigtText = antwort.Text.Length;
            }
            if (struktur)
            {
                Neuzeichnen(false);
                LiveZeichnen();
                Neuzeichnen(true);
            }
            if (unten) NachUnten();
        }

        // Kontextgröße des Servers (llama.cpp: /props); 0 = unbekannt
        static int KontextLesen(int port, string schluessel)
        {
            try
            {
                HttpWebRequest r = (HttpWebRequest)WebRequest.Create("http://127.0.0.1:" + port + "/props");
                r.Proxy = null;
                r.Timeout = 3000;
                if (!string.IsNullOrEmpty(schluessel)) r.Headers["Authorization"] = "Bearer " + schluessel;
                using (WebResponse w = r.GetResponse())
                using (StreamReader sr = new StreamReader(w.GetResponseStream(), Encoding.UTF8))
                {
                    string j = sr.ReadToEnd();
                    System.Text.RegularExpressions.Match m = System.Text.RegularExpressions.Regex.Match(j, "\"n_ctx\"\\s*:\\s*(\\d+)");
                    if (m.Success) return int.Parse(m.Groups[1].Value);
                }
            }
            catch { }
            return 0;
        }

        static double Zahl(Dictionary<string, object> d, string k)
        {
            object o;
            if (d == null || !d.TryGetValue(k, out o) || o == null) return -1;
            try { return Convert.ToDouble(o, CultureInfo.InvariantCulture); } catch { return -1; }
        }

        // timings (llama.cpp) und usage (OpenAI-Format) aus einem Stream-Stück
        void LeistungLesen(Dictionary<string, object> st)
        {
            if (st == null) return;
            object o;
            lock (sperre)
            {
                if (st.TryGetValue("timings", out o))
                {
                    Dictionary<string, object> t = o as Dictionary<string, object>;
                    double v;
                    if ((v = Zahl(t, "predicted_per_second")) > 0) tokS = v;
                    if ((v = Zahl(t, "prompt_per_second")) > 0) promptTokS = v;
                    if ((v = Zahl(t, "predicted_n")) >= 0) tokAusgabe = (long)v;
                    if ((v = Zahl(t, "cache_n")) >= 0) tokCache = (long)v;
                    double pn = Zahl(t, "prompt_n");
                    if (pn >= 0 && tokPrompt < 0) tokPrompt = (long)pn + Math.Max(0, tokCache);
                }
                if (st.TryGetValue("usage", out o))
                {
                    Dictionary<string, object> u = o as Dictionary<string, object>;
                    double v;
                    if ((v = Zahl(u, "prompt_tokens")) >= 0) tokPrompt = (long)v;
                    if ((v = Zahl(u, "completion_tokens")) >= 0) tokAusgabe = (long)v;
                }
            }
        }

        // Zeile „Leistung“: Token pro Sekunde, Token, Zeiten, Kontext
        string LeistungText(bool ende)
        {
            CultureInfo de = new CultureInfo("de-DE");
            List<string> l = new List<string>();
            lock (sperre)
            {
                double dauer = ersteAusgabe != DateTime.MinValue ? ((ende ? letzteAusgabe : DateTime.Now) - ersteAusgabe).TotalSeconds : 0;
                double ts = tokS > 0 && ende ? tokS : (dauer > 0.5 && stuecke > 1 ? (stuecke - 1) / dauer : -1);
                long aus = tokAusgabe >= 0 && ende ? tokAusgabe : stuecke;
                if (ts > 0) l.Add(ts.ToString("0.0", de) + " Token/s");
                if (aus > 0) l.Add(aus.ToString("#,0", de) + " Token Antwort");
                if (ersteAusgabe != DateTime.MinValue) l.Add("erste Ausgabe nach " + (ersteAusgabe - gesendet).TotalSeconds.ToString("0.0", de) + " s");
                if (dauer > 0) l.Add("Dauer " + dauer.ToString("0.0", de) + " s");
                if (promptTokS > 0 && ende) l.Add("Frage gelesen mit " + promptTokS.ToString("0", de) + " Token/s");
                if (tokPrompt >= 0)
                {
                    long genutzt = tokPrompt + Math.Max(0, aus);
                    string k = "Kontext " + genutzt.ToString("#,0", de);
                    if (kontextGroesse > 0) k += " von " + kontextGroesse.ToString("#,0", de) + " Token (" + (100.0 * genutzt / kontextGroesse).ToString("0", de) + " %)";
                    else k += " Token";
                    l.Add(k);
                }
                else if (kontextGroesse > 0) l.Add("Kontext " + kontextGroesse.ToString("#,0", de) + " Token");
            }
            return string.Join("  ·  ", l.ToArray());
        }

        void Abbrechen()
        {
            abbrechen = true;
            try { HttpWebRequest r = anfrage; if (r != null) r.Abort(); } catch { }
        }

        public bool Laeuft { get { return laeuft; } }
    }
}

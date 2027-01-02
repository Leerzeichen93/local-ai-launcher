// Hilfe.cs
// Erklärungen zu allen Einstellungen, das kleine Fragezeichen hinter jeder
// Einstellung (Maus darüber oder anklicken) und der Reiter "Hilfe".

using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Text;
using System.Windows.Forms;

namespace ModellStarter
{
    static class Hilfetexte
    {
        // Reihenfolge = Reihenfolge in der Hilfe-Übersicht
        public static readonly List<KeyValuePair<string, string>> Parameter = new List<KeyValuePair<string, string>>();
        static readonly Dictionary<string, string> nachName = new Dictionary<string, string>();

        static void T(string name, string text)
        {
            Parameter.Add(new KeyValuePair<string, string>(name, text));
            nachName[name] = text;
        }

        public static string Zu(string name)
        {
            string t;
            return nachName.TryGetValue(name, out t) ? t : null;
        }

        static Hilfetexte()
        {
            T("Kontext (-c)",
                "Wie viel Text das Modell auf einmal im Blick hat: Aufgabe, gelesene Dateien, bisheriges Gespräch und Antwort. "
                + "Gemessen in Tokens (ein Token ist ungefähr ein Wortteil).\n\n"
                + "Mehr Kontext erlaubt längere Sitzungen in Claude Code, braucht aber mehr Grafikspeicher für den Zwischenspeicher (KV-Cache). "
                + "Für Claude Code sind mindestens 64 K sinnvoll.\n\n"
                + "Die Liste enthält nur Vorschläge. Du kannst jede beliebige Zahl eintippen (ab 512). "
                + "„Maximum“ rechnet den größten Kontext aus, der mit den übrigen Einstellungen in Grafik- und Arbeitsspeicher zusammen passt, "
                + "höchstens so lang, wie das Modell trainiert ist. Etwa 10 % des Arbeitsspeichers (mindestens 3 GB) bleiben für Windows und andere Programme frei. "
                + "Bei GPU-Schichten „Automatisch“ wandern dafür Teile des Modells in den Arbeitsspeicher, das macht es langsamer. "
                + "Der berechnete Wert steht neben dem Feld und geht an Server und Claude Code.\n\n"
                + "Die Liste enthält nur Vorschläge. Du kannst jede beliebige Zahl eintippen (ab 512). "
                + "„Maximum“ rechnet den größten Kontext aus, der mit den übrigen Einstellungen in Grafik- und Arbeitsspeicher zusammen passt, "
                + "höchstens so lang, wie das Modell trainiert ist. Etwa 10 % des Arbeitsspeichers (mindestens 3 GB) bleiben für Windows und andere Programme frei. "
                + "Bei GPU-Schichten „Automatisch“ wandern dafür Teile des Modells in den Arbeitsspeicher, das macht es langsamer. "
                + "Der berechnete Wert steht neben dem Feld und geht an Server und Claude Code.\n\n"
                + "Lädt das Modell nicht oder wird es sehr langsam, zuerst hier verkleinern. Claude Code bekommt automatisch denselben Wert.");
            T("GPU-Schichten (-ngl)",
                "Wie viele Schichten des Modells auf der Grafikkarte gerechnet werden.\n\n"
                + "Automatisch (empfohlen): llama.cpp legt so viel auf die Grafikkarte, wie in den Grafikspeicher passt.\n\n"
                + "Fester Wert: Mehr Schichten auf der GPU machen das Modell schneller, brauchen aber mehr Grafikspeicher. "
                + "Sind es zu viele, bricht das Laden mit einem Speicherfehler ab. 0 rechnet alles auf der CPU.");
            T("MoE-Experten auf CPU",
                "Nur für MoE-Modelle wie Qwen4-35B-A3B. Die Experten der ersten N Schichten bleiben im Arbeitsspeicher und werden von der CPU gerechnet.\n\n"
                + "Das spart viel Grafikspeicher, damit mehr Kontext auf die Grafikkarte passt. Dafür wird das Schreiben etwas langsamer.\n\n"
                + "Meist besser aus lassen: Steht „GPU-Schichten“ auf Automatisch, legt llama.cpp selbst genau so viele Experten in den Arbeitsspeicher, "
                + "dass Modell und eingestellter Kontext auf die Grafikkarte passen. Ist dieser Schalter an, verteilt llama.cpp nicht mehr selbst; "
                + "dann muss der Kontext auf die Grafikkarte passen, sonst bricht das Laden mit „out of memory“ ab.\n\n"
                + "Der Regler reicht bis zur Schichtzahl des Modells, die der Starter aus der GGUF-Datei liest. Ganz rechts liegen alle Experten im Arbeitsspeicher. "
                + "Auch der Regler für GPU-Schichten richtet sich danach.");
            T("Ladeart (--load-mode)",
                "Wie die Modelldatei in den Speicher kommt.\n\n"
                + "Ganz in den RAM laden: Die Datei wird beim Start komplett gelesen. Der Start dauert länger, danach läuft alles gleichmäßig schnell.\n\n"
                + "Nur einblenden (mmap): Startet schneller, Teile werden erst bei Bedarf von der Festplatte geholt. Der erste Lauf ist deshalb zäh.\n\n"
                + "Im RAM festhalten (mlock): Wie ganz laden, zusätzlich darf Windows nichts davon auslagern. Braucht genug freien Arbeitsspeicher.");
            T("Flash Attention (-fa)",
                "Ein Rechenverfahren, das Speicher spart und meist schneller ist.\n\n"
                + "Es ist nötig, damit der KV-Cache als q8_0 oder q4_0 gespeichert werden kann. "
                + "An ist für aktuelle NVIDIA-Karten empfohlen. Automatisch lässt llama.cpp entscheiden.");
            T("KV-Cache-Typ (-ctk/-ctv)",
                "In welchem Format der Zwischenspeicher des Gesprächs im Grafikspeicher liegt.\n\n"
                + "q8_0 braucht etwa halb so viel Platz wie f16, fast ohne Qualitätsverlust. Damit passt doppelt so viel Kontext.\n\n"
                + "f16 ist minimal genauer. q4_0 spart noch mehr, kann bei langen Texten aber Fehler verursachen.");
            T("Batch (-b)",
                "Wie viele Tokens der Aufgabe der Server auf einmal annimmt (logische Stapelgröße).\n\n"
                + "Größere Werte können das Einlesen langer Aufgaben beschleunigen. Meist reicht der Standard.");
            T("Mikro-Batch (-ub)",
                "Wie viele Tokens die Grafikkarte in einem Rechenschritt verarbeitet.\n\n"
                + "Größere Werte (z. B. 1024 oder 2048) beschleunigen oft das Einlesen langer Texte, etwa wenn Claude Code viele Dateien schickt. "
                + "Sie brauchen aber mehr Grafikspeicher. Der Wert darf nicht größer sein als Batch.");
            T("Plätze (-np)",
                "Wie viele Anfragen der Server gleichzeitig bearbeiten kann. Der Kontext wird auf die Plätze aufgeteilt: "
                + "Bei 131072 Tokens und 2 Plätzen hat jeder Platz 65536.\n\n"
                + "Claude Code schickt manchmal kleine Nebenanfragen. Mit 2 Plätzen überschreiben die nicht den Zwischenspeicher des Hauptgesprächs, "
                + "das spart Wartezeit. Claude Code bekommt automatisch den Kontext pro Platz.");
            T("MTP (--spec-type draft-mtp)",
                "Vorausschreiben (Multi-Token-Prediction): Zusatzschichten im Modell raten die nächsten Tokens, das Hauptmodell prüft sie in einem Schritt.\n\n"
                + "Jeder Treffer spart Zeit. Das Schreiben wird oft deutlich schneller, die Antwort bleibt gleich gut.\n\n"
                + "Geht nur bei Modellen mit MTP-Schichten, z. B. Qwen4. Die Trefferquote zeigt der Benchmark.");
            T("Tiefe (--spec-draft-n-max)",
                "Wie viele Tokens pro Schritt vorausgeraten werden.\n\n"
                + "Mehr kann schneller sein, wenn viel getroffen wird. Bei vielen Fehlversuchen wird es langsamer. "
                + "Meist sind 2 oder 3 am besten. Am besten mit dem Benchmark vergleichen.");
            T("Chat-Vorlage (--chat-template-file)",
                "Die Vorlage legt fest, wie Gespräch, Systemanweisung und Werkzeugaufrufe für das Modell aufbereitet werden. "
                + "Normalerweise steckt sie schon in der GGUF-Datei.\n\n"
                + "Manche Modelle (Qwen 3.5, 3.6, 3.8) brauchen eine korrigierte Vorlage, sonst meldet Claude Code Fehler 500 "
                + "„System message must be at the beginning“.");
            T("Denkmodus (--reasoning)",
                "Ob das Modell vor der Antwort erst nachdenkt.\n\n"
                + "An: gründlicher bei schwierigen Aufgaben, aber langsamer und mit mehr Tokens. Aus: antwortet direkt. "
                + "Automatisch: Die Chat-Vorlage des Modells entscheidet.");
            T("Denkformat (--reasoning-format)",
                "Wie der Server das Nachdenken zurückgibt.\n\n"
                + "Getrennt (deepseek): Das Denken kommt in einem eigenen Feld, Claude Code und die Weboberfläche zeigen es getrennt an.\n\n"
                + "Im Antworttext (none): Das Denken steht mit <think> im normalen Text. Für Claude Code ist Standard richtig.");
            T("Sampling",
                "Sampling bestimmt, wie das Modell aus den möglichen nächsten Wörtern auswählt.\n\n"
                + "Aus: Es gelten die Standardwerte von llama.cpp und dem Modell. Ein: Die vier Werte darunter werden beim Serverstart gesetzt.");
            T("Temperatur (--temp)",
                "Wie zufällig das Modell Wörter wählt.\n\n"
                + "Niedrig (0,2 bis 0,6): vorhersehbarer, gut für Code. Hoch (1,0 und mehr): abwechslungsreicher, aber mehr Fehler. "
                + "Die Modellhersteller empfehlen meist einen Wert, oft zwischen 0,6 und 1,0.");
            T("Top-p (--top-p)",
                "Das Modell wählt nur aus den wahrscheinlichsten Wörtern, die zusammen diesen Anteil ausmachen.\n\n"
                + "0,95 heißt: nur aus den obersten 95 %. Kleiner ist vorsichtiger, 1 schaltet es aus.");
            T("Top-k (--top-k)",
                "Das Modell wählt nur aus den k wahrscheinlichsten Wörtern.\n\n20 bis 40 ist üblich, 0 schaltet es aus.");
            T("Min-p (--min-p)",
                "Wörter, deren Wahrscheinlichkeit unter diesem Anteil des besten Worts liegt, fallen weg.\n\n"
                + "0,05 entfernt unsinnige Ausreißer. 0 schaltet es aus.");
            T("Port",
                "Die Nummer, unter der der Server erreichbar ist: http://127.0.0.1:Port.\n\n"
                + "Nur ändern, wenn 8080 schon von einem anderen Programm belegt ist. Claude Code und die Weboberfläche bekommen den Port automatisch. "
                + "Andere Rechner kommen nur an den Server, wenn du ihn darunter in der Karte „Heimnetz“ freigibst.");
            T("Im Heimnetz freigeben",
                "Andere Rechner in deinem Netz dürfen das Modell benutzen, z. B. Claude Code auf einem zweiten Laptop. Das Modell rechnet hier, die Dateien und Befehle bleiben auf dem anderen Rechner.\n\n"
                + "Freigegeben wird nur der Modellserver, nicht der Starter mit Terminal und Werkzeugen. Ohne den Zugangsschlüssel antwortet das Modell nicht. "
                + "Die Verbindung ist nicht verschlüsselt, deshalb nur im eigenen Netz benutzen und den Port nie im Router nach außen öffnen.\n\n"
                + "Auf dem anderen Rechner richtet werkzeuge/claude-lokal die Verbindung ein. Die Weboberfläche fragt bei eingeschalteter Freigabe auch hier nach dem Schlüssel.");
            T("Zugangsschlüssel",
                "Den Schlüssel erzeugt der Starter. Er steht nur in der Datei netz.ini neben dem Starter, nicht im Log und nicht in der Kommandozeile.\n\n"
                + "„Neu erzeugen“ sperrt alle bisherigen Rechner aus, sobald der Server neu startet.");
            T("Firewall",
                "Windows blockiert Zugriffe von anderen Rechnern. „Firewall einrichten“ legt eine Regel an, die llama-server nur in privaten Netzen und nur für Geräte im eigenen Teilnetz erlaubt. Windows fragt dabei nach Administratorrechten.\n\n"
                + "Frühere Regeln für dieses llama-server ersetzt der Starter, weil eine alte Sperre sonst Vorrang hätte. Nach einem Wechsel des llama.cpp-Ordners ist die Regel neu fällig.");
            T("Weitere Parameter",
                "Für llama-server-Parameter, die oben keinen eigenen Schalter haben, z. B. --threads 8 (Anzahl der CPU-Kerne).\n\n"
                + "Modell, Alias, Host und Port setzt der Starter selbst, diese werden abgelehnt. "
                + "Was genau herauskommt, zeigt die Kommandozeile unten im Fenster.");
            T("Antwort höchstens",
                "Obergrenze für die Länge der Antwort im Benchmark, das Nachdenken zählt mit.\n\n"
                + "Ist sie zu klein, wird die Antwort abgeschnitten. 16384 reicht für ein vollständiges Programm wie das Snake-Spiel.");
            T("Testen mit",
                "Womit die Modelle beim Benchmark laufen.\n\n"
                + "Modelle im Starter: Der Starter startet den Server selbst (llama.cpp oder Strata) und lädt jedes angehakte Modell.\n\n"
                + "Unsloth Studio (Browser): Getestet wird das Modell, das gerade in Unsloth Studio geladen ist. Geladen und gewechselt wird es dort im Browser, "
                + "der Starter schickt nur die Aufgaben und wertet die Antworten aus. Kontext und GPU-Aufteilung stellst du ebenfalls dort ein.\n\n"
                + "Während der Messung das Modell im Browser nicht wechseln und dort nicht chatten: Ein Wechsel macht den Lauf ungültig, ein Chat bremst ihn. "
                + "Websuche und andere Werkzeuge von Unsloth Studio sind beim Benchmark aus.");
            T("API-Schlüssel von Unsloth Studio",
                "Unsloth Studio beantwortet Anfragen anderer Programme nur mit einem Schlüssel.\n\n"
                + "Anlegen: Unsloth Studio im Browser öffnen > Settings > API, dort einen neuen Schlüssel erzeugen und hier einfügen. Er beginnt mit sk-unsloth-. "
                + "Ein Schlüssel, der nur Chat-Anfragen erlaubt, genügt.\n\n"
                + "Der Schlüssel steht in unsloth.ini im Ordner des Starters und geht nur an Unsloth Studio auf diesem Rechner.");
            T("Durchläufe je Modell",
                "Wie oft die Aufgabe pro Modell wiederholt wird. Mehrere Durchläufe zeigen, wie stark die Werte schwanken. "
                + "Jeder Durchlauf beginnt ohne Zwischenspeicher, also von null.");
            T("Server jedes Mal neu laden",
                "Startet den Server vor jedem Durchlauf neu. So beginnt jeder Lauf mit frisch geladenem Modell, "
                + "der Benchmark dauert aber länger. Aus: Der Server bleibt für alle Durchläufe eines Modells geladen.");
            T("Art des Benchmarks",
                "Einzelaufgabe: Der Text im Feld „Aufgabe“ geht an das Modell. Gemessen werden Tempo, Tokens und Speicher, die Qualität bewertest du selbst.\n\n"
                + "Aufgabenpaket mit Punkten: Mehrere schwere Aufgaben mit bekannter Lösung (Rechnen, Logik, Wissen, Code, Spiel-Code, Denkfreiheit) laufen nacheinander. "
                + "Der Starter prüft jede Antwort automatisch und vergibt Punkte. So lässt sich vergleichen, welches Modell oder welche Quantisierung klüger ist.\n\n"
                + "Das Paket steht in benchmarks\\aufgabenpaket.txt und lässt sich mit „Aufgabenpaket bearbeiten“ ändern und erweitern. "
                + "Code-Aufgaben brauchen Python 3 auf dem Rechner, sonst werden sie übersprungen. Dabei wird Code ausgeführt, den das Modell geschrieben hat.");
            T("Temperatur",
                "Wie zufällig das Modell antwortet. 0 = immer das wahrscheinlichste Wort, höher = abwechslungsreicher.\n\n"
                + "Für faire Vergleiche alle Läufe mit derselben Temperatur und demselben Seed machen. 0,6 passt gut für Denkmodelle wie Qwen. "
                + "-1 = Vorgabe des Servers (Reiter Server) verwenden.");
            T("Seed",
                "Startwert für den Zufall. Mit gleichem Seed, gleicher Temperatur und gleichen Einstellungen antwortet dasselbe Modell meist gleich. "
                + "So hängt ein Unterschied zwischen zwei Modellen am Modell und nicht am Würfelglück.\n\n"
                + "-1 = jedes Mal zufällig. Mehrere Durchläufe mit zufälligem Seed zeigen dagegen, wie stark ein Modell schwankt.");
        }

        // Text für einen Tooltip in Zeilen umbrechen
        public static string Umbrechen(string text, int breite)
        {
            StringBuilder sb = new StringBuilder();
            foreach (string absatz in text.Split('\n'))
            {
                int zeile = 0;
                foreach (string wort in absatz.Split(' '))
                {
                    if (wort.Length == 0) continue;
                    if (zeile > 0 && zeile + wort.Length + 1 > breite) { sb.Append('\n'); zeile = 0; }
                    else if (zeile > 0) { sb.Append(' '); zeile++; }
                    sb.Append(wort);
                    zeile += wort.Length;
                }
                sb.Append('\n');
            }
            return sb.ToString().TrimEnd('\n');
        }
    }

    // Kleines Fragezeichen: Maus darüber zeigt die Erklärung, Klick öffnet sie als Blase
    class Fragezeichen : Control
    {
        static readonly ToolTip tip = NeuerTip();
        readonly string titel, text;
        bool ueber;

        static ToolTip NeuerTip()
        {
            ToolTip t = new ToolTip();
            t.AutoPopDelay = 30000;
            t.InitialDelay = 300;
            t.ReshowDelay = 100;
            return t;
        }

        public Fragezeichen(string titel, string text)
        {
            this.titel = titel;
            this.text = text;
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            Size = new Size(Design.S(20), Design.S(20));
            Margin = new Padding(Design.S(6), Design.S(2), 0, 0);
            Cursor = Cursors.Help;
            tip.SetToolTip(this, Hilfetexte.Umbrechen(text, 70));
        }

        Color Untergrund()
        {
            for (Control c = Parent; c != null; c = c.Parent)
                if (c.BackColor.A == 255) return c.BackColor;
            return Design.Flaeche;
        }

        protected override void OnMouseEnter(EventArgs e) { ueber = true; Invalidate(); base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { ueber = false; Invalidate(); base.OnMouseLeave(e); }

        protected override void OnClick(EventArgs e)
        {
            base.OnClick(e);
            tip.Hide(this);
            HilfeBlase.Zeigen(this, titel, text);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.Clear(Untergrund());
            g.SmoothingMode = SmoothingMode.AntiAlias;
            Rectangle r = new Rectangle(1, 1, Width - 3, Height - 3);
            using (SolidBrush b = new SolidBrush(ueber ? Design.AkzentHell : Design.Flaeche)) g.FillEllipse(b, r);
            using (Pen p = new Pen(ueber ? Design.Akzent : Design.Linie2, Design.S(1))) g.DrawEllipse(p, r);
            TextRenderer.DrawText(g, "?", Design.SchriftHalbfett(13), ClientRectangle, Design.AkzentText,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
        }
    }

    // Erklärung als kleine Blase neben dem Fragezeichen; schließt sich beim Wegklicken
    class HilfeBlase : Form
    {
        public static void Zeigen(Control neben, string titel, string text)
        {
            HilfeBlase b = new HilfeBlase(titel, text);
            Point p = neben.PointToScreen(new Point(0, neben.Height + Design.S(6)));
            Rectangle bild = Screen.FromControl(neben).WorkingArea;
            if (p.X + b.Width > bild.Right) p.X = bild.Right - b.Width - Design.S(8);
            if (p.Y + b.Height > bild.Bottom) p.Y = neben.PointToScreen(Point.Empty).Y - b.Height - Design.S(6);
            if (p.X < bild.Left) p.X = bild.Left;
            if (p.Y < bild.Top) p.Y = bild.Top;
            b.Location = p;
            b.Show(neben.FindForm());
        }

        HilfeBlase(string titel, string text)
        {
            FormBorderStyle = FormBorderStyle.None;
            ShowInTaskbar = false;
            StartPosition = FormStartPosition.Manual;
            BackColor = Design.Flaeche;
            LinuxAnzeige.Begleiten(this);
            KeyPreview = true;

            TableLayoutPanel t = new TableLayoutPanel();
            t.ColumnCount = 1;
            t.AutoSize = true;
            t.AutoSizeMode = AutoSizeMode.GrowAndShrink;
            t.BackColor = Design.Flaeche;
            t.Padding = new Padding(Design.S(18), Design.S(14), Design.S(18), Design.S(16));
            Label k = Design.Text(titel, 14, Design.Tinte, true);
            k.Margin = new Padding(0, 0, 0, Design.S(6));
            t.Controls.Add(k);
            Label l = Design.Text(text, 14, Design.Tinte2, false);
            l.MaximumSize = new Size(Design.S(400), 0);
            t.Controls.Add(l);
            Controls.Add(t);
            AutoSize = true;
            AutoSizeMode = AutoSizeMode.GrowAndShrink;

            foreach (Control c in new Control[] { this, t, k, l }) c.Click += delegate { Close(); };
            KeyDown += delegate(object s, KeyEventArgs e) { if (e.KeyCode == Keys.Escape) Close(); };
            Deactivate += delegate { Close(); };
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            using (Pen p = new Pen(Design.Linie2)) e.Graphics.DrawRectangle(p, 0, 0, Width - 1, Height - 1);
        }

        protected override void OnLayout(LayoutEventArgs e) { base.OnLayout(e); Invalidate(); }
    }

    // Reiter "Hilfe"
    class HilfeSeite : Panel
    {
        readonly TableLayoutPanel spalte = new TableLayoutPanel();
        readonly List<Label> absaetze = new List<Label>();

        public HilfeSeite()
        {
            AutoScroll = true;
            BackColor = Design.Hintergrund;
            spalte.Dock = DockStyle.Top;
            spalte.AutoSize = true;
            spalte.ColumnCount = 1;
            spalte.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            spalte.BackColor = Design.Hintergrund;
            Controls.Add(spalte);

            Karte k;
            if (Plattform.IstLinux)
            {
                k = NeueKarte("Einrichtung auf einem neuen Rechner", "Gilt für Ubuntu (auch Debian, Linux Mint, Pop!_OS) und Arch Linux (auch CachyOS). Ausführlich in EINRICHTUNG-LINUX.txt im Ordner des Starters.");
                Absatz(k, "1.  Einen Ordner anlegen, z. B. ki im persönlichen Ordner, darin die Ordner modelle und starter. Das Paket des Starters nach starter entpacken.");
                Absatz(k, "2.  Im Ordner starter: Rechtsklick auf einrichten.sh > „Als Programm ausführen“, oder dort ein Terminal öffnen und „bash einrichten.sh“ eingeben. Das Terminal fragt einmal nach dem Passwort und installiert Mono, Poppler, Tesseract, SQLite, Vulkan und pygame. Danach steht der Modell-Starter im Anwendungsmenü und auf dem Schreibtisch.");
                Absatz(k, "3.  Beim ersten Start lädt die Systemprüfung llama.cpp für Linux (NVIDIA: CUDA, andere Grafikkarten: Vulkan, sonst CPU) und bietet Claude Code an. Beides geht später über „Aktualisieren …“.");
                Absatz(k, "4.  Modelle als .gguf-Dateien (z. B. von huggingface.co) in den Ordner modelle legen. Unterordner sind erlaubt, Dateien nicht umbenennen.");
                Absatz(k, "5.  NVIDIA: den Herstellertreiber verwenden (Ubuntu: „Software & Aktualisierungen“ > „Zusätzliche Treiber“, CachyOS: „sudo chwd -a“). CUDA braucht ihn ab Version 525.");
                Absatz(k, "6.  Claude Code läuft unter Linux in einem eigenen Terminalfenster statt im Reiter „Terminal“. Ein Doppelklick auf ein Projekt in diesem Reiter öffnet es dort.");
            }
            else
            {
                k = NeueKarte("Einrichtung auf einem neuen Rechner", "Gilt für jeden Windows-10/11-Rechner mit 64 Bit. Ausführlich in EINRICHTUNG.txt im Ordner des Starters.");
                Absatz(k, "1.  Einen Ordner anlegen, z. B. D:\\ki, darin die Ordner llama, modelle und starter.");
                Absatz(k, "2.  llama.cpp von github.com/ggml-org/llama.cpp/releases laden: NVIDIA die CUDA-ZIP (plus passende cudart-ZIP), AMD oder Intel die Vulkan-ZIP, ohne Grafikkarte die CPU-ZIP. In den Ordner llama entpacken, sodass llama-server.exe direkt darin liegt.");
                Absatz(k, "3.  Modelle als .gguf-Dateien (z. B. von huggingface.co) in den Ordner modelle legen. Unterordner sind erlaubt, Dateien nicht umbenennen.");
                Absatz(k, "4.  Den Starter nach starter entpacken und build.cmd doppelklicken. Wurde der Starter samt ModellStarter.exe kopiert, entfällt das.");
                Absatz(k, "5.  ModellStarter.exe starten. Fehlt etwas, öffnet sich „Ordner und Programme“ zum Auswählen.");
                Absatz(k, "6.  Optional Claude Code: starter\\werkzeuge\\claude-code-installieren.cmd doppelklicken, danach den Starter neu öffnen.");
            }
            FlowLayoutPanel einrKnoepfe = new FlowLayoutPanel();
            einrKnoepfe.AutoSize = true;
            einrKnoepfe.BackColor = Design.Flaeche;
            einrKnoepfe.Margin = new Padding(0, Design.S(4), 0, 0);
            Knopf anleitung = new Knopf("Einrichtungsanleitung öffnen", KnopfArt.Sekundaer);
            anleitung.Click += delegate { DateiOeffnen(System.IO.Path.Combine(Application.StartupPath, Plattform.IstLinux ? "EINRICHTUNG-LINUX.txt" : "EINRICHTUNG.txt")); };
            Knopf werkzeuge = new Knopf("Ordner „werkzeuge“ öffnen", KnopfArt.Sekundaer);
            werkzeuge.Click += delegate { DateiOeffnen(System.IO.Path.Combine(Application.StartupPath, "werkzeuge")); };
            einrKnoepfe.Controls.Add(anleitung);
            einrKnoepfe.Controls.Add(werkzeuge);
            k.Inhalt.Controls.Add(einrKnoepfe);

            k = NeueKarte("Erste Schritte", "So kommst du in vier Schritten vom Modell zur Antwort.");
            Absatz(k, "1.  Links in der Liste ein Modell anklicken.");
            Absatz(k, "2.  Im Reiter „Server“ die Einstellungen prüfen. Die Standardwerte passen meistens. Jede Einstellung hat ein Fragezeichen mit Erklärung.");
            Absatz(k, "3.  Oben „Server starten“ drücken. Der Reiter „Log“ zeigt, wie das Modell geladen wird. Steht oben „Bereit“, ist der Server fertig.");
            Absatz(k, "4.  „Weboberfläche öffnen“ zum Chatten im Browser, oder „Claude Code starten“, damit die KI im Projektordner programmiert.");
            Absatz(k, "Einstellungen merkt sich der Starter je Modell. „Standardwerte für dieses Modell“ (ganz unten im Reiter „Server“) setzt sie zurück.");

            k = NeueKarte("Die Reiter", null);
            Eintrag(k, "Server", "Alle Einstellungen für llama-server als Schalter, Listen und Regler. Unten im Fenster steht die fertige Kommandozeile, „Kopieren“ legt sie in die Zwischenablage.");
            Eintrag(k, "Chat", "Chatfenster direkt im Starter, wie bei claude.ai: links die gespeicherten Chats, rechts der Verlauf. Einen alten Chat anklicken und einfach weiterschreiben, auch nach einem Neustart von Modell oder Starter und auch mit einem anderen Modell. Enter sendet, Umschalt+Enter macht eine neue Zeile. „Gedächtnis mitschicken“ gibt dem Modell den Text aus dem Reiter „Gedächtnis“ mit. Die Chats liegen im Ordner chats neben dem Starter. Die Gedanken des Modells lassen sich per Klick auf- und zuklappen. Unten stehen Token pro Sekunde, Anzahl Token und der genutzte Kontext, dieselben Werte auch klein unter jeder Antwort. Rechtsklick kopiert Text.");
            Eintrag(k, "Claude Code", "Oben unter „Projekt“ wählst du, woran Claude Code arbeitet, wie bei Claude im Browser. In der Liste stehen die Ordner im Projekte-Ordner, Ordner mit früheren Sitzungen und selbst hinzugefügte. „Neues Projekt …“ legt einen Ordner an, „Aus Liste nehmen“ blendet nur aus (der Ordner bleibt). „Als ZIP exportieren …“ packt den Projektordner mit allen Claude-Code-Sitzungen des Projekts in eine ZIP-Datei (ohne node_modules und .venv), „ZIP importieren …“ holt sie auf einem anderen PC herein: Die Pfade in den Sitzungen werden auf den neuen Ordner umgeschrieben, danach geht es mit „Letzte Sitzung fortsetzen“ weiter. Gibt es das Projekt dort schon, gewinnt je Datei der neuere Stand. Beim Wechsel zeigt „Frühere Sitzungen“ die Sitzungen dieses Projekts. Dann eine neue Sitzung starten. Kontext und Port übernimmt der Starter automatisch. Unter „Frühere Sitzungen“ stehen alle bisherigen Unterhaltungen mit Datum und Projekt: „Weiterführen“ öffnet sie wieder mit dem ganzen Verlauf (claude --resume), „Letzte im Projekt fortsetzen“ nimmt die jüngste. „Umbenennen“ vergibt einen Namen für die Liste, „Löschen“ verschiebt nach claude-daten\\sitzungen-geloescht. Der Schalter „Gedanken des Modells immer anzeigen“ zeigt das Nachdenken des Modells direkt im Verlauf, sonst klappt Strg+O es auf. „Projekt-Gedächtnis“ legt in jedem Projektordner eine GEDAECHTNIS.md an und bindet sie in die CLAUDE.md des Projekts ein. Claude Code liest sie bei jedem Start und trägt dort wichtige Entscheidungen, den Stand und offene Punkte ein; du kannst sie auch selbst bearbeiten. Schalter aus nimmt nur den Eintrag aus der CLAUDE.md, die Datei bleibt. „Parallele Agenten“ legt fest, wie viele Unteragenten Claude Code gleichzeitig arbeiten lässt. Jeder braucht einen eigenen Platz im Server (Reiter „Server“, Plätze -np); „Automatisch“ nimmt genau so viele. Mehr Agenten als Plätze bringen nichts, sie warten nur und lesen den Kontext jedes Mal neu ein. Gilt ab der nächsten Sitzung.");
            Eintrag(k, "Mistral Vibe", "Die Alternative zu Claude Code. Im Reiter „Claude Code“ unter „Programm“ umstellen, beim ersten Mal „Vibe installieren“ drücken (holt uv, Python und Vibe, ohne Administratorrechte; „Vibe aktualisieren“ bringt später die neueste Version). Vibe arbeitet nur mit dem lokalen Modell, ein Konto bei Mistral ist nicht nötig, Nutzungsdaten sind aus. Allein die Anweisungen von Vibe belegen rund 9.000 Tokens, deshalb mindestens 32K Kontext einstellen, besser 64K oder mehr. Projekt, Kontext, Freigaben, Websuche, Nachschlagewerk, Gedächtnis-Text und Vorlagen sind dieselben wie bei Claude Code. Beim ersten Start in einem Projekt fragt Vibe, ob es dem Ordner vertrauen soll: Nur dann liest es die AGENTS.md und damit das Projekt-Gedächtnis. „Frühere Sitzungen“ zeigt beide Programme, jede Unterhaltung läuft in ihrem eigenen weiter. Eigene Einstellungen gehören in vibe-daten/config.toml. „Als ZIP exportieren …“ nimmt nur die Sitzungen von Claude Code mit.");
            Eintrag(k, "Terminal", "Ist im Reiter „Claude Code“ der Schalter „Im Starter anzeigen“ an, läuft Claude Code hier im Starter statt in einem eigenen Fenster. Oben stehen deine Projekte: das aktuelle hervorgehoben, daneben die anderen zum Wechseln (die Zahl zeigt laufende Sitzungen), „+“ legt ein neues Projekt an. Wählst du oben ein Projekt, in dem gerade nichts läuft, führt der Starter dort die letzte Unterhaltung mit ganzem Verlauf weiter (wenn der Server bereit ist); sonst hilft der Knopf „Letzte Sitzung fortsetzen“. Darunter die laufenden Sitzungen des Projekts, mehrere gleichzeitig sind möglich. In das schwarze Feld klicken, dann tippen. „In eigenem Fenster“ löst eine Sitzung heraus, „Sitzung beenden“ beendet sie (weiterführen geht später trotzdem).");
            Eintrag(k, "Werkzeuge", "Was Claude Code darf: je Werkzeug (Dateien lesen, ändern, Befehle, Webseiten) und je Programm (Git, Python, pip, Node.js, curl, Löschen) die Stufe Aus, Fragt oder Erlaubt. Unter „Programme auf diesem Rechner“ sucht der Starter Android SDK, Android Studio, Java, Gradle, .NET, Poppler (pdftotext, pdftohtml, pdftoppm) und mehr selbst; liegt etwas woanders, „Ordner wählen …“. Deren Ordner bekommt Claude Code beim Start mit. „Websuche im Internet“ lässt Claude Code mit dem lokalen Modell im Internet suchen und Webseiten lesen (DuckDuckGo ohne Konto, Brave mit Schlüssel oder SearXNG). Unten steht, mit welchen Schaltern Claude Code startet. Gilt ab dem nächsten Start von Claude Code.");
            Eintrag(k, "Gedächtnis", "Langzeitgedächtnis für Claude Code: ein Text (CLAUDE.md), den Claude Code bei jedem Start liest, mit Sprache, Vorlieben und Arbeitsweise. Die Hardware trägt der Starter auf Wunsch selbst ein. Darunter die Vorlagen (Skills), z. B. das Design „Navy Präzision“: anlegen, bearbeiten, ein- und ausschalten. Ganz unten das Nachschlagewerk (siehe unten).");
            Eintrag(k, "Benchmark", "Eine feste Aufgabe oder ein ganzes Aufgabenpaket an ein oder mehrere Modelle schicken und Geschwindigkeit, Tokens, Dauer und Speicher vergleichen. Beim Aufgabenpaket prüft der Starter die Antworten selbst und zeigt die Punkte in der Vergleichstabelle. Temperatur und Seed sorgen für vergleichbare Läufe. „Mitlesen“ zeigt die Antwort live. Unter „Testen mit“ lässt sich statt der Modelle im Starter auch das Modell messen, das gerade in Unsloth Studio im Browser geladen ist. Einzelne oder abgebrochene Läufe lassen sich in der Tabelle löschen.");
            Eintrag(k, "Training", "Eigene Modelle nachtrainieren mit Unsloth Studio (Feintuning mit LoRA/QLoRA, im Browser, ganz auf diesem Rechner). „Installieren“ führt das offizielle Skript von unsloth.ai in einem eigenen Fenster aus (mehrere GB, braucht eine NVIDIA-Karte und Git; fehlt Git, kommt es über winget mit). „Starten und öffnen“ startet Unsloth Studio auf einem freien Port ab 8888, nur für diesen Rechner, und öffnet den Browser; läuft der Modell-Server noch, bietet der Starter an, ihn anzuhalten, damit der Grafikspeicher frei ist. Die Tabelle zeigt, welche Modellgrößen auf die Grafikkarte passen (bei 6 GB: bis etwa 7 Milliarden Parameter, am besten 1 bis 4). Fertige Modelle in Unsloth Studio als GGUF exportieren und in den Modellordner legen, dann laufen sie hier wie jedes andere Modell.");
            Eintrag(k, "Log", "Die Ausgabe von llama-server in Farbe. Fehler sind rot, Warnungen gelb. Jeder Start wird zusätzlich im Ordner logs gespeichert.");
            Eintrag(k, "Hilfe", "Diese Seite. Mit der Taste F1 kommst du jederzeit hierher.");
            Eintrag(k, "Hell und dunkel", "Der Starter richtet sich nach Windows (Einstellungen > Personalisierung > Farben > App-Modus) und wechselt sofort mit, auch während er läuft. Fest hell oder fest dunkel stellst du ganz unten auf dieser Seite unter „Darstellung“ ein.");

            k = NeueKarte("Zwei Engines: llama.cpp und Strata", "Links über der Modellliste unter „Engine“ wählen.");
            Eintrag(k, "llama.cpp", "Startet beliebige .gguf-Dateien aus dem Modellordner. Alle Einstellungen im Reiter „Server“ gelten nur hierfür.");
            Eintrag(k, "Strata", "Eine eigene, schnelle Engine (github.com/Niko1221/Strata) mit abgestimmten Modellpaketen, z. B. Qwen4-35B-A3B. Strata lädt das gewählte Paket beim ersten Start selbst herunter; eigene .gguf-Dateien laufen damit nicht, dafür bleibt llama.cpp. Einstellbar sind Modellfamilie, Modellpaket, Port, Kontext für Claude Code, ein API-Schlüssel und weitere Parameter. Die Werte stehen in strata.ini.");
            Eintrag(k, "Strata installieren und aktualisieren", "„Strata installieren“ startet das offizielle Installationsskript in einem PowerShell-Fenster; dort ggf. Fragen beantworten und am Ende Enter drücken. Danach heißt der Knopf „Strata aktualisieren“ (strata update). Findet der Starter strata.exe nicht, mit „strata.exe …“ selbst wählen.");
            Eintrag(k, "Auswahl prüfen", "Zeigt in einem eigenen Fenster, was Strata für Familie und Paket laden würde (strata launch --plan), ohne etwas zu starten. Bei unbekanntem Namen nennt Strata dort die möglichen.");
            Eintrag(k, "Vergleichen", "Ist Strata installiert, steht die Strata-Auswahl im Reiter „Benchmark“ mit in der Modellliste. So lassen sich beide Engines in einer Serie mit derselben Aufgabe vergleichen; der Starter wechselt die Engine dabei selbst.");

            k = NeueKarte("Nachschlagewerk und PDF in Markdown", "Reiter „Gedächtnis“, Karte „Nachschlagewerk“.");
            Eintrag(k, "Wozu", "Claude Code sucht in deinem eigenen Ordner mit Normen, Fachliteratur und Datenblättern und zitiert mit Dateiname und Seite. Alles bleibt auf dem Rechner.");
            Eintrag(k, "Einrichten", "Einmal „PDF-Werkzeug installieren“ (lädt Poppler mit pdftotext nach werkzeuge\\poppler und die Datenbank sqlite3.dll). Dann den PDF-Ordner wählen und „Indexieren“ drücken. Danach liest „Indexieren“ nur neue und geänderte Dateien. „Neu aufbauen“ liest alles noch einmal.");
            Eintrag(k, "Neue Dateien", "Ist „Neue und geänderte Dateien im Ordner selbst erkennen“ an (Standard), merkt der Starter von selbst, wenn im Ordner PDFs dazukommen, sich ändern oder gelöscht werden, und trägt nur diese nach. Er prüft beim Start und laufend, solange er offen ist. Nach dem Ablegen wartet er etwa 15 Sekunden, bis nichts mehr kopiert wird. Die Prüfung liest nur Namen, Größe und Datum, keine Inhalte, und dauert bei 20.000 Dateien etwa eine Viertelsekunde. Das allererste Einlesen startest du selbst mit „Indexieren“. Was gerade passiert, zeigt in jedem Reiter eine Leiste über der Fußzeile: bemerkt, prüft, liest Datei x von y mit Prozent, Restzeit und Dateiname, danach kurz das Ergebnis. Ein Klick darauf führt zum Nachschlagewerk (Pausieren, Abbrechen). Markdown-Dateien legt das nicht an, der Text steht im Index; .md-Dateien entstehen nur über „PDF in Markdown umwandeln“.");
            Eintrag(k, "Große Sammlungen", "Der Index liegt auf der Festplatte (nachschlagewerk\\nachschlagewerk.db), nicht im Arbeitsspeicher. Auch 70 GB PDFs gehen. „Dauer schätzen“ zählt vorher die Dateien, liest eine Stichprobe und sagt, wie lange es etwa dauert und wie viel Platz der Index braucht. Beim Indexieren zeigt ein Balken den Fortschritt mit Restzeit. „Abbrechen“ hält an, „Indexieren“ macht später dort weiter. Wird der Starter mittendrin geschlossen, macht er beim nächsten Start von selbst weiter.");
            Eintrag(k, "Unterordner ausschließen", "„Unterordner …“ nimmt einen Ordner aus dem Nachschlagewerk heraus (z. B. Privates oder Doppeltes). Schon gelesene Dateien daraus fallen beim nächsten „Indexieren“ aus dem Index.");
            Eintrag(k, "Für Claude Code", "Stufe Aus, Fragt oder Erlaubt. Claude Code bekommt die Werkzeuge library_search (suchen), library_read (Seiten lesen), library_list (Dateien auflisten), pdf_to_markdown und pdf_to_html (PDF mit Gestaltung als HTML, je Seite eine Datei mit Hintergrundbild, z. B. um eine Vorlage im selben Aussehen nachzubauen; braucht deutlich mehr Tokens als Markdown). Gilt ab dem nächsten Start von Claude Code.");
            Eintrag(k, "PDF in Markdown", "„PDFs umwandeln …“ oder „Ganzen Ordner umwandeln …“ legt neben jede PDF (oder in einen gewählten Ordner) eine .md-Datei mit Überschriften und Seitenmarken. Das lesen Modelle schneller. Claude Code kann das bei Bedarf auch selbst. Liegt die PDF außerhalb des Nachschlagewerks, wird sie gleich mit durchsuchbar.");
            Eintrag(k, "Gescannte PDFs", "PDFs, die nur Bilder enthalten, haben keinen Text. Der Starter erkennt sie beim Indexieren, „Gescannte PDFs anzeigen“ listet sie (auch Dateien, die nicht lesbar waren).");
            Eintrag(k, "Pausieren", "Während Indexieren oder Texterkennung laufen, steht neben „Abbrechen“ der Knopf „Pausieren“. Er hält an, sobald die gerade gelesenen Dateien bzw. Seiten fertig sind, und gibt Prozessor und Festplatte frei. „Fortsetzen“ macht genau dort weiter. Schließt du den Starter in der Pause, bleibt es pausiert: Beim nächsten Start steht auf dem Knopf „Fortsetzen“, nichts läuft von selbst los.");
            Eintrag(k, "Texterkennung", "„Texterkennung installieren“ lädt Tesseract mit deutschen und englischen Sprachdaten (Windows fragt dabei nach Administrator-Rechten). Danach werden gescannte PDFs nach jedem Indexieren automatisch im Hintergrund gelesen und durchsuchbar, etwa 2 bis 5 Sekunden je Seite. Jede erkannte Seite wird gespeichert, nichts wird doppelt erkannt. Der Schalter darüber schaltet das Automatische aus.");

            k = NeueKarte("Ordner und andere Rechner", null);
            Absatz(k, "Der Starter sucht llama-server.exe, die Modelle und Claude Code selbst: in seinem Ordner, im Ordner darüber und in den Nachbarordnern (z. B. llama, llama.cpp, modelle, models). Modelle in Unterordnern werden mitgelesen.");
            Absatz(k, "Unter der Modellliste zeigt „Ordner …“, was gefunden wurde. Dort lässt sich jeder Pfad von Hand wählen, „Automatisch“ sucht wieder selbst.");
            Absatz(k, "Neue Versionen des Starters findet „Aktualisieren …“ selbst auf GitHub (Zeile „Neueste“ unter „Modell-Starter“). „Version … installieren“ lädt sie, der Starter baut sich neu, startet wieder und löscht danach Download, entpackte Dateien und die alte Quelle. Ein laufender Server und die Claude-Code-Sitzungen im Reiter „Terminal“ laufen dabei weiter, die neue Version übernimmt sie (das Log des Servers zeigt erst nach dem nächsten Serverstart wieder alles). Nur ein Update von llama.cpp selbst braucht einen Neustart des Servers. Eine ZIP-Datei geht weiterhin über „Aus ZIP-Datei einspielen …“. Einstellungen, Freigaben, Profile und Benchmarks bleiben.");
            Absatz(k, "„Aktualisieren …“ zeigt die installierte und die neueste Version von llama.cpp und Claude Code und installiert Updates. Vorgeschlagen ist der Ordner der bisherigen Version, mit „Wählen …“ geht jeder andere. Bei llama.cpp bleibt die alte Version als Sicherung im Ordner „…-alt“, Modelle im Ordner werden nicht angefasst. „Eigene ZIP-Datei einspielen …“ spielt eine llama.cpp-ZIP vom PC ein, etwa einen eigenen Build (bei CUDA die cudart-ZIP mit markieren). DLLs der bisherigen Variante, die die neue nicht mitbringt, werden dabei entfernt, damit nach einem Wechsel etwa von CUDA zu Vulkan keine alte ggml-cuda.dll mehr geladen wird.");
            Absatz(k, "Für einen anderen Rechner den ganzen Ordner „starter“ mitkopieren und neben den llama-Ordner legen. Es gibt ihn für Windows 10/11 (64 Bit) und für Linux (mit Mono). Ohne NVIDIA-Grafikkarte fehlt nur die Anzeige des Grafikspeichers.");

            k = NeueKarte("Wenn etwas nicht klappt", null);
            Eintrag(k, "„Port belegt“", "Ein anderer Server läuft schon auf diesem Port. Der Starter bietet an, ihn zu beenden. Sonst unter „Sonstiges“ einen anderen Port wählen.");
            Eintrag(k, "Laden bricht mit Speicherfehler ab", "Der Grafikspeicher reicht nicht. Nacheinander probieren: Kontext verkleinern, KV-Cache auf q8_0, „MoE-Experten auf CPU“ einschalten, GPU-Schichten auf Automatisch.");
            Eintrag(k, "Sehr langsam", "Im Log nachsehen, wie viele Schichten auf der GPU liegen („offloaded“). Liegt zu viel auf der CPU, Kontext verkleinern oder MoE-Experten auf CPU nutzen. Ladeart „Ganz in den RAM laden“ verhindert einen zähen ersten Lauf.");
            Eintrag(k, "Claude Code meldet Fehler 500", "Bei „System message must be at the beginning“ die eigene Chat-Vorlage einschalten (Reiter Server, Karte „Chat und Denken“).");
            Eintrag(k, "Strata bleibt bei „Lädt“", "Beim ersten Start lädt Strata das Modellpaket herunter, das kann je nach Leitung lange dauern; der Fortschritt steht im Reiter „Log“. Meldet Strata einen unbekannten Namen, mit „Auswahl prüfen“ die richtigen Namen ansehen.");
            Eintrag(k, "Nachschlagewerk findet nichts", "Im Reiter „Gedächtnis“ mit „Probesuche“ testen. Steht dort „0 Seiten“ oder „ohne Text“, fehlt das PDF-Werkzeug oder die PDFs sind gescannt (dann „Texterkennung installieren“).");
            Eintrag(k, "Terminal bleibt leer", "Klappt das Einbetten auf einem Rechner nicht, öffnet sich Claude Code wie früher in einem eigenen Fenster; der Reiter „Log“ sagt dann Bescheid. Den Schalter „Im Starter anzeigen“ kannst du auch ausschalten.");
            Eintrag(k, "Chat antwortet nicht", "Der Server muss laufen (oben „Bereit“). Die Frage steht nach einem Fehler wieder im Eingabefeld und kann noch einmal gesendet werden. Sehr lange Chats können den Kontext sprengen (unten steht, wie viel schon belegt ist); dann einen neuen Chat beginnen oder im Reiter „Server“ den Kontext erhöhen.");
            Eintrag(k, "Websuche: DuckDuckGo blockiert", "DuckDuckGo lehnt automatische Anfragen manchmal ab. Steht im Reiter „Werkzeuge“ in der Karte „Websuche im Internet“ der Schalter „Ausweichen“ auf „An“, sucht der Starter dann über SearXNG oder Brave (falls eingetragen), sonst über Tavily. Tavily geht ohne Konto, aber nur mit begrenzter Menge. Die Suchbegriffe gehen dabei an den jeweiligen Dienst. Auf Dauer am unabhängigsten ist eine eigene SearXNG-Suche.");
            Eintrag(k, "SearXNG einrichten", "Reiter „Werkzeuge“, Karte „Websuche im Internet“, Anbieter „SearXNG“: Der Knopf „SearXNG einrichten“ macht alles selbst. Unter Linux braucht er kein Docker: SearXNG kommt in den Ordner searxng neben dem Starter und startet bei der ersten Suche von selbst. Unter Windows läuft es über Docker: Fehlt Docker Desktop, bietet er die Installation an (danach Windows neu starten und Docker Desktop einmal öffnen). Dann startet er SearXNG mit JSON-Ausgabe auf einem freien Port ab 8888, nur für diesen Rechner und mit Neustart-Automatik, trägt die Adresse ein und testet die Suche. Die Einstellungen liegen in searxng\\settings.yml neben dem Starter.");
            Eintrag(k, "Gedanken in Claude Code nicht lesbar", "Im Reiter „Claude Code“ den Schalter „Gedanken des Modells immer anzeigen“ einschalten und eine neue Sitzung starten. Dann stehen die Gedanken (mit ∴ davor) direkt über jeder Antwort. Ist der Schalter aus, zeigt Claude Code nur „Thought for …“ und Strg+O klappt alle Gedanken auf (noch einmal Strg+O oder Esc zurück, ↑/↓ blättert). Steht trotzdem nichts da, denkt das Modell nicht: im Reiter „Server“ unter „Chat und Denken“ den Denkmodus auf „An“ und das Denkformat auf „Standard“ stellen.");
            Eintrag(k, "Claude Code startet nicht", "Unter „Ordner …“ prüfen, ob Claude Code gefunden wird. Claude Code muss auf dem Rechner installiert sein.");
            Eintrag(k, "Mistral Vibe startet nicht", "Im Reiter „Claude Code“ das Programm „Mistral Vibe“ wählen und „Vibe installieren“ drücken. Liegt Vibe woanders, den Pfad unter „Ordner …“ wählen.");
            Eintrag(k, "Benchmark-Tabelle lässt sich nicht ändern", "ergebnisse.csv ist wahrscheinlich in Excel oder einer anderen Tabellenkalkulation geöffnet. Dort schließen und noch einmal versuchen.");

            // Darstellung: hell, dunkel oder wie Windows (bewusst unten auf der Hilfeseite statt in der Fußzeile)
            k = NeueKarte("Darstellung", "Farbschema des Starters.");
            ComboBox farbe = Wahl.Liste(new Wahl("system", Plattform.IstLinux ? "Wie das System (Standard)" : "Wie Windows (Standard)"), new Wahl("hell", "Immer hell"), new Wahl("dunkel", "Immer dunkel"));
            Wahl.Setzen(farbe, Farbschema.Modus);
            farbe.SelectedIndexChanged += delegate { Farbschema.ModusWaehlen(Wahl.Lesen(farbe)); };
            k.Inhalt.Controls.Add(farbe);

            k = NeueKarte("Alle Einstellungen erklärt", "Dieselben Texte wie hinter den Fragezeichen.");
            foreach (KeyValuePair<string, string> p in Hilfetexte.Parameter) Eintrag(k, p.Key, p.Value);

            Resize += delegate { Umbrechen(); };
        }

        void DateiOeffnen(string pfad)
        {
            if (!System.IO.File.Exists(pfad) && !System.IO.Directory.Exists(pfad))
            {
                Hinweisfenster.Show(this, "Nicht gefunden:\n" + pfad, "Hilfe", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }
            try { if (System.IO.Directory.Exists(pfad)) Plattform.OrdnerOeffnen(pfad); else Plattform.TextOeffnen(pfad); }
            catch (Exception ex) { Hinweisfenster.Show(this, ex.Message, "Hilfe"); }
        }

        Karte NeueKarte(string titel, string untertitel)
        {
            Karte k = new Karte();
            k.Anchor = AnchorStyles.Left | AnchorStyles.Right | AnchorStyles.Top;
            k.AutoSize = true;
            k.Titel(titel, untertitel);
            spalte.Controls.Add(k);
            return k;
        }

        void Absatz(Karte k, string text)
        {
            Label l = Design.Text(text, 14, Design.Tinte, false);
            l.Margin = new Padding(0, 0, 0, Design.S(8));
            absaetze.Add(l);
            k.Inhalt.Controls.Add(l);
        }

        void Eintrag(Karte k, string titel, string text)
        {
            Label t = Design.Text(titel, 14, Design.Tinte, true);
            t.Margin = new Padding(0, Design.S(6), 0, Design.S(2));
            k.Inhalt.Controls.Add(t);
            Label l = Design.Text(text, 14, Design.Tinte2, false);
            l.Margin = new Padding(0, 0, 0, Design.S(8));
            absaetze.Add(l);
            k.Inhalt.Controls.Add(l);
        }

        int umbruchBreite = -1;

        void Umbrechen()
        {
            int breite = Math.Max(Design.S(300), ClientSize.Width - Design.S(80));
            breite = Math.Min(breite, Design.S(980));
            if (breite == umbruchBreite) return;
            umbruchBreite = breite;
            // auch die Karten anhalten, sonst ordnet jede Karte sich nach jedem einzelnen Absatz neu an
            spalte.SuspendLayout();
            foreach (Control k in spalte.Controls) if (k is Karte) ((Karte)k).Inhalt.SuspendLayout();
            foreach (Label l in absaetze) l.MaximumSize = new Size(breite, 0);
            foreach (Control k in spalte.Controls) if (k is Karte) ((Karte)k).Inhalt.ResumeLayout();
            spalte.ResumeLayout();
        }
    }
}

// EinstellungsSeite.cs
// Reiter „Server“: alle Einstellungen als Schalter, Auswahllisten und Regler, in Karten gruppiert.

using System;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Windows.Forms;

namespace ModellStarter
{
    class EinstellungsSeite : Panel
    {
        readonly Konfiguration konfig;
        readonly TableLayoutPanel spalte = new TableLayoutPanel();
        ServerEinstellungen e;
        string modellName = "";
        bool laden;

        public event Action Geaendert;
        public event Action StandardGewuenscht;
        public event Action NetzGeaendert;

        // Bedienelemente
        ComboBox kontext, ladeart, flash, kvTyp, batch, ubatch, denken, denkFormat;
        Schalter gpuAuto, cpuMoeAn, mtpAn, vorlageAn, samplingAn;
        Label schichtInfo;            // „Das Modell hat N Schichten …“ unter MoE-Experten
        ZahlRegler gpuSchichten, cpuMoe, plaetze, mtpTiefe, temp, topP, topK, minP;
        TextBox vorlagePfad, weitere;
        Button vorlageWaehlen;
        NumericUpDown port;
        Panel vorlageHinweis;
        Label kontextHinweis;
        Label kvInfo, gpuInfo, moeInfo, belegung;   // erwartete Speicherbelegung (Schätzung aus der GGUF-Datei)
        GgufInfo modellInfo;
        string belegungsStand = "";

        // Karte „Heimnetz“ (gilt für alle Modelle)
        readonly Heimnetz netz;
        Schalter netzAn;
        TextBox netzAdresse, netzSchluessel;
        Label netzStatus;
        Knopf adresseKopieren, schluesselKopieren, schluesselNeu, firewall, netzwerkOeffnen;
        int netzPruefung;             // nur das Ergebnis der letzten Prüfung zählt

        // Grafik- und Arbeitsspeicher des Rechners in GB (-1 = unbekannt), kommt vom Speichermonitor
        public Func<double> VramGesamtGb, RamGesamtGb;

        public EinstellungsSeite(Konfiguration k, Heimnetz n)
        {
            konfig = k;
            netz = n;
            AutoScroll = true;
            BackColor = Design.Hintergrund;
            Padding = new Padding(0, 0, Design.S(8), 0);

            spalte.Dock = DockStyle.Top;
            spalte.AutoSize = true;
            spalte.AutoSizeMode = AutoSizeMode.GrowAndShrink;
            spalte.ColumnCount = 1;
            spalte.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            spalte.BackColor = Design.Hintergrund;
            Controls.Add(spalte);

            BaueSpeicher();
            BaueGeschwindigkeit();
            BaueMtp();
            BaueChat();
            BaueSampling();
            BaueSonstiges();
            BaueHeimnetz();
        }

        // ------------------------------------------------------------ Aufbau-Helfer

        Karte NeueKarte(string titel, string untertitel)
        {
            Karte k = new Karte();
            k.Anchor = AnchorStyles.Left | AnchorStyles.Right | AnchorStyles.Top;
            k.AutoSize = true;
            k.Titel(titel, untertitel);
            spalte.Controls.Add(k);
            return k;
        }

        // Eine Zeile: links Beschriftung mit Hilfetext, rechts das Bedienelement
        void Zeile(Karte k, string beschriftung, string hilfe, params Control[] elemente)
        {
            TableLayoutPanel z = new TableLayoutPanel();
            z.ColumnCount = 2;
            z.RowCount = 1;
            z.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, Design.S(250)));
            z.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            z.AutoSize = true;
            z.AutoSizeMode = AutoSizeMode.GrowAndShrink;
            z.Dock = DockStyle.Top;
            z.BackColor = Design.Flaeche;
            z.Margin = new Padding(0, 0, 0, Design.S(10));

            FlowLayoutPanel links = new FlowLayoutPanel();
            links.FlowDirection = FlowDirection.TopDown;
            links.WrapContents = false;
            links.AutoSize = true;
            links.Margin = new Padding(0, Design.S(6), Design.S(12), 0);
            Label b = Design.Text(beschriftung, 14, Design.Tinte, true);
            string erklaerung = Hilfetexte.Zu(beschriftung);
            if (erklaerung != null)
            {
                // Beschriftung mit Fragezeichen dahinter
                FlowLayoutPanel kopf = new FlowLayoutPanel();
                kopf.WrapContents = false;
                kopf.AutoSize = true;
                kopf.BackColor = Design.Flaeche;
                kopf.Margin = new Padding(0);
                b.Margin = new Padding(0);
                b.MaximumSize = new Size(Design.S(210), 0);
                kopf.Controls.Add(b);
                kopf.Controls.Add(new Fragezeichen(beschriftung, erklaerung));
                links.Controls.Add(kopf);
            }
            else links.Controls.Add(b);
            if (hilfe != null)
            {
                Label h = Design.Text(hilfe, 13, Design.Gedaempft, false);
                h.MaximumSize = new Size(Design.S(235), 0);
                h.Margin = new Padding(0, Design.S(2), 0, 0);
                links.Controls.Add(h);
            }
            z.Controls.Add(links, 0, 0);

            FlowLayoutPanel rechts = new FlowLayoutPanel();
            rechts.WrapContents = true;
            rechts.AutoSize = true;
            rechts.Dock = DockStyle.Fill;
            rechts.Margin = new Padding(0);
            foreach (Control c in elemente) rechts.Controls.Add(c);
            z.Controls.Add(rechts, 1, 0);

            k.Inhalt.Controls.Add(z);
        }

        ZahlRegler Regler(decimal min, decimal max, int nachkomma, decimal schritt)
        {
            ZahlRegler r = new ZahlRegler(min, max, nachkomma, schritt);
            r.Geaendert += Melden;
            return r;
        }

        Schalter NeuerSchalter(string text)
        {
            Schalter s = new Schalter(text);
            s.CheckedChanged += delegate { Melden(); };
            return s;
        }

        ComboBox NeueListe(params Wahl[] w)
        {
            ComboBox c = Wahl.Liste(w);
            c.SelectedIndexChanged += delegate { Melden(); };
            return c;
        }

        // ------------------------------------------------------------ Karten

        void BaueSpeicher()
        {
            Karte k = NeueKarte("Speicher und GPU", "Wie viel das Modell auf einmal sieht und wo es liegt.");

            kontext = new ComboBox();
            kontext.DropDownStyle = ComboBoxStyle.DropDown;
            kontext.FlatStyle = FlatStyle.Flat;
            kontext.Font = Design.Schrift(14);
            kontext.Width = Design.S(160);
            kontext.Margin = new Padding(0, Design.S(4), Design.S(8), Design.S(4));
            kontext.Items.AddRange(new object[] { MaxText, "8192", "16384", "32768", "65536", "131072", "196608", "262144" });
            kontext.TextChanged += delegate { Melden(); };
            Label tokens = Design.Text("Tokens", 14, Design.Gedaempft, false);
            tokens.Margin = new Padding(0, Design.S(8), Design.S(12), 0);
            kontextHinweis = Design.Text("", 13, Design.Gedaempft, false);
            kontextHinweis.Margin = new Padding(0, Design.S(9), 0, 0);
            kvInfo = Design.Text("", 13, Design.Gedaempft, false);
            kvInfo.Margin = new Padding(0, Design.S(2), 0, 0);
            Zeile(k, "Kontext (-c)", "Auswählen oder beliebige Zahl eintippen. „Maximum“ nimmt den größten Kontext, der in Grafik- und Arbeitsspeicher zusammen passt. Claude Code bekommt denselben Wert.", kontext, tokens, kontextHinweis, kvInfo);

            gpuAuto = NeuerSchalter("Automatisch verteilen");
            gpuSchichten = Regler(0, 200, 0, 1);   // Höchstwert folgt der Schichtzahl des Modells (Anzeigen)
            gpuInfo = Design.Text("", 13, Design.Gedaempft, false);
            gpuInfo.Margin = new Padding(0, Design.S(2), 0, 0);
            Zeile(k, "GPU-Schichten (-ngl)", "Automatisch ist empfohlen. Ein fester Wert schaltet die Auto-Verteilung ab.", gpuAuto, gpuSchichten, gpuInfo);

            cpuMoeAn = NeuerSchalter("Festlegen");
            cpuMoe = Regler(0, 200, 0, 1);
            schichtInfo = Design.Text("", 13, Design.Gedaempft, false);
            schichtInfo.Margin = new Padding(0, Design.S(2), 0, 0);
            moeInfo = Design.Text("", 13, Design.Gedaempft, false);
            moeInfo.Margin = new Padding(0, Design.S(2), 0, 0);
            Zeile(k, "MoE-Experten auf CPU", "--n-cpu-moe: Experten der ersten N Schichten bleiben im RAM.", cpuMoeAn, cpuMoe, moeInfo, schichtInfo);

            ladeart = NeueListe(
                new Wahl("none", "Ganz in den RAM laden (empfohlen)"),
                new Wahl("mmap", "Nur einblenden (mmap)"),
                new Wahl("mlock", "Im RAM festhalten (mlock)"),
                new Wahl("auto", "Standard von llama.cpp"));
            Zeile(k, "Ladeart (--load-mode)", "Einblenden lädt schneller, der erste Lauf ist aber zäh.", ladeart);

            belegung = Design.Text("", 14, Design.Tinte, true);
            belegung.Margin = new Padding(0, Design.S(6), 0, 0);
            Zeile(k, "Erwartete Belegung", "Geschätzt aus der Modelldatei und den Werten oben. Auf etwa 1 GB genau.", belegung);
        }

        void BaueGeschwindigkeit()
        {
            Karte k = NeueKarte("Geschwindigkeit", "Einlesen, Zwischenspeicher und parallele Anfragen.");

            flash = NeueListe(new Wahl("on", "An"), new Wahl("off", "Aus"), new Wahl("auto", "Automatisch"));
            Zeile(k, "Flash Attention (-fa)", null, flash);

            kvTyp = NeueListe(
                new Wahl("q8_0", "q8_0 – spart Speicher (empfohlen)"),
                new Wahl("f16", "f16 – genauer, doppelt so groß"),
                new Wahl("q4_0", "q4_0 – am kleinsten"));
            Zeile(k, "KV-Cache-Typ (-ctk/-ctv)", "Speicherformat des Gesprächs-Zwischenspeichers.", kvTyp);

            batch = NeueListe(new Wahl("0", "Standard (2048)"), new Wahl("512", "512"), new Wahl("1024", "1024"),
                new Wahl("2048", "2048"), new Wahl("4096", "4096"), new Wahl("8192", "8192"));
            Zeile(k, "Batch (-b)", null, batch);

            ubatch = NeueListe(new Wahl("0", "Standard (512)"), new Wahl("128", "128"), new Wahl("256", "256"),
                new Wahl("512", "512"), new Wahl("1024", "1024"), new Wahl("2048", "2048"), new Wahl("4096", "4096"));
            Zeile(k, "Mikro-Batch (-ub)", "Größer kann das Einlesen beschleunigen, braucht aber mehr VRAM.", ubatch);

            plaetze = Regler(1, 4, 0, 1);
            Zeile(k, "Plätze (-np)", "Mehrere Plätze teilen sich den Kontext. 2 schützt den Zwischenspeicher vor Nebenanfragen.", plaetze);
        }

        void BaueMtp()
        {
            Karte k = NeueKarte("MTP – Vorausschreiben", "Nur für Modelle mit MTP-Schichten, z. B. Qwen4.");
            mtpAn = NeuerSchalter("Eingeschaltet");
            Zeile(k, "MTP (--spec-type draft-mtp)", null, mtpAn);
            mtpTiefe = Regler(1, 4, 0, 1);
            Zeile(k, "Tiefe (--spec-draft-n-max)", "Wie viele Tokens vorausgeraten werden.", mtpTiefe);
        }

        void BaueChat()
        {
            Karte k = NeueKarte("Chat und Denken", null);

            vorlageAn = NeuerSchalter("Eigene Vorlage");
            vorlagePfad = new TextBox();
            vorlagePfad.Font = Design.Schrift(14);
            vorlagePfad.Width = Design.S(360);
            vorlagePfad.Margin = new Padding(0, Design.S(8), Design.S(8), 0);
            vorlagePfad.TextChanged += delegate { Melden(); };
            vorlageWaehlen = new Knopf("Durchsuchen …", KnopfArt.Sekundaer);
            vorlageWaehlen.Click += delegate { VorlageWaehlen(); };
            Zeile(k, "Chat-Vorlage (--chat-template-file)", "Für Qwen 3.5/3.6/3.8 die korrigierte Vorlage verwenden.", vorlageAn, vorlagePfad, vorlageWaehlen);

            // Hinweis bei Qwen 3.5/3.6/3.8 ohne eigene Vorlage
            vorlageHinweis = new FlowLayoutPanel();
            ((FlowLayoutPanel)vorlageHinweis).WrapContents = false;
            vorlageHinweis.AutoSize = true;
            vorlageHinweis.BackColor = Design.Flaeche;
            vorlageHinweis.Margin = new Padding(Design.S(250), 0, 0, Design.S(10));
            Label warn = Design.Text("●", 14, Design.Warnung, false);
            warn.Margin = new Padding(0, Design.S(10), Design.S(6), 0);
            Label text = Design.Text("Warnung: Dieses Modell braucht die eigene Vorlage, sonst kommt Fehler 500.", 13, Design.Tinte, true);
            text.Margin = new Padding(0, Design.S(12), Design.S(8), 0);
            Knopf einsetzen = new Knopf("Vorlage einsetzen", KnopfArt.Sekundaer);
            einsetzen.Click += delegate
            {
                vorlagePfad.Text = konfig.StandardVorlage;
                vorlageAn.Checked = true;
            };
            vorlageHinweis.Controls.Add(warn);
            vorlageHinweis.Controls.Add(text);
            vorlageHinweis.Controls.Add(einsetzen);
            k.Inhalt.Controls.Add(vorlageHinweis);

            denken = NeueListe(new Wahl("auto", "Automatisch (Vorlage entscheidet)"), new Wahl("on", "An"), new Wahl("off", "Aus"));
            Zeile(k, "Denkmodus (--reasoning)", "Aus antwortet schneller, aber oft weniger gründlich.", denken);

            denkFormat = NeueListe(new Wahl("", "Standard"), new Wahl("deepseek", "Denken getrennt (deepseek)"), new Wahl("none", "Denken im Antworttext (none)"));
            Zeile(k, "Denkformat (--reasoning-format)", null, denkFormat);
        }

        void BaueSampling()
        {
            Karte k = NeueKarte("Sampling", "Wie frei das Modell formuliert.");
            samplingAn = NeuerSchalter("Eigene Werte setzen");
            Zeile(k, "Sampling", "Aus: Standardwerte von llama.cpp und Modell.", samplingAn);
            temp = Regler(0, 2, 2, 0.05m);
            Zeile(k, "Temperatur (--temp)", null, temp);
            topP = Regler(0, 1, 2, 0.01m);
            Zeile(k, "Top-p (--top-p)", null, topP);
            topK = Regler(0, 200, 0, 1);
            Zeile(k, "Top-k (--top-k)", null, topK);
            minP = Regler(0, 1, 2, 0.01m);
            Zeile(k, "Min-p (--min-p)", null, minP);
        }

        void BaueSonstiges()
        {
            Karte k = NeueKarte("Sonstiges", null);

            port = new NumericUpDown();
            port.Minimum = 1024;
            port.Maximum = 65535;
            port.Width = Design.S(110);
            port.Font = Design.Schrift(14);
            port.Margin = new Padding(0, Design.S(4), 0, Design.S(4));
            port.ValueChanged += delegate { Melden(); };
            Zeile(k, "Port", "Nur auf diesem Rechner erreichbar, außer du gibst den Server unten im Heimnetz frei.", port);

            weitere = new TextBox();
            weitere.Font = Design.Festbreite(14);
            weitere.Width = Design.S(460);
            weitere.Margin = new Padding(0, Design.S(6), 0, Design.S(4));
            weitere.TextChanged += delegate { Melden(); };
            Zeile(k, "Weitere Parameter", "Für alles, was oben fehlt, z. B. --threads 8.", weitere);

            Knopf standard = new Knopf("Standardwerte für dieses Modell", KnopfArt.Sekundaer);
            standard.Margin = new Padding(Design.S(250), Design.S(6), 0, 0);
            standard.Click += delegate { if (StandardGewuenscht != null) StandardGewuenscht(); };
            k.Inhalt.Controls.Add(standard);
        }

        // Freigabe für Claude Code auf einem anderen Rechner (Heimnetz.cs)
        void BaueHeimnetz()
        {
            Karte k = NeueKarte("Heimnetz", "Claude Code auf einem anderen Rechner mit dem Modell auf diesem Rechner arbeiten lassen. Gilt für alle Modelle (llama.cpp).");

            netzAn = new Schalter("Modellserver freigeben");
            netzAn.Checked = netz.An;
            netzAn.CheckedChanged += delegate
            {
                NetzSpeichern(delegate { netz.Einschalten(netzAn.Checked); });
                NetzAnzeigen(true);
                if (NetzGeaendert != null) NetzGeaendert();
            };
            Zeile(k, "Im Heimnetz freigeben", "Wirkt ab dem nächsten Serverstart. Nur in deinem eigenen Netz einschalten, nicht im Hotel oder Café.", netzAn);

            netzAdresse = NurLesen(260);
            adresseKopieren = KleinerKnopf("Kopieren", delegate { Kopieren(netzAdresse.Text); });
            Zeile(k, "Adresse", "Diese Adresse braucht der andere Rechner.", netzAdresse, adresseKopieren);

            netzSchluessel = NurLesen(320);
            schluesselKopieren = KleinerKnopf("Kopieren", delegate { Kopieren(netzSchluessel.Text); });
            schluesselNeu = KleinerKnopf("Neu erzeugen", delegate
            {
                if (Hinweisfenster.Show(FindForm(), "Der bisherige Schlüssel gilt nach dem nächsten Serverstart nicht mehr. Andere Rechner müssen dann den neuen eintragen.\n\nNeuen Schlüssel erzeugen?",
                    "Heimnetz", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;
                NetzSpeichern(delegate { netz.SchluesselErneuern(); });
                NetzAnzeigen(false);
            });
            Zeile(k, "Zugangsschlüssel", "Ohne ihn beantwortet der Server keine Anfragen.", netzSchluessel, schluesselKopieren, schluesselNeu);

            netzStatus = Design.Text("", 13, Design.Gedaempft, false);
            netzStatus.MaximumSize = new Size(Design.S(460), 0);
            netzStatus.Margin = new Padding(0, Design.S(9), 0, Design.S(4));
            firewall = KleinerKnopf("Firewall einrichten", delegate { FirewallEinrichten(); });
            netzwerkOeffnen = KleinerKnopf("Netzwerkeinstellungen", delegate { try { Plattform.Oeffnen("ms-settings:network-status"); } catch { } });
            Zeile(k, "Firewall", null, netzStatus, firewall, netzwerkOeffnen);

            NetzAnzeigen(false);
            HandleCreated += delegate { NetzAnzeigen(true); };
        }

        TextBox NurLesen(int breite)
        {
            TextBox t = new TextBox();
            t.ReadOnly = true;
            t.Font = Design.Festbreite(14);
            t.Width = Design.S(breite);
            t.Margin = new Padding(0, Design.S(8), Design.S(8), Design.S(4));
            return t;
        }

        Knopf KleinerKnopf(string text, EventHandler klick)
        {
            Knopf b = new Knopf(text, KnopfArt.Sekundaer);
            b.Margin = new Padding(0, Design.S(4), Design.S(8), Design.S(4));
            b.Click += klick;
            return b;
        }

        static void Kopieren(string text)
        {
            try { if (text.Length > 0) Clipboard.SetText(text); } catch { }
        }

        void NetzSpeichern(Action aenderung)
        {
            try { aenderung(); }
            catch (Exception ex)
            {
                Hinweisfenster.Show(FindForm(), "Die Einstellung ließ sich nicht speichern und gilt nur, bis der Starter schließt:\n\n" + ex.Message, "Heimnetz", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
        }

        // pruefen: Firewall und Netzwerkprofil neu abfragen (Windows, im Hintergrund)
        void NetzAnzeigen(bool pruefen)
        {
            if (netzAn == null) return;
            bool an = netz.An;
            System.Collections.Generic.List<string> adressen = an ? Heimnetz.Adressen() : null;
            string text = "";
            if (an)
                foreach (string a in adressen) text += (text.Length > 0 ? "  oder  " : "") + a + ":" + (int)port.Value;
            netzAdresse.Text = !an ? "" : text.Length > 0 ? text : "keine Verbindung zum Router gefunden";
            netzSchluessel.Text = an ? netz.Schluessel : "";
            adresseKopieren.Enabled = an && text.Length > 0;
            schluesselKopieren.Enabled = schluesselNeu.Enabled = an;
            if (!an)
            {
                netzPruefung++;
                NetzStatus("Der Server ist nur auf diesem Rechner erreichbar.", Design.Gedaempft, false, false);
                return;
            }
            if (Plattform.IstLinux)
            {
                NetzStatus("Ubuntu blockiert von Haus aus nichts. Ist die Firewall ufw an, muss sie den Port " + (int)port.Value + " für das Heimnetz erlauben.", Design.Gedaempft, false, false);
                return;
            }
            if (!pruefen || !IsHandleCreated) return;
            NetzStatus("Prüft Firewall und Netzwerk …", Design.Gedaempft, false, false);
            int nr = ++netzPruefung;
            string exe = konfig.LlamaServerExe;
            System.Threading.Thread t = new System.Threading.Thread(delegate()
            {
                bool regel = netz.FirewallEingerichtet(exe);
                bool oeffentlich = Heimnetz.NetzOeffentlich();
                try
                {
                    BeginInvoke(new Action(delegate
                    {
                        if (nr != netzPruefung) return;
                        string s = regel ? "Die Firewall lässt Rechner aus deinem privaten Netz zum Modellserver durch."
                            : "Die Windows-Firewall ist für dieses llama-server noch nicht eingerichtet. Bitte vor dem Serverstart erledigen.";
                        if (oeffentlich) s += "\nWindows stuft dein Netz als „öffentlich“ ein, dort bleibt der Server gesperrt. Bitte in den Netzwerkeinstellungen bei deiner Verbindung „Privates Netzwerk“ wählen.";
                        NetzStatus(s, regel && !oeffentlich ? Design.Gedaempft : Design.Schlecht, !regel, oeffentlich);
                    }));
                }
                catch { }
            });
            t.IsBackground = true;
            t.Start();
        }

        void NetzStatus(string text, Color farbe, bool firewallKnopf, bool netzwerkKnopf)
        {
            netzStatus.Text = text;
            netzStatus.ForeColor = farbe;
            firewall.Visible = firewallKnopf;
            netzwerkOeffnen.Visible = netzwerkKnopf;
        }

        void FirewallEinrichten()
        {
            Cursor = Cursors.WaitCursor;
            string fehler;
            try { fehler = netz.FirewallEinrichten(konfig.LlamaServerExe); }
            catch (Exception ex) { fehler = ex.Message; }
            Cursor = Cursors.Default;
            if (fehler != null) Hinweisfenster.Show(FindForm(), fehler, "Firewall", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            NetzAnzeigen(true);
        }

        // ------------------------------------------------------------ Laden und Auslesen

        public void Anzeigen(ServerEinstellungen einst, string name)
        {
            Anzeigen(einst, name, 0);
        }

        // schichten: Schichtzahl aus der GGUF-Datei (0 = unbekannt); danach richten sich die Höchstwerte
        // mit Modelldatei: liest Schichtzahl und Aufbau für die Speicherschätzung
        public void Anzeigen(ServerEinstellungen einst, string name, string pfad)
        {
            modellInfo = Gguf.Info(pfad);
            belegungsStand = null;
            Anzeigen(einst, name, modellInfo != null ? modellInfo.Schichten : 0);
        }

        public void Anzeigen(ServerEinstellungen einst, string name, int schichten)
        {
            laden = true;
            e = einst;
            modellName = name;
            if (schichten > 0)
            {
                gpuSchichten.Hoechstwert(schichten + 1);   // + Ausgabeschicht
                cpuMoe.Hoechstwert(schichten);
                schichtInfo.Text = "Das Modell hat " + schichten + " Schichten. " + schichten + " = alle Experten im RAM (wie --cpu-moe). "
                    + "Meist besser aus: Bei GPU-Schichten „Automatisch“ legt llama.cpp selbst so viele Experten in den RAM, wie für den Kontext nötig. Ist das hier an, verteilt es nicht mehr selbst.";
            }
            else
            {
                gpuSchichten.Hoechstwert(200);
                cpuMoe.Hoechstwert(200);
                schichtInfo.Text = "Schichtzahl des Modells unbekannt, höchstens 200.";
            }

            kontext.Text = e.KontextMax ? MaxText : e.Kontext.ToString();
            gpuAuto.Checked = e.GpuAuto;
            gpuSchichten.Wert = e.GpuSchichten;
            cpuMoeAn.Checked = e.CpuMoeAn;
            cpuMoe.Wert = e.CpuMoe;
            Wahl.Setzen(ladeart, e.Ladeart);
            Wahl.Setzen(flash, e.FlashAttention);
            Wahl.Setzen(kvTyp, e.KvTyp);
            Wahl.Setzen(batch, e.Batch.ToString());
            Wahl.Setzen(ubatch, e.UBatch.ToString());
            plaetze.Wert = e.Plaetze;
            mtpAn.Checked = e.MtpAn;
            mtpTiefe.Wert = e.MtpTiefe;
            vorlageAn.Checked = e.VorlageAn;
            vorlagePfad.Text = e.VorlagePfad;
            Wahl.Setzen(denken, e.Denken);
            Wahl.Setzen(denkFormat, e.DenkFormat);
            samplingAn.Checked = e.SamplingAn;
            temp.Wert = (decimal)e.Temp;
            topP.Wert = (decimal)e.TopP;
            topK.Wert = e.TopK;
            minP.Wert = (decimal)e.MinP;
            port.Value = Math.Max(port.Minimum, Math.Min(port.Maximum, e.Port));
            weitere.Text = e.Weitere;

            laden = false;
            Aktualisieren();
            NetzAnzeigen(false);
        }

        void Melden()
        {
            if (laden || e == null) return;
            Auslesen();
            Aktualisieren();
            if (netz.An) NetzAnzeigen(false);
            if (Geaendert != null) Geaendert();
        }

        void Auslesen()
        {
            int k;
            e.KontextMax = IstMax();
            if (!e.KontextMax && KontextZahl(out k)) e.Kontext = k;
            e.GpuAuto = gpuAuto.Checked;
            e.GpuSchichten = (int)gpuSchichten.Wert;
            e.CpuMoeAn = cpuMoeAn.Checked;
            e.CpuMoe = (int)cpuMoe.Wert;
            e.Ladeart = Wahl.Lesen(ladeart);
            e.FlashAttention = Wahl.Lesen(flash);
            e.KvTyp = Wahl.Lesen(kvTyp);
            e.Batch = int.Parse(Wahl.Lesen(batch));
            e.UBatch = int.Parse(Wahl.Lesen(ubatch));
            e.Plaetze = (int)plaetze.Wert;
            e.MtpAn = mtpAn.Checked;
            e.MtpTiefe = (int)mtpTiefe.Wert;
            e.VorlageAn = vorlageAn.Checked;
            e.VorlagePfad = vorlagePfad.Text.Trim();
            e.Denken = Wahl.Lesen(denken);
            e.DenkFormat = Wahl.Lesen(denkFormat);
            e.SamplingAn = samplingAn.Checked;
            e.Temp = (double)temp.Wert;
            e.TopP = (double)topP.Wert;
            e.TopK = (int)topK.Wert;
            e.MinP = (double)minP.Wert;
            e.Port = (int)port.Value;
            e.Weitere = weitere.Text;
        }

        // Abhängige Felder sperren und Hinweise zeigen
        void Aktualisieren()
        {
            gpuSchichten.Enabled = !gpuAuto.Checked;
            cpuMoe.Enabled = cpuMoeAn.Checked;
            mtpTiefe.Enabled = mtpAn.Checked;
            vorlagePfad.Enabled = vorlageAn.Checked;
            vorlageWaehlen.Enabled = vorlageAn.Checked;
            temp.Enabled = topP.Enabled = topK.Enabled = minP.Enabled = samplingAn.Checked;
            vorlageHinweis.Visible = Modellliste.BrauchtEigeneVorlage(modellName) && !vorlageAn.Checked;

            int k = 0;
            bool max = IstMax();
            bool gueltig = max || KontextZahl(out k);
            if (max) k = e != null ? e.Kontext : 0;
            kontext.ForeColor = gueltig ? Design.Tinte : Design.Schlecht;
            if (!gueltig)
                kontextHinweis.Text = "Bitte eine ganze Zahl ab 512 oder „Maximum“ eingeben.";
            else if (max)
                kontextHinweis.Text = maxHinweis;
            else if (e != null && e.Plaetze > 1)
                kontextHinweis.Text = "≈ " + (k / 1024) + " K, je Platz " + (k / e.Plaetze / 1024) + " K";
            else
                kontextHinweis.Text = "≈ " + (k / 1024) + " K";
            kontextHinweis.ForeColor = gueltig ? Design.Gedaempft : Design.Schlecht;
            SpeicherAnzeigen();
        }

        const string MaxText = "Maximum";
        string maxHinweis = "";

        bool IstMax()
        {
            string t = kontext.Text.Trim();
            return t.Equals(MaxText, StringComparison.OrdinalIgnoreCase) || t.Equals("max", StringComparison.OrdinalIgnoreCase);
        }

        bool KontextZahl(out int k)
        {
            return int.TryParse(kontext.Text.Replace(".", "").Replace(" ", "").Trim(), out k) && k >= 512;
        }

        // „Maximum“: größten passenden Kontext ausrechnen und in die Einstellungen übernehmen,
        // damit Serverstart und Claude Code denselben Wert bekommen. Liefert den Kontext für die Anzeige.
        int MaximumRechnen(double vramGb, double ramGb)
        {
            if (modellInfo == null || modellInfo.KvKoepfe.Length == 0)
            {
                maxHinweis = "Modelldatei nicht lesbar: es bleibt der letzte Wert " + (e.Kontext / 1024) + " K.";
                return e.Kontext;
            }
            int ub; if (!int.TryParse(Wahl.Lesen(ubatch), out ub)) ub = 0;
            string grund;
            int m = Gguf.MaximalerKontext(modellInfo, Wahl.Lesen(kvTyp), gpuAuto.Checked ? -1 : (int)gpuSchichten.Wert,
                cpuMoeAn.Checked ? (int)cpuMoe.Wert : -1, ub,
                vramGb > 0 ? (long)(vramGb * 1073741824.0) : 0, ramGb > 0 ? (long)(ramGb * 1073741824.0) : 0,
                e.Plaetze, out grund);
            if (m < 512)
            {
                maxHinweis = "Passt mit diesen Einstellungen gar nicht in den Speicher.";
                return e.Kontext;
            }
            maxHinweis = "= " + (m / 1024) + " K" + (e.Plaetze > 1 ? ", je Platz " + (m / e.Plaetze / 1024) + " K" : "")
                + (vramGb <= 0 && ramGb <= 0 ? " (Speicher noch nicht gemessen)" : ", begrenzt durch " + grund)
                + (modellInfo.TrainKontext > 0 && grund != null && !grund.StartsWith("trainierte") ? " · trainiert " + (modellInfo.TrainKontext / 1024) + " K" : "");
            if (m != e.Kontext)
            {
                e.Kontext = m;
                if (!laden && Geaendert != null) Geaendert();
            }
            if (kontextHinweis.Text != maxHinweis) kontextHinweis.Text = maxHinweis;
            return m;
        }

        long ExpertenGesamt() { long x = 0; foreach (long b in modellInfo.ExpertenBytes) x += b; return x; }

        static string Gb(long b) { return (b / 1073741824.0).ToString("0.0", System.Globalization.CultureInfo.CurrentCulture) + " GB"; }

        // Erwartete Belegung von Grafik- und Arbeitsspeicher; auch vom Takt des Hauptfensters aufgerufen,
        // weil die Größe des Grafikspeichers erst nach der ersten Messung bekannt ist
        public void SpeicherAnzeigen()
        {
            if (kvInfo == null) return;
            int k = 0;
            double vramGb = VramGesamtGb != null ? VramGesamtGb() : -1, ramGb = RamGesamtGb != null ? RamGesamtGb() : -1;
            bool max = e != null && IstMax();
            if (max) k = MaximumRechnen(vramGb, ramGb);
            if (modellInfo == null || (!max && !KontextZahl(out k)) || k < 512)
            {
                string t = modellInfo == null ? "Schätzung nicht möglich (Modelldatei nicht lesbar)." : "";
                if (belegungsStand == t) return;
                belegungsStand = t;
                kvInfo.Text = gpuInfo.Text = moeInfo.Text = "";
                belegung.Text = t;
                belegung.ForeColor = Design.Gedaempft;
                return;
            }
            int ub; if (!int.TryParse(Wahl.Lesen(ubatch), out ub)) ub = 0;
            int g = gpuAuto.Checked ? -1 : (int)gpuSchichten.Wert;
            int moe = cpuMoeAn.Checked ? (int)cpuMoe.Wert : -1;
            SpeicherSchaetzung s = Gguf.Schaetzen(modellInfo, k, Wahl.Lesen(kvTyp), g, moe, ub, vramGb > 0 ? (long)(vramGb * 1073741824.0) : 0);

            string stand = k + "|" + Wahl.Lesen(kvTyp) + "|" + g + "|" + moe + "|" + ub + "|" + vramGb.ToString("0.0") + "|" + ramGb.ToString("0.0");
            if (stand == belegungsStand) return;
            belegungsStand = stand;
            if (modellInfo.KvKoepfe.Length == 0) return;

            kvInfo.Text = "Kontext-Speicher (KV-Cache) ≈ " + Gb(s.KvGesamt) + (s.KvGpu < s.KvGesamt && s.KvGpu > 0 ? ", davon " + Gb(s.KvGpu) + " auf der GPU" : s.KvGpu == 0 ? " im RAM" : " auf der GPU");
            int n = modellInfo.Schichten;
            if (s.Automatisch && moe < 0)
                gpuInfo.Text = vramGb > 0
                    ? (s.GpuSchichten > n && s.MoeSchichten == 0 ? "Passt voraussichtlich ganz auf die GPU (" + Gb(s.GewichteGpu) + " Modell)."
                        : "llama.cpp verteilt etwa so: " + Math.Min(s.GpuSchichten, n) + " von " + n + " Schichten auf der GPU"
                          + (s.MoeSchichten > 0 ? ", Experten von " + s.MoeSchichten + " Schichten im RAM" : "") + ".")
                    : "llama.cpp verteilt selbst. Modell gesamt " + Gb(modellInfo.Gesamt) + ".";
            else
                gpuInfo.Text = "Auf der GPU: Modellteile ≈ " + Gb(s.GewichteGpu) + (g >= 0 ? " (" + Math.Min(g, n) + " von " + n + " Schichten)" : "") + ".";
            moeInfo.Text = !modellInfo.HatExperten ? "Kein MoE-Modell, der Schalter wirkt hier nicht."
                : "Experten im RAM ≈ " + Gb(s.ExpertenRam) + " (alle Experten zusammen " + Gb(ExpertenGesamt()) + ").";

            string gpuText = "Grafikkarte ≈ " + Gb(s.Gpu) + (vramGb > 0 ? " von " + vramGb.ToString("0.0", System.Globalization.CultureInfo.CurrentCulture) + " GB" : "");
            string ramText = "Arbeitsspeicher ≈ " + Gb(s.Ram) + (ramGb > 0 ? " von " + ramGb.ToString("0.0", System.Globalization.CultureInfo.CurrentCulture) + " GB" : "");
            bool gpuZuViel = vramGb > 0 && s.Gpu > (vramGb - 0.5) * 1073741824.0;
            bool ramZuViel = ramGb > 0 && s.Ram > ramGb * 0.95 * 1073741824.0;
            belegung.Text = gpuText + "   ·   " + ramText
                + (gpuZuViel ? "\nPasst so nicht auf die Grafikkarte: Kontext verkleinern, KV-Cache q8_0/q4_0, weniger GPU-Schichten oder GPU-Schichten und MoE auf Automatisch."
                   : ramZuViel ? "\nKnapp im Arbeitsspeicher: Windows lagert dann aus, das wird sehr langsam." : "");
            belegung.ForeColor = gpuZuViel || ramZuViel ? Design.Schlecht : Design.Tinte;
        }

        void VorlageWaehlen()
        {
            using (OpenFileDialog d = new OpenFileDialog())
            {
                d.Filter = "Chat-Vorlage (*.jinja)|*.jinja|Alle Dateien (*.*)|*.*";
                d.InitialDirectory = Directory.Exists(konfig.VorlagenOrdner) ? konfig.VorlagenOrdner : "";
                if (d.ShowDialog(this) == DialogResult.OK) vorlagePfad.Text = d.FileName;
            }
        }
    }
}

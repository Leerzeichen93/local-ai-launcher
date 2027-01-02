// Systempruefung.cs
// Grafikkarte wählen (Automatisch, NVIDIA, AMD, Intel, nur CPU) und prüfen, ob alles zusammenpasst:
// llama-server vorhanden, passende llama.cpp-Version (CUDA, Vulkan, HIP, SYCL), erkennt llama.cpp die Karte,
// Modelle vorhanden und passen in den Speicher, VRAM-Anzeige, Python für Code-Aufgaben, Claude Code.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using System.Web.Script.Serialization;
using Microsoft.Win32;

namespace ModellStarter
{
    // Eine im System gefundene Grafikkarte
    class GrafikAdapter
    {
        public string Name = "";
        public string Hersteller = "";   // nvidia, amd, intel, andere
        public double VramGb = -1;
        public override string ToString() { return Name + (VramGb > 0 ? " (" + VramGb.ToString("0.#") + " GB)" : ""); }
    }

    static class GrafikInfo
    {
        static List<GrafikAdapter> gefunden;

        public static string HerstellerAusName(string name)
        {
            string n = (name ?? "").ToLowerInvariant();
            if (n.Contains("nvidia") || n.Contains("geforce") || n.Contains("quadro") || n.Contains("rtx")) return "nvidia";
            if (n.Contains("amd") || n.Contains("radeon") || n.Contains("advanced micro")) return "amd";
            if (n.Contains("intel") || n.Contains(" arc")) return "intel";
            return "andere";
        }

        public static string HerstellerText(string h)
        {
            switch (h)
            {
                case "nvidia": return "NVIDIA";
                case "amd": return "AMD";
                case "intel": return "Intel";
                case "keine": return "keine (nur CPU)";
                default: return "Automatisch";
            }
        }

        // Alle Grafikkarten, größter Grafikspeicher zuerst
        public static List<GrafikAdapter> Adapter()
        {
            if (gefunden != null) return gefunden;
            List<GrafikAdapter> l = new List<GrafikAdapter>();
            try { if (Plattform.IstLinux) LinuxLesen(l); else WindowsLesen(l); }
            catch { }
            l.Sort(delegate(GrafikAdapter a, GrafikAdapter b) { return b.VramGb.CompareTo(a.VramGb); });
            gefunden = l;
            return l;
        }

        static void WindowsLesen(List<GrafikAdapter> l)
        {
            const string klasse = @"SYSTEM\CurrentControlSet\Control\Class\{4d36e968-e325-11ce-bfc1-08002be10318}";
            using (RegistryKey k = Registry.LocalMachine.OpenSubKey(klasse))
            {
                if (k == null) return;
                foreach (string unter in k.GetSubKeyNames())
                {
                    if (!Regex.IsMatch(unter, @"^\d{4}$")) continue;
                    try
                    {
                        using (RegistryKey a = k.OpenSubKey(unter))
                        {
                            if (a == null) continue;
                            string name = a.GetValue("DriverDesc") as string;
                            if (string.IsNullOrEmpty(name) || name.IndexOf("Microsoft", StringComparison.OrdinalIgnoreCase) >= 0) continue;
                            GrafikAdapter g = new GrafikAdapter();
                            g.Name = name;
                            g.Hersteller = HerstellerAusName(name + " " + (a.GetValue("ProviderName") as string));
                            object q = a.GetValue("HardwareInformation.qwMemorySize");
                            if (q == null) q = a.GetValue("HardwareInformation.MemorySize");
                            long bytes = 0;
                            if (q is long) bytes = (long)q;
                            else if (q is int) bytes = (uint)(int)q;
                            else if (q is byte[] && ((byte[])q).Length >= 4)
                                bytes = ((byte[])q).Length >= 8 ? BitConverter.ToInt64((byte[])q, 0) : BitConverter.ToUInt32((byte[])q, 0);
                            if (bytes > 0) g.VramGb = bytes / 1073741824.0;
                            bool doppelt = false;
                            foreach (GrafikAdapter x in l) if (x.Name == g.Name && Math.Abs(x.VramGb - g.VramGb) < 0.1) doppelt = true;
                            if (!doppelt) l.Add(g);
                        }
                    }
                    catch { }
                }
            }
        }

        static void LinuxLesen(List<GrafikAdapter> l)
        {
            if (!Directory.Exists("/sys/class/drm")) return;
            foreach (string karte in Directory.GetDirectories("/sys/class/drm", "card*"))
            {
                if (Path.GetFileName(karte).Contains("-")) continue;   // Anschlüsse wie card0-HDMI-A-1
                string geraet = Path.Combine(karte, "device");
                string vendor = Lesen(Path.Combine(geraet, "vendor"));
                if (vendor == null) continue;
                GrafikAdapter g = new GrafikAdapter();
                g.Hersteller = vendor.Contains("10de") ? "nvidia" : vendor.Contains("1002") ? "amd" : vendor.Contains("8086") ? "intel" : "andere";
                g.Name = HerstellerText(g.Hersteller) + "-Grafik (" + Path.GetFileName(karte) + ")";
                string gesamt = Lesen(Path.Combine(geraet, "mem_info_vram_total"));
                long b;
                if (gesamt != null && long.TryParse(gesamt.Trim(), out b) && b > 0) g.VramGb = b / 1073741824.0;
                // NVIDIA: Name und Grafikspeicher kennt nur der Herstellertreiber. Ohne sie stünde bei Notebooks
                // manchmal die Intel-Grafik vorn, und „Automatisch“ würde die NVIDIA-Karte übergehen.
                if (g.Hersteller == "nvidia" && NvidiaTreiber.Name.Length > 0) { g.Name = NvidiaTreiber.Name; g.VramGb = NvidiaTreiber.VramGb; }
                l.Add(g);
            }
        }

        static string Lesen(string datei)
        {
            try { return File.Exists(datei) ? File.ReadAllText(datei) : null; } catch { return null; }
        }

        // Grafikspeicher der größten Karte des Herstellers (oder überhaupt), -1 = unbekannt
        public static double VramGesamt(string hersteller)
        {
            foreach (GrafikAdapter a in Adapter())
                if (hersteller == null || hersteller == "auto" || hersteller == "" || a.Hersteller == hersteller) return a.VramGb;
            return -1;
        }

        // Was unter "Automatisch" gemeint ist: Hersteller der Karte mit dem meisten Grafikspeicher
        public static string AutoHersteller()
        {
            List<GrafikAdapter> l = Adapter();
            return l.Count > 0 ? l[0].Hersteller : "keine";
        }
    }

    // Linux: Was kann der installierte NVIDIA-Treiber? Gelesen über nvidia-smi (gehört zum Herstellertreiber).
    // Mit dem freien Treiber (nouveau) gibt es kein nvidia-smi, dann läuft auch CUDA nicht.
    static class NvidiaTreiber
    {
        static readonly object sperre = new object();
        static bool gelesen;
        static string name = "";
        static double vramGb = -1;
        static int treiber;             // Hauptversion, z. B. 580; 0 = kein Herstellertreiber
        static double architektur;      // „compute capability“, z. B. 8.6 (RTX 3000); 0 = unbekannt

        public static string Name { get { Einlesen(); return name; } }
        public static double VramGb { get { Einlesen(); return vramGb; } }
        public static int Treiber { get { Einlesen(); return treiber; } }

        static void Einlesen()
        {
            lock (sperre)
            {
                if (gelesen) return;
                gelesen = true;
                if (!Plattform.IstLinux) return;
                string aus;
                if (Netz.Ausgabe("nvidia-smi", "--query-gpu=name,memory.total,driver_version,compute_cap --format=csv,noheader,nounits", 10000, out aus) == 0)
                    Auswerten(aus);
            }
        }

        // Erste Zeile, z. B. „NVIDIA GeForce RTX 3060 Laptop GPU, 6144, 580.95.05, 8.6“
        static void Auswerten(string aus)
        {
            string[] t = (aus ?? "").Trim().Split('\n')[0].Split(',');
            if (t.Length < 4) return;
            System.Globalization.CultureInfo inv = System.Globalization.CultureInfo.InvariantCulture;
            double d;
            int n;
            if (!int.TryParse(t[2].Trim().Split('.')[0], out n)) return;
            treiber = n;
            name = t[0].Trim();
            if (double.TryParse(t[1].Trim(), System.Globalization.NumberStyles.Float, inv, out d)) vramGb = d / 1024.0;
            if (double.TryParse(t[3].Trim(), System.Globalization.NumberStyles.Float, inv, out d)) architektur = d;
        }

        // Höchste CUDA-Hauptversion, die Treiber und Karte unterstützen (0 = kein CUDA).
        // CUDA 13 braucht Treiber ab 580 und eine Karte ab Turing (GTX 16xx, RTX 20xx = 7.5), CUDA 12 Treiber ab 525.
        public static int CudaHoechstens
        {
            get
            {
                Einlesen();
                if (treiber >= 580 && architektur >= 7.5) return 13;
                return treiber >= 525 ? 12 : 0;
            }
        }
    }

    class Pruefpunkt
    {
        public int Stufe;          // 0 ok, 1 Hinweis, 2 Fehler
        public string Titel, Text;
        public string Aktion;      // llama, python, claude oder null: zeigt einen Knopf „Installieren“
        public Pruefpunkt Mit(string aktion) { Aktion = aktion; return this; }
        public Pruefpunkt(int stufe, string titel, string text) { Stufe = stufe; Titel = titel; Text = text; }
    }

    class SystemPruefFenster : Form
    {
        readonly Konfiguration konfig;
        readonly SpeicherMonitor speicher;
        ComboBox karte;
        Label erkannt, zusammenfassung;
        TableLayoutPanel ergebnisse;
        Knopf pruefen;
        bool laeuft;
        readonly bool automatisch;   // fehlende Programme gleich zum Installieren anbieten
        bool autoGefragt;

        static int S(int p) { return Design.S(p); }

        public SystemPruefFenster(Konfiguration k, SpeicherMonitor m, bool ersterStart, bool automatisch)
        {
            this.automatisch = automatisch;
            konfig = k;
            speicher = m;
            LinuxAnzeige.Begleiten(this);
            Text = "Systemprüfung";
            Font = Design.Schrift(14);
            BackColor = Design.Flaeche;
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false;
            MinimizeBox = false;
            ShowInTaskbar = false;
            StartPosition = FormStartPosition.CenterParent;
            try { Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch { }

            TableLayoutPanel t = new TableLayoutPanel();
            t.ColumnCount = 1;
            t.AutoSize = true;
            t.AutoSizeMode = AutoSizeMode.GrowAndShrink;
            t.Padding = new Padding(S(28), S(24), S(28), S(20));
            t.BackColor = Design.Flaeche;

            t.Controls.Add(Design.Text(ersterStart ? "Willkommen – kurz einrichten" : "Systemprüfung", 22, Design.Tinte, true));
            Label erkl = Design.Text("Wähle deine Grafikkarte. Der Starter prüft dann, ob llama.cpp, Modelle und Werkzeuge dazu passen.",
                13, Design.Gedaempft, false);
            erkl.MaximumSize = new Size(S(760), 0);
            erkl.Margin = new Padding(0, S(4), 0, S(10));
            t.Controls.Add(erkl);

            FlowLayoutPanel reihe = new FlowLayoutPanel();
            reihe.AutoSize = true;
            reihe.WrapContents = false;
            reihe.BackColor = Design.Flaeche;
            Label kName = Design.Text("Grafikkarte", 14, Design.Tinte, true);
            kName.Margin = new Padding(0, S(12), S(12), 0);
            reihe.Controls.Add(kName);
            string auto = GrafikInfo.AutoHersteller();
            karte = Wahl.Liste(
                new Wahl("auto", "Automatisch (" + GrafikInfo.HerstellerText(auto) + ")"),
                new Wahl("nvidia", "NVIDIA (CUDA oder Vulkan)"),
                new Wahl("amd", "AMD Radeon (Vulkan oder HIP)"),
                new Wahl("intel", "Intel Arc (Vulkan oder SYCL)"),
                new Wahl("keine", "Keine – nur CPU"));
            karte.Width = S(320);
            Wahl.Setzen(karte, string.IsNullOrEmpty(k.Grafikkarte) ? "auto" : k.Grafikkarte);
            reihe.Controls.Add(karte);
            pruefen = new Knopf("Prüfen", KnopfArt.Sekundaer);
            pruefen.Margin = new Padding(S(12), S(2), 0, 0);
            pruefen.Click += delegate { Pruefen(); };
            reihe.Controls.Add(pruefen);
            t.Controls.Add(reihe);

            StringBuilder sb = new StringBuilder("Gefunden: ");
            List<GrafikAdapter> adapter = GrafikInfo.Adapter();
            if (adapter.Count == 0) sb.Append("keine Grafikkarte erkannt");
            for (int i = 0; i < adapter.Count; i++) sb.Append((i > 0 ? " · " : "") + adapter[i]);
            erkannt = Design.Text(sb.ToString(), 13, Design.Gedaempft, false);
            erkannt.MaximumSize = new Size(S(760), 0);
            erkannt.Margin = new Padding(0, S(6), 0, S(12));
            t.Controls.Add(erkannt);

            ergebnisse = new TableLayoutPanel();
            ergebnisse.ColumnCount = 2;
            ergebnisse.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, S(34)));
            ergebnisse.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, S(730)));
            ergebnisse.AutoSize = true;
            ergebnisse.BackColor = Design.Flaeche;
            ergebnisse.Margin = new Padding(0);
            t.Controls.Add(ergebnisse);

            zusammenfassung = Design.Text("", 15, Design.Tinte, true);
            zusammenfassung.MaximumSize = new Size(S(760), 0);
            zusammenfassung.Margin = new Padding(0, S(12), 0, 0);
            t.Controls.Add(zusammenfassung);

            FlowLayoutPanel knoepfe = new FlowLayoutPanel();
            knoepfe.AutoSize = true;
            knoepfe.BackColor = Design.Flaeche;
            knoepfe.Margin = new Padding(0, S(16), 0, 0);
            Knopf speichern = new Knopf("Speichern und schließen", KnopfArt.Primaer);
            speichern.Click += delegate { Speichern(); };
            Knopf schliessen = new Knopf("Schließen", KnopfArt.Sekundaer);
            schliessen.Click += delegate { DialogResult = DialogResult.Cancel; Close(); };
            knoepfe.Controls.Add(speichern);
            knoepfe.Controls.Add(schliessen);
            t.Controls.Add(knoepfe);

            Controls.Add(t);
            AutoSize = true;
            AutoSizeMode = AutoSizeMode.GrowAndShrink;
            CancelButton = schliessen;
            karte.SelectedIndexChanged += delegate { Pruefen(); };
            Shown += delegate { Pruefen(); };
        }

        string GewaehlterHersteller()
        {
            string w = Wahl.Lesen(karte);
            return w == "auto" ? GrafikInfo.AutoHersteller() : w;
        }

        void Speichern()
        {
            konfig.Grafikkarte = Wahl.Lesen(karte);
            try { konfig.Speichern(); }
            catch (Exception ex)
            {
                Hinweisfenster.Show(this, "starter.ini konnte nicht gespeichert werden:\n" + ex.Message, Text, MessageBoxButtons.OK, MessageBoxIcon.Error);
                return;
            }
            speicher.HerstellerSetzen(konfig.Grafikkarte);
            DialogResult = DialogResult.OK;
            Close();
        }

        // ================================================================ Prüfen

        void Pruefen()
        {
            if (laeuft) return;
            laeuft = true;
            pruefen.Enabled = karte.Enabled = false;
            ergebnisse.Controls.Clear();
            ergebnisse.RowStyles.Clear();
            zusammenfassung.ForeColor = Design.Gedaempft;
            zusammenfassung.Text = "Prüft … (llama-server wird kurz gestartet, das dauert ein paar Sekunden)";
            string hersteller = GewaehlterHersteller();
            string wahl = Wahl.Lesen(karte);
            Thread th = new Thread(delegate()
            {
                List<Pruefpunkt> punkte;
                try { punkte = AllePruefungen(hersteller, wahl); }
                catch (Exception ex) { punkte = new List<Pruefpunkt>(); punkte.Add(new Pruefpunkt(2, "Prüfung abgebrochen", ex.Message)); }
                try { BeginInvoke(new MethodInvoker(delegate { Zeigen(punkte); })); } catch { }
            });
            th.IsBackground = true;
            th.Start();
        }

        void Zeigen(List<Pruefpunkt> punkte)
        {
            int fehler = 0, hinweise = 0;
            foreach (Pruefpunkt p in punkte)
            {
                if (p.Stufe == 2) fehler++; else if (p.Stufe == 1) hinweise++;
                Label sym = Design.Text(p.Stufe == 0 ? "✓" : p.Stufe == 1 ? "!" : "✗", 18,
                    p.Stufe == 0 ? Design.Ok : p.Stufe == 1 ? Design.Warnung : Design.Schlecht, true);
                sym.Margin = new Padding(0, S(8), 0, 0);
                FlowLayoutPanel f = new FlowLayoutPanel();
                f.FlowDirection = FlowDirection.TopDown;
                f.AutoSize = true;
                f.WrapContents = false;
                f.BackColor = Design.Flaeche;
                f.Margin = new Padding(0, S(8), 0, S(2));
                f.Controls.Add(Design.Text(p.Titel, 14, Design.Tinte, true));
                Label d = Design.Text(p.Text, 13, Design.Gedaempft, false);
                d.MaximumSize = new Size(S(720), 0);
                f.Controls.Add(d);
                if (p.Aktion != null)
                {
                    string aktion = p.Aktion;
                    Knopf inst = new Knopf(AktionText(aktion), p.Stufe == 2 ? KnopfArt.Primaer : KnopfArt.Sekundaer);
                    inst.Margin = new Padding(0, S(6), 0, S(2));
                    inst.Click += delegate { Installieren(aktion); };
                    f.Controls.Add(inst);
                    LinkLabel link = new LinkLabel();
                    link.Text = "oder selbst laden: " + Link(aktion);
                    link.AutoSize = true;
                    link.Font = Design.Schrift(13);
                    link.LinkColor = Design.AkzentText;
                    link.ActiveLinkColor = Design.Navy;
                    link.LinkArea = new LinkArea(19, Link(aktion).Length);
                    link.Margin = new Padding(0, S(4), 0, S(2));
                    link.LinkClicked += delegate { try { Plattform.Oeffnen(Link(aktion)); } catch { } };
                    f.Controls.Add(link);
                }
                ergebnisse.Controls.Add(sym);
                ergebnisse.Controls.Add(f);
            }
            if (fehler > 0)
            {
                zusammenfassung.ForeColor = Design.Schlecht;
                zusammenfassung.Text = fehler + (fehler == 1 ? " Problem" : " Probleme") + " gefunden – siehe rote Punkte.";
            }
            else if (hinweise > 0)
            {
                zusammenfassung.ForeColor = Design.Warnung;
                zusammenfassung.Text = "Läuft, mit " + hinweise + (hinweise == 1 ? " Hinweis." : " Hinweisen.");
            }
            else
            {
                zusammenfassung.ForeColor = Design.Ok;
                zusammenfassung.Text = "Alles in Ordnung.";
            }
            laeuft = false;
            pruefen.Enabled = karte.Enabled = true;

            // Beim Start: Fehlendes gleich zum automatischen Installieren anbieten (einmal)
            if (automatisch && !autoGefragt)
            {
                autoGefragt = true;
                List<string> fehlt = new List<string>();
                foreach (Pruefpunkt p in punkte)
                {
                    if (p.Aktion == null || fehlt.Contains(p.Aktion)) continue;
                    // llama.cpp nur anbieten, wenn wirklich kein llama-server gefunden wurde (nicht bei bloßen Hinweisen)
                    if (p.Aktion == "llama" ? !konfig.LlamaGefunden : (p.Stufe == 2 || p.Aktion == "python" || p.Aktion == "claude" || p.Aktion == "pygame"))
                        fehlt.Add(p.Aktion);
                }
                // ohne Python gibt es noch keinen pygame-Punkt: nach Python gleich mitinstallieren
                if (fehlt.Contains("python") && !fehlt.Contains("pygame")) fehlt.Insert(fehlt.IndexOf("python") + 1, "pygame");
                if (fehlt.Count > 0)
                    BeginInvoke(new MethodInvoker(delegate { AutomatischAnbieten(fehlt); }));
            }
        }

        void AutomatischAnbieten(List<string> fehlt)
        {
            StringBuilder sb = new StringBuilder("Es fehlt:\n\n");
            foreach (string a in fehlt)
                sb.AppendLine("•  " + (a == "llama" ? "llama.cpp (passend zur Grafikkarte, ca. 50–700 MB von GitHub)"
                                 : a == "python" ? "Python 3 (für die Code-Aufgaben im Benchmark)"
                                 : a == "pygame" ? "pygame (für das Snake-Spiel im Benchmark)"
                                 : "Claude Code (optional, KI schreibt selbst Dateien und Programme)"));
            sb.AppendLine();
            sb.Append("Jetzt automatisch installieren? Bei „Nein“ stehen in der Liste Knöpfe und Download-Links.");
            if (Hinweisfenster.Show(this, sb.ToString(), "Fehlende Programme", MessageBoxButtons.YesNo, MessageBoxIcon.Question) == DialogResult.Yes)
                Installieren(fehlt.ToArray());
        }

        static string Link(string aktion)
        {
            switch (aktion)
            {
                case "llama": return "https://github.com/ggml-org/llama.cpp/releases";
                case "python": return "https://www.python.org/downloads/";
                case "pygame": return "https://www.pygame.org/wiki/GettingStarted";
                default: return "https://code.claude.com/docs/en/setup";
            }
        }

        List<Pruefpunkt> AllePruefungen(string hersteller, string wahl)
        {
            List<Pruefpunkt> r = new List<Pruefpunkt>();
            string hText = GrafikInfo.HerstellerText(hersteller);

            // 1. Grafikkarte
            List<GrafikAdapter> adapter = GrafikInfo.Adapter();
            if (hersteller == "keine") r.Add(new Pruefpunkt(0, "Grafikkarte: keine", "Das Modell läuft nur auf dem Prozessor. Das geht, ist aber deutlich langsamer."));
            else
            {
                GrafikAdapter passend = null;
                foreach (GrafikAdapter a in adapter) if (a.Hersteller == hersteller) { passend = a; break; }
                if (passend != null) r.Add(new Pruefpunkt(0, "Grafikkarte: " + passend, "Passt zur Auswahl " + hText + "."));
                else if (adapter.Count == 0) r.Add(new Pruefpunkt(1, "Grafikkarte: nicht erkannt", "Windows meldet keine Grafikkarte. Die Prüfung mit llama-server unten zeigt, ob sie trotzdem benutzt werden kann."));
                else r.Add(new Pruefpunkt(1, "Grafikkarte: keine " + hText + "-Karte erkannt", "Gefunden: " + adapter[0] + ". Bitte die Auswahl oben prüfen."));
            }

            // 2. llama-server
            if (!konfig.LlamaGefunden)
            {
                r.Add(new Pruefpunkt(2, Plattform.LlamaServer + " nicht gefunden",
                    "Weder neben dem Starter noch an den üblichen Orten oder in LM Studio. Mit dem Knopf wird die passende Version für "
                    + hText + " von github.com/ggml-org/llama.cpp geladen und in " + Path.Combine(konfig.ProgrammOrdner, "llama") + " entpackt.").Mit("llama"));
            }
            else
            {
                if (konfig.LlamaAusLmStudio)
                    r.Add(new Pruefpunkt(1, Plattform.LlamaServer + " aus LM Studio",
                        konfig.LlamaOrdner + "\nFunktioniert meist, wird aber mit LM-Studio-Updates ausgetauscht. Eine eigene, offizielle Version ist zuverlässiger.").Mit("llama"));
                else
                    r.Add(new Pruefpunkt(0, Plattform.LlamaServer + " gefunden", konfig.LlamaOrdner));
                Pruefpunkt bp = BackendPruefen(hersteller);
                if (bp.Stufe > 0 && !konfig.LlamaAusLmStudio) bp.Mit("llama");
                r.Add(bp);
                foreach (Pruefpunkt g in GeraetePruefen(hersteller))
                {
                    if (g.Stufe == 2 && konfig.LlamaAusLmStudio)
                    {
                        // Das llama-server von LM Studio ist für LM Studio gebaut und antwortet nicht immer auf --list-devices.
                        // Das heißt nicht, dass es fehlt: Der Server startet im Starter trotzdem.
                        g.Stufe = 1;
                        g.Text += " Hinweis: Das llama-server aus LM Studio lässt sich nicht immer einzeln prüfen. Startet der Server im Starter, ist alles in Ordnung.";
                    }
                    if (g.Stufe > 0 && !g.Titel.StartsWith("Mehrere")) g.Mit("llama");
                    r.Add(g);
                }
            }

            // 3. Modelle
            List<ModellEintrag> modelle = new List<ModellEintrag>();
            try { modelle = Modellliste.Lesen(konfig.ModelleOrdner); } catch { }
            if (modelle.Count == 0)
                r.Add(new Pruefpunkt(2, "Keine Modelle gefunden", "Im Ordner " + konfig.ModelleOrdner + " liegen keine .gguf-Dateien. Modelle von huggingface.co laden oder unter „Ordner …“ den Pfad wählen."));
            else
            {
                r.Add(new Pruefpunkt(0, modelle.Count + (modelle.Count == 1 ? " Modell gefunden" : " Modelle gefunden"), konfig.ModelleOrdner));
                double ram = speicher.SystemRamGesamt;
                double vram = hersteller == "keine" ? 0 : GrafikInfo.VramGesamt(hersteller);
                if (vram < 0 && speicher.VramGesamt > 0) vram = speicher.VramGesamt;
                if (ram > 0)
                {
                    double platz = ram + Math.Max(0, vram);
                    List<string> zuGross = new List<string>(), knapp = new List<string>();
                    foreach (ModellEintrag m in modelle)
                    {
                        double gb = m.Groesse / 1073741824.0;
                        if (gb > platz - 4) zuGross.Add(m.Name + " (" + m.GroesseText + ")");
                        else if (vram > 0 && gb > vram && gb > platz * 0.75) knapp.Add(m.Name + " (" + m.GroesseText + ")");
                    }
                    string speicherText = "RAM " + ram.ToString("0") + " GB" + (vram > 0 ? " + VRAM " + vram.ToString("0") + " GB" : "");
                    if (zuGross.Count > 0)
                        r.Add(new Pruefpunkt(1, "Zu groß für den Speicher (" + speicherText + ")",
                            string.Join(", ", zuGross.ToArray()) + ". Läuft höchstens sehr langsam, weil Teile ständig von der SSD nachgeladen werden. Eine kleinere Quantisierung wählen."));
                    if (knapp.Count > 0)
                        r.Add(new Pruefpunkt(1, "Knapp, liegt größtenteils im RAM",
                            string.Join(", ", knapp.ToArray()) + ". Läuft, aber langsamer. MoE-Modelle (z. B. A3B) kommen damit am besten zurecht."));
                    if (zuGross.Count == 0 && knapp.Count == 0)
                        r.Add(new Pruefpunkt(0, "Alle Modelle passen in den Speicher", speicherText));
                }
            }

            // 4. VRAM-Anzeige
            string quelle;
            if (hersteller == "keine") { }
            else if (speicher.VramMoeglich(wahl, out quelle))
                r.Add(new Pruefpunkt(0, "Grafikspeicher-Anzeige funktioniert", "Quelle: " + quelle + ". Der Benchmark misst damit den VRAM."));
            else
                r.Add(new Pruefpunkt(1, "Grafikspeicher wird nicht angezeigt",
                    hersteller == "nvidia" ? "nvidia-smi wurde nicht gefunden (kommt mit dem NVIDIA-Treiber)." : "Windows liefert keine Messwerte für den Grafikspeicher. Alles andere funktioniert trotzdem."));

            // 5. Python
            Aufgabenpaket.PythonNeuSuchen();
            string py = Aufgabenpaket.PythonFinden();
            if (py != null)
            {
                r.Add(new Pruefpunkt(0, "Python gefunden", "Befehl „" + py + "“. Die Code-Aufgaben im Benchmark-Paket werden automatisch getestet."));
                if (Aufgabenpaket.PygameDa(py)) r.Add(new Pruefpunkt(0, "pygame installiert", "Das Snake-Spiel im Benchmark wird ohne Fenster probegespielt."));
                else r.Add(new Pruefpunkt(1, "pygame nicht installiert", "Nur für das Snake-Spiel im Benchmark nötig, sonst wird es übersprungen. " + (Plattform.IstLinux ? "Wird über die Paketverwaltung installiert (Ubuntu: python3-pygame, Arch/CachyOS: python-pygame)." : "Wird mit pip installiert (python -m pip install pygame).")).Mit("pygame"));
            }
            else r.Add(new Pruefpunkt(1, "Python nicht gefunden",
                "Nur für die Code-Aufgaben im Benchmark nötig, sonst werden sie übersprungen.").Mit("python"));

            // 6. Claude Code
            if (File.Exists(konfig.ClaudeExe)) r.Add(new Pruefpunkt(0, "Claude Code gefunden", konfig.ClaudeExe));
            else r.Add(new Pruefpunkt(1, "Claude Code nicht installiert",
                "Optional, damit die KI selbst Dateien anlegen und Programme schreiben kann. Installiert wird mit dem offiziellen Installer von Anthropic, ohne Administratorrechte.").Mit("claude"));
            return r;
        }

        // ================================================================ Installieren

        static string AktionText(string aktion)
        {
            switch (aktion)
            {
                case "llama": return "llama.cpp installieren";
                case "python": return "Python installieren";
                case "claude": return "Claude Code installieren";
                case "pygame": return "pygame installieren";
                default: return "Installieren";
            }
        }

        void Status(string text)
        {
            try { BeginInvoke(new MethodInvoker(delegate { zusammenfassung.ForeColor = Design.Tinte; zusammenfassung.Text = text; })); } catch { }
        }

        // Installiert nacheinander; am Ende eine Meldung für alles, bei Fehlern mit Download-Link
        void Installieren(params string[] aktionen)
        {
            if (laeuft) return;
            laeuft = true;
            pruefen.Enabled = karte.Enabled = ergebnisse.Enabled = false;
            string hersteller = GewaehlterHersteller();
            Status(AktionText(aktionen[0]) + " …");
            Thread th = new Thread(delegate()
            {
                StringBuilder gesamt = new StringBuilder();
                List<string> fehlgeschlagen = new List<string>();
                foreach (string aktion in aktionen)
                {
                    bool ok = false;
                    string meldung;
                    try
                    {
                        if (aktion == "llama") ok = LlamaInstallieren(hersteller, out meldung);
                        else if (aktion == "python") ok = PythonInstallieren(out meldung);
                        else if (aktion == "pygame") ok = PygameInstallieren(out meldung);
                        else ok = ClaudeInstallieren(out meldung);
                    }
                    catch (Exception ex) { meldung = ex.Message; }
                    gesamt.AppendLine((ok ? "✓ " : "✗ ") + AktionText(aktion) + ": " + meldung);
                    if (!ok) { fehlgeschlagen.Add(aktion); gesamt.AppendLine("   Selbst laden: " + Link(aktion)); }
                    gesamt.AppendLine();
                }
                try
                {
                    BeginInvoke(new MethodInvoker(delegate
                    {
                        laeuft = false;
                        ergebnisse.Enabled = true;
                        konfig.PfadeBestimmen();
                        Aufgabenpaket.PythonNeuSuchen();
                        if (fehlgeschlagen.Count == 0)
                            Hinweisfenster.Show(this, gesamt.ToString().TrimEnd(), "Installieren", MessageBoxButtons.OK, MessageBoxIcon.Information);
                        else if (Hinweisfenster.Show(this, gesamt.ToString().TrimEnd() + "\n\nDownload-Seite jetzt im Browser öffnen?", "Installieren",
                                 MessageBoxButtons.YesNo, MessageBoxIcon.Warning) == DialogResult.Yes)
                            foreach (string a in fehlgeschlagen) { try { Plattform.Oeffnen(Link(a)); } catch { } }
                        Pruefen();
                    }));
                }
                catch { }
            });
            th.IsBackground = true;
            th.Start();
        }

        // Neueste llama.cpp-Version von GitHub: CUDA (+cudart) für NVIDIA, Vulkan für AMD/Intel, CPU sonst
        bool LlamaInstallieren(string hersteller, out string meldung)
        {
            Status("Sucht die neueste llama.cpp-Version auf GitHub …");
            LlamaRelease rel = LlamaUpdate.Neueste();
            string ziel = Path.Combine(konfig.ProgrammOrdner, "llama");
            string variante = LlamaUpdate.VarianteAusHersteller(hersteller);
            // Fehlt in diesem Build gerade das CUDA-Paket für Linux: Vulkan läuft auf jeder Karte
            if (Plattform.IstLinux && variante == "cuda" && LlamaUpdate.DateienWaehlen(rel, variante, "").Count == 0) variante = "vulkan";
            if (!LlamaUpdate.Installieren(rel, variante, "", ziel, false, Status, out meldung)) return false;
            konfig.Eintraege["llama_ordner"] = konfig.FuerIni(ziel);
            konfig.PfadeBestimmen();
            try { konfig.Speichern(); } catch { }
            return true;
        }

        // Startet ein Programm und wartet; sichtbar = eigenes Konsolenfenster mit Fortschritt
        static int Ausfuehren(string programm, string argumente, bool sichtbar, int wartenMs)
        {
            try
            {
                ProcessStartInfo psi = new ProcessStartInfo(programm, argumente);
                psi.UseShellExecute = sichtbar;
                psi.CreateNoWindow = !sichtbar;
                using (Process p = Process.Start(psi))
                {
                    if (!p.WaitForExit(wartenMs)) { try { p.Kill(); } catch { } return -1; }
                    return p.ExitCode;
                }
            }
            catch { return -2; }
        }

        // Linux: Pakete der Distribution in einem Terminal installieren (sudo fragt dort nach dem Passwort)
        public static int LinuxPakete(string titel, string aptPakete, string dnfPakete, string pacmanPakete)
        {
            string befehle = "if command -v apt-get >/dev/null 2>&1; then\n"
                + "  echo \"Zum Installieren wird das Passwort dieses Benutzers gebraucht (Eingabe bleibt unsichtbar).\"\n"
                + "  sudo apt-get update && sudo apt-get install -y " + aptPakete + "\n"
                + "elif command -v dnf >/dev/null 2>&1; then sudo dnf install -y " + dnfPakete + "\n"
                // Arch, CachyOS: Bei veralteter Paketliste hilft nur die volle Aktualisierung, die soll der Benutzer selbst anstoßen
                + "elif command -v pacman >/dev/null 2>&1; then\n"
                + "  echo \"Zum Installieren wird das Passwort dieses Benutzers gebraucht (Eingabe bleibt unsichtbar).\"\n"
                + "  sudo pacman -S --needed " + pacmanPakete + " || { echo; echo \"Nicht geklappt? Dann zuerst das System aktualisieren: sudo pacman -Syu\"; exit 1; }\n"
                + "else echo \"Bitte diese Pakete über die Softwareverwaltung installieren: " + aptPakete + "\"; exit 1; fi";
            return Plattform.ImTerminal(titel, befehle, null, true, 30 * 60000);
        }

        bool PythonInstallieren(out string meldung)
        {
            if (Plattform.IstLinux)
            {
                Status("Python wird installiert, ein Terminalfenster zeigt den Fortschritt …");
                LinuxPakete("Python installieren", "python3 python3-pygame", "python3 python3-pygame", "python python-pygame");
                Aufgabenpaket.PythonNeuSuchen();
                bool da = Aufgabenpaket.PythonFinden() != null;
                meldung = da ? "Python ist installiert. Die Code-Aufgaben im Benchmark werden jetzt getestet." : "Python wurde nach der Installation nicht gefunden. Bitte die Meldungen im Terminal prüfen.";
                return da;
            }
            Status("Python wird mit winget installiert, ein Konsolenfenster zeigt den Fortschritt …");
            int code = Ausfuehren("cmd.exe", "/c winget install -e --id Python.Python.3.12 --scope user --accept-package-agreements --accept-source-agreements"
                + " || (echo. & echo Installation fehlgeschlagen. & pause)", true, 30 * 60000);
            Aufgabenpaket.PythonNeuSuchen();
            if (Aufgabenpaket.PythonFinden() != null)
            {
                meldung = "Python ist installiert. Die Code-Aufgaben im Benchmark werden jetzt getestet.";
                return true;
            }
            meldung = (code == -2 || code == 9009 ? "winget ist auf diesem Rechner nicht verfügbar. " : "Python wurde nach der Installation nicht gefunden. ")
                + "Beim Installieren von python.org den Haken bei „Add python.exe to PATH“ setzen, danach „Prüfen“ drücken.";
            return false;
        }

        bool PygameInstallieren(out string meldung)
        {
            Status("pygame wird mit pip installiert …");
            Aufgabenpaket.PythonNeuSuchen();
            string py = Aufgabenpaket.PythonFinden();
            if (py == null) { meldung = "Zuerst Python installieren."; return false; }
            string aus;
            bool ok;
            if (Plattform.IstLinux)
            {
                // Ubuntu und Arch erlauben pip nicht mehr systemweit (PEP 668): Paket der Distribution nehmen
                Status("pygame wird installiert, ein Terminalfenster zeigt den Fortschritt …");
                LinuxPakete("pygame installieren", "python3-pygame", "python3-pygame", "python-pygame");
                Aufgabenpaket.PythonNeuSuchen();
                ok = Aufgabenpaket.PygameDa(py);
                aus = "pygame wurde nicht gefunden. Bitte die Meldungen im Terminal prüfen.";
            }
            else ok = Aufgabenpaket.PygameInstallieren(py, out aus);
            meldung = ok ? "pygame ist installiert. Das Snake-Spiel wird im Benchmark jetzt probegespielt." : (Plattform.IstLinux ? aus : "pip meldet: " + aus);
            return ok;
        }

        bool ClaudeInstallieren(out string meldung)
        {
            Status("Claude Code wird installiert, ein Konsolenfenster zeigt den Fortschritt …");
            string skript = Path.Combine(konfig.ProgrammOrdner, "werkzeuge", "claude-code-installieren.cmd");
            if (Plattform.IstLinux)
                Plattform.ImTerminal("Claude Code installieren", "curl -fsSL https://claude.ai/install.sh | bash", null, true, 30 * 60000);
            else if (File.Exists(skript)) Ausfuehren("cmd.exe", "/c \"\"" + skript + "\"\"", true, 30 * 60000);
            else
                Ausfuehren("cmd.exe", "/c cd /d \"%TEMP%\" && curl -fsSL https://claude.ai/install.cmd -o claude-install.cmd && call claude-install.cmd & pause", true, 30 * 60000);
            konfig.PfadeBestimmen();
            if (File.Exists(konfig.ClaudeExe))
            {
                meldung = "Claude Code ist installiert:\n" + konfig.ClaudeExe;
                return true;
            }
            meldung = "Claude Code wurde nicht gefunden. Bitte die Meldungen im Konsolenfenster prüfen.";
            return false;
        }

        // Welche llama.cpp-Version liegt im Ordner? (an den Backend-Dateien erkennbar)
        Pruefpunkt BackendPruefen(string hersteller)
        {
            string[] dateien;
            try { dateien = Directory.GetFiles(konfig.LlamaOrdner); } catch { dateien = new string[0]; }
            bool cuda = false, vulkan = false, hip = false, sycl = false, cudart = false;
            foreach (string d in dateien)
            {
                string n = Path.GetFileName(d).ToLowerInvariant();
                if (n.Contains("ggml-cuda")) cuda = true;
                if (n.Contains("ggml-vulkan")) vulkan = true;
                if (n.Contains("ggml-hip")) hip = true;
                if (n.Contains("ggml-sycl")) sycl = true;
                if (n.StartsWith("cudart64") || n.StartsWith("libcudart")) cudart = true;
            }
            List<string> da = new List<string>();
            if (cuda) da.Add("CUDA");
            if (vulkan) da.Add("Vulkan");
            if (hip) da.Add("HIP");
            if (sycl) da.Add("SYCL");
            string liste = da.Count == 0 ? "keine eigene Backend-Datei (CPU-Version oder fest eingebaut)" : string.Join(", ", da.ToArray());
            const string titel = "llama.cpp-Version";

            switch (hersteller)
            {
                case "nvidia":
                    if (cuda && !cudart && Plattform.IstLinux && !CudaImSystem())
                        return new Pruefpunkt(1, titel + ": CUDA, aber cudart fehlt", "Zum CUDA-Paket gehört das cudart-Paket mit derselben CUDA-Nummer. Ohne diese Dateien rechnet nur der Prozessor. Mit dem Knopf lädt der Starter beides.");
                    if (cuda && !cudart && !Plattform.IstLinux)
                        return new Pruefpunkt(1, titel + ": CUDA, aber cudart fehlt", "Zur CUDA-ZIP gehört eine cudart-ZIP mit derselben CUDA-Nummer. Diese auch in den llama-Ordner entpacken, sonst startet der Server nicht.");
                    if (cuda) return new Pruefpunkt(0, titel + ": CUDA", "Passt zu NVIDIA.");
                    if (Plattform.IstLinux && NvidiaTreiber.CudaHoechstens > 0)
                        return new Pruefpunkt(1, titel + ": " + (vulkan ? "Vulkan" : liste), "Läuft auch mit NVIDIA, liest lange Eingaben mit CUDA aber meist schneller ein. Der Treiber (" + NvidiaTreiber.Treiber
                            + ") unterstützt CUDA. Umstellen mit dem Knopf oder unter „Aktualisieren …“ (dort mit Sicherung). Vorher den Server anhalten.");
                    if (vulkan && Plattform.IstLinux) return new Pruefpunkt(0, titel + ": Vulkan", "Läuft auf NVIDIA. Für das schnellere CUDA fehlt der Herstellertreiber ab Version 525 (Ubuntu: „Zusätzliche Treiber“, CachyOS: „sudo chwd -a“).");
                    if (vulkan) return new Pruefpunkt(1, titel + ": Vulkan", "Läuft auch mit NVIDIA, die CUDA-Version ist aber meist schneller (…-bin-win-cuda-…-x64.zip plus cudart).");
                    return new Pruefpunkt(1, titel + ": " + liste, "Für NVIDIA die CUDA-Version laden. Ob die Karte trotzdem erkannt wird, zeigt der nächste Punkt.");
                case "amd":
                    if (vulkan || hip) return new Pruefpunkt(0, titel + ": " + liste, "Passt zu AMD.");
                    if (cuda) return new Pruefpunkt(2, titel + ": CUDA", "Die CUDA-Version läuft nur mit NVIDIA. Für AMD die Vulkan-ZIP (…-bin-win-vulkan-x64.zip) laden und in den llama-Ordner entpacken.");
                    return new Pruefpunkt(1, titel + ": " + liste, "Für AMD die Vulkan-Version laden. Ob die Karte trotzdem erkannt wird, zeigt der nächste Punkt.");
                case "intel":
                    if (vulkan || sycl) return new Pruefpunkt(0, titel + ": " + liste, "Passt zu Intel.");
                    if (cuda) return new Pruefpunkt(2, titel + ": CUDA", "Die CUDA-Version läuft nur mit NVIDIA. Für Intel die Vulkan- oder SYCL-ZIP laden.");
                    return new Pruefpunkt(1, titel + ": " + liste, "Für Intel die Vulkan-Version laden.");
                default:
                    return new Pruefpunkt(0, titel + ": " + liste, "Für den Betrieb nur mit CPU reicht jede Version.");
            }
        }

        // Linux: Ist CUDA im System installiert (z. B. bei einem selbst gebauten llama.cpp)?
        static bool CudaImSystem()
        {
            string aus;
            return Netz.Ausgabe("/sbin/ldconfig", "-p", 5000, out aus) == 0 && aus.Contains("libcudart.so");
        }

        // llama-server --list-devices: Welche Geräte sieht llama.cpp wirklich?
        List<Pruefpunkt> GeraetePruefen(string hersteller)
        {
            List<Pruefpunkt> r = new List<Pruefpunkt>();
            string ausgabe;
            int code;
            try
            {
                ProcessStartInfo psi = new ProcessStartInfo(konfig.LlamaServerExe, "--list-devices");
                psi.UseShellExecute = false;
                psi.CreateNoWindow = true;
                psi.WorkingDirectory = konfig.LlamaOrdner;
                psi.RedirectStandardOutput = true;
                psi.RedirectStandardError = true;
                using (Process p = Process.Start(psi))
                {
                    Task<string> aus = p.StandardOutput.ReadToEndAsync();
                    Task<string> err = p.StandardError.ReadToEndAsync();
                    if (!p.WaitForExit(30000))
                    {
                        try { p.Kill(); } catch { }
                        r.Add(new Pruefpunkt(1, "llama-server antwortet nicht", "Der Test mit --list-devices hat länger als 30 Sekunden gedauert."));
                        return r;
                    }
                    p.WaitForExit();
                    code = p.ExitCode;
                    ausgabe = aus.Result + "\n" + err.Result;
                }
            }
            catch (Exception ex)
            {
                r.Add(new Pruefpunkt(2, "llama-server startet nicht", ex.Message));
                return r;
            }

            if (code == -1073741515 || code == unchecked((int)0xC0000135))
            {
                r.Add(new Pruefpunkt(2, "llama-server startet nicht: Datei fehlt",
                    "Windows meldet eine fehlende DLL. Bei NVIDIA fehlt meist die cudart-ZIP, sonst wurde die ZIP nicht vollständig entpackt."));
                return r;
            }
            if (ausgabe.IndexOf("invalid argument", StringComparison.OrdinalIgnoreCase) >= 0
                || ausgabe.IndexOf("unknown argument", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                r.Add(new Pruefpunkt(1, "llama.cpp ist zu alt für die Geräteprüfung", "Die Version kennt --list-devices nicht. Eine neuere Version von github.com/ggml-org/llama.cpp/releases laden."));
                return r;
            }

            // Zeilen wie "  Vulkan0: AMD Radeon RX 9070 XT (16304 MiB, 15890 MiB free)"
            List<string> geraete = new List<string>();
            foreach (Match m in Regex.Matches(ausgabe, @"^\s*((?:CUDA|Vulkan|ROCm|HIP|SYCL|Metal|BLAS|RPC)\d*)\s*:\s*(.+)$", RegexOptions.Multiline))
                geraete.Add(m.Groups[1].Value + ": " + m.Groups[2].Value.Trim());

            if (hersteller == "keine")
            {
                r.Add(new Pruefpunkt(0, "llama-server läuft", geraete.Count == 0 ? "Keine Grafikkarte in Benutzung, wie gewählt." : "Gefundene Geräte: " + string.Join(" · ", geraete.ToArray())));
                return r;
            }
            if (geraete.Count == 0)
            {
                r.Add(new Pruefpunkt(2, "llama.cpp findet keine Grafikkarte",
                    "llama-server läuft, sieht aber keine GPU. Meist ist es die CPU-Version oder der Grafiktreiber ist veraltet. Passende ZIP für " + GrafikInfo.HerstellerText(hersteller) + " laden und den Treiber aktualisieren."));
                return r;
            }

            int passend = 0, fremde = 0;
            foreach (string g in geraete)
            {
                if (GrafikInfo.HerstellerAusName(g) == hersteller) passend++; else fremde++;
            }
            if (passend == 0)
                r.Add(new Pruefpunkt(1, "llama.cpp sieht eine andere Grafikkarte", string.Join(" · ", geraete.ToArray())));
            else
                r.Add(new Pruefpunkt(0, "llama.cpp erkennt die Grafikkarte", string.Join(" · ", geraete.ToArray())));
            if (geraete.Count > 1)
                r.Add(new Pruefpunkt(1, "Mehrere Grafik-Geräte gefunden",
                    "llama.cpp verteilt das Modell dann auf alle, auch auf eine integrierte Grafik im Prozessor. Das kann langsamer sein oder zu Speicherfehlern führen. "
                    + "Abhilfe: im Reiter Server unter „Eigene Parameter“ nur die große Karte angeben, z. B. --device " + ErstesGeraet(geraete, hersteller) + "."));
            return r;
        }

        static string ErstesGeraet(List<string> geraete, string hersteller)
        {
            foreach (string g in geraete)
                if (GrafikInfo.HerstellerAusName(g) == hersteller && !Regex.IsMatch(g, @"\(TM\) Graphics|Radeon Graphics|UHD|Iris", RegexOptions.IgnoreCase))
                    return g.Substring(0, g.IndexOf(':'));
            return geraete[0].Substring(0, geraete[0].IndexOf(':'));
        }
    }
}

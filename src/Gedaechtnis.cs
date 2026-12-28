// Gedaechtnis.cs
// Reiter "Gedächtnis": Langzeitgedächtnis und Vorlagen für Claude Code.
//   Gedächtnis = CLAUDE.md im Claude-Datenordner (CLAUDE_CONFIG_DIR). Claude Code liest sie bei jedem Start.
//     Der Starter trägt auf Wunsch die Hardware automatisch ein (Block zwischen Markierungen).
//   Vorlagen = Skills: <Claude-Daten>\skills\<name>\SKILL.md. Claude Code lädt eine Vorlage selbst,
//     wenn die Aufgabe zur Beschreibung passt. Ausgeschaltete Vorlagen liegen in skills-aus.
//     Mitgelieferte Vorlagen (Ordner skills neben dem Starter) werden beim ersten Mal übernommen.

using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Windows.Forms;

namespace ModellStarter
{
    class Vorlage
    {
        public string Ordnername = "", Name = "", Beschreibung = "", Inhalt = "";
        public bool Aktiv;
        public string Pfad = "";   // Ordner der Vorlage
    }

    static class Gedaechtnis
    {
        const string Anfang = "<!-- modell-starter:hardware (schreibt der Modell-Starter selbst, Änderungen hier werden ersetzt) -->";
        const string Ende = "<!-- /modell-starter:hardware -->";

        public static string Datei(Konfiguration k) { return Path.Combine(k.ClaudeDaten, "CLAUDE.md"); }
        public static string SkillsAn(Konfiguration k) { return Path.Combine(k.ClaudeDaten, "skills"); }
        public static string SkillsAus(Konfiguration k) { return Path.Combine(k.ClaudeDaten, "skills-aus"); }
        static string EinstellungsDatei(Konfiguration k) { return Path.Combine(k.ProgrammOrdner, "freigaben.ini"); }

        public static bool HardwareAutomatisch(Konfiguration k)
        {
            string w;
            return !IniDatei.Lesen(EinstellungsDatei(k)).TryGetValue("hardware_automatisch", out w) || w != "nein";
        }

        public static void HardwareAutomatischSetzen(Konfiguration k, bool an)
        {
            Dictionary<string, string> d = new Dictionary<string, string>();
            d["hardware_automatisch"] = an ? "ja" : "nein";
            IniDatei.Schreiben(EinstellungsDatei(k), d);
        }

        public static string Vorlagentext()
        {
            return "# Gedächtnis für Claude Code\n\n"
                + "Claude Code liest diese Datei bei jedem Start. Hier steht, was es immer wissen soll.\n\n"
                + "## Über mich\n\n"
                + "- Bitte immer auf Deutsch antworten.\n"
                + "- Ich arbeite mit Explorer, Editor und Doppelklick, nicht mit der Konsole. Anleitungen bitte ohne Konsolenbefehle.\n"
                + "- Immer vollständige Dateien liefern, keine Ausschnitte.\n\n"
                + "## Vorlieben\n\n"
                + "- Design: Oberflächen nach der Vorlage „Navy Präzision“ gestalten.\n\n"
                + "## Projekte und Notizen\n\n";
        }

        public static string Lesen(Konfiguration k)
        {
            string d = Datei(k);
            return File.Exists(d) ? File.ReadAllText(d, Encoding.UTF8).Replace("\r\n", "\n") : null;
        }

        public static void Schreiben(Konfiguration k, string text)
        {
            Directory.CreateDirectory(k.ClaudeDaten);
            File.WriteAllText(Datei(k), text.Replace("\r\n", "\n"), new UTF8Encoding(false));
        }

        // Hardware-Block im Text ersetzen oder anhängen
        public static string HardwareSetzen(string text, string block)
        {
            string neu = Anfang + "\n" + block.TrimEnd() + "\n" + Ende;
            int a = text.IndexOf("<!-- modell-starter:hardware", StringComparison.Ordinal);
            int e = text.IndexOf(Ende, StringComparison.Ordinal);
            if (a >= 0 && e > a) return text.Substring(0, a) + neu + text.Substring(e + Ende.Length);
            return text.TrimEnd() + "\n\n" + neu + "\n";
        }

        // Beim Start von Claude Code: Datei anlegen bzw. Hardware aktualisieren
        public static void VorStart(Konfiguration k, string modell, int kontext)
        {
            try
            {
                string text = Lesen(k);
                bool auto = HardwareAutomatisch(k);
                if (text == null) text = Vorlagentext();
                else if (!auto) return;
                if (auto) text = HardwareSetzen(text, HardwareText(k, modell, kontext));
                Schreiben(k, text);
            }
            catch { }
        }

        // ------------------------------------------------------------ Projekt-Gedächtnis
        // Je Projektordner eine GEDAECHTNIS.md, die Claude Code selbst pflegt (Entscheidungen, Stand, offene Punkte).
        // Der Starter legt sie an und bindet sie über einen markierten Block in die CLAUDE.md des Projekts ein
        // (@GEDAECHTNIS.md: Claude Code liest sie dann bei jedem Start mit). Aus: Block wird entfernt, die Datei bleibt.

        public const string ProjektDatei = "GEDAECHTNIS.md";
        // Vibe liest AGENTS.md statt CLAUDE.md und kennt kein @Datei: dort steht deshalb eine Leseanweisung
        public static void VorStartVibe(Konfiguration k)
        {
            try
            {
                string text = Lesen(k);
                if (text == null) return;
                string ziel = Path.Combine(k.VibeDaten, "AGENTS.md");
                // eine selbst angelegte AGENTS.md bleibt, wie sie ist
                if (File.Exists(ziel) && !File.ReadAllText(ziel, Encoding.UTF8).StartsWith(KopieAnfang)) return;
                Directory.CreateDirectory(k.VibeDaten);
                File.WriteAllText(ziel, KopieAnfang + " (Kopie von CLAUDE.md, bitte im Reiter „Gedächtnis“ ändern) -->\n" + text, new UTF8Encoding(false));
            }
            catch { }
        }
        const string KopieAnfang = "<!-- modell-starter:kopie";

        const string BlockAnfang = "<!-- modell-starter: projekt-gedaechtnis -->", BlockEnde = "<!-- /modell-starter: projekt-gedaechtnis -->";

        public static void ProjektVorbereiten(string ordner, bool an, bool vibe)
        {
            try
            {
                if (string.IsNullOrEmpty(ordner) || !Directory.Exists(ordner)) return;
                string claudeMd = Path.Combine(ordner, vibe ? "AGENTS.md" : "CLAUDE.md");
                string alt = File.Exists(claudeMd) ? File.ReadAllText(claudeMd, Encoding.UTF8) : null;
                string ohne = alt == null ? "" : BlockEntfernen(alt);
                if (!an)
                {
                    if (alt != null && ohne != alt) File.WriteAllText(claudeMd, ohne, new UTF8Encoding(false));
                    return;
                }
                string gedaechtnis = Path.Combine(ordner, ProjektDatei);
                if (!File.Exists(gedaechtnis))
                    File.WriteAllText(gedaechtnis,
                        "# Projekt-Gedächtnis: " + Path.GetFileName(ordner.TrimEnd('\\', '/')) + "\n\n"
                        + "Wird von der KI gepflegt. Du kannst hier auch selbst etwas ergänzen oder korrigieren.\n\n"
                        + "## Ziel und Stand\n\n## Entscheidungen\n\n## Offene Punkte\n", new UTF8Encoding(false));
                string block = BlockAnfang + "\n"
                    + "## Projekt-Gedächtnis\n"
                    + (vibe ? "Lies zu Beginn jeder Sitzung " + ProjektDatei + " und, falls vorhanden, CLAUDE.md in diesem Ordner.\n\n" : "@" + ProjektDatei + "\n\n")
                    + "Führe " + ProjektDatei + " in diesem Ordner laufend mit: Trage jede wichtige Entscheidung (mit kurzer Begründung), "
                    + "Vorgaben des Nutzers, den aktuellen Stand und offene Punkte knapp und mit Datum ein, sobald sie feststehen, "
                    + "nicht erst am Ende. Halte die Datei kurz: Veraltetes korrigieren oder streichen statt nur anhängen. "
                    + "Keine Passwörter oder Schlüssel eintragen.\n"
                    + BlockEnde + "\n";
                string neu = ohne.TrimEnd() + (ohne.Trim().Length > 0 ? "\n\n" : "") + block;
                if (neu != alt) File.WriteAllText(claudeMd, neu, new UTF8Encoding(false));
            }
            catch { }
        }

        static string BlockEntfernen(string text)
        {
            int a = text.IndexOf(BlockAnfang, StringComparison.Ordinal);
            if (a < 0) return text;
            int e = text.IndexOf(BlockEnde, a, StringComparison.Ordinal);
            if (e < 0) return text;
            e += BlockEnde.Length;
            while (e < text.Length && (text[e] == '\r' || text[e] == '\n')) e++;
            string r = text.Substring(0, a).TrimEnd() + (e < text.Length ? "\n\n" + text.Substring(e) : "\n");
            return r.Trim().Length == 0 ? "" : r;
        }

        // ------------------------------------------------------------ Hardware

        [StructLayout(LayoutKind.Sequential)]
        struct SPEICHER
        {
            public uint dwLength, dwMemoryLoad;
            public ulong ullTotalPhys, ullAvailPhys, ullTotalPageFile, ullAvailPageFile, ullTotalVirtual, ullAvailVirtual, ullAvailExtendedVirtual;
        }
        [DllImport("kernel32.dll")]
        static extern bool GlobalMemoryStatusEx(ref SPEICHER m);

        static double RamGb()
        {
            try
            {
                if (Plattform.IstLinux) { double g, f; if (Plattform.LinuxRam(out g, out f)) return g / 1073741824.0; return 0; }
                SPEICHER m = new SPEICHER();
                m.dwLength = (uint)Marshal.SizeOf(typeof(SPEICHER));
                if (GlobalMemoryStatusEx(ref m)) return m.ullTotalPhys / 1073741824.0;
            }
            catch { }
            return 0;
        }

        static string Prozessor()
        {
            try
            {
                if (Plattform.IstLinux)
                {
                    foreach (string z in File.ReadAllLines("/proc/cpuinfo"))
                        if (z.StartsWith("model name")) return z.Substring(z.IndexOf(':') + 1).Trim();
                }
                else
                {
                    using (Microsoft.Win32.RegistryKey r = Microsoft.Win32.Registry.LocalMachine.OpenSubKey(@"HARDWARE\DESCRIPTION\System\CentralProcessor\0"))
                        if (r != null) return ((r.GetValue("ProcessorNameString") as string) ?? "").Trim();
                }
            }
            catch { }
            return "unbekannt";
        }

        static string System()
        {
            try
            {
                if (Plattform.IstLinux)
                {
                    foreach (string z in File.ReadAllLines("/etc/os-release"))
                        if (z.StartsWith("PRETTY_NAME=")) return z.Substring(12).Trim('"');
                    return "Linux";
                }
                Version v = Environment.OSVersion.Version;
                string name = v.Major == 10 && v.Build >= 22000 ? "Windows 11" : v.Major == 10 ? "Windows 10" : "Windows " + v;
                return name + " (Build " + v.Build + ")" + (Environment.Is64BitOperatingSystem ? ", 64 Bit" : "");
            }
            catch { return Environment.OSVersion.ToString(); }
        }

        public static string HardwareText(Konfiguration k, string modell, int kontext)
        {
            StringBuilder sb = new StringBuilder("## Rechner\n\n");
            sb.Append("- Betriebssystem: " + System() + "\n");
            sb.Append("- Prozessor: " + Prozessor() + ", " + Environment.ProcessorCount + " Threads\n");
            double ram = RamGb();
            if (ram > 0) sb.Append("- Arbeitsspeicher: " + Math.Round(ram).ToString("0") + " GB\n");
            List<GrafikAdapter> g = new List<GrafikAdapter>();
            try { g = GrafikInfo.Adapter(); } catch { }
            if (g.Count == 0) sb.Append("- Grafikkarte: keine erkannt\n");
            foreach (GrafikAdapter a in g) sb.Append("- Grafikkarte: " + a + "\n");
            try
            {
                string cuda;
                string v = LlamaUpdate.VarianteImOrdner(k.LlamaOrdner, out cuda);
                if (v.Length > 0) sb.Append("- llama.cpp: " + LlamaUpdate.VarianteText(v) + (cuda.Length > 0 ? " " + cuda : "") + ", Ordner " + k.LlamaOrdner + "\n");
            }
            catch { }
            if (!string.IsNullOrEmpty(modell))
                sb.Append("- Du läufst lokal als Modell „" + modell + "“ über llama-server" + (kontext > 0 ? ", Kontext " + kontext + " Tokens" : "") + ". Antworten und Dateien knapp halten, der Kontext ist begrenzt.\n");
            sb.Append("- Stand: " + DateTime.Now.ToString("dd.MM.yyyy HH:mm") + "\n");
            return sb.ToString();
        }

        // ------------------------------------------------------------ Vorlagen (Skills)

        public static List<Vorlage> Vorlagen(Konfiguration k)
        {
            List<Vorlage> l = new List<Vorlage>();
            foreach (bool aktiv in new bool[] { true, false })
            {
                string basis = aktiv ? SkillsAn(k) : SkillsAus(k);
                if (!Directory.Exists(basis)) continue;
                foreach (string d in Directory.GetDirectories(basis))
                {
                    string f = Path.Combine(d, "SKILL.md");
                    if (!File.Exists(f)) continue;
                    Vorlage v = VorlageLesen(f);
                    v.Ordnername = Path.GetFileName(d);
                    v.Pfad = d;
                    v.Aktiv = aktiv;
                    l.Add(v);
                }
            }
            l.Sort(delegate(Vorlage a, Vorlage b) { return string.Compare(a.Name, b.Name, StringComparison.OrdinalIgnoreCase); });
            return l;
        }

        static Vorlage VorlageLesen(string datei)
        {
            Vorlage v = new Vorlage();
            string t = File.ReadAllText(datei, Encoding.UTF8).Replace("\r\n", "\n");
            Match m = Regex.Match(t, @"^---\n(.*?)\n---\n?", RegexOptions.Singleline);
            if (m.Success)
            {
                foreach (string z in m.Groups[1].Value.Split('\n'))
                {
                    int i = z.IndexOf(':');
                    if (i <= 0) continue;
                    string s = z.Substring(0, i).Trim().ToLowerInvariant(), w = z.Substring(i + 1).Trim().Trim('"');
                    if (s == "name") v.Name = w;
                    else if (s == "description") v.Beschreibung = w;
                }
                v.Inhalt = t.Substring(m.Length).TrimStart('\n');
            }
            else v.Inhalt = t;
            if (v.Name.Length == 0) v.Name = Path.GetFileName(Path.GetDirectoryName(datei));
            return v;
        }

        public static string Ordnername(string name)
        {
            string s = (name ?? "").Trim().ToLowerInvariant()
                .Replace("ä", "ae").Replace("ö", "oe").Replace("ü", "ue").Replace("ß", "ss");
            s = Regex.Replace(s, @"[^a-z0-9]+", "-").Trim('-');
            if (s.Length > 60) s = s.Substring(0, 60).Trim('-');
            return s.Length == 0 ? "vorlage" : s;
        }

        // Speichert eine Vorlage; alterOrdner = bisheriger Ordner (oder null bei neu)
        public static void VorlageSpeichern(Konfiguration k, Vorlage v, string alterOrdner)
        {
            string name = Ordnername(v.Name);
            string basis = v.Aktiv ? SkillsAn(k) : SkillsAus(k);
            string ziel = Path.Combine(basis, name);
            if (alterOrdner != null && !string.Equals(Path.GetFullPath(alterOrdner), Path.GetFullPath(ziel), StringComparison.OrdinalIgnoreCase))
            {
                if (Directory.Exists(ziel)) throw new Exception("Es gibt schon eine Vorlage mit dem Namen „" + name + "“.");
                Directory.CreateDirectory(basis);
                Directory.Move(alterOrdner, ziel);
            }
            else if (alterOrdner == null && Directory.Exists(ziel)) throw new Exception("Es gibt schon eine Vorlage mit dem Namen „" + name + "“.");
            Directory.CreateDirectory(ziel);
            string beschreibung = Regex.Replace(v.Beschreibung ?? "", @"\s+", " ").Trim().Replace("\"", "'");
            string text = "---\nname: " + name + "\ndescription: \"" + beschreibung + "\"\n---\n\n" + (v.Inhalt ?? "").Replace("\r\n", "\n").Trim() + "\n";
            File.WriteAllText(Path.Combine(ziel, "SKILL.md"), text, new UTF8Encoding(false));
            v.Ordnername = name;
            v.Pfad = ziel;
        }

        public static void AktivSetzen(Konfiguration k, Vorlage v, bool aktiv)
        {
            if (v.Aktiv == aktiv) return;
            string basis = aktiv ? SkillsAn(k) : SkillsAus(k);
            Directory.CreateDirectory(basis);
            string ziel = Path.Combine(basis, v.Ordnername);
            if (Directory.Exists(ziel)) Directory.Delete(ziel, true);
            Directory.Move(v.Pfad, ziel);
            v.Pfad = ziel;
            v.Aktiv = aktiv;
        }

        public static void Loeschen(Konfiguration k, Vorlage v)
        {
            if (Directory.Exists(v.Pfad)) Directory.Delete(v.Pfad, true);
            // mitgelieferte Vorlage nicht beim nächsten Start wiederbringen
            File.AppendAllText(Path.Combine(k.ClaudeDaten, "skills-geloescht.txt"), v.Ordnername + "\n", new UTF8Encoding(false));
        }

        // Mitgelieferte Vorlagen aus <Starter>\skills übernehmen (einmalig, gelöschte nicht wieder)
        public static void MitgelieferteUebernehmen(Konfiguration k)
        {
            try
            {
                string quelle = Path.Combine(k.ProgrammOrdner, "skills");
                if (!Directory.Exists(quelle)) return;
                string geloeschtDatei = Path.Combine(k.ClaudeDaten, "skills-geloescht.txt");
                List<string> geloescht = new List<string>();
                if (File.Exists(geloeschtDatei)) foreach (string z in File.ReadAllLines(geloeschtDatei)) geloescht.Add(z.Trim());
                foreach (string d in Directory.GetDirectories(quelle))
                {
                    string n = Path.GetFileName(d);
                    if (!File.Exists(Path.Combine(d, "SKILL.md")) || geloescht.Contains(n)) continue;
                    if (Directory.Exists(Path.Combine(SkillsAn(k), n)) || Directory.Exists(Path.Combine(SkillsAus(k), n))) continue;
                    Kopieren(d, Path.Combine(SkillsAn(k), n));
                }
            }
            catch { }
        }

        static void Kopieren(string von, string nach)
        {
            Directory.CreateDirectory(nach);
            foreach (string f in Directory.GetFiles(von)) File.Copy(f, Path.Combine(nach, Path.GetFileName(f)), true);
            foreach (string d in Directory.GetDirectories(von)) Kopieren(d, Path.Combine(nach, Path.GetFileName(d)));
        }
    }

    // ==================================================================== Reiter "Gedächtnis"

    partial class GedaechtnisSeite : Panel
    {
        readonly Konfiguration konfig;
        TableLayoutPanel spalte, vorlagenListe, editor;
        TextBox gedaechtnis, eName, eBeschreibung, eInhalt;
        Schalter hardwareAuto;
        Label gStatus, eTitel;
        Timer speicherTakt;
        Vorlage bearbeitet;      // null = neue Vorlage
        bool laedt;

        public Func<string> LaufendesModell;
        public Func<int> Kontext;

        static int S(int p) { return Design.S(p); }

        public GedaechtnisSeite(Konfiguration k)
        {
            konfig = k;
            AutoScroll = true;
            BackColor = Design.Hintergrund;
            spalte = new TableLayoutPanel();
            spalte.Dock = DockStyle.Top;
            spalte.AutoSize = true;
            spalte.ColumnCount = 1;
            spalte.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            Controls.Add(spalte);

            // ---------------- Gedächtnis
            Karte g = NeueKarte("Gedächtnis",
                "Claude Code liest diesen Text bei jedem Start (CLAUDE.md). Schreib hinein, was es immer wissen soll: Sprache, Vorlieben, Arbeitsweise, laufende Projekte. Wird beim Tippen gespeichert.");
            FlowLayoutPanel r = Reihe();
            hardwareAuto = new Schalter("Hardware bei jedem Start eintragen");
            hardwareAuto.Checked = Gedaechtnis.HardwareAutomatisch(k);
            hardwareAuto.CheckedChanged += delegate { if (!laedt) { try { Gedaechtnis.HardwareAutomatischSetzen(konfig, hardwareAuto.Checked); } catch { } } };
            Knopf hw = new Knopf("Hardware jetzt eintragen", KnopfArt.Sekundaer);
            hw.Margin = new Padding(S(8), 0, S(8), 0);
            hw.Click += delegate { HardwareEintragen(); };
            Knopf editorKnopf = new Knopf("Im Editor öffnen", KnopfArt.Sekundaer);
            editorKnopf.Click += delegate { Speichern(); try { Plattform.TextOeffnen(Gedaechtnis.Datei(konfig)); } catch { } };
            r.Controls.Add(hardwareAuto);
            r.Controls.Add(hw);
            r.Controls.Add(editorKnopf);
            g.Inhalt.Controls.Add(r);

            gedaechtnis = Mehrzeilig(S(340));
            gedaechtnis.TextChanged += delegate { if (!laedt) { gStatus.Text = "Ungespeichert …"; speicherTakt.Stop(); speicherTakt.Start(); } };
            g.Inhalt.Controls.Add(gedaechtnis);
            gStatus = Design.Text("", 13, Design.Gedaempft, false);
            gStatus.Margin = new Padding(0, S(6), 0, 0);
            g.Inhalt.Controls.Add(gStatus);
            speicherTakt = new Timer();
            speicherTakt.Interval = 800;
            speicherTakt.Tick += delegate { speicherTakt.Stop(); Speichern(); };

            // ---------------- Vorlagen
            Karte v = NeueKarte("Vorlagen",
                "Anleitungen, die Claude Code selbst lädt, wenn eine Aufgabe zur Beschreibung passt, z. B. die Designvorlage „Navy Präzision“. Nur eingeschaltete Vorlagen sind aktiv. Gilt ab dem nächsten Start von Claude Code.");
            vorlagenListe = new TableLayoutPanel();
            vorlagenListe.ColumnCount = 1;
            vorlagenListe.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            vorlagenListe.AutoSize = true;
            vorlagenListe.Dock = DockStyle.Top;
            vorlagenListe.BackColor = Design.Flaeche;
            v.Inhalt.Controls.Add(vorlagenListe);
            FlowLayoutPanel vr = Reihe();
            vr.Margin = new Padding(0, S(10), 0, 0);
            Knopf neu = new Knopf("Neue Vorlage", KnopfArt.Primaer);
            neu.Margin = new Padding(0, 0, S(8), 0);
            neu.Click += delegate { Bearbeiten(null); };
            Knopf ordner = new Knopf("Ordner öffnen", KnopfArt.Sekundaer);
            ordner.Click += delegate { try { Directory.CreateDirectory(Gedaechtnis.SkillsAn(konfig)); Plattform.OrdnerOeffnen(Gedaechtnis.SkillsAn(konfig)); } catch { } };
            vr.Controls.Add(neu);
            vr.Controls.Add(ordner);
            v.Inhalt.Controls.Add(vr);

            // Editor (erscheint beim Bearbeiten)
            editor = new TableLayoutPanel();
            editor.ColumnCount = 1;
            editor.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            editor.AutoSize = true;
            editor.Dock = DockStyle.Top;
            editor.BackColor = Design.Flaeche;
            editor.Margin = new Padding(0, S(16), 0, 0);
            editor.Visible = false;
            eTitel = Design.Text("Vorlage bearbeiten", 17, Design.Tinte, true);
            editor.Controls.Add(eTitel);
            editor.Controls.Add(Beschriftung("Name (kurz, z. B. mein-design)"));
            eName = Einzeilig();
            editor.Controls.Add(eName);
            editor.Controls.Add(Beschriftung("Wann verwenden? Ein Satz, danach entscheidet Claude Code, ob es die Vorlage lädt."));
            eBeschreibung = Einzeilig();
            editor.Controls.Add(eBeschreibung);
            editor.Controls.Add(Beschriftung("Inhalt: die eigentliche Anleitung (Markdown)"));
            eInhalt = Mehrzeilig(S(300));
            editor.Controls.Add(eInhalt);
            FlowLayoutPanel er = Reihe();
            er.Margin = new Padding(0, S(10), 0, 0);
            Knopf eSpeichern = new Knopf("Vorlage speichern", KnopfArt.Primaer);
            eSpeichern.Margin = new Padding(0, 0, S(8), 0);
            eSpeichern.Click += delegate { VorlageSpeichern(); };
            Knopf eAbbrechen = new Knopf("Abbrechen", KnopfArt.Sekundaer);
            eAbbrechen.Click += delegate { editor.Visible = false; Neuordnen(); };
            er.Controls.Add(eSpeichern);
            er.Controls.Add(eAbbrechen);
            editor.Controls.Add(er);
            v.Inhalt.Controls.Add(editor);

            NachschlagewerkBauen();

            Gedaechtnis.MitgelieferteUebernehmen(konfig);
            Laden();
            VisibleChanged += delegate { if (Visible) { Laden(); NachschlagewerkAnzeigen(); } else Speichern(); };
        }

        // ---------------------------------------------------------------- Bausteine

        Karte NeueKarte(string titel, string untertitel)
        {
            Karte k = new Karte();
            k.Anchor = AnchorStyles.Left | AnchorStyles.Right | AnchorStyles.Top;
            k.AutoSize = true;
            k.Titel(titel, untertitel);
            spalte.Controls.Add(k);
            return k;
        }

        FlowLayoutPanel Reihe()
        {
            FlowLayoutPanel r = new FlowLayoutPanel();
            r.AutoSize = true;
            r.WrapContents = true;
            r.BackColor = Design.Flaeche;
            r.Margin = new Padding(0, 0, 0, S(10));
            return r;
        }

        TextBox Mehrzeilig(int hoehe)
        {
            TextBox t = new TextBox();
            t.Multiline = true;
            t.AcceptsReturn = true;
            t.AcceptsTab = true;
            t.ScrollBars = ScrollBars.Vertical;
            t.WordWrap = true;
            t.Font = Design.Festbreite(14);
            t.Height = hoehe;
            t.Dock = DockStyle.Top;
            t.BorderStyle = BorderStyle.FixedSingle;
            t.Margin = new Padding(0, S(4), 0, 0);
            return t;
        }

        TextBox Einzeilig()
        {
            TextBox t = new TextBox();
            t.Font = Design.Schrift(14);
            t.Dock = DockStyle.Top;
            t.Margin = new Padding(0, S(4), 0, S(6));
            return t;
        }

        Label Beschriftung(string text)
        {
            Label l = Design.Text(text, 13, Design.Gedaempft, false);
            l.Margin = new Padding(0, S(8), 0, 0);
            return l;
        }

        // ---------------------------------------------------------------- Gedächtnis

        void Laden()
        {
            if (speicherTakt.Enabled) return;   // ungespeicherte Eingabe nicht überschreiben
            string text = null;
            try { text = Gedaechtnis.Lesen(konfig); } catch { }
            laedt = true;
            hardwareAuto.Checked = Gedaechtnis.HardwareAutomatisch(konfig);
            if (text == null)
            {
                text = Gedaechtnis.Vorlagentext();
                if (hardwareAuto.Checked) text = Gedaechtnis.HardwareSetzen(text, Gedaechtnis.HardwareText(konfig, Modell(), KontextWert()));
                gedaechtnis.Text = text.Replace("\n", "\r\n");
                laedt = false;
                Speichern();
            }
            else
            {
                gedaechtnis.Text = text.Replace("\n", "\r\n");
                gStatus.Text = "Gespeichert in " + Gedaechtnis.Datei(konfig);
            }
            laedt = false;
            VorlagenZeigen();
        }

        string Modell() { try { return LaufendesModell != null ? LaufendesModell() : ""; } catch { return ""; } }
        int KontextWert() { try { return Kontext != null ? Kontext() : 0; } catch { return 0; } }

        void Speichern()
        {
            speicherTakt.Stop();
            if (laedt) return;
            try
            {
                Gedaechtnis.Schreiben(konfig, gedaechtnis.Text);
                gStatus.ForeColor = Design.Gedaempft;
                gStatus.Text = "Gespeichert in " + Gedaechtnis.Datei(konfig);
            }
            catch (Exception ex) { gStatus.ForeColor = Design.Schlecht; gStatus.Text = "Nicht gespeichert: " + ex.Message; }
        }

        void HardwareEintragen()
        {
            string text = gedaechtnis.Text.Replace("\r\n", "\n");
            text = Gedaechtnis.HardwareSetzen(text, Gedaechtnis.HardwareText(konfig, Modell(), KontextWert()));
            gedaechtnis.Text = text.Replace("\n", "\r\n");
            Speichern();
        }

        // ---------------------------------------------------------------- Vorlagen

        void VorlagenZeigen()
        {
            vorlagenListe.SuspendLayout();
            vorlagenListe.Controls.Clear();
            List<Vorlage> l = new List<Vorlage>();
            try { l = Gedaechtnis.Vorlagen(konfig); } catch { }
            if (l.Count == 0)
            {
                Label leer = Design.Text("Noch keine Vorlagen. „Neue Vorlage“ legt eine an.", 14, Design.Gedaempft, false);
                vorlagenListe.Controls.Add(leer);
            }
            foreach (Vorlage v in l)
            {
                Vorlage diese = v;
                TableLayoutPanel z = new TableLayoutPanel();
                z.ColumnCount = 3;
                z.RowCount = 2;
                z.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
                z.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
                z.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
                z.AutoSize = true;
                z.Dock = DockStyle.Top;
                z.BackColor = Design.Flaeche;
                z.Margin = new Padding(0, S(4), 0, S(8));
                Schalter s = new Schalter(v.Name);
                s.Checked = v.Aktiv;
                s.Font = Design.SchriftHalbfett(14);
                s.CheckedChanged += delegate
                {
                    try { Gedaechtnis.AktivSetzen(konfig, diese, s.Checked); }
                    catch (Exception ex) { Hinweisfenster.Show(FindForm(), "Ging nicht: " + ex.Message, "Vorlagen", MessageBoxButtons.OK, MessageBoxIcon.Warning); }
                };
                z.Controls.Add(s, 0, 0);
                Label b = Design.Text(v.Beschreibung.Length > 0 ? v.Beschreibung : "(ohne Beschreibung)", 13, Design.Gedaempft, false);
                b.MaximumSize = new Size(S(680), 0);
                b.Margin = new Padding(S(50), 0, S(12), 0);
                z.Controls.Add(b, 0, 1);
                Knopf bearbeiten = new Knopf("Bearbeiten", KnopfArt.Sekundaer);
                bearbeiten.Margin = new Padding(0, 0, S(8), 0);
                bearbeiten.Click += delegate { Bearbeiten(diese); };
                z.Controls.Add(bearbeiten, 1, 0);
                z.SetRowSpan(bearbeiten, 2);
                Knopf loeschen = new Knopf("Löschen", KnopfArt.Sekundaer);
                loeschen.Click += delegate
                {
                    if (Hinweisfenster.Show(FindForm(), "Vorlage „" + diese.Name + "“ löschen?", "Vorlagen", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;
                    try { Gedaechtnis.Loeschen(konfig, diese); } catch { }
                    if (editor.Visible && bearbeitet == diese) editor.Visible = false;
                    VorlagenZeigen();
                };
                z.Controls.Add(loeschen, 2, 0);
                z.SetRowSpan(loeschen, 2);
                vorlagenListe.Controls.Add(z);
            }
            vorlagenListe.ResumeLayout();
            Neuordnen();
        }

        void Bearbeiten(Vorlage v)
        {
            bearbeitet = v;
            eTitel.Text = v == null ? "Neue Vorlage" : "Vorlage „" + v.Name + "“ bearbeiten";
            eName.Text = v == null ? "" : v.Name;
            eBeschreibung.Text = v == null ? "" : v.Beschreibung;
            eInhalt.Text = (v == null ? "# Titel der Vorlage\n\nHier steht, wie Claude Code vorgehen soll.\n" : v.Inhalt).Replace("\r\n", "\n").Replace("\n", "\r\n");
            editor.Visible = true;
            Neuordnen();
            eName.Focus();
            try { ScrollControlIntoView(editor); } catch { }
        }

        void VorlageSpeichern()
        {
            if (eName.Text.Trim().Length == 0) { Hinweisfenster.Show(FindForm(), "Bitte einen Namen eingeben.", "Vorlagen", MessageBoxButtons.OK, MessageBoxIcon.Information); return; }
            if (eBeschreibung.Text.Trim().Length == 0) { Hinweisfenster.Show(FindForm(), "Bitte in einem Satz beschreiben, wann die Vorlage verwendet werden soll. Danach entscheidet Claude Code.", "Vorlagen", MessageBoxButtons.OK, MessageBoxIcon.Information); return; }
            Vorlage v = bearbeitet ?? new Vorlage();
            string alt = bearbeitet != null ? bearbeitet.Pfad : null;
            if (bearbeitet == null) v.Aktiv = true;
            v.Name = eName.Text.Trim();
            v.Beschreibung = eBeschreibung.Text.Trim();
            v.Inhalt = eInhalt.Text;
            try { Gedaechtnis.VorlageSpeichern(konfig, v, alt); }
            catch (Exception ex) { Hinweisfenster.Show(FindForm(), ex.Message, "Vorlagen", MessageBoxButtons.OK, MessageBoxIcon.Warning); return; }
            editor.Visible = false;
            VorlagenZeigen();
        }

        // Karten an geänderten Inhalt anpassen
        void Neuordnen()
        {
            foreach (Control c in spalte.Controls)
            {
                Karte k = c as Karte;
                if (k == null || k.Width <= 0) continue;
                k.Inhalt.PerformLayout();
                k.Height = k.GetPreferredSize(new Size(k.Width, 0)).Height;
            }
            spalte.PerformLayout();
            PerformLayout();
        }
    }
}

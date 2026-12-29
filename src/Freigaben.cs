// Freigaben.cs
// Reiter "Werkzeuge": was Claude Code darf. Je Werkzeug und je Programm eine Stufe:
//   aus      = gesperrt (--disallowedTools), das Modell sieht es nicht
//   fragt    = Claude Code fragt jedes Mal nach (Standard von Claude Code)
//   erlaubt  = ohne Nachfrage (--allowedTools)
// Programme sind Befehle, die Claude Code über das Werkzeug Bash startet, z. B. "Bash(git *)".
// Mistral Vibe bekommt dieselben Stufen über seine Konfigurationsdatei (VibeStarter.cs).
// Gespeichert in freigaben.ini neben dem Starter. Nie --dangerously-skip-permissions.

using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using System.Windows.Forms;

namespace ModellStarter
{
    class FreigabePunkt
    {
        public string Schluessel, Name, Erklaerung, Standard;
        public string[] Regeln;          // Werkzeugnamen bzw. Bash-Regeln
        public FreigabePunkt(string schluessel, string name, string erklaerung, string standard, params string[] regeln)
        {
            Schluessel = schluessel; Name = name; Erklaerung = erklaerung; Standard = standard; Regeln = regeln;
        }
    }

    class Freigaben
    {
        public static readonly FreigabePunkt[] Werkzeuge =
        {
            new FreigabePunkt("lesen", "Dateien lesen und suchen", "Read, Glob, Grep: Dateien im Projektordner öffnen und durchsuchen.", "erlaubt", "Read", "Glob", "Grep"),
            new FreigabePunkt("aendern", "Dateien anlegen und ändern", "Edit, Write, NotebookEdit: schreibt Code und Texte in den Projektordner.", "fragt", "Edit", "Write", "NotebookEdit"),
            new FreigabePunkt("bash", "Befehle ausführen", "Bash: startet Programme in der Konsole. Welche, steht unten bei „Programme“.", "fragt", "Bash"),
            new FreigabePunkt("webfetch", "Webseiten abrufen", "WebFetch: lädt eine Webseite, deren Adresse bekannt ist.", "fragt", "WebFetch"),
            new FreigabePunkt("websearch", "Websuche von Anthropic", "WebSearch: braucht die Server von Anthropic und geht mit einem lokalen Modell nicht. Für das Internet die Karte „Websuche im Internet“ unten nutzen.", "aus", "WebSearch"),
        };

        public static readonly FreigabePunkt[] Programme =
        {
            new FreigabePunkt("p_git", "Git", "Versionsverwaltung: git status, git commit …", "fragt", "Bash(git *)"),
            new FreigabePunkt("p_python", "Python", "Python-Programme starten (python, python3, py).", "fragt", "Bash(python *)", "Bash(python3 *)", "Bash(py *)"),
            new FreigabePunkt("p_pip", "pip", "Python-Pakete installieren (lädt aus dem Internet).", "fragt", "Bash(pip *)", "Bash(pip3 *)"),
            new FreigabePunkt("p_node", "Node.js und npm", "JavaScript starten und Pakete installieren (node, npm, npx).", "fragt", "Bash(node *)", "Bash(npm *)", "Bash(npx *)"),
            new FreigabePunkt("p_curl", "curl", "Dateien aus dem Internet laden.", "fragt", "Bash(curl *)"),
            new FreigabePunkt("p_loeschen", "Löschen", "Dateien und Ordner löschen (rm, del, rmdir).", "fragt", "Bash(rm *)", "Bash(del *)", "Bash(rmdir *)"),
        };

        public static readonly string[] Modi = { "default", "acceptEdits", "plan" };

        readonly string pfad;
        public readonly Dictionary<string, string> Stufen = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        public string Modus = "default";
        public string ExtraErlaubt = "", ExtraGesperrt = "";   // Programmnamen, durch Komma getrennt
        public readonly Dictionary<string, string> Gefunden = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);   // g_… -> Pfad
        public bool Gesucht;   // Programmsuche lief schon einmal
        public string WebAnbieter = "duckduckgo", WebSchluessel = "", WebAdresse = "";
        public bool WebAusweichen = true;   // klappt der Anbieter nicht: die übrigen fragen, zuletzt Tavily ohne Konto
        Konfiguration konfig;

        public Freigaben(string pfad) { this.pfad = pfad; }

        public static Freigaben Laden(Konfiguration k)
        {
            Freigaben f = new Freigaben(Path.Combine(k.ProgrammOrdner, "freigaben.ini"));
            Dictionary<string, string> w = IniDatei.Lesen(f.pfad);
            foreach (FreigabePunkt p in Alle())
            {
                string s;
                f.Stufen[p.Schluessel] = w.TryGetValue(p.Schluessel, out s) && (s == "aus" || s == "fragt" || s == "erlaubt") ? s : p.Standard;
            }
            string m;
            if (w.TryGetValue("modus", out m) && Array.IndexOf(Modi, m) >= 0) f.Modus = m;
            if (w.TryGetValue("extra_erlaubt", out m)) f.ExtraErlaubt = m;
            if (w.TryGetValue("extra_gesperrt", out m)) f.ExtraGesperrt = m;
            f.Gesucht = w.ContainsKey("gesucht");
            f.konfig = k;
            string st0;
            f.Stufen["internet"] = w.TryGetValue("internet", out st0) && (st0 == "aus" || st0 == "fragt" || st0 == "erlaubt") ? st0 : "fragt";
            if (w.TryGetValue("websuche_anbieter", out m) && (m == "duckduckgo" || m == "brave" || m == "searxng" || m == "tavily")) f.WebAnbieter = m;
            f.WebAusweichen = !(w.TryGetValue("websuche_ausweichen", out m) && m == "nein");
            if (w.TryGetValue("websuche_schluessel", out m)) f.WebSchluessel = m;
            if (w.TryGetValue("websuche_adresse", out m)) f.WebAdresse = m;
            f.Stufen["bibliothek"] = w.TryGetValue("bibliothek", out st0) && (st0 == "aus" || st0 == "fragt" || st0 == "erlaubt") ? st0 : "erlaubt";
            if (w.TryGetValue("bibliothek_ordner", out m)) f.BibliothekOrdner = m;
            if (w.TryGetValue("bibliothek_ausschliessen", out m))
                foreach (string a in m.Split('|')) if (a.Trim().Length > 0) f.BibliothekAusschliessen.Add(a.Trim());
            f.BibliothekOcr = !(w.TryGetValue("bibliothek_texterkennung", out m) && m == "aus");
            f.BibliothekBeobachten = !(w.TryGetValue("bibliothek_beobachten", out m) && m == "aus");
            foreach (GesuchtesProgramm g in ProgrammSuche.Katalog)
            {
                string pf, st;
                if (w.TryGetValue(g.Schluessel + "_pfad", out pf) && pf.Length > 0) f.Gefunden[g.Schluessel] = pf;
                f.Stufen[g.Schluessel] = w.TryGetValue(g.Schluessel, out st) && (st == "aus" || st == "fragt" || st == "erlaubt") ? st : "fragt";
            }
            // Poppler kommt meist erst später über „PDF-Werkzeug installieren“ dazu: ohne neue Suche mitnehmen
            string pop;
            if (f.Gefunden.TryGetValue("g_poppler", out pop) && !File.Exists(pop)) f.Gefunden.Remove("g_poppler");
            if (!f.Gefunden.ContainsKey("g_poppler"))
            {
                try { pop = Bibliothek.PdftotextFinden(k.ProgrammOrdner); if (pop != null) f.Gefunden["g_poppler"] = Path.GetFullPath(pop); } catch { }
            }
            return f;
        }

        public void Speichern()
        {
            if (!File.Exists(pfad))
                File.WriteAllText(pfad, "# Freigaben für Claude Code (Reiter „Werkzeuge“ im Modell-Starter).\r\n"
                    + "# Stufen: aus, fragt, erlaubt. modus: default, acceptEdits, plan.\r\n", new UTF8Encoding(false));
            Dictionary<string, string> w = new Dictionary<string, string>(Stufen, StringComparer.OrdinalIgnoreCase);
            w["modus"] = Modus;
            w["extra_erlaubt"] = ExtraErlaubt;
            w["extra_gesperrt"] = ExtraGesperrt;
            if (Gesucht) w["gesucht"] = "ja";
            w["websuche_anbieter"] = WebAnbieter;
            w["websuche_schluessel"] = WebSchluessel;
            w["websuche_adresse"] = WebAdresse;
            w["websuche_ausweichen"] = WebAusweichen ? "ja" : "nein";
            w["bibliothek_ordner"] = BibliothekOrdner;
            w["bibliothek_ausschliessen"] = string.Join("|", BibliothekAusschliessen.ToArray());
            w["bibliothek_texterkennung"] = BibliothekOcr ? "automatisch" : "aus";
            w["bibliothek_beobachten"] = BibliothekBeobachten ? "automatisch" : "aus";
            foreach (GesuchtesProgramm g in ProgrammSuche.Katalog)
            {
                string pf;
                w[g.Schluessel + "_pfad"] = Gefunden.TryGetValue(g.Schluessel, out pf) ? pf : "";
                if (!Gefunden.ContainsKey(g.Schluessel)) w.Remove(g.Schluessel);
            }
            IniDatei.Schreiben(pfad, w);
        }

        public static IEnumerable<FreigabePunkt> Alle()
        {
            foreach (FreigabePunkt p in Werkzeuge) yield return p;
            foreach (FreigabePunkt p in Programme) yield return p;
        }

        public string Stufe(string schluessel)
        {
            string s;
            return Stufen.TryGetValue(schluessel, out s) ? s : "fragt";
        }

        // Nur einfache Programmnamen zulassen (keine Anführungszeichen, & | usw.)
        public static List<string> Namen(string text)
        {
            List<string> r = new List<string>();
            foreach (string t in (text ?? "").Split(new char[] { ',', ';', ' ' }, StringSplitOptions.RemoveEmptyEntries))
                if (Regex.IsMatch(t, @"^[A-Za-z0-9._\-]{1,40}$") && !r.Contains(t)) r.Add(t);
            return r;
        }

        public void Listen(out List<string> erlaubt, out List<string> gesperrt)
        {
            erlaubt = new List<string>();
            gesperrt = new List<string>();
            foreach (FreigabePunkt p in Werkzeuge)
            {
                string s = Stufe(p.Schluessel);
                if (s == "erlaubt") erlaubt.AddRange(p.Regeln);
                else if (s == "aus") gesperrt.AddRange(p.Regeln);
            }
            if (Stufe("internet") == "erlaubt" && WebsucheVorhanden) erlaubt.Add("mcp__websuche");
            if (Stufe("bibliothek") == "erlaubt" && BibliothekBereit) erlaubt.Add("mcp__nachschlagewerk");
            if (Stufe("bash") == "aus") return;   // Programme spielen dann keine Rolle
            foreach (FreigabePunkt p in Programme)
            {
                string s = Stufe(p.Schluessel);
                if (s == "erlaubt") erlaubt.AddRange(p.Regeln);
                else if (s == "aus") gesperrt.AddRange(p.Regeln);
            }
            foreach (GesuchtesProgramm g in ProgrammSuche.Katalog)
            {
                if (g.Fest != null || !Gefunden.ContainsKey(g.Schluessel)) continue;
                string s = Stufe(g.Schluessel);
                if (s == "erlaubt") erlaubt.AddRange(g.Regeln);
                else if (s == "aus") gesperrt.AddRange(g.Regeln);
            }
            foreach (string n in Namen(ExtraErlaubt)) erlaubt.Add("Bash(" + n + " *)");
            foreach (string n in Namen(ExtraGesperrt)) gesperrt.Add("Bash(" + n + " *)");
        }

        // Startparameter für Claude Code (Werte in doppelten Anführungszeichen)
        public string Parameter()
        {
            List<string> erlaubt, gesperrt;
            Listen(out erlaubt, out gesperrt);
            StringBuilder sb = new StringBuilder("--permission-mode " + Modus);
            if (erlaubt.Count > 0) sb.Append(" --allowedTools \"" + string.Join(",", erlaubt.ToArray()) + "\"");
            if (gesperrt.Count > 0) sb.Append(" --disallowedTools \"" + string.Join(",", gesperrt.ToArray()) + "\"");
            return sb.ToString();
        }

        // Dasselbe für die Linux-Shell (einfache Anführungszeichen)
        public string ParameterLinux()
        {
            List<string> erlaubt, gesperrt;
            Listen(out erlaubt, out gesperrt);
            StringBuilder sb = new StringBuilder("--permission-mode " + Modus);
            if (erlaubt.Count > 0) sb.Append(" --allowedTools " + Plattform.Zitat(string.Join(",", erlaubt.ToArray())));
            if (gesperrt.Count > 0) sb.Append(" --disallowedTools " + Plattform.Zitat(string.Join(",", gesperrt.ToArray())));
            return sb.ToString();
        }

        // ------------------------------------------------------------ Websuche im Internet (MCP-Server websuche.exe)

        public string WebsucheExe { get { return konfig == null ? "" : Path.Combine(konfig.ProgrammOrdner, "websuche.exe"); } }
        public bool WebsucheVorhanden { get { return konfig != null && File.Exists(WebsucheExe); } }
        public string McpDatei { get { return konfig == null ? "" : Path.Combine(konfig.ClaudeDaten, "modell-starter-mcp.json"); } }

        // Schreibt die MCP-Konfiguration für Claude Code; null = Websuche aus oder nicht gebaut
        // Nachschlagewerk (nachschlagewerk.exe, Index neben dem Starter)
        public string BibliothekOrdner = "";
        public List<string> BibliothekAusschliessen = new List<string>();   // ausgeschlossene Unterordner (voller Pfad)
        public bool BibliothekOcr = true;                                     // gescannte PDFs automatisch per Texterkennung lesen
        public bool BibliothekBeobachten = true;                              // neue/geänderte Dateien im Ordner selbst erkennen und nachtragen
        public string BibliothekExe { get { return konfig == null ? "" : Path.Combine(konfig.ProgrammOrdner, "nachschlagewerk.exe"); } }
        public string BibliothekIndex { get { return konfig == null ? "" : Path.Combine(konfig.ProgrammOrdner, "nachschlagewerk"); } }
        public bool BibliothekBereit { get { return konfig != null && File.Exists(BibliothekExe) && Bibliothek.Vorhanden(BibliothekIndex); } }
        bool WebAktiv { get { return Stufe("internet") != "aus" && WebsucheVorhanden; } }
        bool BibAktiv { get { return Stufe("bibliothek") != "aus" && BibliothekBereit; } }

        static Dictionary<string, object> Server(string exe, Dictionary<string, object> umg)
        {
            Dictionary<string, object> server = new Dictionary<string, object>();
            server["type"] = "stdio";
            if (Plattform.IstLinux) { server["command"] = "mono"; server["args"] = new object[] { exe }; }
            else { server["command"] = exe; server["args"] = new object[0]; }
            server["env"] = umg;
            return server;
        }

        // Werkzeuge der eigenen MCP-Server (WebsucheServer.cs, BibliothekServer.cs)
        public static string[] McpWerkzeuge(string server)
        {
            return server == "websuche" ? new string[] { "web_search", "read_webpage" }
                : new string[] { "library_search", "library_read", "library_list", "pdf_to_markdown", "pdf_to_html" };
        }

        // Aktive MCP-Server: Name -> command, args, env
        public Dictionary<string, Dictionary<string, object>> McpServer()
        {
            Dictionary<string, Dictionary<string, object>> liste = new Dictionary<string, Dictionary<string, object>>();
            if (WebAktiv)
            {
                Dictionary<string, object> umg = new Dictionary<string, object>();
                umg["WEBSUCHE_ANBIETER"] = WebAnbieter;
                umg["WEBSUCHE_AUSWEICHEN"] = WebAusweichen ? "ja" : "nein";
                if (WebAnbieter == "brave" || (WebAusweichen && WebSchluessel.Length > 0)) umg["WEBSUCHE_SCHLUESSEL"] = WebSchluessel;
                if (WebAnbieter == "searxng" || (WebAusweichen && WebAdresse.Length > 0))
                {
                    umg["WEBSUCHE_ADRESSE"] = WebAdresse;
                    umg["WEBSUCHE_SEARXNG_START"] = Searxng.StartSkript(konfig.ProgrammOrdner, WebAdresse);
                }
                liste["websuche"] = Server(WebsucheExe, umg);
            }
            if (BibAktiv)
            {
                Dictionary<string, object> umg = new Dictionary<string, object>();
                umg["NSW_INDEX"] = BibliothekIndex;
                umg["NSW_ORDNER"] = BibliothekOrdner;
                umg["NSW_PDFTOTEXT"] = Bibliothek.PdftotextFinden(konfig.ProgrammOrdner) ?? "";
                liste["nachschlagewerk"] = Server(BibliothekExe, umg);
            }
            return liste;
        }

        // Schreibt die MCP-Konfiguration für Claude Code; null = nichts aktiv
        public string McpSchreiben()
        {
            Dictionary<string, Dictionary<string, object>> liste = McpServer();
            if (liste.Count == 0) return null;
            Dictionary<string, object> alle = new Dictionary<string, object>();
            alle["mcpServers"] = liste;
            Directory.CreateDirectory(Path.GetDirectoryName(McpDatei));
            File.WriteAllText(McpDatei, new System.Web.Script.Serialization.JavaScriptSerializer().Serialize(alle), new UTF8Encoding(false));
            return McpDatei;
        }

        public string McpParameter(bool linux)
        {
            if (!WebAktiv && !BibAktiv) return "";
            return "--mcp-config " + (linux ? Plattform.Zitat(McpDatei) : "\"" + McpDatei + "\"") + " ";
        }

        // Ordner gefundener Programme für PATH (gesperrte nicht)
        public List<string> PfadOrdner()
        {
            List<string> r = new List<string>();
            if (Stufe("bash") == "aus") return r;
            foreach (GesuchtesProgramm g in ProgrammSuche.Katalog)
            {
                string pf;
                if (g.OhnePfad || !Gefunden.TryGetValue(g.Schluessel, out pf)) continue;
                string stufe = Stufe(g.Fest ?? g.Schluessel);
                if (stufe == "aus") continue;
                string d = Path.GetDirectoryName(pf);
                if (!string.IsNullOrEmpty(d) && Directory.Exists(d) && !r.Contains(d)) r.Add(d);
            }
            return r;
        }

        // Zusätzliche Umgebung für Claude Code: PATH mit den gefundenen Ordnern, dazu JAVA_HOME und ANDROID_HOME
        public List<KeyValuePair<string, string>> Umgebung()
        {
            List<KeyValuePair<string, string>> u = new List<KeyValuePair<string, string>>();
            List<string> ordner = PfadOrdner();
            if (ordner.Count == 0) return u;
            string alt = Environment.GetEnvironmentVariable("PATH") ?? "";
            List<string> neu = new List<string>();
            foreach (string d in ordner)
                if (Array.IndexOf(alt.Split(Path.PathSeparator), d) < 0) neu.Add(d);
            if (neu.Count > 0) u.Add(new KeyValuePair<string, string>("PATH", string.Join(Path.PathSeparator.ToString(), neu.ToArray()) + Path.PathSeparator + alt));
            string java;
            if (string.IsNullOrEmpty(Environment.GetEnvironmentVariable("JAVA_HOME")) && Gefunden.TryGetValue("g_java", out java) && Stufe("g_java") != "aus")
            {
                DirectoryInfo bin = Directory.GetParent(java);
                if (bin != null && bin.Parent != null) u.Add(new KeyValuePair<string, string>("JAVA_HOME", bin.Parent.FullName));
            }
            string adb;
            if (string.IsNullOrEmpty(Environment.GetEnvironmentVariable("ANDROID_HOME")) && Gefunden.TryGetValue("g_adb", out adb))
            {
                DirectoryInfo tools = Directory.GetParent(adb);
                if (tools != null && tools.Parent != null) u.Add(new KeyValuePair<string, string>("ANDROID_HOME", tools.Parent.FullName));
            }
            return u;
        }

        public static string ModusText(string m)
        {
            switch (m)
            {
                case "acceptEdits": return "Dateiänderungen ohne Nachfrage";
                case "plan": return "Nur planen, nichts ändern";
                default: return "Normal: fragt nach, was nicht erlaubt ist";
            }
        }

        public string Kurzfassung()
        {
            int aus = 0, erlaubt = 0;
            foreach (FreigabePunkt p in Werkzeuge) { string s = Stufe(p.Schluessel); if (s == "aus") aus++; else if (s == "erlaubt") erlaubt++; }
            string r = ModusText(Modus) + " · " + erlaubt + " Werkzeuge erlaubt, " + aus + " gesperrt";
            if (WebAktiv) r += " · Websuche";
            if (BibAktiv) r += " · Nachschlagewerk";
            return r;
        }
    }

    // ==================================================================== Reiter "Werkzeuge"

    class WerkzeugSeite : Panel
    {
        readonly Freigaben freigaben;
        readonly Dictionary<string, ComboBox> listen = new Dictionary<string, ComboBox>();
        readonly List<Control> programmTeile = new List<Control>();
        ComboBox modus;
        TextBox extraErlaubt, extraGesperrt;
        Label vorschau, programmHinweis, suchStatus;
        TableLayoutPanel gefundenListe;
        Knopf suchKnopf, ordnerKnopf;
        TableLayoutPanel spalte;
        ComboBox anbieter;
        ComboBox ausweichen;
        Konfiguration konfig;
        TextBox webSchluessel, webAdresse, testFrage;
        Label webErgebnis;
        Knopf testKnopf, searxKnopf, braveKnopf;
        bool laedt, searxLaeuft;

        public event Action Geaendert;
        public Freigaben Freigaben { get { return freigaben; } }

        static int S(int p) { return Design.S(p); }

        public WerkzeugSeite(Konfiguration k)
        {
            konfig = k;
            freigaben = Freigaben.Laden(k);
            AutoScroll = true;
            BackColor = Design.Hintergrund;
            spalte = new TableLayoutPanel();
            spalte.Dock = DockStyle.Top;
            spalte.AutoSize = true;
            spalte.ColumnCount = 1;
            spalte.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            Controls.Add(spalte);
            laedt = true;

            // Grundeinstellung
            Karte grund = NeueKarte(spalte, "Was Claude Code und Vibe dürfen",
                "Aus = gesperrt, das Modell kennt das Werkzeug nicht. Fragt = Claude Code fragt jedes Mal. Erlaubt = ohne Nachfrage. Gilt ab dem nächsten Start und genauso für Mistral Vibe.");
            TableLayoutPanel mz = Zeile(grund, "Arbeitsweise", "Was für alles gilt, das unten nicht auf „Erlaubt“ steht.");
            modus = Wahl.Liste(new Wahl("default", Freigaben.ModusText("default")),
                               new Wahl("acceptEdits", Freigaben.ModusText("acceptEdits")),
                               new Wahl("plan", Freigaben.ModusText("plan")));
            modus.Width = S(360);
            Wahl.Setzen(modus, freigaben.Modus);
            modus.SelectedIndexChanged += delegate { Uebernehmen(); };
            mz.Controls.Add(modus, 1, 0);
            mz.SetRowSpan(modus, 2);

            // Werkzeuge
            Karte werkzeuge = NeueKarte(spalte, "Werkzeuge", null);
            foreach (FreigabePunkt p in Freigaben.Werkzeuge) StufenZeile(werkzeuge, p, null);

            // Programme
            Karte programme = NeueKarte(spalte, "Programme", "Befehle, die Claude Code über „Befehle ausführen“ startet. Bei „Fragt“ entscheidest du jedes Mal selbst.");
            programmHinweis = Design.Text("„Befehle ausführen“ ist aus, deshalb kann Claude Code keine Programme starten.", 13, Design.Schlecht, false);
            programmHinweis.Margin = new Padding(0, 0, 0, S(8));
            programme.Inhalt.Controls.Add(programmHinweis);
            foreach (FreigabePunkt p in Freigaben.Programme) StufenZeile(programme, p, programmTeile);
            extraErlaubt = TextZeile(programme, "Weitere erlauben", "Befehle, wie man sie in der Konsole tippt, durch Komma getrennt (z. B. cargo, dotnet). Programme wie Android Studio stehen unten.", freigaben.ExtraErlaubt);
            extraGesperrt = TextZeile(programme, "Weitere sperren", "Befehle, durch Komma getrennt, z. B. shutdown, format", freigaben.ExtraGesperrt);

            // Gefundene Programme
            Karte gefunden = NeueKarte(spalte, "Programme auf diesem Rechner",
                "Der Starter sucht bekannte Entwicklerprogramme (Android SDK und Studio, Java, Gradle, .NET, CMake, VS Code, Rust, Go, ffmpeg, Poppler für PDFs). "
                + "Ihre Ordner gibt er Claude Code beim Start mit, damit es sie findet. Liegt etwas woanders, mit „Ordner wählen …“ den Installationsordner zeigen.");
            FlowLayoutPanel kr = new FlowLayoutPanel();
            kr.AutoSize = true;
            kr.BackColor = Design.Flaeche;
            kr.Margin = new Padding(0, 0, 0, S(8));
            suchKnopf = new Knopf("Erneut suchen", KnopfArt.Sekundaer);
            suchKnopf.Click += delegate { Suchen(null); };
            ordnerKnopf = new Knopf("Ordner wählen …", KnopfArt.Sekundaer);
            ordnerKnopf.Click += delegate { OrdnerWaehlen(); };
            kr.Controls.Add(suchKnopf);
            kr.Controls.Add(ordnerKnopf);
            gefunden.Inhalt.Controls.Add(kr);
            suchStatus = Design.Text("", 13, Design.Gedaempft, false);
            suchStatus.MaximumSize = new Size(S(900), 0);
            suchStatus.Margin = new Padding(0, 0, 0, S(6));
            gefunden.Inhalt.Controls.Add(suchStatus);
            gefundenListe = new TableLayoutPanel();
            gefundenListe.ColumnCount = 1;
            gefundenListe.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            gefundenListe.AutoSize = true;
            gefundenListe.Dock = DockStyle.Top;
            gefundenListe.BackColor = Design.Flaeche;
            gefundenListe.Margin = new Padding(0);
            gefunden.Inhalt.Controls.Add(gefundenListe);

            // Websuche im Internet
            Karte web = NeueKarte(spalte, "Websuche im Internet",
                "Damit Claude Code mit dem lokalen Modell im Internet suchen und Webseiten lesen kann. Der Starter bringt dafür einen kleinen Suchdienst mit (websuche.exe), "
                + "nichts muss installiert werden. DuckDuckGo geht ohne Konto, lehnt automatische Anfragen aber manchmal ab. Dann hilft „Ausweichen“ oder eine eigene SearXNG-Suche. Brave Search braucht einen API-Schlüssel, SearXNG die Adresse einer Instanz mit JSON-Ausgabe (fragt Google, Bing usw.).");
            TableLayoutPanel wz = Zeile(web, "Websuche (Internet)", "Werkzeuge web_search und read_webpage. Fragt = Claude Code fragt vor jeder Suche.");
            ComboBox wStufe = Wahl.Liste(new Wahl("aus", "Aus"), new Wahl("fragt", "Fragt"), new Wahl("erlaubt", "Erlaubt"));
            wStufe.Width = S(170);
            Wahl.Setzen(wStufe, freigaben.Stufe("internet"));
            wStufe.SelectedIndexChanged += delegate { Uebernehmen(); };
            wz.Controls.Add(wStufe, 1, 0);
            wz.SetRowSpan(wStufe, 2);
            listen["internet"] = wStufe;

            TableLayoutPanel az = Zeile(web, "Anbieter", "Wer die Suche ausführt.");
            anbieter = Wahl.Liste(new Wahl("duckduckgo", Websuche.AnbieterText("duckduckgo")),
                                  new Wahl("brave", Websuche.AnbieterText("brave")),
                                  new Wahl("searxng", Websuche.AnbieterText("searxng")),
                                  new Wahl("tavily", Websuche.AnbieterText("tavily")));
            anbieter.Width = S(300);
            Wahl.Setzen(anbieter, freigaben.WebAnbieter);
            anbieter.SelectedIndexChanged += delegate { Uebernehmen(); };
            az.Controls.Add(anbieter, 1, 0);
            az.SetRowSpan(anbieter, 2);

            TableLayoutPanel auz = Zeile(web, "Ausweichen", "Klappt der Anbieter nicht, sucht der Starter über SearXNG oder Brave (falls eingetragen), sonst über Tavily. Die Suchbegriffe gehen dann an diesen Dienst.");
            ausweichen = Wahl.Liste(new Wahl("ja", "An"), new Wahl("nein", "Aus"));
            ausweichen.Width = S(170);
            Wahl.Setzen(ausweichen, freigaben.WebAusweichen ? "ja" : "nein");
            ausweichen.SelectedIndexChanged += delegate { Uebernehmen(); };
            auz.Controls.Add(ausweichen, 1, 0);
            auz.SetRowSpan(ausweichen, 2);

            TableLayoutPanel sz = Zeile(web, "API-Schlüssel", "Nur für Brave Search. Schlüssel im Brave-Konto unter api-dashboard.search.brave.com.");
            webSchluessel = new TextBox();
            webSchluessel.Font = Design.Schrift(14);
            webSchluessel.Width = S(300);
            webSchluessel.UseSystemPasswordChar = true;
            webSchluessel.Text = freigaben.WebSchluessel;
            webSchluessel.TextChanged += delegate { Uebernehmen(); };
            sz.Controls.Add(webSchluessel, 1, 0);
            sz.SetRowSpan(webSchluessel, 2);

            TableLayoutPanel adz = Zeile(web, "SearXNG-Adresse", "Nur für SearXNG, z. B. http://localhost:8888 bei einer eigenen Instanz.");
            webAdresse = new TextBox();
            webAdresse.Font = Design.Schrift(14);
            webAdresse.Width = S(300);
            webAdresse.Text = freigaben.WebAdresse;
            webAdresse.TextChanged += delegate { Uebernehmen(); };
            adz.Controls.Add(webAdresse, 1, 0);
            adz.SetRowSpan(webAdresse, 2);

            FlowLayoutPanel tr = new FlowLayoutPanel();
            tr.AutoSize = true;
            tr.BackColor = Design.Flaeche;
            tr.Margin = new Padding(0, S(8), 0, 0);
            testFrage = new TextBox();
            testFrage.Font = Design.Schrift(14);
            testFrage.Width = S(300);
            testFrage.Text = "Wetter Berlin heute";
            testFrage.Margin = new Padding(0, S(10), S(8), 0);
            testKnopf = new Knopf("Suche testen", KnopfArt.Sekundaer);
            testKnopf.Click += delegate { WebTesten(); };
            Knopf braveLink = new Knopf("Brave-Schlüssel holen", KnopfArt.Sekundaer);
            braveLink.Margin = new Padding(S(8), S(4), 0, 0);
            braveLink.Click += delegate { try { Plattform.Oeffnen("https://api-dashboard.search.brave.com/"); } catch { } };
            searxKnopf = new Knopf("SearXNG einrichten", KnopfArt.Primaer);
            searxKnopf.Margin = new Padding(S(8), S(4), 0, 0);
            searxKnopf.Click += delegate { SearxngEinrichten(); };
            new ToolTip().SetToolTip(searxKnopf, "Eigene SearXNG-Suchmaschine auf diesem Rechner einrichten" + (Plattform.IstLinux ? "" : " (über Docker)") + ", Adresse eintragen und testen");
            braveKnopf = braveLink;
            tr.Controls.Add(testFrage);
            tr.Controls.Add(testKnopf);
            tr.Controls.Add(braveLink);
            tr.Controls.Add(searxKnopf);
            web.Inhalt.Controls.Add(tr);
            webErgebnis = Design.Text("", 13, Design.Tinte2, false);
            webErgebnis.MaximumSize = new Size(S(900), 0);
            webErgebnis.Margin = new Padding(0, S(8), 0, 0);
            web.Inhalt.Controls.Add(webErgebnis);

            // Vorschau
            Karte start = NeueKarte(spalte, "So wird Claude Code gestartet", null);
            vorschau = Design.Text("", 13, Design.Tinte2, false);
            vorschau.Font = Design.Festbreite(13);
            vorschau.MaximumSize = new Size(S(900), 0);
            start.Inhalt.Controls.Add(vorschau);
            Knopf standard = new Knopf("Standardwerte", KnopfArt.Sekundaer);
            standard.Margin = new Padding(0, S(14), 0, 0);
            standard.Click += delegate { StandardSetzen(); };
            start.Inhalt.Controls.Add(standard);

            laedt = false;
            GefundeneZeigen();
            Anzeigen();
            // beim ersten Mal selbst suchen
            if (!freigaben.Gesucht) HandleCreated += delegate { if (!freigaben.Gesucht) Suchen(null); };
        }

        // ---------------------------------------------------------------- Programmsuche

        void Suchen(string ordner)
        {
            suchKnopf.Enabled = ordnerKnopf.Enabled = false;
            suchStatus.ForeColor = Design.Gedaempft;
            suchStatus.Text = ordner == null ? "Sucht Programme …" : "Durchsucht " + ordner + " …";
            System.Threading.Thread th = new System.Threading.Thread(delegate()
            {
                Dictionary<string, string> r;
                try { r = ordner == null ? ProgrammSuche.Suchen() : ProgrammSuche.InOrdnerSuchen(ordner); }
                catch { r = new Dictionary<string, string>(); }
                try
                {
                    BeginInvoke(new MethodInvoker(delegate
                    {
                        suchKnopf.Enabled = ordnerKnopf.Enabled = true;
                        if (ordner == null)
                        {
                            // von Hand gewählte Orte behalten, wenn es sie noch gibt
                            foreach (KeyValuePair<string, string> alt in new Dictionary<string, string>(freigaben.Gefunden))
                                if (!r.ContainsKey(alt.Key) && File.Exists(alt.Value)) r[alt.Key] = alt.Value;
                            freigaben.Gefunden.Clear();
                        }
                        int neu = 0;
                        foreach (KeyValuePair<string, string> g in r) { if (!freigaben.Gefunden.ContainsKey(g.Key)) neu++; freigaben.Gefunden[g.Key] = g.Value; }
                        freigaben.Gesucht = true;
                        try { freigaben.Speichern(); } catch { }
                        GefundeneZeigen();
                        if (ordner != null)
                        {
                            suchStatus.ForeColor = r.Count > 0 ? Design.Ok : Design.Schlecht;
                            suchStatus.Text = r.Count > 0 ? "Im gewählten Ordner gefunden: " + r.Count + " Programm(e)."
                                : "In diesem Ordner wurde kein bekanntes Programm gefunden. Bitte den Installationsordner wählen (z. B. C:\\Program Files\\Android\\Android Studio oder den Android-SDK-Ordner).";
                        }
                        Anzeigen();
                        if (Geaendert != null) Geaendert();
                    }));
                }
                catch { }
            });
            th.IsBackground = true;
            th.Start();
        }

        // SearXNG auf diesem Rechner einrichten (Docker), Adresse eintragen, Suche testen
        void SearxngEinrichten()
        {
            if (searxLaeuft) return;
            if (Plattform.IstLinux) { SearxngLinux(); return; }
            if (Searxng.DockerFinden() == null) { DockerFehlt(); return; }
            if (Hinweisfenster.Show(FindForm(), "Der Starter richtet jetzt eine eigene SearXNG-Suchmaschine auf diesem Rechner ein:\n\n"
                + "•  Docker wird gestartet, falls es nicht läuft\n"
                + "•  SearXNG wird geladen (beim ersten Mal etwa 200 MB) und mit JSON-Ausgabe gestartet\n"
                + "•  nur von diesem Rechner aus erreichbar, startet mit Docker automatisch wieder\n"
                + "•  danach wird die Adresse eingetragen und die Suche getestet\n\nJetzt einrichten?",
                "SearXNG einrichten", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;
            SearxngAusfuehren();
        }

        // Linux: ohne Docker, in einer eigenen Python-Umgebung neben dem Starter
        void SearxngLinux()
        {
            if (Hinweisfenster.Show(FindForm(), "Der Starter richtet jetzt eine eigene SearXNG-Suchmaschine auf diesem Rechner ein:\n\n"
                + "•  Docker wird nicht gebraucht\n"
                + "•  SearXNG kommt in den Ordner searxng neben dem Starter (etwa 200 MB)\n"
                + "•  nur von diesem Rechner aus erreichbar, startet bei der ersten Suche von selbst\n"
                + "•  fehlt das Paket python3-venv, fragt ein Terminalfenster nach deinem Passwort\n\nJetzt einrichten?",
                "SearXNG einrichten", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;
            SearxngAusfuehren();
        }

        void SearxngAusfuehren()
        {
            searxLaeuft = true;
            searxKnopf.Enabled = false;
            webErgebnis.ForeColor = Design.Gedaempft;
            webErgebnis.Text = "Richtet SearXNG ein …";
            Neuordnen();
            string programmOrdner = konfig.ProgrammOrdner;
            System.Threading.Thread th = new System.Threading.Thread(delegate()
            {
                string adresse = null, fehler = null; bool ohneDocker = false;
                try
                {
                    adresse = Searxng.Einrichten(programmOrdner, delegate(string t)
                    {
                        try { BeginInvoke(new MethodInvoker(delegate { webErgebnis.Text = t; Neuordnen(); })); } catch { }
                    }, out ohneDocker);
                }
                catch (Exception ex) { fehler = ex.Message; }
                try
                {
                    BeginInvoke(new MethodInvoker(delegate
                    {
                        searxLaeuft = false;
                        searxKnopf.Enabled = true;
                        if (ohneDocker) { webErgebnis.Text = ""; DockerFehlt(); return; }
                        if (fehler != null)
                        {
                            webErgebnis.ForeColor = Design.Schlecht;
                            webErgebnis.Text = "SearXNG einrichten ging nicht: " + fehler;
                            Neuordnen();
                            return;
                        }
                        webAdresse.Text = adresse;   // speichert über Uebernehmen
                        Uebernehmen();
                        webErgebnis.ForeColor = Design.Ok;
                        webErgebnis.Text = "SearXNG läuft unter " + adresse + ". Teste die Suche …";
                        Neuordnen();
                        WebTesten();
                    }));
                }
                catch { }
            });
            th.IsBackground = true;
            th.Start();
        }

        // Docker fehlt: Installation über winget anbieten, sonst Downloadseite
        void DockerFehlt()
        {
            DialogResult a = Hinweisfenster.Show(FindForm(), "Für SearXNG wird Docker Desktop gebraucht (kostenlos für private Nutzung). Es ist noch nicht installiert.\n\n"
                + "„Ja“: Der Starter installiert Docker Desktop jetzt in einem eigenen Fenster (über winget, Windows fragt nach Administratorrechten).\n"
                + "„Nein“: Die Downloadseite öffnet sich im Browser.\n\n"
                + "Danach Windows neu starten, Docker Desktop einmal öffnen und die Bedingungen bestätigen, dann hier noch einmal „SearXNG einrichten“ drücken.",
                "Docker fehlt", MessageBoxButtons.YesNoCancel, MessageBoxIcon.Question);
            if (a == DialogResult.No) { try { Plattform.Oeffnen("https://www.docker.com/products/docker-desktop/"); } catch { } return; }
            if (a != DialogResult.Yes) return;
            searxKnopf.Enabled = false;
            webErgebnis.ForeColor = Design.Gedaempft;
            webErgebnis.Text = "Installiert Docker Desktop (eigenes Fenster) …";
            Neuordnen();
            System.Threading.Thread th = new System.Threading.Thread(delegate()
            {
                bool winget = Searxng.WingetDa();
                if (winget) { try { Searxng.DockerInstallieren(); } catch { } }
                try
                {
                    BeginInvoke(new MethodInvoker(delegate
                    {
                        searxKnopf.Enabled = true;
                        if (!winget)
                        {
                            try { Plattform.Oeffnen("https://www.docker.com/products/docker-desktop/"); } catch { }
                            webErgebnis.Text = "winget fehlt auf diesem Rechner. Die Downloadseite von Docker Desktop ist offen: herunterladen, installieren, Windows neu starten, dann noch einmal „SearXNG einrichten“.";
                        }
                        else if (Searxng.DockerFinden() != null)
                            webErgebnis.Text = "Docker Desktop ist installiert. Bitte Windows neu starten, Docker Desktop einmal öffnen und dann noch einmal „SearXNG einrichten“ drücken.";
                        else
                            webErgebnis.Text = "Docker Desktop wurde nicht gefunden. Wenn die Installation lief: Windows neu starten und noch einmal drücken.";
                        Neuordnen();
                    }));
                }
                catch { }
            });
            th.IsBackground = true;
            th.Start();
        }

        void WebTesten()
        {
            string frage = testFrage.Text.Trim();
            if (frage.Length == 0) return;
            string a = freigaben.WebAnbieter, k = freigaben.WebSchluessel, adr = freigaben.WebAdresse;
            bool aus2 = freigaben.WebAusweichen;
            string start = Searxng.StartSkript(konfig.ProgrammOrdner, adr);
            testKnopf.Enabled = false;
            webErgebnis.ForeColor = Design.Gedaempft;
            webErgebnis.Text = "Sucht mit " + Websuche.AnbieterText(a) + " …";
            Neuordnen();
            System.Threading.Thread th = new System.Threading.Thread(delegate()
            {
                string text; bool ok;
                try
                {
                    string hinweis;
                    List<SuchTreffer> l = Websuche.Suchen(a, k, adr, start, aus2, frage, 3, out hinweis);
                    ok = l.Count > 0;
                    StringBuilder sb = new StringBuilder(ok ? "Funktioniert. Die ersten Treffer:\n" : "Die Suche lief, fand aber nichts.");
                    foreach (SuchTreffer t in l) sb.Append("\n•  " + t.Titel + "\n    " + t.Adresse);
                    if (hinweis.Length > 0) sb.Append("\n\n" + hinweis);
                    text = sb.ToString();
                }
                catch (Exception ex) { ok = false; text = "Fehler: " + ex.Message; }
                try
                {
                    BeginInvoke(new MethodInvoker(delegate
                    {
                        testKnopf.Enabled = true;
                        webErgebnis.ForeColor = ok ? Design.Ok : Design.Schlecht;
                        webErgebnis.Text = text;
                        Neuordnen();
                    }));
                }
                catch { }
            });
            th.IsBackground = true;
            th.Start();
        }

        // Karten an geänderten Inhalt anpassen (nach dem Suchen wachsen sie sonst nicht mit)
        void Neuordnen()
        {
            if (spalte == null) return;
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

        void OrdnerWaehlen()
        {
            using (FolderBrowserDialog d = new FolderBrowserDialog())
            {
                d.Description = "Installationsordner wählen, z. B. Android Studio oder das Android SDK";
                d.ShowNewFolderButton = false;
                if (d.ShowDialog(FindForm()) == DialogResult.OK) Suchen(d.SelectedPath);
            }
        }

        void GefundeneZeigen()
        {
            laedt = true;
            gefundenListe.SuspendLayout();
            foreach (Control c in gefundenListe.Controls) programmTeile.Remove(c);
            gefundenListe.Controls.Clear();
            foreach (GesuchtesProgramm g in ProgrammSuche.Katalog) { listen.Remove(g.Schluessel); }
            List<string> fehlt = new List<string>();
            List<string> fest = new List<string>();
            foreach (GesuchtesProgramm g in ProgrammSuche.Katalog)
            {
                string pf;
                if (!freigaben.Gefunden.TryGetValue(g.Schluessel, out pf)) { if (g.Fest == null) fehlt.Add(g.Name); continue; }
                if (g.Fest != null) { fest.Add(g.Name + ": " + Path.GetDirectoryName(pf)); continue; }

                TableLayoutPanel z = new TableLayoutPanel();
                z.ColumnCount = 2;
                z.RowCount = 2;
                z.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
                z.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
                z.AutoSize = true;
                z.Dock = DockStyle.Top;
                z.BackColor = Design.Flaeche;
                z.Margin = new Padding(0, S(4), 0, S(6));
                Label n = Design.Text(g.Name, 14, Design.Tinte, true);
                n.Margin = new Padding(0, S(4), S(12), 0);
                z.Controls.Add(n, 0, 0);
                Label e = Design.Text(g.Erklaerung + (g.OhnePfad ? "" : "\n" + pf), 13, Design.Gedaempft, false);
                e.MaximumSize = new Size(S(620), 0);
                e.Margin = new Padding(0, S(2), S(12), 0);
                z.Controls.Add(e, 0, 1);
                ComboBox c = Wahl.Liste(new Wahl("aus", "Aus"), new Wahl("fragt", "Fragt"), new Wahl("erlaubt", "Erlaubt"));
                c.Width = S(170);
                Wahl.Setzen(c, freigaben.Stufe(g.Schluessel));
                c.SelectedIndexChanged += delegate { Uebernehmen(); };
                z.Controls.Add(c, 1, 0);
                z.SetRowSpan(c, 2);
                listen[g.Schluessel] = c;
                programmTeile.Add(c);
                gefundenListe.Controls.Add(z);
            }
            if (fest.Count > 0)
            {
                Label l = Design.Text("Für die Liste oben gefunden: " + string.Join(" · ", fest.ToArray()), 13, Design.Gedaempft, false);
                l.MaximumSize = new Size(S(900), 0);
                l.Margin = new Padding(0, S(8), 0, 0);
                gefundenListe.Controls.Add(l);
            }
            if (freigaben.Gesucht && fehlt.Count > 0)
            {
                Label l = Design.Text("Nicht gefunden: " + string.Join(", ", fehlt.ToArray()), 13, Design.Gedaempft, false);
                l.MaximumSize = new Size(S(900), 0);
                l.Margin = new Padding(0, S(8), 0, 0);
                gefundenListe.Controls.Add(l);
            }
            gefundenListe.ResumeLayout();
            laedt = false;
            if (suchStatus.Text.StartsWith("Sucht")) suchStatus.Text = "";
        }

        Karte NeueKarte(TableLayoutPanel spalte, string titel, string untertitel)
        {
            Karte k = new Karte();
            k.Anchor = AnchorStyles.Left | AnchorStyles.Right | AnchorStyles.Top;
            k.AutoSize = true;
            k.Titel(titel, untertitel);
            spalte.Controls.Add(k);
            return k;
        }

        TableLayoutPanel Zeile(Karte k, string name, string erklaerung)
        {
            TableLayoutPanel z = new TableLayoutPanel();
            z.ColumnCount = 2;
            z.RowCount = 2;
            z.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            z.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            z.AutoSize = true;
            z.Dock = DockStyle.Top;
            z.BackColor = Design.Flaeche;
            z.Margin = new Padding(0, S(4), 0, S(6));
            Label n = Design.Text(name, 14, Design.Tinte, true);
            n.Margin = new Padding(0, S(4), S(12), 0);
            z.Controls.Add(n, 0, 0);
            Label e = Design.Text(erklaerung, 13, Design.Gedaempft, false);
            e.MaximumSize = new Size(S(520), 0);
            e.Margin = new Padding(0, S(2), S(12), 0);
            z.Controls.Add(e, 0, 1);
            k.Inhalt.Controls.Add(z);
            return z;
        }

        void StufenZeile(Karte k, FreigabePunkt p, List<Control> sammeln)
        {
            TableLayoutPanel z = Zeile(k, p.Name, p.Erklaerung);
            ComboBox c = Wahl.Liste(new Wahl("aus", "Aus"), new Wahl("fragt", "Fragt"), new Wahl("erlaubt", "Erlaubt"));
            c.Width = S(170);
            Wahl.Setzen(c, freigaben.Stufe(p.Schluessel));
            c.SelectedIndexChanged += delegate { Uebernehmen(); };
            z.Controls.Add(c, 1, 0);
            z.SetRowSpan(c, 2);
            listen[p.Schluessel] = c;
            if (sammeln != null) sammeln.Add(c);
        }

        TextBox TextZeile(Karte k, string name, string erklaerung, string wert)
        {
            TableLayoutPanel z = Zeile(k, name, erklaerung);
            TextBox t = new TextBox();
            t.Font = Design.Schrift(14);
            t.Width = S(300);
            t.Margin = new Padding(0, S(4), 0, 0);
            t.Text = wert;
            t.TextChanged += delegate { Uebernehmen(); };
            z.Controls.Add(t, 1, 0);
            z.SetRowSpan(t, 2);
            programmTeile.Add(t);
            return t;
        }

        void Uebernehmen()
        {
            if (laedt) return;
            foreach (KeyValuePair<string, ComboBox> p in listen) freigaben.Stufen[p.Key] = Wahl.Lesen(p.Value);
            freigaben.Modus = Wahl.Lesen(modus);
            freigaben.ExtraErlaubt = extraErlaubt.Text.Trim();
            freigaben.ExtraGesperrt = extraGesperrt.Text.Trim();
            freigaben.WebAnbieter = Wahl.Lesen(anbieter);
            freigaben.WebSchluessel = webSchluessel.Text.Trim();
            freigaben.WebAdresse = webAdresse.Text.Trim();
            freigaben.WebAusweichen = Wahl.Lesen(ausweichen) != "nein";
            // Nachschlagewerk wird im Reiter Gedächtnis eingestellt: aktuellen Stand übernehmen, nicht überschreiben
            try { Freigaben frisch = Freigaben.Laden(konfig); freigaben.Stufen["bibliothek"] = frisch.Stufe("bibliothek"); freigaben.BibliothekOrdner = frisch.BibliothekOrdner;
                freigaben.BibliothekAusschliessen = frisch.BibliothekAusschliessen; freigaben.BibliothekOcr = frisch.BibliothekOcr; freigaben.BibliothekBeobachten = frisch.BibliothekBeobachten; } catch { }
            try { freigaben.Speichern(); } catch { }
            Anzeigen();
            if (Geaendert != null) Geaendert();
        }

        void StandardSetzen()
        {
            laedt = true;
            foreach (FreigabePunkt p in Freigaben.Alle()) Wahl.Setzen(listen[p.Schluessel], p.Standard);
            Wahl.Setzen(modus, "default");
            extraErlaubt.Text = extraGesperrt.Text = "";
            Wahl.Setzen(listen["internet"], "fragt");
            Wahl.Setzen(anbieter, "duckduckgo");
            Wahl.Setzen(ausweichen, "ja");
            laedt = false;
            Uebernehmen();
        }

        void Anzeigen()
        {
            string b = freigaben.Stufe("bash");
            bool bash = b != "aus";
            foreach (Control c in programmTeile) c.Enabled = bash;
            programmHinweis.Visible = b != "fragt";
            programmHinweis.Text = bash
                ? "„Befehle ausführen“ ist erlaubt: Claude Code startet jedes Programm ohne Nachfrage, nur „Aus“ sperrt noch."
                : "„Befehle ausführen“ ist aus, deshalb kann Claude Code keine Programme starten.";
            programmHinweis.ForeColor = bash ? Design.Warnung : Design.Schlecht;
            string a = Wahl.Lesen(anbieter);
            bool webAn = freigaben.Stufe("internet") != "aus";
            anbieter.Enabled = ausweichen.Enabled = testKnopf.Enabled = testFrage.Enabled = webAn;
            webSchluessel.Enabled = webAn && (a == "brave" || freigaben.WebAusweichen);
            webAdresse.Enabled = webAn && (a == "searxng" || freigaben.WebAusweichen);
            searxKnopf.Visible = a == "searxng";
            searxKnopf.Enabled = webAn && !searxLaeuft;
            braveKnopf.Visible = a == "brave";
            if (webAn && !freigaben.WebsucheVorhanden && webErgebnis.Text.Length == 0)
            {
                webErgebnis.ForeColor = Design.Schlecht;
                webErgebnis.Text = "websuche.exe fehlt neben dem Starter. Bitte build.cmd noch einmal doppelklicken, es baut sie mit.";
            }
            StringBuilder v = new StringBuilder("claude " + freigaben.McpParameter(false) + freigaben.Parameter());
            foreach (KeyValuePair<string, string> u in freigaben.Umgebung())
            {
                if (u.Key == "PATH")
                {
                    int ende = u.Value.LastIndexOf(Path.PathSeparator + (Environment.GetEnvironmentVariable("PATH") ?? ""));
                    v.Append("\n\nPATH zusätzlich: " + (ende > 0 ? u.Value.Substring(0, ende) : u.Value).Replace(Path.PathSeparator.ToString(), "\n                 "));
                }
                else v.Append("\n" + u.Key + "=" + u.Value);
            }
            vorschau.Text = v.ToString();
            Neuordnen();
        }
    }
}

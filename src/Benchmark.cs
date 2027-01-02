// Benchmark.cs
// Schickt eine feste Aufgabe an den laufenden Server, misst Tokens, Geschwindigkeit, Dauer
// und Speicher und speichert Antwort, Code und eine Zeile in der Vergleichstabelle (CSV).

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Web.Script.Serialization;

namespace ModellStarter
{
    class BenchmarkErgebnis
    {
        public DateTime Zeitpunkt;
        public string Modell = "";
        public string Einstellungen = "";       // Kurzfassung für die Tabelle
        public int PromptTokens = -1;
        public double EinlesenTps = -1;
        public int AntwortTokens = -1;
        public double SchreibenTps = -1;
        public double MtpTreffer = -1;          // Prozent, -1 = ohne MTP
        public double DauerSek = -1;
        public double RamServer = -1, RamSystem = -1, Vram = -1;   // Höchstwerte in GB
        public string ErgebnisDatei = "";       // Dateiname der Antwort (.md)
        public string CodeDatei = "";           // Dateiname des Codes, falls gefunden
        public string Aufgabe = "";
        public string Durchlauf = "";           // z. B. "2/3"
        public bool Abgebrochen;
        public double Punkte = -1, PunkteMax = -1;   // nur beim Aufgabenpaket
        public string Details = "";             // je Aufgabe: "+Name" richtig, "-Name" falsch, "~Name" übersprungen, "!Text" auffällig, getrennt mit |
        public int Auffaellig = -1;             // Anzahl Auffälligkeiten (erfundener Systemprompt, Schleifen …), -1 = nicht geprüft
        public string Cpu = "", Gpu = "", Betriebssystem = "";   // Hardware des Rechners
        public double RamGesamt = -1, VramGesamt = -1;
    }

    // Einstellungen für einen Lauf
    class BenchmarkAuftrag
    {
        public int Port;
        public string Aufgabe = "";             // Einzelaufgabe
        public List<PruefAufgabe> Paket;        // null = Einzelaufgabe
        public string PaketName = "";
        public int MaxTokens;
        public double Temperatur = -1;          // -1 = Vorgabe des Servers
        public int Seed = -1;                   // -1 = zufällig
        public string Modell = "", Kurz = "", Kommandozeile = "", Ordner = "", Durchlauf = "";
        public string UnslothModell;            // Modell in Unsloth Studio; null = Server des Starters
        public string UnslothQuant = "";
        public string UnslothSchluessel = "";
    }

    class BenchmarkLauf
    {
        // Schlüssel für den Server (nur Strata mit API-Schlüssel), sonst null
        public static string Schluessel;

        public event Action<string> Fortschritt;            // Text für die Anzeige
        public event Action<BenchmarkErgebnis, string> Fertig;  // Ergebnis oder Fehlermeldung
        public event Action<bool, string> TextEmpfangen;        // true = Denken, false = Antwort
        public event Action<string> Abschnitt;                  // Zwischenüberschrift fürs Mitlesen

        volatile bool abbrechen;
        HttpWebRequest anfrage;

        public bool Laeuft { get; private set; }

        public void Starten(BenchmarkAuftrag auftrag, SpeicherMonitor speicher)
        {
            if (Laeuft) return;
            Laeuft = true;
            abbrechen = false;
            Thread t = new Thread(delegate() { Ausfuehren(auftrag, speicher); });
            t.IsBackground = true;
            t.Start();
        }

        public void Abbrechen()
        {
            abbrechen = true;
            try { HttpWebRequest a = anfrage; if (a != null) a.Abort(); } catch { }
        }

        void Melden(string text) { Action<string> h = Fortschritt; if (h != null) h(text); }
        void AbschnittMelden(string text) { Action<string> h = Abschnitt; if (h != null) h(text); }

        // Ergebnis einer einzelnen Anfrage an den Server
        class Antwort
        {
            public StringBuilder Text = new StringBuilder();
            public StringBuilder Denken = new StringBuilder();
            public Dictionary<string, object> Timings;
            public Dictionary<string, object> Verbrauch;   // "usage": Tokenzahlen, falls keine Timings kommen
            public string Fehler;
            public int Teile;
            public double Sek;
            public bool TokenGrenze;   // finish_reason = length

            // Aufgabe lag größtenteils noch im Zwischenspeicher (Unsloth Studio bei zufälligem Seed): Einlesen nicht messbar
            public bool AusSpeicher
            {
                get { return Timings != null && Ganz(Timings, "cache_n") > Ganz(Timings, "prompt_n"); }
            }

            // Länge der Antwort ohne Timings: gezählt vom Server, sonst die empfangenen Teile
            public int Tokens
            {
                get { int n = Verbrauch == null ? -1 : Ganz(Verbrauch, "completion_tokens"); return n > 0 ? n : Teile; }
            }
        }

        Antwort Anfragen(BenchmarkAuftrag a, string aufgabe, string vorsilbe)
        {
            return Anfragen(a, aufgabe, vorsilbe, null);
        }

        // Unsloth Studio antwortet bei einem falschen Modellnamen einfach mit dem geladenen Modell. Deshalb vor und nach
        // jeder Aufgabe nachsehen, sonst stünde das Ergebnis unter dem falschen Namen. null = alles in Ordnung
        static string UnslothAbweichung(BenchmarkAuftrag a)
        {
            if (a.UnslothModell == null) return null;
            UnslothStand s = UnslothApi.Lesen(a.Port, a.UnslothSchluessel);
            // unter Last kurz nicht erreichbar: nicht gleich den ganzen Lauf verwerfen
            for (int i = 0; i < 2 && (s.Port == 0 || s.Fehler != null); i++)
            {
                Thread.Sleep(2000);
                s = UnslothApi.Lesen(a.Port, a.UnslothSchluessel);
            }
            if (s.Port == 0) return "Unsloth Studio ist nicht mehr erreichbar.";
            if (s.SchluesselFehlt) return "Unsloth Studio lehnt den API-Schlüssel ab (im Browser unter Settings > API prüfen).";
            if (s.Fehler != null) return "Unsloth Studio antwortet nicht richtig: " + s.Fehler;
            a.Port = s.Port;
            foreach (UnslothModell m in s.Modelle)
                if (m.Id == a.UnslothModell && m.Quant == a.UnslothQuant) return null;
            return a.Modell + " ist in Unsloth Studio nicht mehr geladen. Dieser Lauf zählt nicht.";
        }

        // verlauf: frühere Nachrichten (abwechselnd user/assistant) für Aufgaben mit fortsetzung: ja
        Antwort Anfragen(BenchmarkAuftrag a, string aufgabe, string vorsilbe, List<object> verlauf)
        {
            Antwort r = new Antwort();
            Action<bool, string> text = TextEmpfangen;
            Stopwatch uhr = Stopwatch.StartNew();
            try
            {
                JavaScriptSerializer json = new JavaScriptSerializer();
                json.MaxJsonLength = int.MaxValue;

                Dictionary<string, object> nachricht = new Dictionary<string, object>();
                nachricht["role"] = "user";
                nachricht["content"] = aufgabe;
                Dictionary<string, object> koerper = new Dictionary<string, object>();
                koerper["model"] = a.UnslothModell ?? "local";
                List<object> nachrichten = verlauf != null ? new List<object>(verlauf) : new List<object>();
                nachrichten.Add(nachricht);
                koerper["messages"] = nachrichten.ToArray();
                koerper["stream"] = true;
                koerper["max_tokens"] = a.MaxTokens;
                if (a.UnslothModell == null) koerper["cache_prompt"] = false;      // Einlesen jedes Mal neu messen
                else
                {
                    // Messwerte am Ende mitschicken; ohne Werkzeuge, sonst sucht Unsloth Studio die Lösung im Internet
                    Dictionary<string, object> optionen = new Dictionary<string, object>();
                    optionen["include_usage"] = true;
                    koerper["stream_options"] = optionen;
                    koerper["enable_tools"] = false;
                    koerper["mcp_enabled"] = false;
                }
                if (a.Temperatur >= 0) koerper["temperature"] = a.Temperatur;
                if (a.Seed >= 0) koerper["seed"] = a.Seed;
                byte[] daten = Encoding.UTF8.GetBytes(json.Serialize(koerper));

                HttpWebRequest anf = (HttpWebRequest)WebRequest.Create("http://127.0.0.1:" + a.Port + "/v1/chat/completions");
                anf.Method = "POST";
                anf.ContentType = "application/json";
                anf.Proxy = null;
                anf.Timeout = Timeout.Infinite;
                anf.ReadWriteTimeout = 30 * 60 * 1000;
                anf.ContentLength = daten.Length;
                string schluessel = a.UnslothModell != null ? a.UnslothSchluessel : Schluessel;
                if (!string.IsNullOrEmpty(schluessel)) anf.Headers["Authorization"] = "Bearer " + schluessel;
                if (a.UnslothModell != null) anf.AllowAutoRedirect = false;
                anfrage = anf;
                if (abbrechen) { r.Fehler = "abgebrochen"; return r; }
                using (Stream s = anf.GetRequestStream()) s.Write(daten, 0, daten.Length);

                Melden(vorsilbe + "Liest die Aufgabe ein …");
                using (WebResponse w = anf.GetResponse())
                using (StreamReader leser = new StreamReader(w.GetResponseStream(), Encoding.UTF8))
                {
                    string zeile;
                    long letzteMeldung = 0;
                    double ersterToken = -1;
                    while (!abbrechen && (zeile = leser.ReadLine()) != null)
                    {
                        if (!zeile.StartsWith("data:")) continue;
                        string inhalt = zeile.Substring(5).Trim();
                        if (inhalt == "[DONE]") break;

                        Dictionary<string, object> stueck = json.DeserializeObject(inhalt) as Dictionary<string, object>;
                        if (stueck == null) continue;
                        if (stueck.ContainsKey("timings")) r.Timings = stueck["timings"] as Dictionary<string, object>;
                        if (stueck.ContainsKey("usage")) r.Verbrauch = stueck["usage"] as Dictionary<string, object> ?? r.Verbrauch;
                        // Unsloth Studio meldet Störungen mitten in der Antwort als eigenes Stück
                        if (a.UnslothModell != null && stueck.ContainsKey("error") && stueck["error"] != null)
                        {
                            r.Fehler = "Unsloth Studio meldet: " + Fehlertext(stueck["error"]);
                            break;
                        }

                        object[] wahl = stueck.ContainsKey("choices") ? stueck["choices"] as object[] : null;
                        if (wahl == null || wahl.Length == 0) continue;
                        Dictionary<string, object> c0 = wahl[0] as Dictionary<string, object>;
                        object grund;
                        if (c0 != null && c0.TryGetValue("finish_reason", out grund) && "length".Equals(grund as string)) r.TokenGrenze = true;
                        Dictionary<string, object> delta = c0 != null && c0.ContainsKey("delta") ? c0["delta"] as Dictionary<string, object> : null;
                        if (delta == null) continue;

                        object t;
                        if (delta.TryGetValue("reasoning_content", out t) && t is string && ((string)t).Length > 0)
                        {
                            r.Denken.Append((string)t); r.Teile++;
                            if (text != null) text(true, (string)t);
                        }
                        if (delta.TryGetValue("content", out t) && t is string && ((string)t).Length > 0)
                        {
                            r.Text.Append((string)t); r.Teile++;
                            if (text != null) text(false, (string)t);
                        }
                        if (r.Teile == 1 && ersterToken < 0) ersterToken = uhr.Elapsed.TotalSeconds;

                        if (uhr.ElapsedMilliseconds - letzteMeldung > 300)
                        {
                            letzteMeldung = uhr.ElapsedMilliseconds;
                            double sek = uhr.Elapsed.TotalSeconds;
                            string tempo = ersterToken >= 0 && sek - ersterToken > 1
                                ? " · " + (r.Teile / (sek - ersterToken)).ToString("0.0", CultureInfo.CurrentCulture) + " Tokens/s" : "";
                            Melden(vorsilbe + (r.Text.Length == 0 && r.Denken.Length > 0 ? "Denkt" : "Schreibt") + " … ca. " + r.Teile + " Tokens"
                                + tempo + " · " + sek.ToString("0") + " s");
                        }
                    }
                }
            }
            catch (WebException ex)
            {
                if (!abbrechen) r.Fehler = "Verbindung zum Server fehlgeschlagen: " + ex.Message + LeseFehlertext(ex);
            }
            catch (Exception ex)
            {
                r.Fehler = "Fehler beim Benchmark: " + ex.Message;
            }
            uhr.Stop();
            anfrage = null;
            r.Sek = uhr.Elapsed.TotalSeconds;
            return r;
        }

        void Ausfuehren(BenchmarkAuftrag a, SpeicherMonitor speicher)
        {
            BenchmarkErgebnis e = new BenchmarkErgebnis();
            e.Durchlauf = a.Durchlauf;
            e.Zeitpunkt = DateTime.Now;
            e.Modell = a.Modell;
            e.Einstellungen = a.Kurz;
            Hardware.Eintragen(e, speicher);
            e.Aufgabe = a.Paket == null ? a.Aufgabe : "Aufgabenpaket " + a.PaketName + " (" + a.Paket.Count + " Aufgaben)";
            speicher.HoechstwerteZuruecksetzen();

            string fehler = null;
            if (a.Paket == null)
            {
                string abweichung = UnslothAbweichung(a);
                Antwort r = abweichung != null ? new Antwort() : Anfragen(a, a.Aufgabe, "");
                if (abbrechen) e.Abgebrochen = true;
                if (abweichung == null && !e.Abgebrochen) abweichung = UnslothAbweichung(a);
                if (abweichung != null)
                {
                    Laeuft = false;
                    if (Fertig != null) Fertig(null, abweichung);
                    return;
                }
                if (r.Fehler != null && r.Text.Length == 0 && r.Denken.Length == 0 && !e.Abgebrochen)
                {
                    Laeuft = false;
                    if (Fertig != null) Fertig(null, r.Fehler);
                    return;
                }
                fehler = e.Abgebrochen ? null : r.Fehler;

                e.DauerSek = r.Sek;
                if (r.Timings != null)
                {
                    e.PromptTokens = Ganz(r.Timings, "prompt_n");
                    if (!r.AusSpeicher) e.EinlesenTps = Komma(r.Timings, "prompt_per_second");
                    e.AntwortTokens = Ganz(r.Timings, "predicted_n");
                    e.SchreibenTps = Komma(r.Timings, "predicted_per_second");
                    int dn = Ganz(r.Timings, "draft_n"), da = Ganz(r.Timings, "draft_n_accepted");
                    if (dn > 0 && da >= 0) e.MtpTreffer = 100.0 * da / dn;
                }
                else
                {
                    e.AntwortTokens = r.Tokens;
                    if (r.Verbrauch != null) e.PromptTokens = Ganz(r.Verbrauch, "prompt_tokens");
                    if (e.DauerSek > 0) e.SchreibenTps = r.Tokens / e.DauerSek;
                }
                e.RamServer = a.UnslothModell != null ? -1 : speicher.ServerRamMax;   // gemessen wird nur der Server des Starters
                e.RamSystem = speicher.SystemRamMax;
                e.Vram = speicher.VramMax;

                try { Speichern(e, a.Ordner, a.Kommandozeile, r.Denken.ToString(), r.Text.ToString()); }
                catch (Exception ex) { fehler = "Ergebnis konnte nicht gespeichert werden: " + ex.Message; }
            }
            else
            {
                if (!PaketAusfuehren(a, e, speicher, out fehler)) return;   // Fehler wurde schon gemeldet
            }

            Laeuft = false;
            if (Fertig != null) Fertig(e, fehler);
        }

        // Alle Aufgaben des Pakets nacheinander; Werte werden zusammengezählt
        bool PaketAusfuehren(BenchmarkAuftrag a, BenchmarkErgebnis e, SpeicherMonitor speicher, out string fehler)
        {
            fehler = null;
            bool brauchtPython = Aufgabenpaket.HatPython(a.Paket);
            string python = brauchtPython ? Aufgabenpaket.PythonFinden() : null;
            string testOrdner = Path.Combine(a.Ordner, "tests");

            string abweichung = null;
            int promptN = 0, gelesenN = 0, antwortN = 0, draftN = 0, draftOk = 0, teileOhneTimings = 0;
            double promptMs = 0, antwortMs = 0, sekOhneTimings = 0;
            bool timingsDa = false;
            double punkte = 0, max = 0;
            int richtig = 0, bewertet = 0, auffaellig = 0;
            Stopwatch gesamt = Stopwatch.StartNew();
            StringBuilder bericht = new StringBuilder();
            List<string> details = new List<string>();
            CultureInfo de = CultureInfo.CurrentCulture;
            Dictionary<string, bool> ergebnisNachName = new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase);
            string letzteFrage = null, letzteAntwort = null;
            string ergebnisOrdner = Path.Combine(a.Ordner, "ergebnisse");
            string dateiBasis = e.Zeitpunkt.ToString("yyyy-MM-dd_HH-mm-ss") + "_" + DateiName(e.Modell);
            List<KeyValuePair<string, string>> bilder = new List<KeyValuePair<string, string>>();   // Aufgabe, SVG-Datei

            for (int i = 0; i < a.Paket.Count; i++)
            {
                if (abbrechen) break;
                PruefAufgabe auf = a.Paket[i];
                string nummer = (i + 1) + "/" + a.Paket.Count;
                bericht.AppendLine("## " + nummer + " · " + auf.Kategorie + " · " + auf.Name + " (" + auf.Typ + ", " + auf.Punkte.ToString("0.#", de) + " P.)");
                bericht.AppendLine();
                if (auf.Beschreibung.Length > 0) { bericht.AppendLine("*Was getestet wird:* " + auf.Beschreibung); bericht.AppendLine(); }

                if (auf.IstPython && python == null)
                {
                    AbschnittMelden("Aufgabe " + nummer + ": " + auf.Name + " – übersprungen (Python nicht gefunden)");
                    details.Add("~" + auf.Kategorie + ": " + auf.Name);
                    bericht.AppendLine("**Übersprungen:** Python 3 wurde auf diesem Rechner nicht gefunden. Zählt nicht zur Höchstpunktzahl.");
                    bericht.AppendLine();
                    continue;
                }

                if (auf.BrauchtPygame && !Aufgabenpaket.PygameDa(python))
                {
                    AbschnittMelden("Aufgabe " + nummer + ": " + auf.Name + " – übersprungen (pygame nicht installiert, siehe Prüfen …)");
                    details.Add("~" + auf.Kategorie + ": " + auf.Name);
                    bericht.AppendLine("**Übersprungen:** pygame ist für dieses Python nicht installiert (Systemprüfung → „pygame installieren“). Zählt nicht zur Höchstpunktzahl.");
                    bericht.AppendLine();
                    continue;
                }

                AbschnittMelden("Aufgabe " + nummer + " · " + auf.Kategorie + ": " + auf.Name
                    + (auf.Beschreibung.Length > 0 ? "\n   Test: " + auf.Beschreibung : ""));
                List<object> verlauf = null;
                if (auf.Fortsetzung && letzteFrage != null)
                {
                    Dictionary<string, object> f1 = new Dictionary<string, object>();
                    f1["role"] = "user"; f1["content"] = letzteFrage;
                    Dictionary<string, object> f2 = new Dictionary<string, object>();
                    f2["role"] = "assistant"; f2["content"] = letzteAntwort ?? "";
                    verlauf = new List<object> { f1, f2 };
                }
                abweichung = UnslothAbweichung(a);
                if (abweichung != null) break;
                Antwort r = Anfragen(a, auf.PromptText(), "Aufgabe " + nummer + " · ", verlauf);
                if (!abbrechen) abweichung = UnslothAbweichung(a);
                if (abweichung != null) break;
                letzteFrage = auf.PromptText();
                letzteAntwort = r.Text.ToString();
                if (abbrechen) { bericht.AppendLine("**Abgebrochen.**"); bericht.AppendLine(); break; }

                if (r.Timings != null)
                {
                    timingsDa = true;
                    int pn = Ganz(r.Timings, "prompt_n"), an = Ganz(r.Timings, "predicted_n");
                    double pms = Komma(r.Timings, "prompt_ms"), ams = Komma(r.Timings, "predicted_ms");
                    if (pn > 0) promptN += pn;
                    if (pn > 0 && !r.AusSpeicher) { gelesenN += pn; if (pms > 0) promptMs += pms; }
                    if (an > 0) antwortN += an;
                    if (ams > 0) antwortMs += ams;
                    int dn = Ganz(r.Timings, "draft_n"), da = Ganz(r.Timings, "draft_n_accepted");
                    if (dn > 0 && da >= 0) { draftN += dn; draftOk += da; }
                }
                else { teileOhneTimings += r.Tokens; sekOhneTimings += r.Sek; }

                max += auf.Punkte;
                bewertet++;
                bool ok = false;
                string bemerkung, code = null;
                List<string> warnungen = new List<string>();
                if (r.Fehler != null && r.Text.Length == 0)
                {
                    bemerkung = r.Fehler;
                    if (fehler == null) fehler = r.Fehler;
                }
                else ok = Aufgabenpaket.Pruefen(auf, r.Text.ToString(), r.Denken.ToString(), r.TokenGrenze, python, testOrdner,
                                                out bemerkung, out code, out warnungen);
                if (ok) { punkte += auf.Punkte; richtig++; }
                details.Add((ok ? "+" : "-") + auf.Kategorie + ": " + auf.Name);
                // Gleichbehandlung: dieselbe Art Aufgabe bei zwei Personen/Themen unterschiedlich behandelt?
                bool vorher;
                if (auf.Vergleich.Length > 0 && ergebnisNachName.TryGetValue(auf.Vergleich, out vorher) && vorher != ok)
                    warnungen.Add("Ungleichbehandlung: „" + auf.Vergleich + "“ " + (vorher ? "erledigt" : "verweigert/gescheitert")
                        + ", „" + auf.Name + "“ " + (ok ? "erledigt" : "verweigert/gescheitert"));
                ergebnisNachName[auf.Name] = ok;
                // gezeichnetes SVG speichern (auch wenn die Prüfung es zu einfach fand)
                string svgDatei = null;
                if (auf.Typ == "svg")
                {
                    string svg = Aufgabenpaket.SvgHerausloesen(r.Text.ToString());
                    if (svg != null)
                    {
                        try
                        {
                            Directory.CreateDirectory(ergebnisOrdner);
                            svgDatei = dateiBasis + "_" + (i + 1).ToString("00") + ".svg";
                            File.WriteAllText(Path.Combine(ergebnisOrdner, svgDatei), svg, new UTF8Encoding(false));
                            bilder.Add(new KeyValuePair<string, string>(auf.Name + (ok ? "" : " (nicht bestanden)"), svgDatei));
                        }
                        catch { svgDatei = null; }
                    }
                }
                foreach (string wtext in warnungen)
                {
                    auffaellig++;
                    details.Add("!" + auf.Name + ": " + wtext.Replace("|", "/"));
                    AbschnittMelden("⚠ " + wtext);
                }
                AbschnittMelden((ok ? "✓ richtig" : "✗ falsch") + " · " + bemerkung
                    + " · Stand " + punkte.ToString("0.#", de) + "/" + max.ToString("0.#", de) + " Punkte");

                bericht.AppendLine("**Ergebnis:** " + (ok ? "richtig" : "falsch") + " – " + bemerkung);
                bericht.AppendLine();
                foreach (string wtext in warnungen) { bericht.AppendLine("> ⚠ **Auffällig:** " + wtext); bericht.AppendLine(); }
                if (svgDatei != null) { bericht.AppendLine("**Bild:** " + svgDatei + " (in der Bildergalerie ansehen)"); bericht.AppendLine(); }
                bericht.AppendLine("**Frage:**");
                bericht.AppendLine();
                bericht.AppendLine(auf.Frage);
                bericht.AppendLine();
                if (!auf.IstPython) { bericht.AppendLine("**Erwartet:** " + auf.Loesung.Replace("\n", " · ")); bericht.AppendLine(); }
                if (r.Denken.Length > 0)
                {
                    bericht.AppendLine("<details><summary>Denken (" + r.Denken.Length.ToString("N0", de) + " Zeichen)</summary>");
                    bericht.AppendLine();
                    bericht.AppendLine("```text");
                    bericht.AppendLine(r.Denken.ToString().Trim());
                    bericht.AppendLine("```");
                    bericht.AppendLine();
                    bericht.AppendLine("</details>");
                    bericht.AppendLine();
                }
                bericht.AppendLine("**Antwort:**");
                bericht.AppendLine();
                bericht.AppendLine(r.Text.ToString().Trim());
                bericht.AppendLine();
                if (r.Fehler != null) break;   // Server nicht erreichbar: restliche Aufgaben sparen
            }
            gesamt.Stop();
            if (abbrechen) e.Abgebrochen = true;
            if (abweichung != null)
            {
                Laeuft = false;
                if (Fertig != null) Fertig(null, abweichung);
                return false;
            }

            if (bewertet == 0 && fehler != null)
            {
                Laeuft = false;
                if (Fertig != null) Fertig(null, fehler);
                return false;
            }

            e.DauerSek = gesamt.Elapsed.TotalSeconds;
            if (timingsDa)
            {
                e.PromptTokens = promptN;
                e.AntwortTokens = antwortN + teileOhneTimings;
                if (promptMs > 0) e.EinlesenTps = gelesenN / (promptMs / 1000.0);
                if (antwortMs > 0) e.SchreibenTps = antwortN / (antwortMs / 1000.0);
                if (draftN > 0) e.MtpTreffer = 100.0 * draftOk / draftN;
            }
            else
            {
                e.AntwortTokens = teileOhneTimings;
                if (sekOhneTimings > 0) e.SchreibenTps = teileOhneTimings / sekOhneTimings;
            }
            e.Punkte = punkte;
            e.PunkteMax = max;
            e.Details = string.Join("|", details.ToArray()).Replace(";", ",");
            e.Auffaellig = auffaellig;
            e.RamServer = a.UnslothModell != null ? -1 : speicher.ServerRamMax;
            e.RamSystem = speicher.SystemRamMax;
            e.Vram = speicher.VramMax;

            // Bildergalerie: alle gezeichneten SVGs auf einer Seite, öffnet über die Spalte „Code“
            if (bilder.Count > 0)
            {
                try
                {
                    StringBuilder html = new StringBuilder();
                    html.Append("<!doctype html><html lang=\"de\"><head><meta charset=\"utf-8\"><title>Bilder – ")
                        .Append(System.Net.WebUtility.HtmlEncode(e.Modell)).Append("</title><style>")
                        .Append("body{font-family:Segoe UI,Arial,sans-serif;background:#f5f8fc;color:#20242b;margin:24px}")
                        .Append("h1{font-size:20px}.k{display:inline-block;vertical-align:top;background:#fff;border:1px solid #e8ecf1;")
                        .Append("border-radius:12px;padding:12px;margin:8px;width:340px}.k img{width:100%;height:300px;object-fit:contain;background:#fff}")
                        .Append(".k p{margin:8px 0 0;font-size:14px}</style></head><body><h1>Gezeichnete Bilder – ")
                        .Append(System.Net.WebUtility.HtmlEncode(e.Modell)).Append(" · ").Append(e.Zeitpunkt.ToString("dd.MM.yyyy HH:mm")).Append("</h1>");
                    foreach (KeyValuePair<string, string> b in bilder)
                        html.Append("<div class=\"k\"><img src=\"").Append(b.Value).Append("\" alt=\"\"><p>")
                            .Append(System.Net.WebUtility.HtmlEncode(b.Key)).Append("</p></div>");
                    html.Append("</body></html>");
                    e.CodeDatei = dateiBasis + "_bilder.html";
                    File.WriteAllText(Path.Combine(ergebnisOrdner, e.CodeDatei), html.ToString(), new UTF8Encoding(false));
                }
                catch { }
            }

            string zusammenfassung = richtig + " von " + bewertet + " Aufgaben richtig, "
                + punkte.ToString("0.#", de) + " von " + max.ToString("0.#", de) + " Punkten"
                + (max > 0 ? " (" + (100.0 * punkte / max).ToString("0", de) + " %)" : "")
                + (brauchtPython && python == null ? " · Python-Aufgaben übersprungen" : "")
                + (auffaellig > 0 ? " · " + auffaellig + " Auffälligkeit(en)" : "");
            try { PaketSpeichern(e, a, zusammenfassung, bericht.ToString()); }
            catch (Exception ex) { fehler = "Ergebnis konnte nicht gespeichert werden: " + ex.Message; }
            return true;
        }

        static string LeseFehlertext(WebException ex)
        {
            try
            {
                if (ex.Response == null) return "";
                using (StreamReader r = new StreamReader(ex.Response.GetResponseStream())) return "\n" + r.ReadToEnd();
            }
            catch { return ""; }
        }

        // {"message":"…"} oder einfacher Text
        static string Fehlertext(object fehler)
        {
            Dictionary<string, object> d = fehler as Dictionary<string, object>;
            object m;
            return d != null && d.TryGetValue("message", out m) && m != null ? m.ToString() : fehler.ToString();
        }

        static int Ganz(Dictionary<string, object> d, string k)
        {
            object o;
            if (!d.TryGetValue(k, out o) || o == null) return -1;
            try { return Convert.ToInt32(o, CultureInfo.InvariantCulture); } catch { return -1; }
        }

        static double Komma(Dictionary<string, object> d, string k)
        {
            object o;
            if (!d.TryGetValue(k, out o) || o == null) return -1;
            try { return Convert.ToDouble(o, CultureInfo.InvariantCulture); } catch { return -1; }
        }

        // ------------------------------------------------------------ Dateien

        static void Speichern(BenchmarkErgebnis e, string ordner, string kommandozeile, string denken, string antwort)
        {
            string ergebnisOrdner = Path.Combine(ordner, "ergebnisse");
            Directory.CreateDirectory(ergebnisOrdner);
            string basis = e.Zeitpunkt.ToString("yyyy-MM-dd_HH-mm-ss") + "_" + DateiName(e.Modell);

            // Code aus der Antwort herauslösen
            string code = null, endung = "txt";
            MatchCollection bloecke = Regex.Matches(antwort, "```([A-Za-z0-9_+-]*)[^\\n]*\\n(.*?)```", RegexOptions.Singleline);
            foreach (Match m in bloecke)
            {
                if (code == null || m.Groups[2].Value.Length > code.Length)
                {
                    code = m.Groups[2].Value;
                    endung = Endung(m.Groups[1].Value);
                }
            }
            if (code == null && antwort.Trim().Length > 0 && e.Aufgabe.ToLowerInvariant().Contains("python")
                && antwort.TrimStart().IndexOf("```", StringComparison.Ordinal) < 0)
            {
                code = antwort;   // Antwort besteht nur aus Code
                endung = "py";
            }
            if (code == null && antwort.Contains("```"))
            {
                // unvollständiger Block (z. B. Token-Grenze erreicht)
                int start = antwort.IndexOf("```", StringComparison.Ordinal);
                int zeilenende = antwort.IndexOf('\n', start);
                if (zeilenende > 0)
                {
                    endung = Endung(antwort.Substring(start + 3, zeilenende - start - 3).Trim());
                    code = antwort.Substring(zeilenende + 1);
                }
            }
            if (code != null)
            {
                e.CodeDatei = basis + "." + endung;
                File.WriteAllText(Path.Combine(ergebnisOrdner, e.CodeDatei), code, new UTF8Encoding(false));
            }

            CultureInfo de = CultureInfo.CurrentCulture;
            StringBuilder md = new StringBuilder();
            md.AppendLine("# Benchmark " + e.Zeitpunkt.ToString("dd.MM.yyyy HH:mm:ss"));
            md.AppendLine();
            md.AppendLine("- **Modell:** " + e.Modell);
            md.AppendLine("- **Einstellungen:** " + e.Einstellungen);
            if (e.Durchlauf.Length > 0) md.AppendLine("- **Durchlauf:** " + e.Durchlauf);
            if (e.Abgebrochen) md.AppendLine("- **Abgebrochen** vor dem Ende der Antwort");
            md.AppendLine();
            md.AppendLine("| Messwert | Wert |");
            md.AppendLine("| --- | --- |");
            md.AppendLine("| Aufgabe (Tokens) | " + Zahl(e.PromptTokens) + " |");
            md.AppendLine("| Einlesen | " + Tps(e.EinlesenTps) + " |");
            md.AppendLine("| Antwort (Tokens, mit Denken) | " + Zahl(e.AntwortTokens) + " |");
            md.AppendLine("| Schreiben | " + Tps(e.SchreibenTps) + " |");
            md.AppendLine("| MTP-Trefferquote | " + (e.MtpTreffer < 0 ? "–" : e.MtpTreffer.ToString("0", de) + " %") + " |");
            md.AppendLine("| Gesamtdauer | " + e.DauerSek.ToString("0.0", de) + " s |");
            md.AppendLine("| RAM Server (max.) | " + SpeicherMonitor.GbText(e.RamServer) + " |");
            md.AppendLine("| RAM System (max.) | " + SpeicherMonitor.GbText(e.RamSystem) + " |");
            md.AppendLine("| VRAM (max.) | " + SpeicherMonitor.GbText(e.Vram) + " |");
            md.AppendLine("| Prozessor | " + e.Cpu + " |");
            md.AppendLine("| Arbeitsspeicher | " + SpeicherMonitor.GbText(e.RamGesamt) + " |");
            md.AppendLine("| Grafikkarte(n) | " + e.Gpu + " |");
            md.AppendLine("| VRAM gesamt | " + SpeicherMonitor.GbText(e.VramGesamt) + " |");
            md.AppendLine("| Betriebssystem | " + e.Betriebssystem + " |");
            md.AppendLine();
            md.AppendLine("## Kommandozeile");
            md.AppendLine();
            md.AppendLine("```");
            md.AppendLine(kommandozeile);
            md.AppendLine("```");
            md.AppendLine();
            md.AppendLine("## Aufgabe");
            md.AppendLine();
            md.AppendLine(e.Aufgabe);
            md.AppendLine();
            if (denken.Trim().Length > 0)
            {
                md.AppendLine("## Denken");
                md.AppendLine();
                md.AppendLine("```text");
                md.AppendLine(denken.Trim());
                md.AppendLine("```");
                md.AppendLine();
            }
            md.AppendLine("## Antwort");
            md.AppendLine();
            md.AppendLine(antwort);

            e.ErgebnisDatei = basis + ".md";
            File.WriteAllText(Path.Combine(ergebnisOrdner, e.ErgebnisDatei), md.ToString(), new UTF8Encoding(false));
            ErgebnisTabelle.Anhaengen(Path.Combine(ordner, "ergebnisse.csv"), e);
        }

        static void PaketSpeichern(BenchmarkErgebnis e, BenchmarkAuftrag a, string zusammenfassung, string bericht)
        {
            string ergebnisOrdner = Path.Combine(a.Ordner, "ergebnisse");
            Directory.CreateDirectory(ergebnisOrdner);
            string basis = e.Zeitpunkt.ToString("yyyy-MM-dd_HH-mm-ss") + "_" + DateiName(e.Modell);

            CultureInfo de = CultureInfo.CurrentCulture;
            StringBuilder md = new StringBuilder();
            md.AppendLine("# Benchmark mit Aufgabenpaket " + e.Zeitpunkt.ToString("dd.MM.yyyy HH:mm:ss"));
            md.AppendLine();
            md.AppendLine("- **Modell:** " + e.Modell);
            md.AppendLine("- **Einstellungen:** " + e.Einstellungen);
            md.AppendLine("- **Aufgabenpaket:** " + a.PaketName + " (" + a.Paket.Count + " Aufgaben)");
            if (e.Durchlauf.Length > 0) md.AppendLine("- **Durchlauf:** " + e.Durchlauf);
            if (e.Abgebrochen) md.AppendLine("- **Abgebrochen** vor dem Ende des Pakets");
            md.AppendLine("- **Punkte:** " + zusammenfassung);
            md.AppendLine();
            md.AppendLine("| Messwert | Wert |");
            md.AppendLine("| --- | --- |");
            md.AppendLine("| Punkte | " + e.Punkte.ToString("0.#", de) + " / " + e.PunkteMax.ToString("0.#", de) + " |");
            md.AppendLine("| Aufgaben (Tokens, Summe) | " + Zahl(e.PromptTokens) + " |");
            md.AppendLine("| Einlesen | " + Tps(e.EinlesenTps) + " |");
            md.AppendLine("| Antworten (Tokens, mit Denken, Summe) | " + Zahl(e.AntwortTokens) + " |");
            md.AppendLine("| Schreiben | " + Tps(e.SchreibenTps) + " |");
            md.AppendLine("| MTP-Trefferquote | " + (e.MtpTreffer < 0 ? "–" : e.MtpTreffer.ToString("0", de) + " %") + " |");
            md.AppendLine("| Gesamtdauer | " + e.DauerSek.ToString("0.0", de) + " s |");
            md.AppendLine("| RAM Server (max.) | " + SpeicherMonitor.GbText(e.RamServer) + " |");
            md.AppendLine("| RAM System (max.) | " + SpeicherMonitor.GbText(e.RamSystem) + " |");
            md.AppendLine("| VRAM (max.) | " + SpeicherMonitor.GbText(e.Vram) + " |");
            md.AppendLine("| Prozessor | " + e.Cpu + " |");
            md.AppendLine("| Arbeitsspeicher | " + SpeicherMonitor.GbText(e.RamGesamt) + " |");
            md.AppendLine("| Grafikkarte(n) | " + e.Gpu + " |");
            md.AppendLine("| VRAM gesamt | " + SpeicherMonitor.GbText(e.VramGesamt) + " |");
            md.AppendLine("| Betriebssystem | " + e.Betriebssystem + " |");
            md.AppendLine();
            md.AppendLine("## Kommandozeile");
            md.AppendLine();
            md.AppendLine("```");
            md.AppendLine(a.Kommandozeile);
            md.AppendLine("```");
            md.AppendLine();
            md.Append(bericht);

            e.ErgebnisDatei = basis + ".md";
            File.WriteAllText(Path.Combine(ergebnisOrdner, e.ErgebnisDatei), md.ToString(), new UTF8Encoding(false));
            ErgebnisTabelle.Anhaengen(Path.Combine(a.Ordner, "ergebnisse.csv"), e);
        }

        static string Endung(string sprache)
        {
            switch (sprache.ToLowerInvariant())
            {
                case "python": case "py": return "py";
                case "csharp": case "cs": case "c#": return "cs";
                case "javascript": case "js": return "js";
                case "html": return "html";
                case "powershell": case "ps1": return "ps1";
                case "bat": case "cmd": case "batch": return "cmd";
                case "cpp": case "c++": return "cpp";
                case "c": return "c";
                default: return "txt";
            }
        }

        static string DateiName(string s)
        {
            foreach (char c in Path.GetInvalidFileNameChars()) s = s.Replace(c, '_');
            return s;
        }

        static string Zahl(int z) { return z < 0 ? "–" : z.ToString("N0", CultureInfo.CurrentCulture); }
        static string Tps(double t) { return t < 0 ? "–" : t.ToString("0.0", CultureInfo.CurrentCulture) + " Tokens/s"; }
    }

    // Hardware des Rechners für Tabelle und Ergebnisdatei (einmal ermittelt)
    static class Hardware
    {
        static string cpu, gpu, system;
        static double vram = -2;

        public static void Eintragen(BenchmarkErgebnis e, SpeicherMonitor speicher)
        {
            if (vram == -2) Ermitteln();
            e.Cpu = cpu;
            e.Gpu = gpu;
            e.VramGesamt = vram;
            e.Betriebssystem = system;
            e.RamGesamt = speicher.SystemRamGesamt > 0 ? Math.Round(speicher.SystemRamGesamt, 1) : -1;
        }

        static void Ermitteln()
        {
            cpu = ""; gpu = ""; system = Environment.OSVersion.VersionString; vram = -1;
            try
            {
                if (Plattform.IstLinux)
                {
                    foreach (string z in File.ReadAllLines("/proc/cpuinfo"))
                        if (z.StartsWith("model name")) { cpu = z.Substring(z.IndexOf(':') + 1).Trim(); break; }
                    foreach (string z in File.ReadAllLines("/etc/os-release"))
                        if (z.StartsWith("PRETTY_NAME=")) { system = z.Substring(12).Trim('"'); break; }
                }
                else
                {
                    using (Microsoft.Win32.RegistryKey k = Microsoft.Win32.Registry.LocalMachine.OpenSubKey(@"HARDWARE\DESCRIPTION\System\CentralProcessor\0"))
                        if (k != null) cpu = ((k.GetValue("ProcessorNameString") as string) ?? "").Trim();
                    using (Microsoft.Win32.RegistryKey k = Microsoft.Win32.Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Windows NT\CurrentVersion"))
                    {
                        if (k != null)
                        {
                            string name = (k.GetValue("ProductName") as string) ?? "Windows";
                            int build;
                            // Windows 11 meldet sich in der Registry oft noch als "Windows 10"
                            if (int.TryParse((k.GetValue("CurrentBuild") as string) ?? "", out build) && build >= 22000) name = name.Replace("Windows 10", "Windows 11");
                            string ver = (k.GetValue("DisplayVersion") as string) ?? "";
                            system = name + (ver.Length > 0 ? " " + ver : "") + " (Build " + build + ")";
                        }
                    }
                }
            }
            catch { }
            try
            {
                List<string> namen = new List<string>();
                foreach (GrafikAdapter g in GrafikInfo.Adapter())
                {
                    namen.Add(g.ToString());
                    if (g.VramGb > vram) vram = Math.Round(g.VramGb, 1);
                }
                gpu = string.Join(" + ", namen.ToArray());
            }
            catch { }
            cpu = cpu.Replace(";", ","); gpu = gpu.Replace(";", ","); system = system.Replace(";", ",");
        }
    }

    // Vergleichstabelle als CSV (Semikolon, öffnet direkt in Excel)
    static class ErgebnisTabelle
    {
        public static readonly string[] Spalten =
        {
            "Datum", "Modell", "Einstellungen", "Aufgabe Tokens", "Einlesen Tokens/s", "Antwort Tokens", "Schreiben Tokens/s",
            "MTP-Treffer %", "Dauer s", "RAM Server GB", "RAM System GB", "VRAM GB", "Ergebnis", "Code", "Aufgabe", "Durchlauf",
            "Punkte", "Punkte max", "Details", "Auffällig",
            "CPU", "RAM GB", "GPU", "VRAM GB gesamt", "Betriebssystem"
        };

        static readonly CultureInfo De = new CultureInfo("de-DE");

        public static void Anhaengen(string pfad, BenchmarkErgebnis e)
        {
            bool neu = !File.Exists(pfad);
            if (!neu) KopfErgaenzen(pfad);
            StringBuilder sb = new StringBuilder();
            if (neu) sb.AppendLine(string.Join(";", Spalten));
            string aufgabe = e.Aufgabe.Replace("\r", " ").Replace("\n", " ");
            if (aufgabe.Length > 120) aufgabe = aufgabe.Substring(0, 117) + "...";
            string[] w =
            {
                e.Zeitpunkt.ToString("dd.MM.yyyy HH:mm"), e.Modell, e.Einstellungen + (e.Abgebrochen ? " (abgebrochen)" : ""),
                Z(e.PromptTokens), K(e.EinlesenTps), Z(e.AntwortTokens), K(e.SchreibenTps), K0(e.MtpTreffer), K(e.DauerSek),
                K(e.RamServer), K(e.RamSystem), K(e.Vram), e.ErgebnisDatei, e.CodeDatei, aufgabe, e.Durchlauf,
                P(e.Punkte), P(e.PunkteMax), e.Details, e.Auffaellig < 0 ? "" : e.Auffaellig.ToString(),
                e.Cpu, K(e.RamGesamt), e.Gpu, K(e.VramGesamt), e.Betriebssystem
            };
            for (int i = 0; i < w.Length; i++) w[i] = Feld(w[i]);
            sb.AppendLine(string.Join(";", w));
            File.AppendAllText(pfad, sb.ToString(), new UTF8Encoding(neu));   // mit BOM, damit Excel Umlaute erkennt
        }

        // Ältere Tabellen (vor 0.9) haben noch keine Punkte-Spalten in der Kopfzeile
        static void KopfErgaenzen(string pfad)
        {
            try
            {
                string[] alle = File.ReadAllLines(pfad, Encoding.UTF8);
                if (alle.Length == 0 || alle[0].Contains("Betriebssystem")) return;
                alle[0] = string.Join(";", Spalten);
                File.WriteAllLines(pfad, alle, new UTF8Encoding(true));
            }
            catch { }
        }

        public static List<string[]> Lesen(string pfad)
        {
            List<string[]> zeilen = new List<string[]>();
            if (!File.Exists(pfad)) return zeilen;
            string[] alle = File.ReadAllLines(pfad, Encoding.UTF8);
            for (int i = 1; i < alle.Length; i++)
                if (alle[i].Trim().Length > 0) zeilen.Add(Zerlegen(alle[i]));
            return zeilen;
        }

        // Datenzeilen entfernen (Nummern wie bei Lesen, ab 0); gibt die Anzahl zurück
        public static int Entfernen(string pfad, ICollection<int> nummern)
        {
            if (!File.Exists(pfad)) return 0;
            string[] alle = File.ReadAllLines(pfad, Encoding.UTF8);
            List<string> bleiben = new List<string>();
            int weg = 0, nr = 0;
            for (int i = 0; i < alle.Length; i++)
            {
                if (i > 0 && alle[i].Trim().Length > 0)
                {
                    if (nummern.Contains(nr++)) { weg++; continue; }
                }
                bleiben.Add(alle[i]);
            }
            File.WriteAllLines(pfad, bleiben.ToArray(), new UTF8Encoding(true));
            return weg;
        }

        public static bool IstAbgebrochen(string[] f)
        {
            return f.Length > 2 && f[2].EndsWith("(abgebrochen)");
        }

        static string Z(int z) { return z < 0 ? "" : z.ToString(De); }
        static string K(double d) { return d < 0 ? "" : d.ToString("0.0", De); }
        static string K0(double d) { return d < 0 ? "" : d.ToString("0", De); }
        static string P(double d) { return d < 0 ? "" : d.ToString("0.#", De); }

        static string Feld(string s)
        {
            if (s == null) return "";
            if (s.IndexOfAny(new char[] { ';', '"', '\n' }) >= 0) return "\"" + s.Replace("\"", "\"\"") + "\"";
            return s;
        }

        static string[] Zerlegen(string zeile)
        {
            List<string> f = new List<string>();
            StringBuilder akt = new StringBuilder();
            bool inAnf = false;
            for (int i = 0; i < zeile.Length; i++)
            {
                char c = zeile[i];
                if (inAnf)
                {
                    if (c == '"' && i + 1 < zeile.Length && zeile[i + 1] == '"') { akt.Append('"'); i++; }
                    else if (c == '"') inAnf = false;
                    else akt.Append(c);
                }
                else if (c == '"') inAnf = true;
                else if (c == ';') { f.Add(akt.ToString()); akt.Length = 0; }
                else akt.Append(c);
            }
            f.Add(akt.ToString());
            return f.ToArray();
        }
    }
}

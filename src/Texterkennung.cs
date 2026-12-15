// Texterkennung.cs
// Texterkennung (OCR) für gescannte PDFs im Nachschlagewerk, nur im Starter:
//   pdftoppm (aus Poppler) macht aus jeder Seite ein Bild, Tesseract liest den Text daraus (Deutsch + Englisch).
//   Jede erkannte Seite landet sofort im Zwischenspeicher (Tabelle ocr in nachschlagewerk.db, Schlüssel
//   Dateiname + Größe). Abbrechen, Starter schließen, „Neu aufbauen“ oder Verschieben der Datei verlieren
//   nichts: bereits erkannte Seiten werden nie ein zweites Mal erkannt.
// Installation unter Windows: Tesseract-Installer (UB Mannheim, über GitHub) still nach werkzeuge\tesseract,
// Sprachdaten deu/eng nach werkzeuge\tessdata.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;

namespace ModellStarter
{
    static class Texterkennung
    {
        public static readonly string[] Sprachen = { "deu", "eng" };

        static string Ordner(string programmOrdner, string name) { return Path.Combine(Path.Combine(programmOrdner, "werkzeuge"), name); }

        // tesseract(.exe): neben dem Starter, üblicher Installationsort, Suchpfad
        public static string TesseractFinden(string programmOrdner)
        {
            string exe = Plattform.Exe("tesseract");
            List<string> orte = new List<string>();
            orte.Add(Path.Combine(Ordner(programmOrdner, "tesseract"), exe));
            if (!Plattform.IstLinux)
            {
                foreach (string v in new string[] { "ProgramFiles", "ProgramW6432", "LOCALAPPDATA" })
                {
                    string b = Environment.GetEnvironmentVariable(v);
                    if (!string.IsNullOrEmpty(b)) { orte.Add(Path.Combine(Path.Combine(b, "Tesseract-OCR"), exe)); orte.Add(Path.Combine(Path.Combine(Path.Combine(b, "Programs"), "Tesseract-OCR"), exe)); }
                }
            }
            else orte.Add("/usr/bin/tesseract");
            foreach (string o in orte) if (File.Exists(o)) return o;
            return Plattform.ImSuchpfad(exe);
        }

        // eigener Sprachordner (werkzeuge\tessdata), wenn dort Deutsch liegt; sonst null = Tesseract-Standard
        public static string TessdataFinden(string programmOrdner)
        {
            string d = Ordner(programmOrdner, "tessdata");
            return File.Exists(Path.Combine(d, "deu.traineddata")) ? d : null;
        }

        public static string PdftoppmFinden(string pdftotext)
        {
            if (string.IsNullOrEmpty(pdftotext)) return null;
            string p = Path.Combine(Path.GetDirectoryName(pdftotext), Plattform.Exe("pdftoppm"));
            if (File.Exists(p)) return p;
            return Plattform.ImSuchpfad(Plattform.Exe("pdftoppm"));
        }

        // Kann Tesseract Deutsch? Liefert null, wenn alles bereit ist, sonst was fehlt
        public static string Pruefen(string programmOrdner, string pdftotext, out string beschreibung)
        {
            beschreibung = "";
            string exe = TesseractFinden(programmOrdner);
            if (exe == null) return "Tesseract fehlt";
            if (PdftoppmFinden(pdftotext) == null) return "pdftoppm fehlt (gehört zum PDF-Werkzeug)";
            string tessdata = TessdataFinden(programmOrdner);
            string aus;
            int rc = Ausfuehren(exe, "--list-langs" + (tessdata != null ? " --tessdata-dir " + Zitat(tessdata) : ""), 20000, out aus);
            if (rc != 0 && aus.Length == 0) return "Tesseract startet nicht";
            bool deu = Regex.IsMatch(aus, @"(?m)^\s*deu\s*$");
            string version = "";
            string v;
            if (Ausfuehren(exe, "--version", 20000, out v) >= 0)
            {
                Match m = Regex.Match(v, @"tesseract\s+v?(\d+\.\d+(\.\d+)?)", RegexOptions.IgnoreCase);
                if (m.Success) version = " " + m.Groups[1].Value;
            }
            beschreibung = "Tesseract" + version + (deu ? ", Deutsch" : "");
            if (!deu) return "Deutsche Sprachdaten fehlen";
            return null;
        }

        static string Zitat(string s) { return "\"" + s + "\""; }

        // Programm ohne Fenster ausführen, Ausgabe (UTF-8) sammeln. -1 = Zeit abgelaufen, -2 = nicht startbar
        static int Ausfuehren(string exe, string args, int wartenMs, out string ausgabe)
        {
            ausgabe = "";
            try
            {
                ProcessStartInfo psi = new ProcessStartInfo(exe, args);
                psi.UseShellExecute = false;
                psi.CreateNoWindow = true;
                psi.RedirectStandardOutput = true;
                psi.RedirectStandardError = true;
                psi.StandardOutputEncoding = Encoding.UTF8;
                psi.StandardErrorEncoding = Encoding.UTF8;
                psi.EnvironmentVariables["OMP_THREAD_LIMIT"] = "1";   // mehrere Seiten parallel statt Threads je Seite
                using (Process p = Process.Start(psi))
                {
                    System.Threading.Tasks.Task<string> fehler = p.StandardError.ReadToEndAsync();
                    string o = p.StandardOutput.ReadToEnd();
                    if (!p.WaitForExit(wartenMs)) { try { p.Kill(); } catch { } ausgabe = o; return -1; }
                    p.WaitForExit();
                    ausgabe = o + (o.Length == 0 ? fehler.Result : "");
                    if (p.ExitCode != 0 && o.Length > 0) ausgabe = o + "\n" + fehler.Result;
                    return p.ExitCode;
                }
            }
            catch (Exception ex) { ausgabe = ex.Message; return -2; }
        }

        // ---------------------------------------------------------------- eine Seite erkennen

        static string SeiteErkennen(string pdftoppm, string tesseract, string tessdata, string pdf, int seite, string sprachen)
        {
            string basis = Path.Combine(Path.GetTempPath(), "nsw-ocr-" + Guid.NewGuid().ToString("N"));
            string bild = basis + ".png";
            try
            {
                string aus;
                int rc = Ausfuehren(pdftoppm, "-r 300 -gray -png -f " + seite + " -l " + seite + " -singlefile " + Zitat(pdf) + " " + Zitat(basis), 300000, out aus);
                if (rc != 0 || !File.Exists(bild)) throw new Exception("Seite " + seite + " ließ sich nicht als Bild ausgeben. " + aus.Trim());
                rc = Ausfuehren(tesseract, Zitat(bild) + " stdout -l " + sprachen + (tessdata != null ? " --tessdata-dir " + Zitat(tessdata) : ""), 600000, out aus);
                if (rc != 0) throw new Exception("Texterkennung auf Seite " + seite + " ging nicht. " + aus.Trim());
                bool ohne;
                return Bibliothek.SeitenAusText(aus.Replace("\f", "\n"), out ohne)[0];
            }
            finally { try { File.Delete(bild); } catch { } }
        }

        // ---------------------------------------------------------------- alle gescannten PDFs

        class Dok
        {
            public long Id, Groesse, Zeit;
            public string Anzeige, Pfad, Schluessel, Kopie;
            public string[] Seiten;
            public int Offen;
        }

        // Erkennt alle PDFs ohne Text im Index. Liefert eine Zusammenfassung.
        public static string Lauf(string programmOrdner, string index, string ordner, string pdftotext, Bibliothek.Fortschritt f, Func<bool> abbrechen)
        {
            string tesseract = TesseractFinden(programmOrdner);
            string pdftoppm = PdftoppmFinden(pdftotext);
            string tessdata = TessdataFinden(programmOrdner);
            if (tesseract == null || pdftoppm == null) return "Texterkennung nicht eingerichtet.";
            string sprachen = "deu+eng";
            string liste;
            if (Ausfuehren(tesseract, "--list-langs" + (tessdata != null ? " --tessdata-dir " + Zitat(tessdata) : ""), 20000, out liste) >= 0
                && !Regex.IsMatch(liste, @"(?m)^\s*eng\s*$")) sprachen = "deu";

            f.Neu("Texterkennung bereitet vor", true);
            List<Dok> doks = new List<Dok>();
            using (SqlDb db = Bibliothek.Oeffnen(index))
            {
                db.Abfrage("SELECT id, pfad, groesse, zeit, seiten FROM dokumente WHERE ohne_text = 1 AND ocr = 0 AND extern = 0 AND (fehler IS NULL OR fehler = '') AND pfad LIKE '%.pdf' ORDER BY pfad",
                    delegate(SqlDb.SqlZeile z)
                    {
                        Dok d = new Dok();
                        d.Id = z.Zahl(0); d.Anzeige = z.Text(1); d.Groesse = z.Zahl(2); d.Zeit = z.Zahl(3);
                        d.Seiten = new string[Math.Max(1, (int)z.Zahl(4))];
                        d.Pfad = Path.Combine(ordner, d.Anzeige);
                        d.Schluessel = Bibliothek.OcrSchluessel(d.Pfad, d.Groesse);
                        doks.Add(d);
                        return true;
                    });
                if (doks.Count == 0) return null;
                Bibliothek.MetaSetzen(db, "unterbrochen", "1");   // Starter mittendrin geschlossen: beim nächsten Start weiter
                // schon erkannte Seiten aus dem Zwischenspeicher
                foreach (Dok d in doks)
                {
                    db.Abfrage("SELECT seite, text FROM ocr WHERE schluessel = ?", delegate(SqlDb.SqlZeile z)
                    {
                        int s = (int)z.Zahl(0);
                        if (s >= 1 && s <= d.Seiten.Length) d.Seiten[s - 1] = z.Text(1);
                        return true;
                    }, d.Schluessel);
                }
            }

            // Aufträge: je fehlende Seite einer
            List<KeyValuePair<Dok, int>> auftraege = new List<KeyValuePair<Dok, int>>();
            List<Dok> fertigeDoks = new List<Dok>();
            foreach (Dok d in doks)
            {
                for (int i = 0; i < d.Seiten.Length; i++) if (d.Seiten[i] == null) { auftraege.Add(new KeyValuePair<Dok, int>(d, i + 1)); d.Offen++; }
                if (d.Offen == 0) fertigeDoks.Add(d);
            }
            f.Neu("Texterkennung", true);
            Interlocked.Exchange(ref f.DateienGesamt, doks.Count);
            Interlocked.Exchange(ref f.SeitenGesamt, auftraege.Count);

            object sperre = new object();
            int fehler = 0, erkannt = 0, naechster = 0;
            List<string> fehlerListe = new List<string>();
            int threads = Math.Max(1, Math.Min(8, Environment.ProcessorCount / 2));
            using (SqlDb db = Bibliothek.Oeffnen(index))
            {
                // Dokument fertig: Seiten in den Index übernehmen
                Action<Dok> abschliessen = delegate(Dok d)
                {
                    try
                    {
                        string[] s;
                        lock (sperre) s = (string[])d.Seiten.Clone();
                        int zeichen = 0;
                        for (int i = 0; i < s.Length; i++) { if (s[i] == null) s[i] = ""; zeichen += s[i].Length; }
                        lock (db) Bibliothek.DokumentUebernehmen(db, d.Anzeige, d.Groesse, d.Zeit, s, zeichen < 15 * s.Length);
                        lock (sperre) erkannt++;
                    }
                    catch (Exception ex) { lock (sperre) { fehler++; if (fehlerListe.Count < 10) fehlerListe.Add(d.Anzeige + ": " + ex.Message); } }
                    finally { if (d.Kopie != null) { try { File.Delete(d.Kopie); } catch { } d.Kopie = null; } }
                    Interlocked.Increment(ref f.DateienFertig);
                };
                foreach (Dok d in fertigeDoks) abschliessen(d);

                List<Thread> arbeiter = new List<Thread>();
                for (int t = 0; t < threads; t++)
                {
                    Thread th = new Thread(delegate()
                    {
                        while (true)
                        {
                            KeyValuePair<Dok, int> a;
                            string pdf;
                            if (abbrechen()) return;   // bei Pause hier warten, nicht in der Sperre (sonst warten die anderen Arbeiter mit gespeicherten Ergebnissen)
                            lock (sperre)
                            {
                                if (naechster >= auftraege.Count || abbrechen()) return;
                                a = auftraege[naechster++];
                                Dok d0 = a.Key;
                                // sehr lange Pfade: einmal je Dokument unter kurzem Namen kopieren
                                if (d0.Kopie == null && d0.Pfad.Length >= 240)
                                {
                                    try
                                    {
                                        d0.Kopie = Path.Combine(Path.GetTempPath(), "nsw-ocr-" + Guid.NewGuid().ToString("N") + ".pdf");
                                        File.Copy(Bibliothek.Lang(d0.Pfad), d0.Kopie, true);
                                    }
                                    catch { d0.Kopie = null; }
                                }
                                pdf = d0.Kopie ?? d0.Pfad;
                            }
                            Dok d = a.Key;
                            f.Datei = d.Anzeige + ", Seite " + a.Value + " von " + d.Seiten.Length;
                            string text;
                            try { text = SeiteErkennen(pdftoppm, tesseract, tessdata, pdf, a.Value, sprachen); }
                            catch (Exception ex)
                            {
                                if (abbrechen()) return;
                                text = "";   // leer merken, sonst würde die Seite bei jedem Lauf wieder versucht
                                lock (sperre) { fehler++; if (fehlerListe.Count < 10) fehlerListe.Add(d.Anzeige + ": " + ex.Message); }
                            }
                            try { lock (db) db.Ausfuehren("INSERT OR REPLACE INTO ocr(schluessel, seite, text) VALUES (?,?,?)", d.Schluessel, a.Value, text); }
                            catch { }
                            Interlocked.Increment(ref f.SeitenFertig);
                            bool fertig;
                            lock (sperre) { d.Seiten[a.Value - 1] = text; d.Offen--; fertig = d.Offen == 0; }
                            if (fertig) abschliessen(d);
                        }
                    });
                    th.IsBackground = true;
                    th.Start();
                    arbeiter.Add(th);
                }
                foreach (Thread th in arbeiter) th.Join();
                foreach (Dok d in doks) if (d.Kopie != null) { try { File.Delete(d.Kopie); } catch { } }
                Bibliothek.MetaSetzen(db, "stand", DateTime.UtcNow.Ticks.ToString(System.Globalization.CultureInfo.InvariantCulture));
                Bibliothek.MetaSetzen(db, "unterbrochen", "0");
                Bibliothek.GescanntSchreiben(db, index, ordner);
                long nochOhne = db.Zahl("SELECT COUNT(*) FROM dokumente WHERE ohne_text = 1 AND ocr = 1");
                StringBuilder sb = new StringBuilder();
                if (abbrechen())
                    sb.Append("Texterkennung abgebrochen nach " + Bibliothek.Zahl(Interlocked.Read(ref f.SeitenFertig)) + " von " + Bibliothek.Zahl(auftraege.Count)
                        + " Seiten. Erkannte Seiten sind gespeichert, „Indexieren“ macht dort weiter.");
                else
                {
                    sb.Append("Texterkennung fertig: " + Bibliothek.Zahl(erkannt) + " gescannte PDF(s) sind jetzt durchsuchbar (" + Bibliothek.Zahl(auftraege.Count) + " Seiten neu erkannt).");
                    if (nochOhne > 0) sb.Append("\n" + Bibliothek.Zahl(nochOhne) + " PDF(s) haben auch nach der Texterkennung kaum Text (z. B. nur Zeichnungen).");
                }
                if (fehler > 0) sb.Append("\n" + fehler + " Seite(n) oder Datei(en) gingen nicht:\n" + string.Join("\n", fehlerListe.ToArray()) + (fehler > fehlerListe.Count ? "\n…" : ""));
                return sb.ToString();
            }
        }

        // ---------------------------------------------------------------- Installation (Windows)

        public static string Installieren(string programmOrdner, Action<string> status)
        {
            if (Plattform.IstLinux)
                throw new Exception("Unter Linux bitte die Pakete „tesseract-ocr“ und „tesseract-ocr-deu“ über die Paketverwaltung installieren (oder einrichten.sh noch einmal ausführen, siehe EINRICHTUNG-LINUX.txt).");
            string ziel = Ordner(programmOrdner, "tesseract");
            string exe = TesseractFinden(programmOrdner);
            string tmp = Path.Combine(Path.GetTempPath(), "tesseract-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(tmp);
            try
            {
                if (exe == null)
                {
                    status("Sucht den Tesseract-Installer …");
                    string url = InstallerFinden();
                    string datei = Path.Combine(tmp, url.Substring(url.LastIndexOf('/') + 1));
                    Netz.Herunterladen(url, datei, "Tesseract", status);
                    status("Installiert Tesseract nach " + ziel + " … Windows fragt eventuell nach Administrator-Rechten, bitte mit „Ja“ bestätigen.");
                    Directory.CreateDirectory(ziel);
                    // NSIS-Installer: /S = ohne Rückfragen, /D = Zielordner (muss am Ende stehen, ohne Anführungszeichen)
                    ProcessStartInfo psi = new ProcessStartInfo(datei, "/S /D=" + ziel);
                    psi.UseShellExecute = true;
                    psi.Verb = "runas";
                    try
                    {
                        using (Process p = Process.Start(psi))
                        {
                            if (!p.WaitForExit(600000)) throw new Exception("Der Installer braucht zu lange.");
                        }
                    }
                    catch (System.ComponentModel.Win32Exception) { throw new Exception("Installation abgelehnt (Administrator-Rechte nicht bestätigt)."); }
                    exe = TesseractFinden(programmOrdner);
                    if (exe == null) throw new Exception("Tesseract ist nach der Installation nicht zu finden.");
                }
                // Sprachdaten (Standardmodelle, gute Balance aus Genauigkeit und Tempo)
                string td = Ordner(programmOrdner, "tessdata");
                Directory.CreateDirectory(td);
                foreach (string sp in Sprachen)
                {
                    string f = Path.Combine(td, sp + ".traineddata");
                    if (File.Exists(f) && new FileInfo(f).Length > 100000) continue;
                    string teil = f + ".laden";
                    Netz.Herunterladen("https://raw.githubusercontent.com/tesseract-ocr/tessdata/main/" + sp + ".traineddata", teil, "Sprachdaten " + (sp == "deu" ? "Deutsch" : "Englisch"), status);
                    if (File.Exists(f)) File.Delete(f);
                    File.Move(teil, f);
                }
                string beschreibung;
                string fehlt = Pruefen(programmOrdner, Bibliothek.PdftotextFinden(programmOrdner), out beschreibung);
                if (fehlt != null) throw new Exception(fehlt + ".");
                return "Texterkennung eingerichtet (" + beschreibung + ", " + exe + ").";
            }
            finally { try { Directory.Delete(tmp, true); } catch { } }
        }

        // Neuester 64-Bit-Installer: erst GitHub (tesseract-ocr/tesseract), sonst Download-Seite der UB Mannheim
        static string InstallerFinden()
        {
            Regex muster = new Regex("\"browser_download_url\"\\s*:\\s*\"([^\"]+tesseract-ocr-w64-setup-[^\"]+\\.exe)\"", RegexOptions.IgnoreCase);
            try
            {
                string json = Netz.TextLaden("https://api.github.com/repos/tesseract-ocr/tesseract/releases?per_page=20");
                Match m = muster.Match(json);
                if (m.Success) return m.Groups[1].Value;
            }
            catch { }
            try
            {
                string seite = Netz.TextLaden("https://digi.bib.uni-mannheim.de/tesseract/");
                string beste = null;
                foreach (Match m in Regex.Matches(seite, "tesseract-ocr-w64-setup-(v?[0-9][0-9a-z.\\-]*)\\.exe", RegexOptions.IgnoreCase))
                    if (beste == null || string.CompareOrdinal(m.Value.Replace("setup-v", "setup-"), beste.Replace("setup-v", "setup-")) > 0) beste = m.Value;
                if (beste != null) return "https://digi.bib.uni-mannheim.de/tesseract/" + beste;
            }
            catch { }
            throw new Exception("Kein Tesseract-Installer gefunden. Bitte von github.com/UB-Mannheim/tesseract/wiki laden und nach " + "werkzeuge\\tesseract installieren.");
        }
    }
}

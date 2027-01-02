// Bibliothek.cs
// Nachschlagewerk: ein Ordner mit PDFs (Normen, Fachliteratur …) wird seitenweise gelesen und als
// Volltext-Index auf der Festplatte gespeichert (SQLite FTS5, nachschlagewerk\nachschlagewerk.db).
// Auch sehr große Sammlungen (viele GB) brauchen kaum Arbeitsspeicher. Claude Code durchsucht den Index
// über nachschlagewerk.exe (MCP-Server). Wird im Starter und im MCP-Server verwendet, daher nur mit
// Sqlite.cs als Abhängigkeit.
// PDF -> Text mit pdftotext (Poppler), unter Windows per Knopf geladen; gescannte PDFs per Texterkennung
// (Texterkennung.cs, nur im Starter).

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;

namespace ModellStarter
{
    class BibTreffer
    {
        public long Id;             // Seite im Index
        public string Datei = "";   // Anzeigepfad (relativ zum Bibliotheksordner, Nachträge mit vollem Pfad)
        public int Seite;
        public double Wert;
        public string Auszug = "";
    }

    class BibDokument
    {
        public long Id;
        public string Anzeige = "";
        public int Seiten;
        public bool OhneText;
    }

    static class Bibliothek
    {
        public static readonly string[] Endungen = { ".pdf", ".md", ".txt" };

        // ------------------------------------------------------------ Wörter

        static readonly HashSet<string> Stoppwoerter = new HashSet<string>(StringComparer.Ordinal)
        {
            "der","die","das","und","oder","ist","sind","ein","eine","einer","eines","einem","einen","den","dem","des","im","in","zu","zur","zum",
            "mit","von","vom","fuer","für","auf","an","am","als","bei","nach","aus","bis","wie","wird","werden","wurde","nicht","auch","es","sie","er",
            "the","and","or","of","to","in","is","are","for","on","with","by","as","at","be","this","that","from","it","an","a"
        };

        public static string Stamm(string t)
        {
            if (t.Length <= 5 || char.IsDigit(t[0])) return t;
            foreach (string e in new string[] { "ern", "en", "er", "es", "em", "e", "s", "n" })
                if (t.EndsWith(e, StringComparison.Ordinal) && t.Length - e.Length >= 4) return t.Substring(0, t.Length - e.Length);
            return t;
        }

        public static List<string> Woerter(string text)
        {
            List<string> r = new List<string>();
            StringBuilder sb = new StringBuilder();
            foreach (char c0 in text ?? "")
            {
                char c = char.ToLowerInvariant(c0);
                if (char.IsLetterOrDigit(c)) { if (c == 'ß') sb.Append("ss"); else sb.Append(c); continue; }
                Fertig(sb, r);
            }
            Fertig(sb, r);
            return r;
        }

        static void Fertig(StringBuilder sb, List<string> r)
        {
            if (sb.Length == 0) return;
            string w = sb.ToString();
            sb.Length = 0;
            bool zahl = char.IsDigit(w[0]);
            if (!zahl && w.Length < 2) return;
            if (w.Length > 40 || Stoppwoerter.Contains(w)) return;
            r.Add(Stamm(w));
        }

        // ------------------------------------------------------------ PDF -> Markdown

        // ------------------------------------------------------------ lange Pfade (über 260 Zeichen)
        // Unter Windows mit Präfix \\?\ ansprechen (braucht die .config-Datei neben der .exe, die build.cmd mitliefert).
        public static string Lang(string p)
        {
            if (Path.DirectorySeparatorChar != '\\' || p == null || p.Length < 240 || p.StartsWith(@"\\?\")) return p;
            if (p.StartsWith(@"\\")) return @"\\?\UNC\" + p.Substring(2);
            return @"\\?\" + p;
        }

        public static string OhnePraefix(string p)
        {
            if (p == null) return p;
            if (p.StartsWith(@"\\?\UNC\")) return @"\\" + p.Substring(8);
            if (p.StartsWith(@"\\?\")) return p.Substring(4);
            return p;
        }

        public static string PdfText(string pdftotext, string pdf)
        {
            // sehr lange Pfade: erst unter kurzem Namen kopieren, pdftotext kommt damit nicht immer zurecht
            if (pdf.Length >= 240)
            {
                string kurz = Path.Combine(Path.GetTempPath(), "nsw-" + Guid.NewGuid().ToString("N") + ".pdf");
                File.Copy(Lang(pdf), kurz, true);
                try { return PdfText(pdftotext, kurz); }
                finally { try { File.Delete(kurz); } catch { } }
            }
            if (string.IsNullOrEmpty(pdftotext) || !File.Exists(pdftotext)) throw new Exception("pdftotext fehlt. Im Starter unter „Nachschlagewerk“ auf „PDF-Werkzeug installieren“ drücken.");
            string tmp = Path.Combine(Path.GetTempPath(), "nsw-" + Guid.NewGuid().ToString("N") + ".txt");
            try
            {
                ProcessStartInfo psi = new ProcessStartInfo(pdftotext, "-enc UTF-8 -eol unix \"" + pdf + "\" \"" + tmp + "\"");
                psi.UseShellExecute = false;
                psi.CreateNoWindow = true;
                psi.RedirectStandardError = true;
                psi.RedirectStandardOutput = true;
                using (Process p = Process.Start(psi))
                {
                    p.StandardOutput.ReadToEndAsync();
                    string fehler = p.StandardError.ReadToEnd();
                    if (!p.WaitForExit(180000)) { try { p.Kill(); } catch { } throw new Exception("Zeitüberschreitung beim Lesen der PDF."); }
                    if (!File.Exists(tmp)) throw new Exception("PDF ließ sich nicht lesen: " + fehler.Trim());
                }
                return File.ReadAllText(tmp, Encoding.UTF8);
            }
            finally { try { File.Delete(tmp); } catch { } }
        }

        // Markdown mit Seitenmarken; Seiten aus pdftotext sind mit \f getrennt
        public static string TextZuMarkdown(string text, string titel, out int seiten, out bool ohneText)
        {
            string[] teile = (text ?? "").Replace("\r", "").Split('\f');
            int n = teile.Length;
            if (n > 1 && teile[n - 1].Trim().Length == 0) n--;   // pdftotext endet mit \f
            StringBuilder md = new StringBuilder("# " + titel + "\n");
            int zeichen = 0;
            for (int i = 0; i < n; i++)
            {
                md.Append("\n<!-- Seite " + (i + 1) + " -->\n\n");
                string s = SeiteZuMarkdown(teile[i]);
                zeichen += s.Length;
                md.Append(s).Append("\n");
            }
            seiten = Math.Max(n, 1);
            ohneText = zeichen < 15 * seiten;
            return md.ToString();
        }

        static readonly Regex Nummer = new Regex(@"^(\d+(\.\d+){0,4}|[A-Z]\.\d+(\.\d+)*|Anhang [A-Z]|Annex [A-Z]|Abschnitt \d+)\s+\S", RegexOptions.Compiled);
        static readonly Regex Aufzaehlung = new Regex(@"^([•·▪◦●\-–—*]|\(?[a-z0-9]{1,2}\))\s+", RegexOptions.Compiled);

        static string SeiteZuMarkdown(string seite)
        {
            string[] zeilen = seite.Split('\n');
            StringBuilder r = new StringBuilder();
            StringBuilder absatz = new StringBuilder();
            Action fertig = delegate
            {
                if (absatz.Length > 0) { r.Append(absatz.ToString().Trim()).Append("\n\n"); absatz.Length = 0; }
            };
            foreach (string roh in zeilen)
            {
                string z = Regex.Replace(roh, @"\s+", " ").Trim();
                if (z.Length == 0) { fertig(); continue; }
                bool ueberschrift = z.Length <= 90 && !z.EndsWith(".") && !z.EndsWith(",") &&
                    (Nummer.IsMatch(z) && z.Split(' ').Length <= 14 || (z.Length >= 4 && z == z.ToUpperInvariant() && Regex.IsMatch(z, @"[A-ZÄÖÜ]{3}")));
                if (ueberschrift && !Regex.IsMatch(z, @"^\d+([.,]\d+)?\s*(mm|cm|m|kg|N|%|°C|bar|MPa)\b"))
                {
                    fertig();
                    r.Append("## ").Append(z).Append("\n\n");
                    continue;
                }
                Match a = Aufzaehlung.Match(z);
                if (a.Success)
                {
                    fertig();
                    absatz.Append("- ").Append(z.Substring(a.Length));
                    continue;
                }
                if (absatz.Length > 0)
                {
                    // Silbentrennung am Zeilenende zusammenführen
                    if (absatz[absatz.Length - 1] == '-' && absatz.Length > 1 && char.IsLetter(absatz[absatz.Length - 2]) && char.IsLower(z[0]))
                        absatz.Length--;
                    else absatz.Append(' ');
                }
                absatz.Append(z);
            }
            fertig();
            return r.ToString().TrimEnd();
        }

        // Textdatei (.md/.txt) in Abschnitte von etwa 3000 Zeichen teilen
        public static string TextdateiZuMarkdown(string inhalt, string titel, out int seiten)
        {
            string t = (inhalt ?? "").Replace("\r", "");
            StringBuilder md = new StringBuilder("# " + titel + "\n");
            seiten = 0;
            int pos = 0;
            while (pos < t.Length)
            {
                int ende = Math.Min(t.Length, pos + 3000);
                if (ende < t.Length)
                {
                    int absatz = t.LastIndexOf("\n\n", ende, ende - pos);
                    if (absatz > pos + 1000) ende = absatz;
                }
                seiten++;
                md.Append("\n<!-- Seite " + seiten + " -->\n\n").Append(t.Substring(pos, ende - pos).Trim()).Append("\n");
                pos = ende;
            }
            if (seiten == 0) { seiten = 1; md.Append("\n<!-- Seite 1 -->\n\n"); }
            return md.ToString();
        }

        public static string[] SeitenAusMarkdown(string md)
        {
            string[] teile = Regex.Split(md, @"\n<!-- Seite \d+ -->\n");
            // teile[0] ist der Titel
            string[] r = new string[Math.Max(0, teile.Length - 1)];
            for (int i = 1; i < teile.Length; i++) r[i - 1] = teile[i].Trim();
            return r;
        }

        // ------------------------------------------------------------ Index auf der Festplatte (SQLite FTS5)
        // nachschlagewerk.db im Index-Ordner:
        //   dokumente   Pfad (relativ zum Bibliotheksordner), Größe, Änderungszeit, Seiten, ohne Text, Texterkennung, Fehler
        //   seiten      Text je Seite; seiten_fts ist der Volltextindex darüber (FTS5, Umlaute ohne Akzente)
        //   ocr         Zwischenspeicher der Texterkennung je Datei (Name + Größe) und Seite, überlebt „Neu aufbauen“
        //   meta        Stand, unterbrochen …
        // Jede Datei wird einzeln gespeichert: Abbruch oder Absturz verliert höchstens die gerade gelesene Datei.

        public static string DbPfad(string index) { return Path.Combine(index, "nachschlagewerk.db"); }

        public static bool Vorhanden(string index) { return File.Exists(DbPfad(index)); }

        // null = in Ordnung, sonst Hinweis, was fehlt
        public static string SqliteFehlt()
        {
            if (SqlDb.Version() != null) return null;
            return Path.DirectorySeparatorChar == '\\'
                ? "sqlite3.dll fehlt (Datenbank für den Index). „PDF-Werkzeug installieren“ lädt sie mit."
                : "libsqlite3 fehlt (Ubuntu: Paket „libsqlite3-0“, Arch/CachyOS: „sqlite“).";
        }

        public static SqlDb Oeffnen(string index)
        {
            Directory.CreateDirectory(index);
            SqlDb db = new SqlDb(DbPfad(index), false);
            try
            {
                db.Ausfuehren("PRAGMA journal_mode=WAL");
                db.Ausfuehren("PRAGMA synchronous=NORMAL");
                Schema(db);
            }
            catch (Exception ex)
            {
                db.Dispose();
                if (ex.Message.IndexOf("fts5", StringComparison.OrdinalIgnoreCase) >= 0)
                    throw new Exception("Die SQLite-Bibliothek kann keine Volltextsuche (FTS5). Bitte „PDF-Werkzeug installieren“ drücken, das lädt eine passende sqlite3.dll.");
                throw;
            }
            return db;
        }

        static void Schema(SqlDb db)
        {
            db.Ausfuehren("CREATE TABLE IF NOT EXISTS dokumente(id INTEGER PRIMARY KEY, pfad TEXT NOT NULL UNIQUE COLLATE NOCASE, groesse INTEGER, zeit INTEGER, "
                + "seiten INTEGER DEFAULT 0, zeichen INTEGER DEFAULT 0, ohne_text INTEGER DEFAULT 0, ocr INTEGER DEFAULT 0, extern INTEGER DEFAULT 0, fehler TEXT)");
            db.Ausfuehren("CREATE TABLE IF NOT EXISTS seiten(id INTEGER PRIMARY KEY, dok INTEGER NOT NULL, nr INTEGER NOT NULL, text TEXT)");
            db.Ausfuehren("CREATE INDEX IF NOT EXISTS seiten_dok ON seiten(dok, nr)");
            db.Ausfuehren("CREATE VIRTUAL TABLE IF NOT EXISTS seiten_fts USING fts5(text, content='seiten', content_rowid='id', tokenize='unicode61 remove_diacritics 2')");
            db.Ausfuehren("CREATE TRIGGER IF NOT EXISTS seiten_ai AFTER INSERT ON seiten BEGIN INSERT INTO seiten_fts(rowid, text) VALUES (new.id, new.text); END");
            db.Ausfuehren("CREATE TRIGGER IF NOT EXISTS seiten_ad AFTER DELETE ON seiten BEGIN INSERT INTO seiten_fts(seiten_fts, rowid, text) VALUES ('delete', old.id, old.text); END");
            db.Ausfuehren("CREATE TABLE IF NOT EXISTS ocr(schluessel TEXT NOT NULL, seite INTEGER NOT NULL, text TEXT, PRIMARY KEY(schluessel, seite))");
            db.Ausfuehren("CREATE TABLE IF NOT EXISTS meta(k TEXT PRIMARY KEY, v TEXT)");
        }

        public static string Meta(SqlDb db, string k)
        {
            string r = null;
            db.Abfrage("SELECT v FROM meta WHERE k = ?", delegate(SqlDb.SqlZeile z) { r = z.Text(0); return false; }, k);
            return r;
        }

        public static void MetaSetzen(SqlDb db, string k, string v)
        {
            db.Ausfuehren("INSERT OR REPLACE INTO meta(k, v) VALUES (?, ?)", k, v);
        }

        // Ein Dokument mit seinen Seiten speichern (ersetzt eine frühere Fassung). Aufrufer hält die Sperre.
        static void DokumentSchreiben(SqlDb db, string pfad, long groesse, long zeit, string[] seiten, bool ohneText, bool ocr, bool fremd, string fehler)
        {
            long zeichen = 0;
            if (seiten != null) foreach (string s in seiten) zeichen += s.Length;
            db.Ausfuehren("BEGIN IMMEDIATE");
            try
            {
                long alt = db.Zahl("SELECT id FROM dokumente WHERE pfad = ?", pfad);
                if (alt > 0) db.Ausfuehren("DELETE FROM seiten WHERE dok = ?", alt);
                if (alt > 0)
                    db.Ausfuehren("UPDATE dokumente SET groesse=?, zeit=?, seiten=?, zeichen=?, ohne_text=?, ocr=?, extern=?, fehler=? WHERE id=?",
                        groesse, zeit, seiten == null ? 0 : seiten.Length, zeichen, ohneText, ocr, fremd, fehler, alt);
                else
                {
                    db.Ausfuehren("INSERT INTO dokumente(pfad, groesse, zeit, seiten, zeichen, ohne_text, ocr, extern, fehler) VALUES (?,?,?,?,?,?,?,?,?)",
                        pfad, groesse, zeit, seiten == null ? 0 : seiten.Length, zeichen, ohneText, ocr, fremd, fehler);
                    alt = db.LetzteId;
                }
                if (seiten != null)
                    for (int i = 0; i < seiten.Length; i++)
                        if (seiten[i].Trim().Length > 0) db.Ausfuehren("INSERT INTO seiten(dok, nr, text) VALUES (?,?,?)", alt, i + 1, seiten[i]);
                db.Ausfuehren("COMMIT");
            }
            catch { try { db.Ausfuehren("ROLLBACK"); } catch { } throw; }
        }

        // Ergebnis der Texterkennung in den Index übernehmen
        public static void DokumentUebernehmen(SqlDb db, string pfad, long groesse, long zeit, string[] seiten, bool ohneText)
        {
            DokumentSchreiben(db, pfad, groesse, zeit, seiten, ohneText, true, false, null);
        }

        static void DokumentLoeschen(SqlDb db, long id)
        {
            db.Ausfuehren("DELETE FROM seiten WHERE dok = ?", id);
            db.Ausfuehren("DELETE FROM dokumente WHERE id = ?", id);
        }

        // Seiten eines Textes (pdftotext: Seiten mit \f getrennt) säubern
        public static string[] SeitenAusText(string text, out bool ohneText)
        {
            string[] teile = (text ?? "").Replace("\r", "").Split('\f');
            int n = teile.Length;
            if (n > 1 && teile[n - 1].Trim().Length == 0) n--;
            string[] r = new string[Math.Max(n, 1)];
            int zeichen = 0;
            for (int i = 0; i < r.Length; i++) { r[i] = i < n ? SeiteZuMarkdown(teile[i]).Trim() : ""; zeichen += r[i].Length; }
            ohneText = zeichen < 15 * r.Length;
            return r;
        }

        // Schlüssel für den Zwischenspeicher der Texterkennung: Dateiname + Größe (findet verschobene Dateien wieder)
        public static string OcrSchluessel(string pfad, long groesse)
        {
            string n = pfad.Substring(pfad.LastIndexOfAny(new char[] { '\\', '/' }) + 1);
            return n.ToLowerInvariant() + "|" + groesse;
        }

        // ------------------------------------------------------------ Fortschritt

        public class Fortschritt
        {
            public volatile string Phase = "";
            public volatile string Datei = "";
            public long DateienGesamt, DateienFertig, BytesGesamt, BytesFertig, SeitenGesamt, SeitenFertig;
            public DateTime PhaseStart = DateTime.UtcNow;
            public bool NachSeiten;   // Texterkennung: Restzeit nach Seiten statt Bytes
            public volatile bool Pausiert;   // angehalten: Restzeit ruht, die Pause zählt nicht mit
            DateTime pauseSeit;

            public void Pausieren()
            {
                if (Pausiert) return;
                pauseSeit = DateTime.UtcNow;
                Pausiert = true;
            }

            public void Fortsetzen()
            {
                if (!Pausiert) return;
                PhaseStart = PhaseStart + (DateTime.UtcNow - pauseSeit);   // Pausenzeit aus der Restzeit-Rechnung nehmen
                Pausiert = false;
            }

            public void Neu(string phase, bool nachSeiten)
            {
                Phase = phase; NachSeiten = nachSeiten; PhaseStart = DateTime.UtcNow;
                if (Pausiert) pauseSeit = PhaseStart;
                Interlocked.Exchange(ref DateienGesamt, 0); Interlocked.Exchange(ref DateienFertig, 0);
                Interlocked.Exchange(ref BytesGesamt, 0); Interlocked.Exchange(ref BytesFertig, 0);
                Interlocked.Exchange(ref SeitenGesamt, 0); Interlocked.Exchange(ref SeitenFertig, 0);
                Datei = "";
            }

            // 0 … 1, -1 = unbekannt
            public double Anteil
            {
                get
                {
                    if (NachSeiten) { long g = Interlocked.Read(ref SeitenGesamt); return g > 0 ? Math.Min(1.0, (double)Interlocked.Read(ref SeitenFertig) / g) : -1; }
                    long b = Interlocked.Read(ref BytesGesamt);
                    if (b > 0) return Math.Min(1.0, (double)Interlocked.Read(ref BytesFertig) / b);
                    long d = Interlocked.Read(ref DateienGesamt);
                    return d > 0 ? Math.Min(1.0, (double)Interlocked.Read(ref DateienFertig) / d) : -1;
                }
            }

            public TimeSpan? Restzeit
            {
                get
                {
                    if (Pausiert) return null;
                    double a = Anteil;
                    double s = (DateTime.UtcNow - PhaseStart).TotalSeconds;
                    if (a <= 0.002 || s < 8) return null;
                    return TimeSpan.FromSeconds(s / a * (1 - a));
                }
            }

            public string Text()
            {
                StringBuilder sb = new StringBuilder(Pausiert ? "⏸ Pausiert · " + Phase : Phase);
                if (NachSeiten)
                    sb.Append(": Seite " + Zahl(Interlocked.Read(ref SeitenFertig)) + " von " + Zahl(Interlocked.Read(ref SeitenGesamt))
                        + " (" + Zahl(Interlocked.Read(ref DateienFertig)) + " von " + Zahl(Interlocked.Read(ref DateienGesamt)) + " Dateien)");
                else if (Interlocked.Read(ref DateienGesamt) > 0)
                    sb.Append(": " + Zahl(Interlocked.Read(ref DateienFertig)) + " von " + Zahl(Interlocked.Read(ref DateienGesamt)) + " Dateien, "
                        + Groesse(Interlocked.Read(ref BytesFertig)) + " von " + Groesse(Interlocked.Read(ref BytesGesamt)));
                double a = Anteil;
                if (a >= 0) sb.Append(" · " + (a * 100).ToString("0.0", Deutsch) + " %");
                TimeSpan? r = Restzeit;
                if (r.HasValue) sb.Append(" · noch etwa " + Dauer(r.Value));
                string d = Datei;
                if (!string.IsNullOrEmpty(d)) sb.Append("\n" + d);
                return sb.ToString();
            }
        }

        public static readonly CultureInfo Deutsch = new CultureInfo("de-DE");

        public static string Zahl(long n) { return n.ToString("#,0", Deutsch); }

        public static string Groesse(long b)
        {
            if (b >= 1L << 30) return (b / (double)(1L << 30)).ToString("0.0", Deutsch) + " GB";
            if (b >= 1L << 20) return (b / (double)(1L << 20)).ToString("0", Deutsch) + " MB";
            return Math.Max(1, b / 1024).ToString("0", Deutsch) + " KB";
        }

        public static string Dauer(TimeSpan t)
        {
            if (t.TotalMinutes < 1) return "1 Min.";
            if (t.TotalHours < 1) return Math.Ceiling(t.TotalMinutes) + " Min.";
            if (t.TotalDays < 1) return (int)t.TotalHours + " Std. " + t.Minutes + " Min.";
            return (int)t.TotalDays + " Tage " + t.Hours + " Std.";
        }

        // ------------------------------------------------------------ Dateien sammeln

        public class Datei { public string Pfad, Anzeige; public long Groesse, Zeit; }

        // Alle passenden Dateien unter ordner; auslassen = vollständige Ordnerpfade (Index-Ordner, ausgeschlossene Unterordner)
        public static List<Datei> Sammeln(string ordner, List<string> auslassen, List<string> uebersprungen, Func<bool> abbrechen)
        {
            List<Datei> r = new List<Datei>();
            string basis = Path.GetFullPath(ordner).TrimEnd('\\', '/');
            HashSet<string> aus = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (string a in auslassen) if (!string.IsNullOrEmpty(a)) { try { aus.Add(Path.GetFullPath(a).TrimEnd('\\', '/')); } catch { } }
            Stack<string> offen = new Stack<string>();
            offen.Push(basis);
            while (offen.Count > 0)
            {
                if (abbrechen != null && abbrechen()) break;
                string o = offen.Pop();
                if (aus.Contains(o)) continue;
                FileInfo[] dateien; DirectoryInfo[] unter;
                try
                {
                    DirectoryInfo di = new DirectoryInfo(Lang(o));
                    dateien = di.GetFiles();
                    unter = di.GetDirectories();
                }
                catch (Exception ex) { uebersprungen.Add(o + ": " + ex.Message); continue; }
                HashSet<string> pdfs = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach (FileInfo f in dateien) if (f.Extension.Equals(".pdf", StringComparison.OrdinalIgnoreCase)) pdfs.Add(Path.GetFileNameWithoutExtension(f.Name));
                foreach (FileInfo f in dateien)
                {
                    string pfad = OhnePraefix(f.FullName);
                    try
                    {
                        string e = f.Extension.ToLowerInvariant();
                        if (Array.IndexOf(Endungen, e) < 0) continue;
                        // umgewandelte Markdown-Datei neben der PDF nicht doppelt aufnehmen
                        if (e != ".pdf" && pdfs.Contains(Path.GetFileNameWithoutExtension(f.Name))) continue;
                        Datei d = new Datei();
                        d.Pfad = pfad;
                        d.Anzeige = pfad.Length > basis.Length ? pfad.Substring(basis.Length).TrimStart('\\', '/') : f.Name;
                        d.Groesse = f.Length;
                        d.Zeit = f.LastWriteTimeUtc.Ticks;
                        r.Add(d);
                    }
                    catch (Exception ex) { uebersprungen.Add(pfad + ": " + ex.Message); }
                }
                foreach (DirectoryInfo u in unter)
                {
                    if (u.Name.StartsWith(".")) continue;
                    if ((u.Attributes & FileAttributes.ReparsePoint) != 0) continue;   // Verknüpfungen nicht doppelt laufen
                    offen.Push(OhnePraefix(u.FullName).TrimEnd('\\', '/'));
                }
            }
            r.Sort(delegate(Datei a, Datei b) { return string.Compare(a.Anzeige, b.Anzeige, StringComparison.OrdinalIgnoreCase); });
            return r;
        }

        // ------------------------------------------------------------ Indexieren

        // Ganzen Ordner (nach)indexieren: nur neue und geänderte Dateien, Abbruch jederzeit, „Indexieren“ macht dort weiter.
        public static string Indexieren(string ordner, string index, string pdftotext, List<string> ausschliessen, Fortschritt f, Func<bool> abbrechen, bool neu, out int ohneTextAnzahl)
        {
            ohneTextAnzahl = 0;
            if (!Directory.Exists(Lang(ordner))) throw new Exception("Den Ordner gibt es nicht: " + ordner);
            string fehltDb = SqliteFehlt();
            if (fehltDb != null) throw new Exception(fehltDb);

            f.Neu("Sucht Dateien", false);
            f.Datei = ordner;
            List<string> uebersprungen = new List<string>();
            List<string> aus = new List<string>(ausschliessen ?? new List<string>());
            aus.Add(index);
            List<Datei> dateien = Sammeln(ordner, aus, uebersprungen, abbrechen);
            if (abbrechen()) return "Abgebrochen. „Indexieren“ macht dort weiter.";

            using (SqlDb db = Oeffnen(index))
            {
                if (neu)
                {
                    f.Datei = "Leert den alten Index …";
                    db.Ausfuehren("DROP TABLE IF EXISTS seiten_fts");
                    db.Ausfuehren("DROP TABLE IF EXISTS seiten");
                    db.Ausfuehren("DROP TABLE IF EXISTS dokumente");
                    Schema(db);   // Zwischenspeicher der Texterkennung (ocr) bleibt
                }
                MetaSetzen(db, "unterbrochen", "1");
                MetaSetzen(db, "ordner", ordner);
                AltenIndexLoeschen(index);

                // Bestand
                Dictionary<string, long[]> alt = new Dictionary<string, long[]>(StringComparer.OrdinalIgnoreCase);   // id, groesse, zeit
                db.Abfrage("SELECT id, pfad, groesse, zeit FROM dokumente WHERE extern = 0", delegate(SqlDb.SqlZeile z)
                {
                    alt[z.Text(1)] = new long[] { z.Zahl(0), z.Zahl(2), z.Zahl(3) };
                    return true;
                });
                List<Datei> zuTun = new List<Datei>();
                HashSet<string> da = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                long bytes = 0;
                foreach (Datei d in dateien)
                {
                    da.Add(d.Anzeige);
                    long[] a;
                    if (alt.TryGetValue(d.Anzeige, out a) && a[1] == d.Groesse && a[2] == d.Zeit) continue;
                    zuTun.Add(d);
                    bytes += d.Groesse;
                }
                // verschwundene Dateien (auch ausgeschlossene Unterordner) aus dem Index nehmen
                int entfernt = 0;
                db.Ausfuehren("BEGIN");
                foreach (KeyValuePair<string, long[]> e in alt)
                    if (!da.Contains(e.Key)) { DokumentLoeschen(db, e.Value[0]); entfernt++; }
                db.Ausfuehren("COMMIT");

                // umwandeln: mehrere Dateien gleichzeitig lesen, gespeichert wird nacheinander
                f.Neu("Liest Dateien", false);
                Interlocked.Exchange(ref f.DateienGesamt, zuTun.Count);
                Interlocked.Exchange(ref f.BytesGesamt, bytes);
                int fehler = 0, naechster = 0;
                object sperre = new object();
                List<string> fehlerListe = new List<string>();
                int threads = Math.Max(1, Math.Min(4, Environment.ProcessorCount - 1));
                List<Thread> arbeiter = new List<Thread>();
                for (int t = 0; t < threads; t++)
                {
                    Thread th = new Thread(delegate()
                    {
                        while (true)
                        {
                            Datei d;
                            if (abbrechen()) return;   // bei Pause hier warten, nicht in der Sperre (sonst warten die anderen Arbeiter mit gespeicherten Ergebnissen)
                            lock (sperre)
                            {
                                if (naechster >= zuTun.Count || abbrechen()) return;
                                d = zuTun[naechster++];
                            }
                            f.Datei = d.Anzeige;
                            string[] seiten = null; bool ohne = false; string meldung = null;
                            try
                            {
                                if (d.Pfad.EndsWith(".pdf", StringComparison.OrdinalIgnoreCase))
                                    seiten = SeitenAusText(PdfText(pdftotext, d.Pfad), out ohne);
                                else
                                    { int sn; seiten = SeitenAusMarkdown(TextdateiZuMarkdown(File.ReadAllText(Lang(d.Pfad), Encoding.UTF8), Path.GetFileNameWithoutExtension(d.Pfad), out sn)); }
                            }
                            catch (Exception ex) { meldung = ex.Message; seiten = null; }
                            if (abbrechen() && seiten == null) return;   // durch Abbruch gestorben: beim nächsten Mal neu
                            lock (db)
                            {
                                try
                                {
                                    // Texterkennung aus dem Zwischenspeicher übernehmen, falls die Datei schon einmal erkannt wurde
                                    bool ocr = false;
                                    if (ohne && seiten != null) ocr = AusZwischenspeicher(db, OcrSchluessel(d.Pfad, d.Groesse), seiten, out ohne);
                                    DokumentSchreiben(db, d.Anzeige, d.Groesse, d.Zeit, seiten, seiten != null && ohne, ocr, false, meldung);
                                }
                                catch (Exception ex) { meldung = (meldung ?? "") + " " + ex.Message; }
                            }
                            lock (sperre)
                            {
                                if (meldung != null) { fehler++; if (fehlerListe.Count < 10) fehlerListe.Add(d.Anzeige + ": " + meldung.Trim()); }
                            }
                            Interlocked.Increment(ref f.DateienFertig);
                            Interlocked.Add(ref f.BytesFertig, d.Groesse);
                        }
                    });
                    th.IsBackground = true;
                    th.Start();
                    arbeiter.Add(th);
                }
                foreach (Thread th in arbeiter) th.Join();
                bool abgebrochen = abbrechen();
                MetaSetzen(db, "unterbrochen", "0");   // nur wenn der Starter mittendrin geschlossen wird, bleibt "1" stehen
                MetaSetzen(db, "stand", DateTime.UtcNow.Ticks.ToString(CultureInfo.InvariantCulture));
                ohneTextAnzahl = (int)db.Zahl("SELECT COUNT(*) FROM dokumente WHERE ohne_text = 1");
                GescanntSchreiben(db, index, ordner);
                if (abgebrochen)
                    return "Abgebrochen nach " + Zahl(Interlocked.Read(ref f.DateienFertig)) + " von " + Zahl(zuTun.Count) + " Dateien. Alles bis dahin ist gespeichert, „Indexieren“ macht dort weiter.";

                StringBuilder sb = new StringBuilder();
                sb.Append(Zusammenfassung(db) + " (" + Zahl(zuTun.Count) + " neu gelesen" + (entfernt > 0 ? ", " + Zahl(entfernt) + " entfernt" : "") + ").");
                if (ohneTextAnzahl > 0) sb.Append("\n" + Zahl(ohneTextAnzahl) + " PDF(s) enthalten kaum Text (wohl gescannt). Liste: „Gescannte PDFs“.");
                long fehlerGesamt = db.Zahl("SELECT COUNT(*) FROM dokumente WHERE fehler IS NOT NULL AND fehler <> ''");
                if (fehler > 0) sb.Append("\n" + fehler + " Datei(en) ließen sich nicht lesen:\n" + string.Join("\n", fehlerListe.ToArray()) + (fehler > fehlerListe.Count ? "\n…" : ""));
                else if (fehlerGesamt > 0) sb.Append("\n" + fehlerGesamt + " Datei(en) waren schon früher nicht lesbar (stehen in „Gescannte PDFs“ unten). „Neu aufbauen“ versucht es noch einmal.");
                if (uebersprungen.Count > 0)
                    sb.Append("\n" + uebersprungen.Count + " Datei(en) oder Ordner übersprungen:\n" + string.Join("\n", uebersprungen.GetRange(0, Math.Min(10, uebersprungen.Count)).ToArray())
                        + (uebersprungen.Count > 10 ? "\n…" : ""));
                return sb.ToString();
            }
        }

        // Reste des Index bis Version 1.6 (im Arbeitsspeicher geladen) entfernen
        static void AltenIndexLoeschen(string index)
        {
            try
            {
                foreach (string f in new string[] { "index.nsw", "dokumente.tsv" }) { string p = Path.Combine(index, f); if (File.Exists(p)) File.Delete(p); }
                foreach (string f in Directory.GetFiles(index, "extra-*.nsw")) File.Delete(f);
                string texte = Path.Combine(index, "texte");
                if (Directory.Exists(texte)) Directory.Delete(texte, true);
            }
            catch { }
        }

        // Liefert true, wenn alle Seiten im Zwischenspeicher der Texterkennung stehen (dann sind sie in seiten eingesetzt)
        public static bool AusZwischenspeicher(SqlDb db, string schluessel, string[] seiten, out bool ohneText)
        {
            ohneText = true;
            string[] neu = new string[seiten.Length];
            int gefunden = 0;
            db.Abfrage("SELECT seite, text FROM ocr WHERE schluessel = ?", delegate(SqlDb.SqlZeile z)
            {
                int s = (int)z.Zahl(0);
                if (s >= 1 && s <= neu.Length && neu[s - 1] == null) { neu[s - 1] = z.Text(1); gefunden++; }
                return true;
            }, schluessel);
            if (gefunden < seiten.Length) return false;
            int zeichen = 0;
            for (int i = 0; i < seiten.Length; i++) { seiten[i] = neu[i]; zeichen += neu[i].Length; }
            ohneText = zeichen < 15 * seiten.Length;
            return true;
        }

        // gescannt.txt im Index-Ordner: PDFs ohne Text und nicht lesbare Dateien, mit vollem Pfad (anklickbar)
        public static void GescanntSchreiben(SqlDb db, string index, string ordner)
        {
            List<string> ohne = new List<string>(), ocr = new List<string>(), kaputt = new List<string>();
            db.Abfrage("SELECT pfad, ohne_text, ocr, fehler, seiten, extern FROM dokumente WHERE ohne_text = 1 OR ocr = 1 OR (fehler IS NOT NULL AND fehler <> '') ORDER BY pfad",
                delegate(SqlDb.SqlZeile z)
                {
                    string p = z.Zahl(5) == 1 ? z.Text(0) : Path.Combine(ordner, z.Text(0));
                    if (z.Text(3).Length > 0) kaputt.Add(p + "\n    " + z.Text(3));
                    else if (z.Zahl(1) == 1) ohne.Add(p + "  (" + z.Zahl(4) + " Seiten" + (z.Zahl(2) == 1 ? ", auch nach Texterkennung kaum Text" : "") + ")");
                    else ocr.Add(p + "  (" + z.Zahl(4) + " Seiten)");
                    return true;
                });
            StringBuilder sb = new StringBuilder();
            sb.Append("Nachschlagewerk: PDFs ohne Text, Texterkennung und Fehler\r\nStand " + DateTime.Now.ToString("dd.MM.yyyy HH:mm", CultureInfo.InvariantCulture) + "\r\n\r\n");
            sb.Append("Ohne Text (gescannt, noch nicht durchsuchbar): " + ohne.Count + "\r\n");
            foreach (string s in ohne) sb.Append("  " + s.Replace("\n", "\r\n") + "\r\n");
            sb.Append("\r\nPer Texterkennung durchsuchbar gemacht: " + ocr.Count + "\r\n");
            foreach (string s in ocr) sb.Append("  " + s + "\r\n");
            sb.Append("\r\nNicht lesbar: " + kaputt.Count + "\r\n");
            foreach (string s in kaputt) sb.Append("  " + s.Replace("\n", "\r\n") + "\r\n");
            try { File.WriteAllText(Path.Combine(index, "gescannt.txt"), sb.ToString(), new UTF8Encoding(true)); } catch { }
        }

        // Eine PDF (oder Textdatei) in Markdown umwandeln und speichern; liefert die Seitenzahl
        public static int DateiUmwandeln(string pdftotext, string quelle, string ziel, out bool ohneText)
        {
            int seiten; ohneText = false;
            string titel = Path.GetFileNameWithoutExtension(quelle);
            string md = Path.GetExtension(quelle).ToLowerInvariant() == ".pdf"
                ? TextZuMarkdown(PdfText(pdftotext, quelle), titel, out seiten, out ohneText)
                : TextdateiZuMarkdown(File.ReadAllText(Lang(quelle), Encoding.UTF8), titel, out seiten);
            string zo = Path.GetDirectoryName(ziel);
            if (!string.IsNullOrEmpty(zo)) Directory.CreateDirectory(Lang(zo));
            File.WriteAllText(Lang(ziel), md, new UTF8Encoding(false));
            return seiten;
        }

        // Ein Dokument nachtragen (z. B. nach pdf_to_markdown außerhalb des Bibliotheksordners). anzeige = voller Pfad.
        public static void Nachtragen(string index, string anzeige, string md)
        {
            string[] seiten = SeitenAusMarkdown(md);
            int zeichen = 0;
            foreach (string s in seiten) zeichen += s.Length;
            using (SqlDb db = Oeffnen(index))
            {
                DokumentSchreiben(db, anzeige, 0, DateTime.UtcNow.Ticks, seiten, zeichen < 15 * Math.Max(1, seiten.Length), false, true, null);
                MetaSetzen(db, "stand", DateTime.UtcNow.Ticks.ToString(CultureInfo.InvariantCulture));
            }
        }

        // ------------------------------------------------------------ Abschätzen

        // Zählt Dateien und Größe, liest eine Stichprobe und rechnet Dauer und Platz hoch
        public static string Schaetzen(string ordner, string index, string pdftotext, List<string> ausschliessen, Fortschritt f, Func<bool> abbrechen, bool ocrDa)
        {
            if (!Directory.Exists(Lang(ordner))) throw new Exception("Den Ordner gibt es nicht: " + ordner);
            f.Neu("Zählt Dateien", false);
            f.Datei = ordner;
            List<string> ueb = new List<string>();
            List<string> aus = new List<string>(ausschliessen ?? new List<string>());
            aus.Add(index);
            List<Datei> alle = Sammeln(ordner, aus, ueb, abbrechen);
            if (abbrechen()) return "Abgebrochen.";
            long gesamt = 0; int pdfAnzahl = 0; long pdfBytes = 0;
            List<Datei> pdfs = new List<Datei>();
            foreach (Datei d in alle)
            {
                gesamt += d.Groesse;
                if (d.Pfad.EndsWith(".pdf", StringComparison.OrdinalIgnoreCase)) { pdfAnzahl++; pdfBytes += d.Groesse; pdfs.Add(d); }
            }
            // schon im Index (unverändert)?
            long schonDa = 0;
            if (Vorhanden(index) && SqliteFehlt() == null)
            {
                try
                {
                    using (SqlDb db = Oeffnen(index))
                    {
                        Dictionary<string, long> stand = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);
                        db.Abfrage("SELECT pfad, groesse, zeit FROM dokumente WHERE extern = 0", delegate(SqlDb.SqlZeile z) { stand[z.Text(0)] = z.Zahl(1) ^ (z.Zahl(2) * 31); return true; });
                        foreach (Datei d in alle) { long w; if (stand.TryGetValue(d.Anzeige, out w) && w == (d.Groesse ^ (d.Zeit * 31))) schonDa += d.Groesse; }
                    }
                }
                catch { }
            }

            StringBuilder sb = new StringBuilder();
            sb.Append(Zahl(alle.Count) + " Dateien, " + Groesse(gesamt) + " (davon " + Zahl(pdfAnzahl) + " PDFs mit " + Groesse(pdfBytes) + ")");
            if (schonDa > 0) sb.Append(", davon " + Groesse(schonDa) + " schon im Index");
            sb.Append(".");
            if (pdfs.Count == 0 || pdftotext == null)
            {
                if (pdftotext == null && pdfs.Count > 0) sb.Append("\nFür die Dauer fehlt noch das PDF-Werkzeug.");
                return sb.ToString();
            }

            // Stichprobe: bis zu 12 PDFs gleichmäßig über die Liste verteilt
            int n = Math.Min(12, pdfs.Count);
            f.Neu("Liest eine Stichprobe", false);
            Interlocked.Exchange(ref f.DateienGesamt, n);
            long probeBytes = 0, probeText = 0, probeSeiten = 0, gescanntBytes = 0, gescanntSeiten = 0;
            int gescannt = 0, gelesen = 0;
            Stopwatch uhr = new Stopwatch();
            for (int i = 0; i < n && !abbrechen(); i++)
            {
                Datei d = pdfs[(int)((long)i * pdfs.Count / n)];
                f.Datei = d.Anzeige;
                try
                {
                    uhr.Start();
                    bool ohne;
                    string[] s = SeitenAusText(PdfText(pdftotext, d.Pfad), out ohne);
                    uhr.Stop();
                    gelesen++;
                    probeBytes += d.Groesse;
                    probeSeiten += s.Length;
                    foreach (string x in s) probeText += Encoding.UTF8.GetByteCount(x);
                    if (ohne) { gescannt++; gescanntBytes += d.Groesse; gescanntSeiten += s.Length; }
                }
                catch { uhr.Stop(); }
                Interlocked.Increment(ref f.DateienFertig);
            }
            if (abbrechen()) return "Abgebrochen.";
            if (gelesen == 0 || probeBytes == 0) { sb.Append("\nDie Stichprobe ließ sich nicht lesen."); return sb.ToString(); }

            long offen = Math.Max(0, pdfBytes - schonDa);
            int threads = Math.Max(1, Math.Min(4, Environment.ProcessorCount - 1));
            double sekProByte = uhr.Elapsed.TotalSeconds / probeBytes;
            double dauer = offen * sekProByte / threads * 1.15;   // etwas Luft für Speichern und Festplatte
            double textAnteil = (double)probeText / probeBytes;
            long dbBytes = (long)(pdfBytes * textAnteil * 2.3) + 10L * 1024 * 1024;   // Text + Volltextindex
            sb.Append("\nEinlesen dauert etwa " + Dauer(TimeSpan.FromSeconds(Math.Max(30, dauer))) + " (" + threads + " Dateien gleichzeitig).");
            sb.Append("\nDer Index braucht etwa " + Groesse(dbBytes) + " Platz");
            try
            {
                string wurzel = Path.GetPathRoot(Path.GetFullPath(index));
                DriveInfo lw = new DriveInfo(wurzel);
                sb.Append(" auf " + wurzel.TrimEnd('\\') + " (frei: " + Groesse(lw.AvailableFreeSpace) + ")");
                if (lw.AvailableFreeSpace < dbBytes * 2) sb.Append(". Achtung: wird knapp");
            }
            catch { }
            sb.Append(".");
            if (gescannt > 0)
            {
                double anteil = (double)gescanntBytes / probeBytes;
                long seitenGescannt = (long)(gescanntSeiten / (double)gescanntBytes * offen * anteil);
                sb.Append("\nIn der Stichprobe waren " + gescannt + " von " + gelesen + " PDFs gescannt (ohne Text), hochgerechnet etwa " + Zahl(seitenGescannt) + " Seiten.");
                int ocrThreads = Math.Max(1, Environment.ProcessorCount / 2);
                sb.Append(ocrDa ? " Die Texterkennung braucht dafür zusätzlich etwa " : " Mit Texterkennung kämen etwa ");
                sb.Append(Dauer(TimeSpan.FromSeconds(seitenGescannt * 4.0 / ocrThreads)) + (ocrDa ? "" : " dazu."));
            }
            else sb.Append("\nIn der Stichprobe war keine gescannte PDF.");
            sb.Append("\nSchätzung aus " + gelesen + " Stichproben, die echte Dauer kann abweichen.");
            return sb.ToString();
        }

        // ------------------------------------------------------------ Suchen und Lesen

        // FTS5-Abfrage aus freier Frage: Wortstämme als Präfix, alle (AND) oder irgendeins (OR)
        static string FtsAusdruck(string frage, bool alle)
        {
            List<string> teile = new List<string>();
            foreach (string roh in Regex.Split((frage ?? "").ToLowerInvariant(), @"[^\p{L}\p{Nd}]+"))
            {
                if (roh.Length == 0 || roh.Length > 40) continue;
                bool zahl = char.IsDigit(roh[0]);
                if (!zahl && roh.Length < 2) continue;
                string ss = roh.Replace("ß", "ss");
                if (Stoppwoerter.Contains(roh) || Stoppwoerter.Contains(ss)) continue;
                // ß und ss: beide Schreibweisen suchen (der Index kennt die Schreibweise der PDF)
                List<string> formen = new List<string>();
                foreach (string v in new string[] { roh, ss, roh.Replace("ss", "ß") })
                {
                    string t = RemoveDiacritics(Stamm(v));
                    string q = "\"" + t.Replace("\"", "") + "\"" + (t.Length >= 4 && !zahl ? "*" : "");
                    if (!formen.Contains(q)) formen.Add(q);
                }
                string teil = formen.Count == 1 ? formen[0] : "(" + string.Join(" OR ", formen.ToArray()) + ")";
                if (!teile.Contains(teil)) teile.Add(teil);
            }
            return string.Join(alle ? " AND " : " OR ", teile.ToArray());
        }

        static string RemoveDiacritics(string s)
        {
            string n = s.Normalize(NormalizationForm.FormD);
            StringBuilder sb = new StringBuilder();
            foreach (char c in n) if (CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark) sb.Append(c);
            return sb.ToString().Normalize(NormalizationForm.FormC);
        }

        public static List<BibTreffer> Suchen(string index, string frage, int anzahl, string dateiFilter)
        {
            List<BibTreffer> r = new List<BibTreffer>();
            if (!Vorhanden(index)) return r;
            string filter = (dateiFilter ?? "").Trim();
            using (SqlDb db = Oeffnen(index))
            {
                HashSet<long> schon = new HashSet<long>();
                foreach (bool alle in new bool[] { true, false })
                {
                    if (r.Count >= anzahl) break;
                    string ausdruck = FtsAusdruck(frage, alle);
                    if (ausdruck.Length == 0) break;
                    int grenze = filter.Length > 0 ? 5000 : anzahl * 3 + 20;
                    db.Abfrage("SELECT k.rowid, k.rank, s.nr, d.pfad FROM (SELECT rowid, rank FROM seiten_fts WHERE seiten_fts MATCH ? ORDER BY rank LIMIT ?) k "
                        + "JOIN seiten s ON s.id = k.rowid JOIN dokumente d ON d.id = s.dok WHERE (? = '' OR d.pfad LIKE ?) ORDER BY k.rank",
                        delegate(SqlDb.SqlZeile z)
                        {
                            long id = z.Zahl(0);
                            if (schon.Contains(id)) return true;
                            schon.Add(id);
                            BibTreffer t = new BibTreffer();
                            t.Id = id; t.Wert = -z.Kommazahl(1); t.Seite = (int)z.Zahl(2); t.Datei = z.Text(3);
                            r.Add(t);
                            return r.Count < anzahl;
                        }, ausdruck, grenze, filter, "%" + filter + "%");
                    foreach (BibTreffer t in r)
                        if (t.Auszug.Length == 0)
                            db.Abfrage("SELECT snippet(seiten_fts, 0, '', '', ' … ', 48) FROM seiten_fts WHERE seiten_fts MATCH ? AND rowid = ?",
                                delegate(SqlDb.SqlZeile z) { t.Auszug = Regex.Replace(z.Text(0), @"\s+", " ").Trim(); return false; }, ausdruck, t.Id);
                }
            }
            return r;
        }

        public static string SeiteLesen(string index, BibDokument d, int seite)
        {
            if (seite < 1 || seite > d.Seiten) throw new Exception("Seite " + seite + " gibt es nicht (" + d.Seiten + " Seiten).");
            string t = "";
            using (SqlDb db = Oeffnen(index))
                db.Abfrage("SELECT text FROM seiten WHERE dok = ? AND nr = ?", delegate(SqlDb.SqlZeile z) { t = z.Text(0); return false; }, d.Id, seite);
            return t;
        }

        // ganzes Dokument als Markdown mit Seitenmarken
        public static string MarkdownLesen(string index, BibDokument d)
        {
            string[] seiten = new string[Math.Max(1, d.Seiten)];
            using (SqlDb db = Oeffnen(index))
                db.Abfrage("SELECT nr, text FROM seiten WHERE dok = ? ORDER BY nr", delegate(SqlDb.SqlZeile z)
                {
                    int n = (int)z.Zahl(0);
                    if (n >= 1 && n <= seiten.Length) seiten[n - 1] = z.Text(1);
                    return true;
                }, d.Id);
            string titel = Path.GetFileNameWithoutExtension(d.Anzeige);
            StringBuilder md = new StringBuilder("# " + titel + "\n");
            for (int i = 0; i < seiten.Length; i++) md.Append("\n<!-- Seite " + (i + 1) + " -->\n\n" + (seiten[i] ?? "") + "\n");
            return md.ToString();
        }

        public static BibDokument DokumentFinden(string index, string datei)
        {
            if (!Vorhanden(index)) return null;
            string g = (datei ?? "").Trim().Replace('/', Path.DirectorySeparatorChar).Replace('\\', Path.DirectorySeparatorChar);
            if (g.Length == 0) return null;
            string name = Path.GetFileName(g);
            BibDokument genau = null, teil = null;
            using (SqlDb db = Oeffnen(index))
            {
                db.Abfrage("SELECT id, pfad, seiten FROM dokumente WHERE seiten > 0 AND (pfad = ? OR pfad LIKE ? OR pfad LIKE ?) ORDER BY length(pfad) LIMIT 50", delegate(SqlDb.SqlZeile z)
                {
                    BibDokument d = new BibDokument();
                    d.Id = z.Zahl(0); d.Anzeige = z.Text(1); d.Seiten = (int)z.Zahl(2);
                    string a = d.Anzeige.Replace('/', Path.DirectorySeparatorChar).Replace('\\', Path.DirectorySeparatorChar);
                    if (string.Equals(a, g, StringComparison.OrdinalIgnoreCase)) { genau = d; return false; }
                    if (teil == null) teil = d;
                    return true;
                }, datei.Trim(), "%" + g + "%", "%" + name);
            }
            return genau ?? teil;
        }

        // Liste der Dokumente (für library_list); filter leer = alle
        public static List<BibDokument> Liste(string index, string filter, int grenze, out long gesamt)
        {
            List<BibDokument> r = new List<BibDokument>();
            gesamt = 0;
            if (!Vorhanden(index)) return r;
            string f = (filter ?? "").Trim();
            using (SqlDb db = Oeffnen(index))
            {
                gesamt = db.Zahl("SELECT COUNT(*) FROM dokumente WHERE seiten > 0 AND (? = '' OR pfad LIKE ?)", f, "%" + f + "%");
                db.Abfrage("SELECT id, pfad, seiten, ohne_text FROM dokumente WHERE seiten > 0 AND (? = '' OR pfad LIKE ?) ORDER BY pfad LIMIT ?", delegate(SqlDb.SqlZeile z)
                {
                    BibDokument d = new BibDokument();
                    d.Id = z.Zahl(0); d.Anzeige = z.Text(1); d.Seiten = (int)z.Zahl(2); d.OhneText = z.Zahl(3) == 1;
                    r.Add(d);
                    return true;
                }, f, "%" + f + "%", grenze);
            }
            return r;
        }

        public static DateTime Stand(string index)
        {
            if (!Vorhanden(index) || SqliteFehlt() != null) return DateTime.MinValue;
            try
            {
                using (SqlDb db = Oeffnen(index))
                {
                    long t;
                    string s = Meta(db, "stand");
                    if (s != null && long.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out t)) return new DateTime(t, DateTimeKind.Utc);
                }
            }
            catch { }
            return DateTime.MinValue;
        }

        // Schneller Abgleich Ordner ⇄ Index, ohne eine Datei zu öffnen: liest nur Namen, Größe und Änderungszeit.
        // neu/geaendert/weg = Anzahl der Dateien, die „Indexieren“ lesen bzw. entfernen würde.
        // juengste = Änderungszeit (UTC) der jüngsten neuen oder geänderten Datei, um laufende Kopiervorgänge abzuwarten.
        public static int Abweichungen(string ordner, string index, List<string> ausschliessen, out int neu, out int geaendert, out int weg, out DateTime juengste)
        {
            neu = geaendert = weg = 0;
            juengste = DateTime.MinValue;
            if (!Vorhanden(index) || SqliteFehlt() != null || !Directory.Exists(Lang(ordner))) return 0;
            List<string> aus = new List<string>(ausschliessen ?? new List<string>());
            aus.Add(index);
            List<Datei> dateien = Sammeln(ordner, aus, new List<string>(), null);
            Dictionary<string, long[]> alt = new Dictionary<string, long[]>(StringComparer.OrdinalIgnoreCase);
            using (SqlDb db = Oeffnen(index))
            {
                string bisher = Meta(db, "ordner");
                if (bisher != null && !string.Equals(bisher.TrimEnd('\\', '/'), ordner.TrimEnd('\\', '/'), StringComparison.OrdinalIgnoreCase)) return 0;   // Index gehört zu einem anderen Ordner: das erste Einlesen nur von Hand
                db.Abfrage("SELECT pfad, groesse, zeit FROM dokumente WHERE extern = 0", delegate(SqlDb.SqlZeile z)
                {
                    alt[z.Text(0)] = new long[] { z.Zahl(1), z.Zahl(2) };
                    return true;
                });
            }
            HashSet<string> da = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (Datei d in dateien)
            {
                da.Add(d.Anzeige);
                long[] a;
                bool bekannt = alt.TryGetValue(d.Anzeige, out a);
                if (bekannt && a[0] == d.Groesse && a[1] == d.Zeit) continue;
                if (bekannt) geaendert++; else neu++;
                DateTime t = new DateTime(d.Zeit, DateTimeKind.Utc);
                if (t > juengste) juengste = t;
            }
            foreach (string k in alt.Keys) if (!da.Contains(k)) weg++;
            return neu + geaendert + weg;
        }

        // Wurde das letzte Indexieren nicht zu Ende gebracht (Starter geschlossen)?
        public static bool Unterbrochen(string index)
        {
            if (!Vorhanden(index) || SqliteFehlt() != null) return false;
            try { using (SqlDb db = Oeffnen(index)) return Meta(db, "unterbrochen") == "1"; }
            catch { return false; }
        }

        public static string Zusammenfassung(string index)
        {
            if (!Vorhanden(index)) return "Noch kein Index.";
            string fehlt = SqliteFehlt();
            if (fehlt != null) return fehlt;
            try { using (SqlDb db = Oeffnen(index)) return Zusammenfassung(db); }
            catch (Exception ex) { return "Index nicht lesbar: " + ex.Message; }
        }

        static string Zusammenfassung(SqlDb db)
        {
            long doks = 0, seiten = 0, ohne = 0, ocr = 0;
            db.Abfrage("SELECT COUNT(*), COALESCE(SUM(seiten), 0), COALESCE(SUM(ohne_text), 0), COALESCE(SUM(CASE WHEN ocr = 1 AND ohne_text = 0 THEN 1 ELSE 0 END), 0) FROM dokumente WHERE seiten > 0",
                delegate(SqlDb.SqlZeile z) { doks = z.Zahl(0); seiten = z.Zahl(1); ohne = z.Zahl(2); ocr = z.Zahl(3); return false; });
            if (doks == 0) return "Noch kein Index.";
            string st = Meta(db, "stand");
            long t;
            string stand = st != null && long.TryParse(st, NumberStyles.Integer, CultureInfo.InvariantCulture, out t)
                ? " · Stand " + new DateTime(t, DateTimeKind.Utc).ToLocalTime().ToString("dd.MM.yyyy HH:mm", CultureInfo.InvariantCulture) : "";
            return Zahl(doks) + " Dokumente, " + Zahl(seiten) + " Seiten"
                + (ocr > 0 ? ", " + Zahl(ocr) + " per Texterkennung" : "")
                + (ohne > 0 ? ", " + Zahl(ohne) + " ohne Text (gescannt)" : "") + stand;
        }

        // pdftotext suchen: neben dem Starter (werkzeuge\poppler), im Suchpfad, üblicher Linux-Ort
        public static string PdftotextFinden(string programmOrdner)
        {
            string exe = Path.DirectorySeparatorChar == '\\' ? "pdftotext.exe" : "pdftotext";
            try
            {
                string p = Path.Combine(programmOrdner, "werkzeuge", "poppler");
                if (Directory.Exists(p))
                    foreach (string f in Directory.GetFiles(p, exe, SearchOption.AllDirectories)) return f;
            }
            catch { }
            foreach (string d in (Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator))
            {
                try { string f = Path.Combine(d.Trim().Trim('"'), exe); if (d.Trim().Length > 0 && File.Exists(f)) return f; } catch { }
            }
            if (File.Exists("/usr/bin/pdftotext")) return "/usr/bin/pdftotext";
            return null;
        }
    }
}

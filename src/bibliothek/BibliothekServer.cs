// BibliothekServer.cs
// nachschlagewerk.exe: MCP-Server (stdio, JSON-RPC 2.0) für Claude Code. Durchsucht den PDF-Ordner,
// den der Starter indexiert hat, und wandelt PDFs bei Bedarf in Markdown (oder mit Gestaltung in HTML) um. Werkzeuge:
//   library_search   Volltextsuche, Treffer mit Datei, Seite und Auszug
//   library_read     Seiten eines Dokuments als Markdown lesen
//   library_list     Dokumente auflisten
//   pdf_to_markdown  eine PDF in eine .md-Datei umwandeln (geht auch gleich in den Index)
//   pdf_to_html      eine PDF mit Gestaltung (Positionen, Schriften, Farben, Seitenbilder) in HTML umwandeln
// Einstellungen über Umgebungsvariablen: NSW_INDEX, NSW_ORDNER, NSW_PDFTOTEXT.
// Wird von build.cmd als eigene Konsolen-Datei gebaut (zusammen mit src\Bibliothek.cs und src\Sqlite.cs).
// Der Index liegt in NSW_INDEX\nachschlagewerk.db (SQLite FTS5) und wird je Anfrage frisch gelesen,
// der Starter kann währenddessen weiter indexieren.

using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Web.Script.Serialization;

namespace ModellStarter
{
    static class BibliothekServer
    {
        static readonly JavaScriptSerializer Js = new JavaScriptSerializer();
        static TextWriter aus;
        static string index, ordner, pdftotext;

        static int Main(string[] args)
        {
            Js.MaxJsonLength = int.MaxValue;
            try { SqlDb.Laden(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "sqlite3.dll")); } catch { }
            index = Environment.GetEnvironmentVariable("NSW_INDEX") ?? "";
            ordner = Environment.GetEnvironmentVariable("NSW_ORDNER") ?? "";
            pdftotext = Environment.GetEnvironmentVariable("NSW_PDFTOTEXT") ?? "";
            if (args.Length >= 2 && args[0] == "--test")
            {
                try { Console.WriteLine(Suche(args[1], 5, "")); return 0; }
                catch (Exception ex) { Console.WriteLine("Fehler: " + ex.Message); return 1; }
            }
            TextReader ein = new StreamReader(Console.OpenStandardInput(), new UTF8Encoding(false));
            StreamWriter w = new StreamWriter(Console.OpenStandardOutput(), new UTF8Encoding(false));
            w.AutoFlush = true;
            w.NewLine = "\n";
            aus = w;
            string zeile;
            while ((zeile = ein.ReadLine()) != null)
            {
                if (zeile.Trim().Length == 0) continue;
                Dictionary<string, object> n;
                try { n = Js.DeserializeObject(zeile) as Dictionary<string, object>; }
                catch { Fehler(null, -32700, "Parse error"); continue; }
                if (n == null) continue;
                try { Bearbeiten(n); }
                catch (Exception ex) { object id; if (n.TryGetValue("id", out id)) Fehler(id, -32603, ex.Message); }
            }
            return 0;
        }

        static void Laden()
        {
            string fehlt = Bibliothek.SqliteFehlt();
            if (fehlt != null) throw new Exception(fehlt);
            if (!Bibliothek.Vorhanden(index)) throw new Exception("Das Nachschlagewerk ist noch nicht indexiert. Im Modell-Starter, Reiter Gedächtnis, auf „Indexieren“ drücken.");
        }

        static void Bearbeiten(Dictionary<string, object> n)
        {
            object id;
            bool hatId = n.TryGetValue("id", out id) && id != null;
            string methode = n.ContainsKey("method") ? n["method"] as string : null;
            Dictionary<string, object> p = n.ContainsKey("params") ? n["params"] as Dictionary<string, object> : null;
            if (methode == null || !hatId) return;
            switch (methode)
            {
                case "initialize":
                {
                    string version = p != null && p.ContainsKey("protocolVersion") ? p["protocolVersion"] as string : null;
                    Dictionary<string, object> r = new Dictionary<string, object>();
                    r["protocolVersion"] = version ?? "2025-06-18";
                    r["capabilities"] = new Dictionary<string, object> { { "tools", new Dictionary<string, object> { { "listChanged", false } } } };
                    r["serverInfo"] = new Dictionary<string, object> { { "name", "nachschlagewerk" }, { "version", "1.0" } };
                    r["instructions"] = "The user's reference library (standards, technical literature). Use library_search first, cite file and page, then library_read for details.";
                    Antwort(id, r);
                    break;
                }
                case "ping": Antwort(id, new Dictionary<string, object>()); break;
                case "tools/list":
                    Antwort(id, new Dictionary<string, object> { { "tools", new object[] {
                        Werkzeug("library_search", "Full-text search in the user's reference library (standards such as DIN/EN/ISO, technical books, manuals). Returns file, page and a snippet for the best matching pages. Use precise technical terms; German and English work. Always cite file and page in the answer.",
                            new object[] { "query" }, Feld("query", "string", "Search terms, e.g. 'Schweißnaht Prüfung Ausführungsklasse EXC2'"), Feld("count", "integer", "Number of results (1-30, default 10)"), Feld("file_filter", "string", "Optional: only files whose path contains this text, e.g. 'DIN EN 1090'")),
                        Werkzeug("library_read", "Read one or more pages of a library document as Markdown. Use the file and page from library_search.",
                            new object[] { "file", "page" }, Feld("file", "string", "File as shown by library_search or library_list"), Feld("page", "integer", "First page (1-based)"), Feld("pages", "integer", "Number of pages to read (1-5, default 1)")),
                        Werkzeug("library_list", "List the documents in the reference library with their page counts.",
                            new object[0], Feld("filter", "string", "Optional: only files whose path contains this text")),
                        Werkzeug("pdf_to_markdown", "Convert a PDF file to a Markdown (.md) file that is faster to read. The result is also added to the library index. Returns the path of the .md file.",
                            new object[] { "path" }, Feld("path", "string", "PDF path (absolute, relative to the working folder, or a file name from the library)"), Feld("output", "string", "Optional: path of the .md file to write (default: same name in the working folder)")),
                        Werkzeug("pdf_to_html", "Convert a PDF to HTML that keeps the layout: text positions, fonts, sizes, colors, plus one background image per page with graphics and pictures. Use this only when the design matters, e.g. to rebuild a document, form or template in the same look. For the content of a PDF use pdf_to_markdown or library_read instead: the HTML needs several times more tokens. Returns the path of the .html file; read it (or only the pages you need) and open the page images to see the design.",
                            new object[] { "path" }, Feld("path", "string", "PDF path (absolute, relative to the working folder, or a file name from the library)"), Feld("output", "string", "Optional: path of the .html file to write (default: folder '<name>-html' in the working folder)"), Feld("first_page", "integer", "Optional: first page to convert (default 1)"), Feld("last_page", "integer", "Optional: last page to convert (default: last page)"), Feld("images", "boolean", "Optional: also write the page background images (default true)")),
                    } } });
                    break;
                case "tools/call":
                {
                    string name = p != null && p.ContainsKey("name") ? p["name"] as string : "";
                    Dictionary<string, object> a = p != null && p.ContainsKey("arguments") ? p["arguments"] as Dictionary<string, object> : null;
                    if (a == null) a = new Dictionary<string, object>();
                    string text; bool fehler = false;
                    try
                    {
                        if (name == "library_search") text = Suche(Str(a, "query"), Zahl(a, "count", 10, 1, 30), Str(a, "file_filter"));
                        else if (name == "library_read") text = Lesen(Str(a, "file"), Zahl(a, "page", 1, 1, 100000), Zahl(a, "pages", 1, 1, 5));
                        else if (name == "library_list") text = Liste(Str(a, "filter"));
                        else if (name == "pdf_to_markdown") text = Umwandeln(Str(a, "path"), Str(a, "output"));
                        else if (name == "pdf_to_html") text = ZuHtml(Str(a, "path"), Str(a, "output"), Zahl(a, "first_page", 0, 0, 100000), Zahl(a, "last_page", 0, 0, 100000), Str(a, "images").ToLowerInvariant() != "false");
                        else { Fehler(id, -32602, "Unknown tool: " + name); return; }
                    }
                    catch (Exception ex) { text = "Fehler: " + ex.Message; fehler = true; }
                    Dictionary<string, object> inhalt = new Dictionary<string, object> { { "type", "text" }, { "text", text } };
                    Antwort(id, new Dictionary<string, object> { { "content", new object[] { inhalt } }, { "isError", fehler } });
                    break;
                }
                default: Fehler(id, -32601, "Method not found: " + methode); break;
            }
        }

        static string Suche(string frage, int anzahl, string filter)
        {
            Laden();
            List<BibTreffer> l = Bibliothek.Suchen(index, frage, anzahl, filter);
            if (l.Count == 0) return "Keine Treffer für: " + frage + ". Andere Begriffe oder Synonyme versuchen.";
            StringBuilder sb = new StringBuilder("Treffer im Nachschlagewerk für: " + frage + "\n\n");
            for (int i = 0; i < l.Count; i++)
                sb.Append((i + 1) + ". " + l[i].Datei + ", Seite " + l[i].Seite + "\n   " + l[i].Auszug + "\n\n");
            return sb.ToString().TrimEnd();
        }

        static string Lesen(string datei, int seite, int anzahl)
        {
            Laden();
            BibDokument d = Bibliothek.DokumentFinden(index, datei);
            if (d == null) throw new Exception("Datei nicht im Nachschlagewerk: " + datei + ". library_list zeigt die Dateien.");
            StringBuilder sb = new StringBuilder("# " + d.Anzeige + " (" + d.Seiten + " Seiten)\n");
            for (int s = seite; s < seite + anzahl && s <= d.Seiten; s++)
                sb.Append("\n## Seite " + s + "\n\n" + Bibliothek.SeiteLesen(index, d, s) + "\n");
            string t = sb.ToString();
            return t.Length > 40000 ? t.Substring(0, 40000) + "\n\n[… gekürzt]" : t;
        }

        static string Liste(string filter)
        {
            Laden();
            StringBuilder sb = new StringBuilder();
            long n;
            List<BibDokument> l = Bibliothek.Liste(index, filter, 300, out n);
            foreach (BibDokument d in l) sb.Append(d.Anzeige + " (" + d.Seiten + " S." + (d.OhneText ? ", gescannt ohne Text" : "") + ")\n");
            return (n > l.Count ? "Erste " + l.Count + " von " + n + " passenden Dokumenten (mit filter eingrenzen):\n" : n + " Dokumente:\n") + sb.ToString().TrimEnd();
        }

        static string Umwandeln(string pfad, string ziel)
        {
            if (pfad.Length == 0) throw new Exception("Pfad fehlt.");
            string voll = Path.IsPathRooted(pfad) ? pfad : Path.GetFullPath(pfad);
            if (!File.Exists(voll) && ordner.Length > 0 && File.Exists(Path.Combine(ordner, pfad))) voll = Path.Combine(ordner, pfad);
            string md; int seiten; bool ohne = false;
            bool imIndex = false;
            if (!File.Exists(voll))
            {
                // Name aus der Bibliothek: dort liegt das Markdown schon fertig
                try { Laden(); } catch { }
                BibDokument d = Bibliothek.Vorhanden(index) ? Bibliothek.DokumentFinden(index, pfad) : null;
                if (d == null) throw new Exception("Datei nicht gefunden: " + pfad);
                md = Bibliothek.MarkdownLesen(index, d);
                seiten = d.Seiten;
                imIndex = true;
                voll = d.Anzeige;
            }
            else md = Bibliothek.TextZuMarkdown(Bibliothek.PdfText(pdftotext, voll), Path.GetFileNameWithoutExtension(voll), out seiten, out ohne);

            if (ziel.Length == 0) ziel = Path.Combine(Environment.CurrentDirectory, Path.GetFileNameWithoutExtension(voll) + ".md");
            else if (!Path.IsPathRooted(ziel)) ziel = Path.GetFullPath(ziel);
            string zo = Path.GetDirectoryName(ziel);
            if (!string.IsNullOrEmpty(zo)) Directory.CreateDirectory(zo);
            File.WriteAllText(ziel, md, new UTF8Encoding(false));

            // außerhalb des Bibliotheksordners: gleich in den Index nachtragen
            if (!imIndex && index.Length > 0)
            {
                bool inBib = ordner.Length > 0 && Path.GetFullPath(voll).StartsWith(Path.GetFullPath(ordner), StringComparison.OrdinalIgnoreCase) && Bibliothek.Vorhanden(index);
                if (!inBib) { try { Bibliothek.Nachtragen(index, voll, md); imIndex = true; } catch { } }
                else imIndex = true;
            }
            return "Umgewandelt: " + voll + "\nMarkdown: " + ziel + " (" + seiten + " Seiten, Seiten mit <!-- Seite N --> markiert)"
                + (ohne ? "\nHinweis: Die PDF enthält kaum Text (wohl gescannt). Liegt sie im Nachschlagewerk-Ordner, macht die Texterkennung des Starters sie durchsuchbar." : "")
                + (imIndex ? "\nIm Nachschlagewerk durchsuchbar." : "");
        }

        // PDF mit Gestaltung nach HTML (pdftohtml aus Poppler, liegt neben pdftotext)
        static string ZuHtml(string pfad, string ziel, int von, int bis, bool bilder)
        {
            if (pfad.Length == 0) throw new Exception("Pfad fehlt.");
            string voll = Path.IsPathRooted(pfad) ? pfad : Path.GetFullPath(pfad);
            if (!File.Exists(voll) && ordner.Length > 0 && File.Exists(Path.Combine(ordner, pfad))) voll = Path.Combine(ordner, pfad);
            if (!File.Exists(voll))
            {
                // Name aus der Bibliothek
                BibDokument d = null;
                try { Laden(); d = Bibliothek.DokumentFinden(index, pfad); } catch { }
                string dp = d == null ? null : (Path.IsPathRooted(d.Anzeige) ? d.Anzeige : Path.Combine(ordner, d.Anzeige));
                if (dp == null || !dp.EndsWith(".pdf", StringComparison.OrdinalIgnoreCase) || !File.Exists(Bibliothek.Lang(dp))) throw new Exception("PDF nicht gefunden: " + pfad);
                voll = dp;
            }
            string exe = PdftohtmlFinden();
            if (exe == null) throw new Exception("pdftohtml fehlt. Im Starter unter „Nachschlagewerk“ auf „PDF-Werkzeug installieren“ drücken.");

            string name = Path.GetFileNameWithoutExtension(voll);
            if (ziel.Length == 0) ziel = Path.Combine(Environment.CurrentDirectory, name + "-html", name + ".html");
            else if (!Path.IsPathRooted(ziel)) ziel = Path.GetFullPath(ziel);
            if (!ziel.EndsWith(".html", StringComparison.OrdinalIgnoreCase) && !ziel.EndsWith(".htm", StringComparison.OrdinalIgnoreCase)) ziel += ".html";
            string zo = Path.GetDirectoryName(ziel);
            if (!string.IsNullOrEmpty(zo)) Directory.CreateDirectory(zo);

            // pdftohtml mag keine sehr langen Pfade: dann über kurze Namen im Temp-Ordner
            string quelle = voll, ausgabe = ziel, tmpOrdner = null;
            if (voll.Length >= 240 || ziel.Length >= 200)
            {
                tmpOrdner = Path.Combine(Path.GetTempPath(), "nsw-" + Guid.NewGuid().ToString("N"));
                Directory.CreateDirectory(tmpOrdner);
                quelle = Path.Combine(tmpOrdner, "q.pdf");
                File.Copy(Bibliothek.Lang(voll), quelle, true);
                ausgabe = Path.Combine(tmpOrdner, "aus", name.Length > 40 ? name.Substring(0, 40) : name) + ".html";
                Directory.CreateDirectory(Path.GetDirectoryName(ausgabe));
            }
            try
            {
                StringBuilder arg = new StringBuilder("-q -c -s -noframes -enc UTF-8 -nodrm");
                if (von > 0) arg.Append(" -f " + von);
                if (bis > 0) arg.Append(" -l " + bis);
                if (!bilder) arg.Append(" -i");
                arg.Append(" \"" + quelle + "\" \"" + ausgabe + "\"");
                System.Diagnostics.ProcessStartInfo psi = new System.Diagnostics.ProcessStartInfo(exe, arg.ToString());
                psi.UseShellExecute = false;
                psi.CreateNoWindow = true;
                psi.RedirectStandardError = true;
                psi.RedirectStandardOutput = true;
                using (System.Diagnostics.Process p = System.Diagnostics.Process.Start(psi))
                {
                    p.StandardOutput.ReadToEndAsync();
                    string fehler = p.StandardError.ReadToEnd();
                    if (!p.WaitForExit(300000)) { try { p.Kill(); } catch { } throw new Exception("Zeitüberschreitung beim Umwandeln der PDF."); }
                    if (!File.Exists(ausgabe)) throw new Exception("PDF ließ sich nicht umwandeln: " + fehler.Trim());
                }
                List<string> dateien = new List<string>();
                if (tmpOrdner != null)
                {
                    // Ergebnis an den gewünschten Ort; Bildnamen im HTML passen, weil sie relativ sind
                    string basisAlt = Path.GetFileNameWithoutExtension(ausgabe), basisNeu = Path.GetFileNameWithoutExtension(ziel);
                    foreach (string f in Directory.GetFiles(Path.GetDirectoryName(ausgabe)))
                    {
                        string fn = Path.GetFileName(f);
                        if (f == ausgabe) continue;
                        string neu = Path.Combine(zo, fn.StartsWith(basisAlt) ? basisNeu + fn.Substring(basisAlt.Length) : fn);
                        File.Copy(f, Bibliothek.Lang(neu), true);
                    }
                    string html = File.ReadAllText(ausgabe, Encoding.UTF8).Replace("src=\"" + basisAlt, "src=\"" + basisNeu);
                    File.WriteAllText(Bibliothek.Lang(ziel), html, new UTF8Encoding(false));
                }
                int seiten = 0, bildzahl = 0;
                string inhalt = File.ReadAllText(Bibliothek.Lang(ziel), Encoding.UTF8);
                for (int i = inhalt.IndexOf("<!-- Page "); i >= 0; i = inhalt.IndexOf("<!-- Page ", i + 1)) seiten++;
                string bn = Path.GetFileNameWithoutExtension(ziel);
                foreach (string f in Directory.GetFiles(zo, bn + "*.png")) bildzahl++;
                foreach (string f in Directory.GetFiles(zo, bn + "*.jpg")) bildzahl++;
                long tokens = inhalt.Length / 3;
                return "Umgewandelt: " + voll + "\nHTML: " + ziel + " (" + seiten + (seiten == 1 ? " Seite, " : " Seiten, ") + (inhalt.Length / 1024) + " KB, etwa " + tokens.ToString("N0", System.Globalization.CultureInfo.GetCultureInfo("de-DE")) + " Tokens)"
                    + (bildzahl > 0 ? "\nSeitenbilder: " + bildzahl + " Dateien " + bn + "NNN.png im selben Ordner (Hintergrund je Seite mit Grafiken und Bildern)" : "")
                    + "\nAufbau: je Seite ein <div> mit festen Maßen, Text als <p> mit absoluter Position (top/left in px), Schriften und Farben als CSS-Klassen .ftNN."
                    + (tokens > 30000 ? "\nHinweis: groß. Nur die nötigen Seiten lesen (Abschnitte beginnen mit <!-- Page N -->) oder mit first_page/last_page umwandeln." : "");
            }
            finally { if (tmpOrdner != null) try { Directory.Delete(tmpOrdner, true); } catch { } }
        }

        static string PdftohtmlFinden()
        {
            string exe = Path.DirectorySeparatorChar == '\\' ? "pdftohtml.exe" : "pdftohtml";
            if (pdftotext.Length > 0)
            {
                string f = Path.Combine(Path.GetDirectoryName(pdftotext) ?? "", exe);
                if (File.Exists(f)) return f;
            }
            foreach (string d in (Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator))
            {
                try { string f = Path.Combine(d.Trim().Trim('"'), exe); if (d.Trim().Length > 0 && File.Exists(f)) return f; } catch { }
            }
            return File.Exists("/usr/bin/pdftohtml") ? "/usr/bin/pdftohtml" : null;
        }

        // ------------------------------------------------------------ JSON-Hilfen

        static Dictionary<string, object> Feld(string name, string typ, string beschreibung)
        {
            return new Dictionary<string, object> { { "__name", name }, { "type", typ }, { "description", beschreibung } };
        }

        static Dictionary<string, object> Werkzeug(string name, string beschreibung, object[] pflicht, params Dictionary<string, object>[] felder)
        {
            Dictionary<string, object> props = new Dictionary<string, object>();
            foreach (Dictionary<string, object> f in felder)
            {
                string n = (string)f["__name"];
                f.Remove("__name");
                props[n] = f;
            }
            return new Dictionary<string, object>
            {
                { "name", name }, { "description", beschreibung },
                { "inputSchema", new Dictionary<string, object> { { "type", "object" }, { "properties", props }, { "required", pflicht } } },
            };
        }

        static string Str(Dictionary<string, object> d, string k) { object o; return d.TryGetValue(k, out o) && o != null ? o.ToString() : ""; }

        static int Zahl(Dictionary<string, object> d, string k, int standard, int min, int max)
        {
            object o;
            if (!d.TryGetValue(k, out o) || o == null) return standard;
            try { return Math.Max(min, Math.Min(max, Convert.ToInt32(o))); } catch { return standard; }
        }

        static void Antwort(object id, object ergebnis)
        {
            aus.WriteLine(Js.Serialize(new Dictionary<string, object> { { "jsonrpc", "2.0" }, { "id", id }, { "result", ergebnis } }));
        }

        static void Fehler(object id, int code, string text)
        {
            aus.WriteLine(Js.Serialize(new Dictionary<string, object> { { "jsonrpc", "2.0" }, { "id", id },
                { "error", new Dictionary<string, object> { { "code", code }, { "message", text } } } }));
        }
    }
}

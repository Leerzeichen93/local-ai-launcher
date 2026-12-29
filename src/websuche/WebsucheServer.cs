// WebsucheServer.cs
// websuche.exe: kleiner MCP-Server (Model Context Protocol, stdio, JSON-RPC 2.0) für Claude Code.
// Der Modell-Starter trägt ihn beim Start von Claude Code ein (--mcp-config). Werkzeuge:
//   web_search    Suche im Internet (Anbieter aus WEBSUCHE_ANBIETER: duckduckgo, brave, searxng, tavily)
//   read_webpage  Webseite als Text lesen
// Jeder Aufruf läuft in einem eigenen Thread und endet spätestens nach FRIST Sekunden mit einer Antwort.
// So blockiert eine hängende Seite weder den Abbruch (Esc in Claude Code) noch die nächste Suche.
// Einstellungen kommen über Umgebungsvariablen aus dem Reiter "Werkzeuge".
// Wird von build.cmd als eigene Konsolen-Datei gebaut (zusammen mit src\Websuche.cs).

using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Text;
using System.Threading;
using System.Web.Script.Serialization;

namespace ModellStarter
{
    static class WebsucheServer
    {
        const int FRIST = 45;   // Sekunden je Aufruf, alles zusammen (Verbinden, Warten, Laden)
        static readonly object schreibSperre = new object();
        static TextWriter aus;

        // Ein laufender Werkzeugaufruf
        class Aufruf
        {
            public bool Erledigt;            // beantwortet oder abgebrochen: es darf keine (weitere) Antwort folgen
            public HttpWebRequest Anfrage;   // zum Abbrechen der Verbindung

            // true nur für den Ersten, der den Aufruf abschließt
            public bool Abschliessen()
            {
                lock (this) { if (Erledigt) return false; Erledigt = true; return true; }
            }

            public void Merken(HttpWebRequest r)
            {
                bool zuSpaet;
                lock (this) { Anfrage = r; zuSpaet = Erledigt; }
                if (zuSpaet) Trennen();
            }

            public void Trennen()
            {
                HttpWebRequest r;
                lock (this) r = Anfrage;
                if (r != null) ThreadPool.QueueUserWorkItem(delegate { try { r.Abort(); } catch { } });
            }
        }

        static readonly Dictionary<string, Aufruf> laufende = new Dictionary<string, Aufruf>();

        static JavaScriptSerializer NeuJs()
        {
            JavaScriptSerializer js = new JavaScriptSerializer();
            js.MaxJsonLength = int.MaxValue;
            return js;
        }

        static string Umg(string n, string standard)
        {
            string w = Environment.GetEnvironmentVariable(n);
            return string.IsNullOrEmpty(w) ? standard : w;
        }

        static int Main(string[] args)
        {
            ServicePointManager.DefaultConnectionLimit = 20;   // Standard sind 2 je Server: hängende Anfragen würden neue aufhalten
            // Testaufruf ohne Claude Code: websuche.exe --test "frage"
            if (args.Length >= 2 && args[0] == "--test")
            {
                try { Console.WriteLine(Suche(args[1], 5)); return 0; }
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
                Dictionary<string, object> nachricht;
                try { nachricht = NeuJs().DeserializeObject(zeile) as Dictionary<string, object>; }
                catch { Fehler(null, -32700, "Parse error"); continue; }
                if (nachricht == null) continue;
                try { Bearbeiten(nachricht); }
                catch (Exception ex)
                {
                    object id;
                    if (nachricht.TryGetValue("id", out id)) Fehler(id, -32603, ex.Message);
                }
            }
            return 0;
        }

        static void Bearbeiten(Dictionary<string, object> n)
        {
            object id;
            bool hatId = n.TryGetValue("id", out id) && id != null;
            string methode = n.ContainsKey("method") ? n["method"] as string : null;
            Dictionary<string, object> p = n.ContainsKey("params") ? n["params"] as Dictionary<string, object> : null;
            if (methode == "notifications/cancelled")
            {
                object rid;
                if (p != null && p.TryGetValue("requestId", out rid) && rid != null) Abbrechen(rid);
                return;
            }
            if (methode == null || !hatId) return;   // Antworten und Benachrichtigungen (notifications/initialized …)

            switch (methode)
            {
                case "initialize":
                {
                    string version = p != null && p.ContainsKey("protocolVersion") ? p["protocolVersion"] as string : null;
                    Dictionary<string, object> r = new Dictionary<string, object>();
                    r["protocolVersion"] = version ?? "2025-06-18";
                    r["capabilities"] = new Dictionary<string, object> { { "tools", new Dictionary<string, object> { { "listChanged", false } } } };
                    r["serverInfo"] = new Dictionary<string, object> { { "name", "websuche" }, { "version", "1.0" } };
                    r["instructions"] = "Use web_search to find current information on the internet, then read_webpage to read a result in full.";
                    Antwort(id, r);
                    break;
                }
                case "ping":
                    Antwort(id, new Dictionary<string, object>());
                    break;
                case "tools/list":
                    Antwort(id, new Dictionary<string, object> { { "tools", new object[] { SucheWerkzeug(), LesenWerkzeug() } } });
                    break;
                case "tools/call":
                {
                    string name = p != null && p.ContainsKey("name") ? p["name"] as string : "";
                    Dictionary<string, object> a = p != null && p.ContainsKey("arguments") ? p["arguments"] as Dictionary<string, object> : null;
                    if (a == null) a = new Dictionary<string, object>();
                    if (name != "web_search" && name != "read_webpage") { Fehler(id, -32602, "Unknown tool: " + name); return; }
                    Starten(id, name, a);
                    break;
                }
                default:
                    Fehler(id, -32601, "Method not found: " + methode);
                    break;
            }
        }

        static void Starten(object id, string name, Dictionary<string, object> a)
        {
            Aufruf aufruf = new Aufruf();
            lock (laufende) laufende[id.ToString()] = aufruf;
            Thread arbeit = new Thread(delegate()
            {
                string text; bool fehler = false;
                Websuche.BeiAnfrage = aufruf.Merken;
                try { text = Ausfuehren(name, a); }
                catch (Exception ex) { text = "Fehler: " + ex.Message; fehler = true; }
                Abschluss(id, aufruf, text, fehler);
            });
            arbeit.IsBackground = true;
            Thread wache = new Thread(delegate()
            {
                if (arbeit.Join(FRIST * 1000)) return;
                string was = name == "web_search" ? "Die Suche mit " + Websuche.AnbieterText(Umg("WEBSUCHE_ANBIETER", "duckduckgo")) : "Die Webseite";
                Abschluss(id, aufruf, "Fehler: " + was + " hat nach " + FRIST + " Sekunden nicht geantwortet."
                    + (name == "web_search" ? " Bitte im Starter im Reiter „Werkzeuge“ die Websuche testen oder einen anderen Anbieter wählen." : ""), true);
                aufruf.Trennen();
            });
            wache.IsBackground = true;
            arbeit.Start();
            wache.Start();
        }

        static string Ausfuehren(string name, Dictionary<string, object> a)
        {
            object o;
            if (name == "web_search")
            {
                int anzahl = 8;
                if (a.TryGetValue("count", out o) && o != null) { try { anzahl = Convert.ToInt32(o); } catch { } }
                return Suche(Str(a, "query"), anzahl);
            }
            int max = 12000;
            if (a.TryGetValue("max_chars", out o) && o != null) { try { max = Math.Max(1000, Math.Min(60000, Convert.ToInt32(o))); } catch { } }
            return Websuche.SeiteLesen(Str(a, "url"), max);
        }

        static void Abschluss(object id, Aufruf aufruf, string text, bool fehler)
        {
            if (!aufruf.Abschliessen()) return;
            Vergessen(id, aufruf);
            Dictionary<string, object> inhalt = new Dictionary<string, object> { { "type", "text" }, { "text", text } };
            Antwort(id, new Dictionary<string, object> { { "content", new object[] { inhalt } }, { "isError", fehler } });
        }

        // Esc in Claude Code: Verbindung trennen, keine Antwort mehr schicken (so verlangt es MCP)
        static void Abbrechen(object id)
        {
            Aufruf aufruf;
            lock (laufende) if (!laufende.TryGetValue(id.ToString(), out aufruf)) return;
            if (!aufruf.Abschliessen()) return;
            Vergessen(id, aufruf);
            aufruf.Trennen();
        }

        static void Vergessen(object id, Aufruf aufruf)
        {
            Aufruf a;
            lock (laufende) if (laufende.TryGetValue(id.ToString(), out a) && a == aufruf) laufende.Remove(id.ToString());
        }

        static string Suche(string frage, int anzahl)
        {
            string hinweis;
            List<SuchTreffer> l = Websuche.Suchen(Umg("WEBSUCHE_ANBIETER", "duckduckgo"), Umg("WEBSUCHE_SCHLUESSEL", ""),
                Umg("WEBSUCHE_ADRESSE", ""), Umg("WEBSUCHE_SEARXNG_START", ""), Umg("WEBSUCHE_AUSWEICHEN", "nein") == "ja", frage, anzahl, out hinweis);
            string text = Websuche.AlsText(l, frage);
            return hinweis.Length > 0 ? text + "\n\n(" + hinweis + ")" : text;
        }

        static Dictionary<string, object> SucheWerkzeug()
        {
            return new Dictionary<string, object>
            {
                { "name", "web_search" },
                { "description", "Search the internet (like Google) and return titles, URLs and short snippets of the best results. "
                    + "Use it for current events, documentation, error messages, prices or anything not in your knowledge. "
                    + "Then use read_webpage on the most relevant URL to read it." },
                { "inputSchema", new Dictionary<string, object>
                    {
                        { "type", "object" },
                        { "properties", new Dictionary<string, object>
                            {
                                { "query", new Dictionary<string, object> { { "type", "string" }, { "description", "Search terms" } } },
                                { "count", new Dictionary<string, object> { { "type", "integer" }, { "description", "Number of results (1-20, default 8)" } } },
                            } },
                        { "required", new object[] { "query" } },
                    } },
            };
        }

        static Dictionary<string, object> LesenWerkzeug()
        {
            return new Dictionary<string, object>
            {
                { "name", "read_webpage" },
                { "description", "Download a web page and return its readable text (without HTML). Use it after web_search to read a result." },
                { "inputSchema", new Dictionary<string, object>
                    {
                        { "type", "object" },
                        { "properties", new Dictionary<string, object>
                            {
                                { "url", new Dictionary<string, object> { { "type", "string" }, { "description", "Full URL starting with http:// or https://" } } },
                                { "max_chars", new Dictionary<string, object> { { "type", "integer" }, { "description", "Maximum characters to return (default 12000)" } } },
                            } },
                        { "required", new object[] { "url" } },
                    } },
            };
        }

        static string Str(Dictionary<string, object> d, string k)
        {
            object o;
            return d.TryGetValue(k, out o) && o != null ? o.ToString() : "";
        }

        static void Senden(Dictionary<string, object> r)
        {
            string zeile = NeuJs().Serialize(r);
            lock (schreibSperre) aus.WriteLine(zeile);
        }

        static void Antwort(object id, object ergebnis)
        {
            Dictionary<string, object> r = new Dictionary<string, object> { { "jsonrpc", "2.0" }, { "id", id }, { "result", ergebnis } };
            Senden(r);
        }

        static void Fehler(object id, int code, string text)
        {
            Dictionary<string, object> r = new Dictionary<string, object>
            {
                { "jsonrpc", "2.0" }, { "id", id },
                { "error", new Dictionary<string, object> { { "code", code }, { "message", text } } }
            };
            Senden(r);
        }
    }
}

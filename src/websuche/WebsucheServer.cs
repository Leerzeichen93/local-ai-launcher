// WebsucheServer.cs
// websuche.exe: kleiner MCP-Server (Model Context Protocol, stdio, JSON-RPC 2.0) für Claude Code.
// Der Modell-Starter trägt ihn beim Start von Claude Code ein (--mcp-config). Werkzeuge:
//   web_search    Suche im Internet (Anbieter aus WEBSUCHE_ANBIETER: duckduckgo, brave, searxng)
//   read_webpage  Webseite als Text lesen
// Einstellungen kommen über Umgebungsvariablen aus dem Reiter "Werkzeuge".
// Wird von build.cmd als eigene Konsolen-Datei gebaut (zusammen mit src\Websuche.cs).

using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Web.Script.Serialization;

namespace ModellStarter
{
    static class WebsucheServer
    {
        static readonly JavaScriptSerializer Js = new JavaScriptSerializer();
        static TextWriter aus;

        static string Umg(string n, string standard)
        {
            string w = Environment.GetEnvironmentVariable(n);
            return string.IsNullOrEmpty(w) ? standard : w;
        }

        static int Main(string[] args)
        {
            Js.MaxJsonLength = int.MaxValue;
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
                try { nachricht = Js.DeserializeObject(zeile) as Dictionary<string, object>; }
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
                    string text; bool fehler = false;
                    try
                    {
                        if (name == "web_search")
                        {
                            int anzahl = 8;
                            object o;
                            if (a.TryGetValue("count", out o) && o != null) { try { anzahl = Convert.ToInt32(o); } catch { } }
                            text = Suche(Str(a, "query"), anzahl);
                        }
                        else if (name == "read_webpage")
                        {
                            int max = 12000;
                            object o;
                            if (a.TryGetValue("max_chars", out o) && o != null) { try { max = Math.Max(1000, Math.Min(60000, Convert.ToInt32(o))); } catch { } }
                            text = Websuche.SeiteLesen(Str(a, "url"), max);
                        }
                        else { Fehler(id, -32602, "Unknown tool: " + name); return; }
                    }
                    catch (Exception ex) { text = "Fehler: " + ex.Message; fehler = true; }
                    Dictionary<string, object> inhalt = new Dictionary<string, object> { { "type", "text" }, { "text", text } };
                    Antwort(id, new Dictionary<string, object> { { "content", new object[] { inhalt } }, { "isError", fehler } });
                    break;
                }
                default:
                    Fehler(id, -32601, "Method not found: " + methode);
                    break;
            }
        }

        static string Suche(string frage, int anzahl)
        {
            List<SuchTreffer> l = Websuche.Suchen(Umg("WEBSUCHE_ANBIETER", "duckduckgo"), Umg("WEBSUCHE_SCHLUESSEL", ""),
                Umg("WEBSUCHE_ADRESSE", ""), frage, anzahl);
            return Websuche.AlsText(l, frage);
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

        static void Antwort(object id, object ergebnis)
        {
            Dictionary<string, object> r = new Dictionary<string, object> { { "jsonrpc", "2.0" }, { "id", id }, { "result", ergebnis } };
            aus.WriteLine(Js.Serialize(r));
        }

        static void Fehler(object id, int code, string text)
        {
            Dictionary<string, object> r = new Dictionary<string, object>
            {
                { "jsonrpc", "2.0" }, { "id", id },
                { "error", new Dictionary<string, object> { { "code", code }, { "message", text } } }
            };
            aus.WriteLine(Js.Serialize(r));
        }
    }
}

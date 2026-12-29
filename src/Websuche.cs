// Websuche.cs
// Suche im Internet für Claude Code mit lokalem Modell. Wird zweimal verwendet:
// im Starter (Knopf "Testen") und in websuche.exe, dem kleinen MCP-Server, den Claude Code startet.
// Anbieter:
//   duckduckgo  ohne Konto (HTML-Seite von DuckDuckGo, kann bei sehr vielen Anfragen kurz sperren)
//   brave       Brave Search API, braucht einen API-Schlüssel
//   tavily      Tavily ohne Konto (offizieller „keyless“-Zugang, mengenbegrenzt)
//   searxng     eigene oder bekannte SearXNG-Instanz (fragt Google, Bing usw.), JSON-Ausgabe muss an sein
// Ausweichen: Klappt der gewählte Anbieter nicht, fragt Suchen() der Reihe nach die übrigen eingerichteten
// (SearXNG, Brave, Tavily). Hat ein Anbieter abgelehnt, wird er erst nach einer Pause wieder gefragt.
// Bewusst ohne Abhängigkeiten zu anderen Dateien des Starters.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Web.Script.Serialization;

namespace ModellStarter
{
    class SuchTreffer
    {
        public string Titel = "", Adresse = "", Auszug = "";
    }

    static class Websuche
    {
        const string Browser = "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/131.0 Safari/537.36";

        public static string AnbieterText(string a)
        {
            switch (a)
            {
                case "brave": return "Brave Search (API-Schlüssel)";
                case "searxng": return "SearXNG (eigene Adresse)";
                case "tavily": return "Tavily (ohne Konto, begrenzt)";
                default: return "DuckDuckGo (ohne Konto)";
            }
        }

        static void Tls()
        {
            try { ServicePointManager.SecurityProtocol |= (SecurityProtocolType)3072; } catch { }
        }

        static string Kurz(string a)
        {
            return a == "brave" ? "Brave Search" : a == "searxng" ? "SearXNG" : a == "tavily" ? "Tavily" : "DuckDuckGo";
        }

        // Der Anbieter lehnt gerade ab: bis dahin nicht wieder fragen
        class Abgelehnt : Exception
        {
            public readonly int Sekunden;
            public Abgelehnt(string text, int sekunden) : base(text) { Sekunden = sekunden; }
        }

        class Pause { public DateTime Bis; public string Grund; }
        static readonly Dictionary<string, Pause> pausen = new Dictionary<string, Pause>();
        const int SUCHZEIT = 9000;   // ms je Anfrage, damit beim Hängen noch Zeit zum Ausweichen bleibt

        // Je Thread: erfährt von jeder neuen Anfrage, damit websuche.exe sie abbrechen kann
        [ThreadStatic] public static Action<HttpWebRequest> BeiAnfrage;

        static HttpWebRequest Anfrage(string url)
        {
            Tls();
            HttpWebRequest r = (HttpWebRequest)WebRequest.Create(url);
            r.UserAgent = Browser;
            r.Timeout = 20000;
            r.ReadWriteTimeout = 20000;
            r.AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate;
            r.Headers["Accept-Language"] = "de-DE,de;q=0.9,en;q=0.8";
            if (BeiAnfrage != null) BeiAnfrage(r);
            return r;
        }

        static string Lesen(WebResponse w)
        {
            using (StreamReader s = new StreamReader(w.GetResponseStream(), Encoding.UTF8)) return s.ReadToEnd();
        }

        // startSkript: startet die eigene SearXNG-Instanz, falls sie nicht läuft (leer = keins).
        // hinweis: leer, oder warum ein anderer Anbieter geantwortet hat.
        public static List<SuchTreffer> Suchen(string anbieter, string schluessel, string adresse, string startSkript, bool ausweichen,
            string frage, int anzahl, out string hinweis)
        {
            hinweis = "";
            if (string.IsNullOrEmpty(frage) || frage.Trim().Length == 0) throw new Exception("Leere Suchanfrage.");
            if (anzahl < 1) anzahl = 8;
            if (anzahl > 20) anzahl = 20;
            List<string> reihe = new List<string>();
            reihe.Add(anbieter);
            if (ausweichen)
            {
                if (!string.IsNullOrEmpty(adresse) && !reihe.Contains("searxng")) reihe.Add("searxng");
                if (!string.IsNullOrEmpty(schluessel) && !reihe.Contains("brave")) reihe.Add("brave");
                if (!reihe.Contains("tavily")) reihe.Add("tavily");
            }
            StringBuilder fehler = new StringBuilder();
            foreach (string a in reihe)
            {
                try
                {
                    Pause p;
                    lock (pausen) pausen.TryGetValue(a, out p);
                    if (p != null && DateTime.UtcNow < p.Bis) throw new Exception(p.Grund);
                    List<SuchTreffer> r;
                    if (a == "brave") r = Brave(schluessel, frage, anzahl);
                    else if (a == "searxng") r = SearXng(adresse, startSkript, frage);
                    else if (a == "tavily") r = Tavily(frage, anzahl);
                    else r = DuckDuckGo(frage);
                    if (r.Count > anzahl) r.RemoveRange(anzahl, r.Count - anzahl);
                    if (fehler.Length > 0) hinweis = "Gesucht mit " + Kurz(a) + ", weil es vorher nicht ging: " + fehler.ToString().Trim();
                    return r;
                }
                catch (Exception ex)
                {
                    Abgelehnt ab = ex as Abgelehnt;
                    if (ab != null)
                        lock (pausen) pausen[a] = new Pause { Bis = DateTime.UtcNow.AddSeconds(Math.Max(30, Math.Min(3600, ab.Sekunden))), Grund = ab.Message };
                    string t = ex.Message;
                    WebException we = ex as WebException;
                    if (we != null && we.Status == WebExceptionStatus.Timeout)
                    {
                        t = "keine Antwort in " + SUCHZEIT / 1000 + " Sekunden";
                        // nicht bei jeder Suche erneut darauf warten
                        if (reihe.Count > 1) lock (pausen) pausen[a] = new Pause { Bis = DateTime.UtcNow.AddSeconds(120), Grund = t };
                    }
                    if (!t.StartsWith(Kurz(a))) t = Kurz(a) + ": " + t;
                    fehler.Append(t + "\n");
                }
            }
            throw new Exception(fehler.ToString().Trim());
        }

        // ------------------------------------------------------------ DuckDuckGo (HTML-Version)

        const string DdgGesperrt = "DuckDuckGo blockiert gerade automatische Anfragen.";

        static List<SuchTreffer> DuckDuckGo(string frage)
        {
            HttpWebRequest r = Anfrage("https://html.duckduckgo.com/html/");
            r.Timeout = r.ReadWriteTimeout = SUCHZEIT;
            r.Method = "POST";
            r.ContentType = "application/x-www-form-urlencoded";
            byte[] daten = Encoding.UTF8.GetBytes("q=" + Uri.EscapeDataString(frage) + "&kl=de-de");
            r.ContentLength = daten.Length;
            using (Stream s = r.GetRequestStream()) s.Write(daten, 0, daten.Length);
            string html;
            try
            {
                using (HttpWebResponse w = (HttpWebResponse)r.GetResponse())
                {
                    if ((int)w.StatusCode == 202) throw new Abgelehnt(DdgGesperrt, 900);
                    html = Lesen(w);
                }
            }
            catch (WebException ex)
            {
                HttpWebResponse h = ex.Response as HttpWebResponse;
                if (h != null && ((int)h.StatusCode == 403 || (int)h.StatusCode == 429)) throw new Abgelehnt(DdgGesperrt, 900);
                throw;
            }
            List<SuchTreffer> l = DuckDuckGoLesen(html);
            if (l.Count == 0 && html.IndexOf("anomaly", StringComparison.OrdinalIgnoreCase) >= 0)
                throw new Abgelehnt(DdgGesperrt, 900);
            return l;
        }

        public static List<SuchTreffer> DuckDuckGoLesen(string html)
        {
            List<SuchTreffer> l = new List<SuchTreffer>();
            // jeder Treffer beginnt mit <div class="result ...">; Werbung hat result--ad
            MatchCollection starts = Regex.Matches(html, @"<div[^>]+class=""([^""]*\bresult\b[^""]*)""", RegexOptions.IgnoreCase);
            for (int i = 0; i < starts.Count; i++)
            {
                if (starts[i].Groups[1].Value.Contains("result--ad")) continue;
                int von = starts[i].Index, bis = i + 1 < starts.Count ? starts[i + 1].Index : html.Length;
                string b = html.Substring(von, bis - von);
                Match a = Regex.Match(b, @"<a[^>]+class=""[^""]*result__a[^""]*""[^>]*href=""([^""]+)""[^>]*>(.*?)</a>", RegexOptions.IgnoreCase | RegexOptions.Singleline);
                if (!a.Success) a = Regex.Match(b, @"<a[^>]+href=""([^""]+)""[^>]*class=""[^""]*result__a[^""]*""[^>]*>(.*?)</a>", RegexOptions.IgnoreCase | RegexOptions.Singleline);
                if (!a.Success) continue;
                SuchTreffer t = new SuchTreffer();
                t.Adresse = EchteAdresse(WebUtility.HtmlDecode(a.Groups[1].Value));
                if (t.Adresse.Contains("duckduckgo.com/y.js")) continue;   // Werbung
                t.Titel = Text(a.Groups[2].Value);
                Match s = Regex.Match(b, @"class=""[^""]*result__snippet[^""]*""[^>]*>(.*?)</(a|div|td)>", RegexOptions.IgnoreCase | RegexOptions.Singleline);
                if (s.Success) t.Auszug = Text(s.Groups[1].Value);
                if (t.Adresse.Length > 0) l.Add(t);
            }
            return l;
        }

        // //duckduckgo.com/l/?uddg=https%3A%2F%2F... -> https://...
        static string EchteAdresse(string href)
        {
            Match m = Regex.Match(href, @"[?&]uddg=([^&]+)");
            if (m.Success) return Uri.UnescapeDataString(m.Groups[1].Value);
            if (href.StartsWith("//")) return "https:" + href;
            return href;
        }

        // ------------------------------------------------------------ Brave Search API

        static List<SuchTreffer> Brave(string schluessel, string frage, int anzahl)
        {
            if (string.IsNullOrEmpty(schluessel)) throw new Exception("Für Brave Search fehlt der API-Schlüssel (Reiter Werkzeuge, Karte „Websuche im Internet“).");
            HttpWebRequest r = Anfrage("https://api.search.brave.com/res/v1/web/search?q=" + Uri.EscapeDataString(frage) + "&count=" + anzahl);
            r.Timeout = r.ReadWriteTimeout = SUCHZEIT;
            r.Accept = "application/json";
            r.Headers["X-Subscription-Token"] = schluessel.Trim();
            string json;
            try { using (WebResponse w = r.GetResponse()) json = Lesen(w); }
            catch (WebException ex)
            {
                HttpWebResponse h = ex.Response as HttpWebResponse;
                if (h != null && ((int)h.StatusCode == 401 || (int)h.StatusCode == 403 || (int)h.StatusCode == 422)) throw new Exception("Brave Search lehnt den API-Schlüssel ab.");
                if (h != null && (int)h.StatusCode == 429) throw new Abgelehnt("Brave Search: Anfragegrenze erreicht.", 60);
                throw;
            }
            List<SuchTreffer> l = new List<SuchTreffer>();
            Dictionary<string, object> d = Json(json);
            Dictionary<string, object> web = d != null && d.ContainsKey("web") ? d["web"] as Dictionary<string, object> : null;
            object[] res = web != null && web.ContainsKey("results") ? web["results"] as object[] : null;
            if (res != null)
                foreach (object o in res)
                {
                    Dictionary<string, object> e = o as Dictionary<string, object>;
                    if (e == null) continue;
                    SuchTreffer t = new SuchTreffer();
                    t.Titel = Text(Wert(e, "title"));
                    t.Adresse = Wert(e, "url");
                    t.Auszug = Text(Wert(e, "description"));
                    if (t.Adresse.Length > 0) l.Add(t);
                }
            return l;
        }

        // ------------------------------------------------------------ Tavily ohne Konto (docs.tavily.com/documentation/keyless)

        static List<SuchTreffer> Tavily(string frage, int anzahl)
        {
            HttpWebRequest r = Anfrage("https://api.tavily.com/search");
            r.Timeout = r.ReadWriteTimeout = SUCHZEIT;
            r.UserAgent = "Modell-Starter";
            r.Method = "POST";
            r.ContentType = "application/json";
            r.Headers["X-Tavily-Access-Mode"] = "keyless";
            Dictionary<string, object> d = new Dictionary<string, object>();
            d["query"] = frage;
            d["max_results"] = anzahl;
            byte[] daten = Encoding.UTF8.GetBytes(new JavaScriptSerializer().Serialize(d));
            string json;
            try
            {
                r.ContentLength = daten.Length;
                using (Stream s = r.GetRequestStream()) s.Write(daten, 0, daten.Length);
                using (WebResponse w = r.GetResponse()) json = Lesen(w);
            }
            catch (WebException ex)
            {
                HttpWebResponse h = ex.Response as HttpWebResponse;
                if (h == null) throw;
                int code = (int)h.StatusCode, warten;
                if (code == 429 || code == 432 || code == 433)
                    throw new Abgelehnt("Tavily: Grenze für Anfragen ohne Konto erreicht.", int.TryParse(h.Headers["Retry-After"], out warten) ? warten : 600);
                if (code == 401 || code == 403) throw new Abgelehnt("Tavily lehnt Anfragen ohne Konto gerade ab.", 900);
                throw;
            }
            List<SuchTreffer> l = Treffer(Json(json), "content");
            foreach (SuchTreffer t in l) if (t.Auszug.Length > 500) t.Auszug = t.Auszug.Substring(0, 500) + " …";
            return l;
        }

        // Liste "results" mit title/url und einem Feld für den Auszug
        static List<SuchTreffer> Treffer(Dictionary<string, object> d, string auszug)
        {
            List<SuchTreffer> l = new List<SuchTreffer>();
            object[] res = d != null && d.ContainsKey("results") ? d["results"] as object[] : null;
            if (res == null) return l;
            foreach (object o in res)
            {
                Dictionary<string, object> e = o as Dictionary<string, object>;
                if (e == null) continue;
                SuchTreffer t = new SuchTreffer();
                t.Titel = Text(Wert(e, "title"));
                t.Adresse = Wert(e, "url");
                t.Auszug = Text(Wert(e, auszug));
                if (t.Adresse.Length > 0) l.Add(t);
            }
            return l;
        }

        // ------------------------------------------------------------ SearXNG

        static readonly object startSperre = new object();

        static List<SuchTreffer> SearXng(string adresse, string startSkript, string frage)
        {
            if (string.IsNullOrEmpty(adresse)) throw new Exception("Für SearXNG fehlt die Adresse (z. B. http://localhost:8888).");
            string basis = adresse.Trim().TrimEnd('/');
            if (!basis.StartsWith("http", StringComparison.OrdinalIgnoreCase)) basis = "http://" + basis;
            string json = null;
            try { json = SearXngFragen(basis, frage); }
            catch (WebException ex)
            {
                if (ex.Status != WebExceptionStatus.ConnectFailure || string.IsNullOrEmpty(startSkript) || !File.Exists(startSkript)) throw;
            }
            if (json == null) { SearXngStarten(basis, startSkript); json = SearXngFragen(basis, frage); }
            Dictionary<string, object> d = Json(json);
            List<SuchTreffer> l = Treffer(d, "content");
            object[] stumm = d != null && d.ContainsKey("unresponsive_engines") ? d["unresponsive_engines"] as object[] : null;
            if (l.Count == 0 && stumm != null && stumm.Length > 0) throw new Exception("Die Suchmaschinen hinter SearXNG haben nicht geantwortet.");
            return l;
        }

        static string SearXngFragen(string basis, string frage)
        {
            HttpWebRequest r = Anfrage(basis + "/search?q=" + Uri.EscapeDataString(frage) + "&format=json&language=de");
            r.Timeout = r.ReadWriteTimeout = SUCHZEIT;
            r.Accept = "application/json";
            try { using (WebResponse w = r.GetResponse()) return Lesen(w); }
            catch (WebException ex)
            {
                HttpWebResponse h = ex.Response as HttpWebResponse;
                if (h != null && (int)h.StatusCode == 403) throw new Exception("Diese SearXNG-Instanz erlaubt keine JSON-Ausgabe (format=json). Bei einer eigenen Instanz in settings.yml unter search: formats: json ergänzen.");
                throw;
            }
        }

        // Eigene Instanz ohne Docker (searxng/start.sh) starten und warten, bis sie Verbindungen annimmt
        static void SearXngStarten(string basis, string startSkript)
        {
            lock (startSperre)
            {
                Uri u = new Uri(basis);
                if (Erreichbar(u)) return;
                ProcessStartInfo psi = new ProcessStartInfo("/bin/bash", "\"" + startSkript + "\"");
                psi.UseShellExecute = false;
                using (Process p = Process.Start(psi)) p.WaitForExit(5000);
                DateTime bis = DateTime.UtcNow.AddSeconds(15);
                while (DateTime.UtcNow < bis)
                {
                    Thread.Sleep(300);
                    if (Erreichbar(u)) return;
                }
            }
            throw new Exception("SearXNG ließ sich nicht starten (siehe searxng/searxng.log neben dem Starter).");
        }

        static bool Erreichbar(Uri u)
        {
            try { using (System.Net.Sockets.TcpClient c = new System.Net.Sockets.TcpClient()) { c.Connect(u.Host, u.Port); return true; } }
            catch { return false; }
        }

        // ------------------------------------------------------------ Webseite als Text

        public static string SeiteLesen(string url, int maxZeichen)
        {
            if (string.IsNullOrEmpty(url) || !(url.StartsWith("http://", StringComparison.OrdinalIgnoreCase) || url.StartsWith("https://", StringComparison.OrdinalIgnoreCase)))
                throw new Exception("Bitte eine vollständige Adresse mit http:// oder https:// angeben.");
            HttpWebRequest r = Anfrage(url);
            r.Accept = "text/html,application/xhtml+xml,text/plain;q=0.9,*/*;q=0.5";
            string inhalt, typ;
            using (WebResponse w = r.GetResponse())
            {
                typ = (w.ContentType ?? "").ToLowerInvariant();
                if (typ.Length > 0 && !typ.Contains("text") && !typ.Contains("html") && !typ.Contains("json") && !typ.Contains("xml"))
                    throw new Exception("Die Adresse liefert keinen Text (" + typ + ").");
                using (Stream s = w.GetResponseStream())
                using (MemoryStream m = new MemoryStream())
                {
                    byte[] puffer = new byte[65536];
                    int n, gesamt = 0;
                    while ((n = s.Read(puffer, 0, puffer.Length)) > 0 && gesamt < 4 * 1048576) { m.Write(puffer, 0, n); gesamt += n; }
                    inhalt = Encoding.UTF8.GetString(m.ToArray());
                }
            }
            string text = typ.Contains("html") || inhalt.TrimStart().StartsWith("<") ? HtmlZuText(inhalt) : inhalt;
            if (text.Length > maxZeichen) text = text.Substring(0, maxZeichen) + "\n\n[… gekürzt, " + text.Length + " Zeichen insgesamt]";
            return text;
        }

        public static string HtmlZuText(string html)
        {
            string titel = "";
            Match t = Regex.Match(html, @"<title[^>]*>(.*?)</title>", RegexOptions.IgnoreCase | RegexOptions.Singleline);
            if (t.Success) titel = Text(t.Groups[1].Value);
            string s = Regex.Replace(html, @"<(script|style|noscript|svg|head|nav|footer|form)[^>]*>.*?</\1>", " ", RegexOptions.IgnoreCase | RegexOptions.Singleline);
            s = Regex.Replace(s, @"<!--.*?-->", " ", RegexOptions.Singleline);
            s = Regex.Replace(s, @"<(br|/p|/div|/h[1-6]|/li|/tr|/section|/article|/pre)[^>]*>", "\n", RegexOptions.IgnoreCase);
            s = Regex.Replace(s, @"<li[^>]*>", "\n• ", RegexOptions.IgnoreCase);
            s = Regex.Replace(s, @"<h([1-6])[^>]*>", "\n\n## ", RegexOptions.IgnoreCase);
            s = Regex.Replace(s, @"<[^>]+>", " ");
            s = WebUtility.HtmlDecode(s);
            s = Regex.Replace(s, @"[ \t ]+", " ");
            s = Regex.Replace(s, @" *\n *", "\n");
            s = Regex.Replace(s, @"\n{3,}", "\n\n").Trim();
            return titel.Length > 0 ? "# " + titel + "\n\n" + s : s;
        }

        // ------------------------------------------------------------ Hilfen

        public static string AlsText(List<SuchTreffer> l, string frage)
        {
            if (l.Count == 0) return "Keine Treffer für: " + frage;
            StringBuilder sb = new StringBuilder("Suchergebnisse für: " + frage + "\n\n");
            for (int i = 0; i < l.Count; i++)
            {
                sb.Append((i + 1) + ". " + l[i].Titel + "\n   " + l[i].Adresse + "\n");
                if (l[i].Auszug.Length > 0) sb.Append("   " + l[i].Auszug + "\n");
                sb.Append("\n");
            }
            return sb.ToString().TrimEnd();
        }

        static string Text(string html)
        {
            string s = Regex.Replace(html ?? "", @"<[^>]+>", "");
            s = WebUtility.HtmlDecode(s);
            return Regex.Replace(s, @"\s+", " ").Trim();
        }

        static Dictionary<string, object> Json(string json)
        {
            JavaScriptSerializer js = new JavaScriptSerializer();
            js.MaxJsonLength = int.MaxValue;
            return js.DeserializeObject(json) as Dictionary<string, object>;
        }

        static string Wert(Dictionary<string, object> d, string k)
        {
            object o;
            return d.TryGetValue(k, out o) && o != null ? o.ToString() : "";
        }
    }
}

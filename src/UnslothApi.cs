// UnslothApi.cs
// Verbindung zu einem laufenden Unsloth Studio für den Benchmark: Welche Modelle sind dort gerade geladen?
// Geladen wird das Modell in der Weboberfläche von Unsloth Studio, der Starter schickt nur die Aufgaben.
//
// Schnittstelle (Quelle: Quellcode von Unsloth Studio, studio/backend/routes/inference.py):
//   GET  /api/inference/loaded-models   geladene Modelle; ältere Versionen: /v1/models mit "loaded": true
//   POST /v1/chat/completions           wie bei OpenAI; "timings" kommen nur mit stream_options.include_usage
// Beides braucht einen API-Schlüssel (sk-unsloth-…, in Unsloth Studio unter Settings > API), außer der
// Zugang ohne Schlüssel ist dort eingeschaltet. Der Schlüssel geht nur an 127.0.0.1.

using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Text;
using System.Web.Script.Serialization;

namespace ModellStarter
{
    class UnslothModell
    {
        public string Id = "";        // so heißt das Modell in der Schnittstelle
        public string Quant = "";     // z. B. Q4_K_M, leer = unbekannt oder kein GGUF
        public int Kontext;           // 0 = unbekannt

        public string Name
        {
            get { return Id + (Quant.Length > 0 && Id.IndexOf(Quant, StringComparison.OrdinalIgnoreCase) < 0 ? " · " + Quant : ""); }
        }
    }

    // Ergebnis einer Abfrage
    class UnslothStand
    {
        public int Port;                  // 0 = Unsloth Studio läuft nicht
        public bool SchluesselFehlt;      // Studio läuft, lehnt die Anfrage aber ohne (gültigen) Schlüssel ab
        public string Fehler;             // andere Störung
        public List<UnslothModell> Modelle = new List<UnslothModell>();
    }

    static class UnslothApi
    {
        public static string Adresse(int port) { return "http://127.0.0.1:" + port; }

        // Dauert bis zu einigen Sekunden, im Hintergrund aufrufen
        public static UnslothStand Lesen(int bekannterPort, string schluessel)
        {
            UnslothStand s = new UnslothStand();
            s.Port = UnslothStudio.LaufenderPort(bekannterPort);
            if (s.Port == 0) return s;
            try
            {
                string json;
                try { json = Holen(s.Port, "/api/inference/loaded-models", schluessel); }
                catch (WebException ex)
                {
                    if (Code(ex) != 404) throw;
                    json = Holen(s.Port, "/v1/models", schluessel);
                }
                s.Modelle = Auslesen(json);
            }
            catch (WebException ex)
            {
                int code = Code(ex);
                if (code == 401 || code == 403) s.SchluesselFehlt = true;
                else s.Fehler = ex.Message;
            }
            catch (Exception ex) { s.Fehler = ex.Message; }
            return s;
        }

        static int Code(WebException ex)
        {
            HttpWebResponse r = ex.Response as HttpWebResponse;
            return r == null ? 0 : (int)r.StatusCode;
        }

        static string Holen(int port, string pfad, string schluessel)
        {
            HttpWebRequest q = (HttpWebRequest)WebRequest.Create(Adresse(port) + pfad);
            q.Proxy = null;
            q.AllowAutoRedirect = false;      // den Schlüssel nie an eine andere Adresse weiterreichen
            q.Timeout = 10000;
            q.ReadWriteTimeout = 10000;
            if (!string.IsNullOrEmpty(schluessel)) q.Headers["Authorization"] = "Bearer " + schluessel;
            using (WebResponse a = q.GetResponse())
            using (StreamReader l = new StreamReader(a.GetResponseStream(), Encoding.UTF8)) return l.ReadToEnd();
        }

        // {"object":"list","data":[{"id":"unsloth/Qwen3-4B-GGUF","loaded":true,"quant":"Q4_K_M","context_length":32768},…]}
        public static List<UnslothModell> Auslesen(string json)
        {
            JavaScriptSerializer js = new JavaScriptSerializer();
            js.MaxJsonLength = int.MaxValue;
            List<UnslothModell> l = new List<UnslothModell>();
            Dictionary<string, object> wurzel = js.DeserializeObject(json) as Dictionary<string, object>;
            object daten;
            if (wurzel == null || !wurzel.TryGetValue("data", out daten) || !(daten is IEnumerable))
                throw new Exception("Unsloth Studio hat keine lesbare Modellliste geliefert.");
            foreach (object o in (IEnumerable)daten)
            {
                Dictionary<string, object> m = o as Dictionary<string, object>;
                if (m == null) continue;
                object w;
                if (!m.TryGetValue("loaded", out w) || !(w is bool) || !(bool)w) continue;
                if (m.TryGetValue("task", out w) && w != null) continue;      // Bild-, Ton- und Sprachmodelle
                UnslothModell u = new UnslothModell();
                if (m.TryGetValue("id", out w)) u.Id = w as string ?? "";
                if (u.Id.Length == 0) continue;
                if (m.TryGetValue("quant", out w)) u.Quant = w as string ?? "";
                if (m.TryGetValue("context_length", out w) && w is int) u.Kontext = (int)w;
                l.Add(u);
            }
            return l;
        }

        // ------------------------------------------------------------ Schlüssel (unsloth.ini neben dem Starter)

        static string Datei { get { return Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "unsloth.ini"); } }

        public static string SchluesselLesen()
        {
            try
            {
                string s;
                return IniDatei.Lesen(Datei).TryGetValue("schluessel", out s) ? s : "";
            }
            catch { return ""; }
        }

        public static void SchluesselSpeichern(string schluessel)
        {
            if (!File.Exists(Datei))
            {
                File.WriteAllText(Datei, "# API-Schlüssel von Unsloth Studio (Settings > API) für den Benchmark. Nicht weitergeben.\n", new UTF8Encoding(false));
                // nur für diesen Benutzer lesbar
                string aus;
                if (Plattform.IstLinux) Netz.Ausgabe("chmod", "600 \"" + Datei + "\"", 5000, out aus);
            }
            Dictionary<string, string> w = new Dictionary<string, string>();
            w["schluessel"] = schluessel;
            IniDatei.Schreiben(Datei, w);
        }
    }
}

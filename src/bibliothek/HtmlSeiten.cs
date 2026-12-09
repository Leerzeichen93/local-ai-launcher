// HtmlSeiten.cs
// Teil von nachschlagewerk.exe: zerlegt die Ausgabe von pdftohtml (-c -s) in eine HTML-Datei je Seite.
// Jede Seite steht für sich (eigene Schriftklassen, Hintergrundbild), damit ein Modell nur die Seiten
// liest, die es braucht, statt einer großen Datei, die den Kontext sprengt.
// Die Gestaltung bleibt: absolute Positionen (top/left), Seitengröße, Schriften, Größen, Farben.
// Gekürzt wird nur, was sich wiederholt: gemeinsame Angaben stehen einmal im <style>,
// &#160; wird zu normalen Leerzeichen (white-space:pre), von Unterschneidungen zerrissene
// Wortanfänge („B“ + „ienenelfe“) werden wieder zusammengesetzt.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;

namespace ModellStarter
{
    class HtmlSeite
    {
        public int Nummer;
        public string Datei = "";
        public int Breite, Hoehe;
        public int Zeichen;
        public string Anfang = "";
    }

    static class HtmlSeiten
    {
        static readonly Regex SeitenTrenner = new Regex(@"<!-- Page (\d+) -->");
        static readonly Regex Klasse = new Regex(@"\.(ft\d+)\{([^}]*)\}");
        static readonly Regex SeitenDiv = new Regex(@"<div id=""page\d+-div"" style=""position:relative;width:(\d+)px;height:(\d+)px;"">");
        static readonly Regex Bild = new Regex(@"<img width=""\d+"" height=""\d+"" src=""([^""]+)""[^>]*/>");
        static readonly Regex Absatz = new Regex(@"<p style=""position:absolute;top:(-?\d+)px;left:(-?\d+)px;white-space:nowrap"" class=""(ft\d+)"">(.*?)</p>", RegexOptions.Singleline);
        static readonly Regex Groesse = new Regex(@"font-size:(\d+)px");
        static readonly Regex Familie = new Regex(@"font-family:([^;]+);");
        static readonly Regex Tags = new Regex(@"<[^>]+>");

        class Stueck { public int Oben, Links; public string Klasse, Inhalt; }

        // Zerlegt die Datei quelle (pdftohtml -c -s -noframes) in ordner\seite-NNN.html (+ seite-NNN.png).
        // Gibt die Seiten in Reihenfolge zurück und schreibt ordner\index.html als Übersicht.
        public static List<HtmlSeite> Zerlegen(string quelle, string ordner, string titel)
        {
            string html = File.ReadAllText(quelle, Encoding.UTF8);

            // Schriftklassen sammeln. pdftohtml nennt sie ft<Seite><Nummer> und definiert jede nur auf der
            // ersten Seite, die sie nutzt; spätere Seiten verweisen mit ihrer eigenen Seitenzahl darauf
            // (ft32 = Schrift 2 auf Seite 3), ohne dass es die Klasse gibt. Hier heißen sie einheitlich f<Nummer>.
            Dictionary<string, string> klassen = new Dictionary<string, string>();
            MatchCollection trenner = SeitenTrenner.Matches(html);
            for (int i = 0; i < trenner.Count; i++)
            {
                int von = trenner[i].Index;
                int bis = i + 1 < trenner.Count ? trenner[i + 1].Index : html.Length;
                string vorsilbe = "ft" + trenner[i].Groups[1].Value;
                foreach (Match m in Klasse.Matches(html.Substring(von, bis - von)))
                {
                    string k = m.Groups[1].Value;
                    if (!k.StartsWith(vorsilbe) || k.Length == vorsilbe.Length) continue;
                    string f = "f" + k.Substring(vorsilbe.Length);
                    if (!klassen.ContainsKey(f)) klassen[f] = SchriftAufraeumen(m.Groups[2].Value);
                }
            }

            List<HtmlSeite> seiten = new List<HtmlSeite>();
            for (int i = 0; i < trenner.Count; i++)
            {
                int von = trenner[i].Index;
                int bis = i + 1 < trenner.Count ? trenner[i + 1].Index : html.Length;
                string teil = html.Substring(von, bis - von);
                int nr = int.Parse(trenner[i].Groups[1].Value, CultureInfo.InvariantCulture);
                seiten.Add(SeiteSchreiben(teil, nr, ordner, titel, klassen, Path.GetDirectoryName(quelle)));
            }
            IndexSchreiben(seiten, ordner, titel);
            return seiten;
        }

        static HtmlSeite SeiteSchreiben(string teil, int nr, string ordner, string titel, Dictionary<string, string> klassen, string quellOrdner)
        {
            HtmlSeite s = new HtmlSeite();
            s.Nummer = nr;
            string name = "seite-" + nr.ToString("000", CultureInfo.InvariantCulture);
            s.Datei = name + ".html";

            Match d = SeitenDiv.Match(teil);
            s.Breite = d.Success ? int.Parse(d.Groups[1].Value, CultureInfo.InvariantCulture) : 0;
            s.Hoehe = d.Success ? int.Parse(d.Groups[2].Value, CultureInfo.InvariantCulture) : 0;

            // Hintergrundbild der Seite umbenennen: seite-NNN.png
            string bild = null;
            Match b = Bild.Match(teil);
            if (b.Success)
            {
                string alt = Path.Combine(quellOrdner, WebUtility.HtmlDecode(b.Groups[1].Value));
                string endung = Path.GetExtension(alt);
                string neu = Path.Combine(ordner, name + endung);
                if (File.Exists(alt))
                {
                    if (!string.Equals(Path.GetFullPath(alt), Path.GetFullPath(neu), StringComparison.OrdinalIgnoreCase))
                    {
                        if (File.Exists(neu)) File.Delete(neu);
                        File.Move(alt, neu);
                    }
                    bild = name + endung;
                }
            }

            // Textstücke lesen und zerrissene Wortanfänge zusammensetzen
            List<Stueck> stuecke = new List<Stueck>();
            foreach (Match m in Absatz.Matches(teil))
            {
                Stueck st = new Stueck
                {
                    Oben = int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture),
                    Links = int.Parse(m.Groups[2].Value, CultureInfo.InvariantCulture),
                    Klasse = KlasseNeu(m.Groups[3].Value, nr),
                    Inhalt = m.Groups[4].Value.Replace("&#160;", " ").Replace("<br/>", "\n"),
                };
                Stueck vor = stuecke.Count > 0 ? stuecke[stuecke.Count - 1] : null;
                if (vor != null && Zusammen(vor, st, klassen)) vor.Inhalt = TagsVerbinden(vor.Inhalt, st.Inhalt);
                else stuecke.Add(st);
            }

            HashSet<string> benutzt = new HashSet<string>();
            StringBuilder text = new StringBuilder();
            StringBuilder koerper = new StringBuilder();
            foreach (Stueck st in stuecke)
            {
                benutzt.Add(st.Klasse);
                koerper.Append("<p style=\"top:").Append(st.Oben).Append("px;left:").Append(st.Links).Append("px\" class=\"")
                       .Append(st.Klasse).Append("\">").Append(st.Inhalt).Append("</p>\n");
                if (text.Length < 200) text.Append(WebUtility.HtmlDecode(Tags.Replace(st.Inhalt, ""))).Append(' ');
            }

            StringBuilder sb = new StringBuilder();
            sb.Append("<!DOCTYPE html>\n<html lang=\"de\">\n<head>\n<meta charset=\"utf-8\">\n<title>")
              .Append(WebUtility.HtmlEncode(titel)).Append(" – Seite ").Append(nr).Append("</title>\n<style>\n")
              .Append("body{margin:0;background:#a0a0a0}\n")
              .Append(".seite{position:relative;margin:0 auto;background:#fff;width:").Append(s.Breite).Append("px;height:").Append(s.Hoehe).Append("px}\n")
              .Append(".seite>img{position:absolute;top:0;left:0}\n")
              .Append(".seite p{position:absolute;margin:0;padding:0;white-space:pre}\n");
            List<string> sortiert = new List<string>(benutzt);
            sortiert.Sort(StringComparer.Ordinal);
            foreach (string k in sortiert)
            {
                string def;
                if (klassen.TryGetValue(k, out def)) sb.Append('.').Append(k).Append('{').Append(def).Append("}\n");
            }
            sb.Append("</style>\n</head>\n<body>\n<!-- Seite ").Append(nr).Append(": ").Append(s.Breite).Append(" x ").Append(s.Hoehe)
              .Append(" px. Jedes <p> steht absolut (top/left in px). ")
              .Append(bild != null ? "Grafiken, Linien, Flächen und Bilder liegen im Hintergrundbild " + bild + " (auch Text, den pdftohtml nicht als Text lesen konnte, z. B. manche Ziffern)." : "Ohne Hintergrundbild.")
              .Append(" -->\n<div class=\"seite\">\n");
            if (bild != null) sb.Append("<img src=\"").Append(bild).Append("\" width=\"").Append(s.Breite).Append("\" height=\"").Append(s.Hoehe).Append("\" alt=\"\">\n");
            sb.Append(koerper).Append("</div>\n</body>\n</html>\n");

            string inhalt = sb.ToString();
            File.WriteAllText(Bibliothek.Lang(Path.Combine(ordner, s.Datei)), inhalt, new UTF8Encoding(false));
            s.Zeichen = inhalt.Length;
            string a = Regex.Replace(text.ToString(), @"\s+", " ").Trim();
            s.Anfang = a.Length > 90 ? a.Substring(0, 90) + " …" : a;
            return s;
        }

        // ft32 auf Seite 3 → f2
        static string KlasseNeu(string k, int seite)
        {
            string vorsilbe = "ft" + seite.ToString(CultureInfo.InvariantCulture);
            return k.StartsWith(vorsilbe) && k.Length > vorsilbe.Length ? "f" + k.Substring(vorsilbe.Length) : k;
        }

        // Zwei Stücke derselben Zeile und Schrift, das erste nur 1–2 Zeichen lang und das zweite
        // schließt direkt an: das ist ein von der Unterschneidung zerrissenes Wort.
        static bool Zusammen(Stueck a, Stueck b, Dictionary<string, string> klassen)
        {
            if (Math.Abs(a.Oben - b.Oben) > 2 || a.Klasse != b.Klasse) return false;
            string ta = WebUtility.HtmlDecode(Tags.Replace(a.Inhalt, ""));
            if (ta.Length == 0 || ta.Length > 2 || ta.EndsWith(" ") || ta.Contains("\n")) return false;
            string def;
            int fs = 12;
            if (klassen.TryGetValue(a.Klasse, out def)) { Match g = Groesse.Match(def); if (g.Success) fs = int.Parse(g.Groups[1].Value, CultureInfo.InvariantCulture); }
            double luecke = b.Links - a.Links;
            return luecke > 0 && luecke <= ta.Length * fs * 0.9 + 1;
        }

        // <b>B</b> + <b>ienen</b> → <b>Bienen</b>
        static string TagsVerbinden(string a, string b)
        {
            foreach (string t in new[] { "b", "i" })
            {
                string zu = "</" + t + ">", auf = "<" + t + ">";
                if (a.EndsWith(zu) && b.StartsWith(auf)) return a.Substring(0, a.Length - zu.Length) + b.Substring(auf.Length);
            }
            return a + b;
        }

        // „AAAAAA+Inter-SemiBold“ → font-family:'Inter',sans-serif;font-weight:600
        static string SchriftAufraeumen(string def)
        {
            Match m = Familie.Match(def);
            if (!m.Success) return def;
            string f = m.Groups[1].Value.Trim().Trim('"', '\'');
            f = Regex.Replace(f, @"^[A-Z]{6}\+", "");
            string gewicht = null, stil = null;
            int strich = f.LastIndexOf('-');
            string basis = f, zusatz = "";
            if (strich > 0) { basis = f.Substring(0, strich); zusatz = f.Substring(strich + 1).ToLowerInvariant(); }
            if (zusatz.Contains("italic") || zusatz.Contains("oblique")) stil = "italic";
            if (zusatz.Contains("black") || zusatz.Contains("heavy")) gewicht = "900";
            else if (zusatz.Contains("extrabold") || zusatz.Contains("ultrabold")) gewicht = "800";
            else if (zusatz.Contains("semibold") || zusatz.Contains("demibold")) gewicht = "600";
            else if (zusatz.Contains("bold")) gewicht = "700";
            else if (zusatz.Contains("medium")) gewicht = "500";
            else if (zusatz.Contains("extralight") || zusatz.Contains("ultralight")) gewicht = "200";
            else if (zusatz.Contains("light")) gewicht = "300";
            else if (zusatz.Contains("thin")) gewicht = "100";
            if (gewicht == null && stil == null && zusatz != "regular" && zusatz != "roman" && zusatz != "book") basis = f;
            basis = Regex.Replace(basis, @"(MT|PS|PSMT)$", "");
            string generisch = Regex.IsMatch(basis, "Times|Serif|Georgia|Garamond|Roman", RegexOptions.IgnoreCase) && !basis.Contains("Sans") ? "serif"
                : Regex.IsMatch(basis, "Mono|Courier|Consol", RegexOptions.IgnoreCase) ? "monospace" : "sans-serif";
            string neu = "font-family:'" + basis + "'," + generisch + ";" + (gewicht != null ? "font-weight:" + gewicht + ";" : "") + (stil != null ? "font-style:" + stil + ";" : "");
            return def.Substring(0, m.Index) + neu + def.Substring(m.Index + m.Length);
        }

        static void IndexSchreiben(List<HtmlSeite> seiten, string ordner, string titel)
        {
            StringBuilder sb = new StringBuilder();
            sb.Append("<!DOCTYPE html>\n<html lang=\"de\">\n<head>\n<meta charset=\"utf-8\">\n<title>").Append(WebUtility.HtmlEncode(titel))
              .Append("</title>\n<style>body{font-family:sans-serif;margin:24px}td{padding:2px 10px}</style>\n</head>\n<body>\n<h1>")
              .Append(WebUtility.HtmlEncode(titel)).Append("</h1>\n<table>\n<tr><th>Seite</th><th>Größe</th><th>Anfang</th></tr>\n");
            foreach (HtmlSeite s in seiten)
                sb.Append("<tr><td><a href=\"").Append(s.Datei).Append("\">").Append(s.Nummer).Append("</a></td><td>").Append(s.Breite).Append(" x ").Append(s.Hoehe)
                  .Append("</td><td>").Append(WebUtility.HtmlEncode(s.Anfang)).Append("</td></tr>\n");
            sb.Append("</table>\n</body>\n</html>\n");
            File.WriteAllText(Bibliothek.Lang(Path.Combine(ordner, "index.html")), sb.ToString(), new UTF8Encoding(false));
        }
    }
}

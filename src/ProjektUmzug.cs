// ProjektUmzug.cs
//   Projekt als ZIP exportieren und auf einem anderen Rechner importieren (zwischen PCs wechseln).
//   Das ZIP enthält
//     projekt/...                  den Projektordner (ohne node_modules, .venv, venv, __pycache__)
//     claude/projects/<n>/...      die Claude-Code-Sitzungen des Projekts (auch aus Unterordnern),
//                                  damit „Letzte Sitzung fortsetzen“ (--continue) drüben weiterläuft
//     claude/file-history/<id>/... Dateistände der Sitzungen (für Zurückspulen in Claude Code)
//     claude/sitzungsnamen.ini     eigene Namen der Sitzungen
//     modell-starter-projekt.ini   Name, alter Pfad, Zuordnung der Sitzungsordner
//   Beim Import werden die Pfade in den Sitzungen auf den neuen Projektordner umgeschrieben und die
//   Sitzungen in den passenden Ordner unter <Claude-Daten>\projects gelegt (Claude Code findet sie
//   über den Pfad des Arbeitsordners). Liegt das Projekt schon da, gewinnt je Datei die neuere.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Text;
using System.Text.RegularExpressions;

namespace ModellStarter
{
    class ImportInfo
    {
        public string Name = "", AlterPfad = "", Exportiert = "";
        public int Sitzungen;
    }

    static class ProjektUmzug
    {
        const string Manifest = "modell-starter-projekt.ini";
        static readonly string[] Weglassen = { "node_modules", ".venv", "venv", "__pycache__" };

        // So benennt Claude Code den Ordner einer Sitzung: jedes Zeichen außer a-z, A-Z, 0-9 wird „-“.
        // (Sehr lange Pfade über 200 Zeichen kürzt Claude Code zusätzlich mit einer Prüfsumme; die
        //  kann der Starter nicht nachbilden, dann sucht er einen vorhandenen passenden Ordner.)
        public static string OrdnerName(string pfad)
        {
            StringBuilder sb = new StringBuilder(pfad.Length);
            foreach (char c in pfad) sb.Append((c >= 'a' && c <= 'z') || (c >= 'A' && c <= 'Z') || (c >= '0' && c <= '9') ? c : '-');
            return sb.ToString();
        }

        static string Ohne(string p) { return (p ?? "").TrimEnd('\\', '/'); }

        static bool Unter(string pfad, string wurzel, out string rest)
        {
            pfad = Ohne(pfad); wurzel = Ohne(wurzel); rest = null;
            if (string.Equals(pfad, wurzel, StringComparison.OrdinalIgnoreCase)) { rest = ""; return true; }
            if (pfad.Length > wurzel.Length && pfad.StartsWith(wurzel, StringComparison.OrdinalIgnoreCase)
                && (pfad[wurzel.Length] == '\\' || pfad[wurzel.Length] == '/'))
            { rest = pfad.Substring(wurzel.Length + 1); return true; }
            return false;
        }

        // Arbeitsordner (cwd) einer Sitzungsdatei, aus der ersten Zeile, die einen hat
        static string Arbeitsordner(string jsonl)
        {
            try
            {
                using (FileStream fs = new FileStream(jsonl, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                using (StreamReader r = new StreamReader(fs, Encoding.UTF8))
                {
                    string z; int n = 0;
                    while ((z = r.ReadLine()) != null && n++ < 200)
                    {
                        Match m = Regex.Match(z, "\"cwd\"\\s*:\\s*\"((?:[^\"\\\\]|\\\\.)*)\"");
                        if (m.Success) return Regex.Unescape(m.Groups[1].Value.Replace("\\/", "/"));
                    }
                }
            }
            catch { }
            return null;
        }

        // ================================================================ Export

        // Gibt eine kurze Zusammenfassung zurück. Wirft bei Fehlern.
        public static string Exportieren(Konfiguration k, string ordner, string zipPfad, Action<string> status)
        {
            ordner = Ohne(ordner);
            if (!Directory.Exists(ordner)) throw new Exception("Der Projektordner fehlt: " + ordner);
            string tmp = zipPfad + ".teil";
            int dateien = 0, sitzungen = 0, weg = 0;
            long bytes = 0;
            List<string> ids = new List<string>();
            Dictionary<string, string> man = new Dictionary<string, string>();
            man["format"] = "1";
            man["name"] = Path.GetFileName(ordner);
            man["pfad"] = ordner;
            man["exportiert"] = DateTime.Now.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture);

            using (FileStream fs = new FileStream(tmp, FileMode.Create, FileAccess.Write))
            using (ZipArchive zip = new ZipArchive(fs, ZipArchiveMode.Create))
            {
                // Projektordner
                Stack<string> offen = new Stack<string>();
                offen.Push(ordner);
                string zipVoll = Path.GetFullPath(zipPfad);
                while (offen.Count > 0)
                {
                    string d = offen.Pop();
                    foreach (string u in Directory.GetDirectories(d))
                    {
                        string n = Path.GetFileName(u);
                        if (Array.Exists(Weglassen, delegate(string w) { return string.Equals(w, n, StringComparison.OrdinalIgnoreCase); })) { weg++; continue; }
                        try { if ((new DirectoryInfo(u).Attributes & FileAttributes.ReparsePoint) != 0) continue; } catch { }
                        offen.Push(u);
                    }
                    string rel = d.Length > ordner.Length ? d.Substring(ordner.Length + 1).Replace('\\', '/') + "/" : "";
                    string[] fs2 = Directory.GetFiles(d);
                    if (fs2.Length == 0 && Directory.GetDirectories(d).Length == 0 && rel.Length > 0) zip.CreateEntry("projekt/" + rel);
                    foreach (string f in fs2)
                    {
                        string voll = Path.GetFullPath(f);
                        if (string.Equals(voll, zipVoll, StringComparison.OrdinalIgnoreCase) || string.Equals(voll, Path.GetFullPath(tmp), StringComparison.OrdinalIgnoreCase)) continue;
                        if (dateien % 50 == 0 && status != null) status("Packt " + rel + Path.GetFileName(f) + " …");
                        bytes += Hinein(zip, f, "projekt/" + rel + Path.GetFileName(f));
                        dateien++;
                    }
                }

                // Sitzungen
                string wurzel = ClaudeSitzungen.Wurzel(k);
                int nr = 0;
                if (Directory.Exists(wurzel))
                    foreach (string d in Directory.GetDirectories(wurzel))
                    {
                        string cwd = null;
                        foreach (string j in Directory.GetFiles(d, "*.jsonl")) { cwd = Arbeitsordner(j); if (cwd != null) break; }
                        string rest;
                        if (cwd == null || !Unter(cwd, ordner, out rest)) continue;
                        man["sitzungen" + nr] = rest.Replace('\\', '/');
                        if (status != null) status("Packt Sitzungen …");
                        foreach (string f in Directory.GetFiles(d, "*", SearchOption.AllDirectories))
                        {
                            string r = f.Substring(d.Length + 1).Replace('\\', '/');
                            Hinein(zip, f, "claude/projects/" + nr + "/" + r);
                            if (f.EndsWith(".jsonl", StringComparison.OrdinalIgnoreCase) && Path.GetDirectoryName(f) == d)
                            { sitzungen++; ids.Add(Path.GetFileNameWithoutExtension(f)); }
                        }
                        nr++;
                    }

                // Dateistände und Namen der Sitzungen
                string fh = Path.Combine(k.ClaudeDaten, "file-history");
                foreach (string id in ids)
                {
                    string d = Path.Combine(fh, id);
                    if (!Directory.Exists(d)) continue;
                    foreach (string f in Directory.GetFiles(d, "*", SearchOption.AllDirectories))
                        Hinein(zip, f, "claude/file-history/" + id + "/" + f.Substring(d.Length + 1).Replace('\\', '/'));
                }
                Dictionary<string, string> namen = ClaudeSitzungen.Namen(k), eigene = new Dictionary<string, string>();
                foreach (string id in ids) { string n; if (namen.TryGetValue(id, out n)) eigene[id] = n; }
                if (eigene.Count > 0) Text(zip, "claude/sitzungsnamen.ini", IniText(eigene));

                man["anzahl_sitzungen"] = sitzungen.ToString(CultureInfo.InvariantCulture);
                Text(zip, Manifest, "# Projekt-Export des Modell-Starters\r\n" + IniText(man));
            }
            if (File.Exists(zipPfad)) File.Delete(zipPfad);
            File.Move(tmp, zipPfad);

            string s = dateien + (dateien == 1 ? " Datei" : " Dateien") + " (" + Groesse(bytes) + ") und "
                + (sitzungen == 1 ? "1 Sitzung" : sitzungen + " Sitzungen") + " exportiert nach\n" + zipPfad;
            if (weg > 0) s += "\n\nNicht mitgenommen: " + weg + (weg == 1 ? " Ordner" : " Ordner") + " wie node_modules oder .venv (lassen sich drüben neu installieren).";
            return s;
        }

        static long Hinein(ZipArchive zip, string datei, string name)
        {
            ZipArchiveEntry e = zip.CreateEntry(name, CompressionLevel.Optimal);
            try { DateTime t = File.GetLastWriteTime(datei); if (t.Year >= 1980 && t.Year < 2108) e.LastWriteTime = t; } catch { }
            using (FileStream q = new FileStream(datei, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
            using (Stream z = e.Open())
            {
                q.CopyTo(z);
                return q.Length;
            }
        }

        static void Text(ZipArchive zip, string name, string inhalt)
        {
            ZipArchiveEntry e = zip.CreateEntry(name, CompressionLevel.Optimal);
            using (Stream z = e.Open()) { byte[] b = new UTF8Encoding(false).GetBytes(inhalt); z.Write(b, 0, b.Length); }
        }

        static string IniText(Dictionary<string, string> d)
        {
            StringBuilder sb = new StringBuilder();
            foreach (KeyValuePair<string, string> p in d) sb.Append(p.Key).Append('=').Append((p.Value ?? "").Replace("\r", " ").Replace("\n", " ")).Append("\r\n");
            return sb.ToString();
        }

        static Dictionary<string, string> IniLesen(string text)
        {
            Dictionary<string, string> d = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (string z in text.Split('\n'))
            {
                string l = z.Trim();
                if (l.Length == 0 || l.StartsWith("#") || l.StartsWith(";")) continue;
                int i = l.IndexOf('=');
                if (i > 0) d[l.Substring(0, i).Trim()] = l.Substring(i + 1).Trim();
            }
            return d;
        }

        public static string Groesse(long b)
        {
            if (b < 1024 * 1024) return Math.Max(1, b / 1024) + " KB";
            if (b < 1024L * 1024 * 1024) return (b / 1024.0 / 1024).ToString("0.0", CultureInfo.GetCultureInfo("de-DE")) + " MB";
            return (b / 1024.0 / 1024 / 1024).ToString("0.00", CultureInfo.GetCultureInfo("de-DE")) + " GB";
        }

        // ================================================================ Import

        static Dictionary<string, string> ManifestLesen(ZipArchive zip)
        {
            ZipArchiveEntry e = zip.GetEntry(Manifest);
            if (e == null) throw new Exception("Das ist kein Projekt-Export des Modell-Starters (" + Manifest + " fehlt).");
            using (StreamReader r = new StreamReader(e.Open(), Encoding.UTF8)) return IniLesen(r.ReadToEnd());
        }

        public static ImportInfo Ansehen(string zipPfad)
        {
            using (ZipArchive zip = ZipOeffnen(zipPfad))
            {
                Dictionary<string, string> m = ManifestLesen(zip);
                ImportInfo i = new ImportInfo();
                string v;
                if (m.TryGetValue("name", out v)) i.Name = v;
                if (m.TryGetValue("pfad", out v)) i.AlterPfad = v;
                if (m.TryGetValue("exportiert", out v)) i.Exportiert = v;
                if (m.TryGetValue("anzahl_sitzungen", out v)) int.TryParse(v, out i.Sitzungen);
                if (i.Name.Length == 0 || i.Name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0) i.Name = Path.GetFileNameWithoutExtension(zipPfad);
                return i;
            }
        }

        static ZipArchive ZipOeffnen(string pfad)
        {
            return new ZipArchive(new FileStream(pfad, FileMode.Open, FileAccess.Read, FileShare.Read), ZipArchiveMode.Read);
        }

        // Neuer = ZIP-Eintrag ist mehr als 2 s jünger als die vorhandene Datei (ZIP speichert nur 2-s-genau)
        static bool Neuer(ZipArchiveEntry e, string ziel)
        {
            if (!File.Exists(ziel)) return true;
            try { return e.LastWriteTime.LocalDateTime > File.GetLastWriteTime(ziel).AddSeconds(2); } catch { return true; }
        }

        static void Schreiben(ZipArchiveEntry e, string ziel, Func<string, string> umschreiben)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(ziel));
            if (umschreiben != null)
            {
                string t;
                using (StreamReader r = new StreamReader(e.Open(), new UTF8Encoding(false))) t = r.ReadToEnd();
                File.WriteAllText(ziel, umschreiben(t), new UTF8Encoding(false));
            }
            else
                using (Stream q = e.Open())
                using (FileStream z = new FileStream(ziel, FileMode.Create, FileAccess.Write)) q.CopyTo(z);
            try { File.SetLastWriteTime(ziel, e.LastWriteTime.LocalDateTime); } catch { }
        }

        // Pfad in JSON-Text ersetzen: als JSON-Zeichenkette (\\) und mit Schrägstrichen; nur ganze Ordnernamen
        public static string PfadeUmschreiben(string text, string alt, string neu)
        {
            alt = Ohne(alt); neu = Ohne(neu);
            if (alt.Length == 0 || string.Equals(alt, neu, StringComparison.Ordinal)) return text;
            string ende = "(?![^\\\\/\"'\\s,;:)\\]}>])";
            string[,] formen = {
                { alt.Replace("\\", "\\\\"), neu.Replace("\\", "\\\\") },                 // C:\\x\\projekt
                { alt.Replace('\\', '/'), neu.Replace('\\', '/') },                       // C:/x/projekt
            };
            for (int i = 0; i < formen.GetLength(0); i++)
            {
                string ersatz = formen[i, 1];
                text = Regex.Replace(text, Regex.Escape(formen[i, 0]) + ende, delegate(Match m) { return ersatz; }, RegexOptions.IgnoreCase);
            }
            return text;
        }

        // Zielordner der Sitzungen eines Arbeitsordners (vorhandenen Ordner mit gleichem Namen nehmen, Groß/klein egal)
        static string SitzungsOrdner(Konfiguration k, string arbeitsordner)
        {
            string w = ClaudeSitzungen.Wurzel(k);
            string n = OrdnerName(Ohne(arbeitsordner));
            if (Directory.Exists(w))
                foreach (string d in Directory.GetDirectories(w))
                    if (string.Equals(Path.GetFileName(d), n, StringComparison.OrdinalIgnoreCase)) return d;
            return Path.Combine(w, n);
        }

        public static string Importieren(Konfiguration k, string zipPfad, string ziel, Action<string> status)
        {
            ziel = Ohne(Path.GetFullPath(ziel));
            int neu = 0, gleich = 0, sitzungen = 0, aelterDa = 0;
            using (ZipArchive zip = ZipOeffnen(zipPfad))
            {
                Dictionary<string, string> man = ManifestLesen(zip);
                string alt; man.TryGetValue("pfad", out alt); alt = Ohne(alt ?? "");
                string zielVoll = ziel + Path.DirectorySeparatorChar;
                Func<string, string> umschreiben = delegate(string t) { return PfadeUmschreiben(t, alt, ziel); };
                Directory.CreateDirectory(ziel);

                Dictionary<string, string> namen = null;
                int n = 0;
                foreach (ZipArchiveEntry e in zip.Entries)
                {
                    string name = e.FullName.Replace('\\', '/');
                    if (name.Contains("../") || name.StartsWith("/") || name.Contains(":")) continue;   // nichts außerhalb des Ziels
                    if (++n % 50 == 0 && status != null) status("Entpackt " + name + " …");
                    if (name.StartsWith("projekt/"))
                    {
                        string rel = name.Substring(8);
                        if (rel.Length == 0) continue;
                        string z = Path.GetFullPath(Path.Combine(ziel, rel.Replace('/', Path.DirectorySeparatorChar)));
                        if (!z.StartsWith(zielVoll, StringComparison.OrdinalIgnoreCase)) continue;
                        if (name.EndsWith("/")) { Directory.CreateDirectory(z); continue; }
                        if (!Neuer(e, z)) { gleich++; continue; }
                        Schreiben(e, z, null);
                        neu++;
                    }
                    else if (name.StartsWith("claude/projects/"))
                    {
                        string rest = name.Substring(16);
                        int s = rest.IndexOf('/');
                        if (s <= 0 || name.EndsWith("/")) continue;
                        string unter;
                        if (!man.TryGetValue("sitzungen" + rest.Substring(0, s), out unter)) continue;
                        string arbeit = unter.Length == 0 ? ziel : Path.Combine(ziel, unter.Replace('/', Path.DirectorySeparatorChar));
                        string basis = SitzungsOrdner(k, arbeit);
                        string z = Path.GetFullPath(Path.Combine(basis, rest.Substring(s + 1).Replace('/', Path.DirectorySeparatorChar)));
                        if (!z.StartsWith(basis + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)) continue;
                        bool text = name.EndsWith(".jsonl", StringComparison.OrdinalIgnoreCase) || name.EndsWith(".json", StringComparison.OrdinalIgnoreCase);
                        bool sitzung = name.EndsWith(".jsonl", StringComparison.OrdinalIgnoreCase) && rest.IndexOf('/', s + 1) < 0;
                        if (!Neuer(e, z)) { if (sitzung && File.Exists(z)) aelterDa++; continue; }
                        if (status != null && sitzung) status("Übernimmt Sitzung " + Path.GetFileNameWithoutExtension(z) + " …");
                        Schreiben(e, z, text ? umschreiben : null);
                        if (sitzung) sitzungen++;
                    }
                    else if (name.StartsWith("claude/file-history/") && !name.EndsWith("/"))
                    {
                        string basis = Path.Combine(k.ClaudeDaten, "file-history");
                        string z = Path.GetFullPath(Path.Combine(basis, name.Substring(20).Replace('/', Path.DirectorySeparatorChar)));
                        if (!z.StartsWith(basis + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)) continue;
                        if (Neuer(e, z)) Schreiben(e, z, null);
                    }
                    else if (name == "claude/sitzungsnamen.ini")
                        using (StreamReader r = new StreamReader(e.Open(), Encoding.UTF8)) namen = IniLesen(r.ReadToEnd());
                }
                if (namen != null)
                {
                    Dictionary<string, string> vorhanden = ClaudeSitzungen.Namen(k);
                    foreach (KeyValuePair<string, string> p in namen)
                        if (!vorhanden.ContainsKey(p.Key)) ClaudeSitzungen.NameSetzen(k, p.Key, p.Value);
                }
            }
            string s2 = "Projekt importiert nach\n" + ziel + "\n\n"
                + (neu == 1 ? "1 Datei" : neu + " Dateien") + " übernommen"
                + (gleich > 0 ? ", " + gleich + (gleich == 1 ? " war" : " waren") + " hier schon gleich alt oder neuer" : "") + ".\n"
                + (sitzungen == 1 ? "1 Sitzung" : sitzungen + " Sitzungen") + " übernommen"
                + (aelterDa > 0 ? ", " + aelterDa + (aelterDa == 1 ? " war" : " waren") + " hier schon auf neuerem Stand" : "") + ".";
            if (OrdnerName(ziel).Length > 200)
                s2 += "\n\nHinweis: Der Pfad ist sehr lang. Claude Code legt Sitzungen dafür unter einem gekürzten Namen ab, "
                    + "„Letzte Sitzung fortsetzen“ findet sie dann eventuell nicht. Ein kürzerer Zielordner hilft.";
            return s2;
        }
    }
}

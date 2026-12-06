// Modelle.cs
// Liest die GGUF-Dateien aus dem Modellordner. Dateinamen werden nie geändert.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text.RegularExpressions;

namespace ModellStarter
{
    class ModellEintrag
    {
        public string Pfad;      // vollständiger Pfad der (ersten) Datei
        public string Name;      // Dateiname ohne .gguf
        public long Groesse;     // Bytes, bei geteilten Dateien alle Teile zusammen

        public string GroesseText
        {
            get { return (Groesse / 1073741824.0).ToString("0.0", CultureInfo.CurrentCulture) + " GB"; }
        }
    }

    static class Modellliste
    {
        // Geteilte Modelle: name-00001-of-00003.gguf
        static readonly Regex Teil = new Regex(@"-(\d{5})-of-(\d{5})\.gguf$", RegexOptions.IgnoreCase);

        public static List<ModellEintrag> Lesen(string ordner)
        {
            List<ModellEintrag> liste = new List<ModellEintrag>();
            if (!Directory.Exists(ordner)) return liste;

            Dictionary<string, ModellEintrag> geteilte = new Dictionary<string, ModellEintrag>(StringComparer.OrdinalIgnoreCase);

            // Modelle im Ordner und bis zu zwei Ebenen darunter
            // (z. B. modelle\Qwen4\*.gguf oder LM Studio: models\unsloth\Qwen4-GGUF\*.gguf)
            List<string> dateien = new List<string>(Directory.GetFiles(ordner, "*.gguf", SearchOption.TopDirectoryOnly));
            try
            {
                foreach (string u in Directory.GetDirectories(ordner))
                {
                    try { dateien.AddRange(Directory.GetFiles(u, "*.gguf", SearchOption.TopDirectoryOnly)); } catch { }
                    try { foreach (string u2 in Directory.GetDirectories(u)) dateien.AddRange(Directory.GetFiles(u2, "*.gguf", SearchOption.TopDirectoryOnly)); } catch { }
                }
            }
            catch { }

            foreach (string pfad in dateien)
            {
                string datei = Path.GetFileName(pfad);
                // Bild-Projektoren (mmproj) sind keine eigenständigen Modelle.
                if (datei.StartsWith("mmproj", StringComparison.OrdinalIgnoreCase)) continue;

                long groesse = new FileInfo(pfad).Length;
                Match m = Teil.Match(datei);
                if (m.Success)
                {
                    string basis = datei.Substring(0, m.Index);
                    ModellEintrag e;
                    if (!geteilte.TryGetValue(basis, out e))
                    {
                        e = new ModellEintrag();
                        e.Name = basis;
                        geteilte[basis] = e;
                        liste.Add(e);
                    }
                    e.Groesse += groesse;
                    if (m.Groups[1].Value == "00001") e.Pfad = pfad;
                }
                else
                {
                    ModellEintrag e = new ModellEintrag();
                    e.Pfad = pfad;
                    e.Name = Path.GetFileNameWithoutExtension(pfad);
                    e.Groesse = groesse;
                    liste.Add(e);
                }
            }

            // Geteilte Modelle ohne ersten Teil können nicht gestartet werden.
            liste.RemoveAll(delegate(ModellEintrag e) { return e.Pfad == null; });
            liste.Sort(delegate(ModellEintrag a, ModellEintrag b) { return string.Compare(a.Name, b.Name, StringComparison.OrdinalIgnoreCase); });
            return liste;
        }

        // Ist das ein Qwen 3.5, 3.6 oder 3.8? Dann wird die korrigierte Chat-Vorlage gebraucht.
        public static bool BrauchtEigeneVorlage(string name)
        {
            string n = name.ToLowerInvariant();
            return n.Contains("qwen3.5") || n.Contains("qwen3.6") || n.Contains("qwen3.8")
                || n.Contains("qwen3_5") || n.Contains("qwen3_6") || n.Contains("qwen3_8");
        }
    }
}

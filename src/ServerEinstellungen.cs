// ServerEinstellungen.cs
// Alle Einstellungen für einen Serverstart, je Modell.
// Baut daraus die Kommandozeile und speichert sie als lesbare Textdatei.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;

namespace ModellStarter
{
    class ServerEinstellungen
    {
        // Speicher und GPU
        public int Kontext = 32768;
        public bool KontextMax = false;          // „Maximum“: Kontext berechnet der Starter aus Speicher und Modell (Kontext = letzter Wert)
        public bool GpuAuto = true;
        public int GpuSchichten = 99;
        public bool CpuMoeAn = false;
        public int CpuMoe = 0;
        public string Ladeart = "none";          // none, mmap, mlock, auto

        // Geschwindigkeit
        public string FlashAttention = "on";     // on, off, auto
        public string KvTyp = "q8_0";            // q8_0, f16, q4_0
        public int Batch = 0;                    // 0 = Standard von llama.cpp
        public int UBatch = 0;                   // 0 = Standard von llama.cpp
        public int Plaetze = 1;

        // MTP (Vorausschreiben)
        public bool MtpAn = false;
        public int MtpTiefe = 2;

        // Chat und Denken
        public bool VorlageAn = false;
        public string VorlagePfad = "";
        public string Denken = "auto";           // auto, on, off
        public string DenkFormat = "";           // "" = Standard, deepseek, none

        // Sampling
        public bool SamplingAn = false;
        public double Temp = 0.7;
        public double TopP = 0.95;
        public int TopK = 20;
        public double MinP = 0.0;

        // Sonstiges
        public int Port = 8080;
        public string Weitere = "";

        static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

        // Kontext, den Claude Code kennen muss (bei mehreren Plätzen geteilt)
        public int KontextFuerClaude
        {
            get { return Plaetze > 1 ? Kontext / Plaetze : Kontext; }
        }

        // ------------------------------------------------------------ Standardwerte

        public static ServerEinstellungen StandardFuer(string modellName, Konfiguration k)
        {
            ServerEinstellungen e = new ServerEinstellungen();
            e.Port = k.Port;
            string n = modellName.ToLowerInvariant();

            if (n.Contains("qwen4-35b-a3b"))
            {
                // erprobt am 5.12.2026 (Q4 und Q5)
                e.Kontext = 131072;
                e.MtpAn = true;
                e.MtpTiefe = 2;
                e.SamplingAn = true;
                e.Temp = 1.0; e.TopP = 0.95; e.TopK = 20; e.MinP = 0.0;
            }
            else if (Modellliste.BrauchtEigeneVorlage(modellName))
            {
                // erprobt mit Qwen3.5-9B
                e.Kontext = 65536;
                e.GpuAuto = false;
                e.GpuSchichten = 24;
                e.VorlageAn = true;
                e.VorlagePfad = k.StandardVorlage;
                e.DenkFormat = "deepseek";
            }
            return e;
        }

        // Kurzfassung für die Benchmark-Tabelle
        public string Kurzfassung()
        {
            List<string> t = new List<string>();
            t.Add("c " + Kontext + (KontextMax ? " (max)" : ""));
            t.Add("ngl " + (GpuAuto ? "auto" : GpuSchichten.ToString()));
            if (CpuMoeAn) t.Add("cpu-moe " + CpuMoe);
            t.Add("KV " + KvTyp);
            t.Add("fa " + FlashAttention);
            if (Batch > 0) t.Add("b " + Batch);
            if (UBatch > 0) t.Add("ub " + UBatch);
            t.Add("np " + Plaetze);
            t.Add(MtpAn ? "MTP " + MtpTiefe : "ohne MTP");
            t.Add("laden " + Ladeart);
            if (Denken != "auto") t.Add("denken " + Denken);
            if (SamplingAn) t.Add("temp " + Temp.ToString("0.0#", Inv));
            string w = Weitere.Trim();
            if (w.Length > 0) t.Add(w);
            return string.Join(" · ", t.ToArray());
        }

        // ------------------------------------------------------------ Kommandozeile

        // imNetz: auch für andere Rechner im Heimnetz erreichbar (nur mit Zugangsschlüssel, siehe Heimnetz.cs)
        public string Argumente(string modellPfad, bool imNetz)
        {
            List<string> a = new List<string>();
            a.Add("-m \"" + modellPfad + "\"");
            a.Add("--alias local --jinja");
            a.Add("-c " + Kontext);
            if (!GpuAuto) a.Add("-ngl " + GpuSchichten);
            if (CpuMoeAn) a.Add("--n-cpu-moe " + CpuMoe);
            if (Ladeart != "auto") a.Add("--load-mode " + Ladeart);
            a.Add("-fa " + FlashAttention);
            a.Add("-ctk " + KvTyp + " -ctv " + KvTyp);
            if (Batch > 0) a.Add("-b " + Batch);
            if (UBatch > 0) a.Add("-ub " + UBatch);
            a.Add("-np " + Plaetze);
            if (MtpAn) a.Add("--spec-type draft-mtp --spec-draft-n-max " + MtpTiefe);
            if (VorlageAn && VorlagePfad.Length > 0) a.Add("--chat-template-file \"" + VorlagePfad + "\"");
            if (Denken != "auto") a.Add("--reasoning " + Denken);
            if (DenkFormat.Length > 0) a.Add("--reasoning-format " + DenkFormat);
            if (SamplingAn)
            {
                a.Add("--temp " + Temp.ToString("0.0#", Inv));
                a.Add("--top-p " + TopP.ToString("0.0#", Inv));
                a.Add("--top-k " + TopK);
                a.Add("--min-p " + MinP.ToString("0.0#", Inv));
            }
            string w = Weitere.Replace("\r", " ").Replace("\n", " ").Trim();
            if (w.Length > 0) a.Add(w);
            a.Add("--host " + (imNetz ? "0.0.0.0" : "127.0.0.1") + " --port " + Port);
            return string.Join(" ", a.ToArray());
        }

        // Parameter, die der Starter selbst setzt, dürfen im Freitext nicht vorkommen.
        public string VerboteneParameter()
        {
            string[] verboten = { "-m", "--model", "--host", "--port", "--alias" };
            foreach (string t in Weitere.Split(new char[] { ' ', '\t', '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries))
                foreach (string v in verboten)
                    if (t == v) return v;
            return null;
        }

        // ------------------------------------------------------------ Speichern und Laden

        public void Speichern(string pfad)
        {
            StringBuilder sb = new StringBuilder();
            sb.AppendLine("# Einstellungen des Modell-Starters. Kann im Editor geändert werden.");
            sb.AppendLine("kontext=" + Kontext);
            sb.AppendLine("kontext_max=" + JaNein(KontextMax));
            sb.AppendLine("gpu_auto=" + JaNein(GpuAuto));
            sb.AppendLine("gpu_schichten=" + GpuSchichten);
            sb.AppendLine("cpu_moe_an=" + JaNein(CpuMoeAn));
            sb.AppendLine("cpu_moe=" + CpuMoe);
            sb.AppendLine("ladeart=" + Ladeart);
            sb.AppendLine("flash_attention=" + FlashAttention);
            sb.AppendLine("kv_typ=" + KvTyp);
            sb.AppendLine("batch=" + Batch);
            sb.AppendLine("ubatch=" + UBatch);
            sb.AppendLine("plaetze=" + Plaetze);
            sb.AppendLine("mtp_an=" + JaNein(MtpAn));
            sb.AppendLine("mtp_tiefe=" + MtpTiefe);
            sb.AppendLine("vorlage_an=" + JaNein(VorlageAn));
            sb.AppendLine("vorlage_pfad=" + VorlagePfad);
            sb.AppendLine("denken=" + Denken);
            sb.AppendLine("denk_format=" + DenkFormat);
            sb.AppendLine("sampling_an=" + JaNein(SamplingAn));
            sb.AppendLine("temp=" + Temp.ToString("0.0#", Inv));
            sb.AppendLine("top_p=" + TopP.ToString("0.0#", Inv));
            sb.AppendLine("top_k=" + TopK);
            sb.AppendLine("min_p=" + MinP.ToString("0.0#", Inv));
            sb.AppendLine("port=" + Port);
            sb.AppendLine("weitere=" + Weitere);

            Directory.CreateDirectory(Path.GetDirectoryName(pfad));
            File.WriteAllText(pfad, sb.ToString(), new UTF8Encoding(false));
        }

        public static ServerEinstellungen Laden(string pfad, ServerEinstellungen vorgabe)
        {
            Dictionary<string, string> w = IniDatei.Lesen(pfad);
            ServerEinstellungen e = vorgabe;
            e.Kontext = Zahl(w, "kontext", e.Kontext, 512, 10000000);
            e.KontextMax = Bool(w, "kontext_max", e.KontextMax);
            e.GpuAuto = Bool(w, "gpu_auto", e.GpuAuto);
            e.GpuSchichten = Zahl(w, "gpu_schichten", e.GpuSchichten, 0, 999);
            e.CpuMoeAn = Bool(w, "cpu_moe_an", e.CpuMoeAn);
            e.CpuMoe = Zahl(w, "cpu_moe", e.CpuMoe, 0, 999);
            e.Ladeart = Text(w, "ladeart", e.Ladeart, "none", "mmap", "mlock", "auto");
            e.FlashAttention = Text(w, "flash_attention", e.FlashAttention, "on", "off", "auto");
            e.KvTyp = Text(w, "kv_typ", e.KvTyp, "q8_0", "f16", "q4_0");
            e.Batch = Zahl(w, "batch", e.Batch, 0, 65536);
            e.UBatch = Zahl(w, "ubatch", e.UBatch, 0, 65536);
            e.Plaetze = Zahl(w, "plaetze", e.Plaetze, 1, 16);
            e.MtpAn = Bool(w, "mtp_an", e.MtpAn);
            e.MtpTiefe = Zahl(w, "mtp_tiefe", e.MtpTiefe, 1, 8);
            e.VorlageAn = Bool(w, "vorlage_an", e.VorlageAn);
            if (w.ContainsKey("vorlage_pfad")) e.VorlagePfad = w["vorlage_pfad"];
            e.Denken = Text(w, "denken", e.Denken, "auto", "on", "off");
            e.DenkFormat = Text(w, "denk_format", e.DenkFormat, "", "deepseek", "none");
            e.SamplingAn = Bool(w, "sampling_an", e.SamplingAn);
            e.Temp = Komma(w, "temp", e.Temp);
            e.TopP = Komma(w, "top_p", e.TopP);
            e.TopK = Zahl(w, "top_k", e.TopK, 0, 1000);
            e.MinP = Komma(w, "min_p", e.MinP);
            e.Port = Zahl(w, "port", e.Port, 1024, 65535);
            if (w.ContainsKey("weitere")) e.Weitere = w["weitere"];
            return e;
        }

        static string JaNein(bool b) { return b ? "ja" : "nein"; }

        static bool Bool(Dictionary<string, string> w, string k, bool vorgabe)
        {
            string s;
            if (!w.TryGetValue(k, out s)) return vorgabe;
            return s == "ja" || s == "an" || s == "1" || s.ToLowerInvariant() == "true";
        }

        static int Zahl(Dictionary<string, string> w, string k, int vorgabe, int min, int max)
        {
            string s; int z;
            if (w.TryGetValue(k, out s) && int.TryParse(s, out z) && z >= min && z <= max) return z;
            return vorgabe;
        }

        static double Komma(Dictionary<string, string> w, string k, double vorgabe)
        {
            string s; double z;
            if (w.TryGetValue(k, out s) && double.TryParse(s.Replace(',', '.'), NumberStyles.Float, Inv, out z)) return z;
            return vorgabe;
        }

        static string Text(Dictionary<string, string> w, string k, string vorgabe, params string[] erlaubt)
        {
            string s;
            if (w.TryGetValue(k, out s) && Array.IndexOf(erlaubt, s) >= 0) return s;
            return vorgabe;
        }
    }
}

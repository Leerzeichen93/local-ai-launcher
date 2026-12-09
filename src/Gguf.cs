﻿// Gguf.cs
// Liest den Kopf einer GGUF-Datei: Schichtzahl, Aufbau der Aufmerksamkeit (für den KV-Cache) und die Größe
// jedes Tensors. Daraus schätzt der Starter, wie viel Grafik- und Arbeitsspeicher ein Modell mit den
// gewählten Einstellungen braucht (Reiter „Server“, Karte „Speicher und GPU“).
// Bei geteilten Modellen (…-00001-of-00003.gguf) werden alle Teile gelesen.

using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;

namespace ModellStarter
{
    class GgufInfo
    {
        public int Schichten;                 // <arch>.block_count
        public int Einbettung;                // embedding_length
        public int Vokabular;
        public int TrainKontext;              // <arch>.context_length: trainierte Länge (0 = unbekannt)
        public int[] KvKoepfe;                // je Schicht; 0 = Schicht ohne KV-Cache (z. B. lineare Aufmerksamkeit)
        public int SchluesselLaenge, WertLaenge;
        public long[] SchichtBytes;           // je Schicht ohne Experten
        public long[] ExpertenBytes;          // je Schicht nur MoE-Experten (ffn_*_exps)
        public long EingabeBytes;             // token_embd (bleibt im RAM)
        public long AusgabeBytes;             // output, output_norm (auf der GPU, wenn alle Schichten dort sind)
        public long Gesamt { get { long s = EingabeBytes + AusgabeBytes; for (int i = 0; i < Schichten; i++) s += SchichtBytes[i] + ExpertenBytes[i]; return s; } }
        public bool HatExperten { get { foreach (long b in ExpertenBytes) if (b > 0) return true; return false; } }
    }

    // Ergebnis der Schätzung, alles in Bytes
    class SpeicherSchaetzung
    {
        public long Gpu, Ram, KvGesamt, KvGpu, GewichteGpu, GewichteRam, ExpertenRam, Rechenpuffer;
        public int GpuSchichten, MoeSchichten;   // bei „Automatisch“: wie llama.cpp vermutlich verteilt
        public bool Automatisch;
    }

    static class Gguf
    {
        static readonly Dictionary<string, GgufInfo> merker = new Dictionary<string, GgufInfo>(StringComparer.OrdinalIgnoreCase);
        static readonly Regex Teil = new Regex(@"-(\d{5})-of-(\d{5})\.gguf$", RegexOptions.IgnoreCase);

        // 0 = unbekannt
        public static int Schichten(string pfad)
        {
            GgufInfo i = Info(pfad);
            return i != null ? i.Schichten : 0;
        }

        // null = nicht lesbar
        public static GgufInfo Info(string pfad)
        {
            if (string.IsNullOrEmpty(pfad)) return null;
            lock (merker)
            {
                GgufInfo i;
                if (merker.TryGetValue(pfad, out i)) return i;
                try { i = Lesen(pfad); } catch { i = null; }
                merker[pfad] = i;
                return i;
            }
        }

        // ---------------------------------------------------------------- Schätzung

        static double KvBytesJeWert(string typ)
        {
            switch ((typ ?? "").ToLowerInvariant())
            {
                case "f32": return 4;
                case "q8_0": return 34.0 / 32;
                case "q5_0": return 22.0 / 32;
                case "q5_1": return 24.0 / 32;
                case "q4_0": case "iq4_nl": return 18.0 / 32;
                case "q4_1": return 20.0 / 32;
                default: return 2;   // f16, bf16
            }
        }

        // KV-Cache einer Schicht bei kontext Tokens (alle Plätze zusammen)
        static long KvSchicht(GgufInfo m, int il, long kontext, string kvTyp)
        {
            int k = m.KvKoepfe[il];
            if (k <= 0) return 0;
            return (long)(kontext * k * (m.SchluesselLaenge + m.WertLaenge) * KvBytesJeWert(kvTyp));
        }

        // gpuSchichten < 0 = Automatisch (llama.cpp verteilt selbst), cpuMoe < 0 = aus.
        // vramFrei: verfügbarer Grafikspeicher in Bytes (nur für „Automatisch“), 0 = unbekannt
        public static SpeicherSchaetzung Schaetzen(GgufInfo m, long kontext, string kvTyp, int gpuSchichten, int cpuMoe, int ubatch, long vramFrei)
        {
            int n = m.Schichten;
            if (ubatch <= 0) ubatch = 512;
            long puffer = (long)ubatch * (Math.Max(m.Vokabular, 32000) + 8L * Math.Max(m.Einbettung, 1024)) * 4 + 300L * 1048576;
            SpeicherSchaetzung s;
            if (gpuSchichten >= 0)
            {
                s = Verteilen(m, kontext, kvTyp, gpuSchichten, Math.Max(0, cpuMoe), puffer);
                return s;
            }
            // Automatisch: wie llama.cpp (--fit): erst alles auf die GPU, passt es nicht, Experten von vorn in den RAM,
            // reicht das nicht, ganze Schichten. Ein fest gewählter MoE-Wert schaltet die Automatik ab.
            if (cpuMoe >= 0 || vramFrei <= 0)
            {
                s = Verteilen(m, kontext, kvTyp, n + 1, Math.Max(0, cpuMoe), puffer);
                s.Automatisch = cpuMoe < 0;
                return s;
            }
            long ziel = vramFrei - 1024L * 1048576;   // llama.cpp lässt etwa 1 GB frei
            s = Verteilen(m, kontext, kvTyp, n + 1, 0, puffer);
            if (s.Gpu > ziel && m.HatExperten)
                for (int moe = 1; moe <= n && s.Gpu > ziel; moe++) s = Verteilen(m, kontext, kvTyp, n + 1, moe, puffer);
            for (int g = n; g >= 0 && s.Gpu > ziel; g--) s = Verteilen(m, kontext, kvTyp, g, m.HatExperten ? n : 0, puffer);
            s.Automatisch = true;
            return s;
        }

        // Größter Kontext, der mit den übrigen Einstellungen noch in Grafik- und Arbeitsspeicher zusammen passt,
        // höchstens die trainierte Länge. Ergebnis durch 1024 × Plätze teilbar; begrenzung sagt, was bremst.
        // vram/ram: Gesamtgröße in Bytes, 0 = unbekannt. 0 als Ergebnis = passt gar nicht.
        public static int MaximalerKontext(GgufInfo m, string kvTyp, int gpuSchichten, int cpuMoe, int ubatch,
            long vram, long ram, int plaetze, out string begrenzung)
        {
            long schritt = 1024L * Math.Max(1, plaetze);
            long obergrenze = m.TrainKontext > 0 ? m.TrainKontext : 262144;
            obergrenze = Math.Max(schritt, obergrenze / schritt * schritt);
            long ramGrenze = ram > 0 ? Math.Min((long)(ram * 0.9), ram - 3L * 1073741824) : 0;   // Platz für Windows und andere Programme
            long gpuGrenze = vram > 0 ? vram - 512L * 1048576 : 0;
            Func<long, string> pruefen = delegate (long k)
            {
                SpeicherSchaetzung s = Schaetzen(m, k, kvTyp, gpuSchichten, cpuMoe, ubatch, vram);
                if (gpuGrenze > 0 && s.Gpu > gpuGrenze) return "Grafikspeicher";
                if (ramGrenze > 0 && s.Ram > ramGrenze) return "Arbeitsspeicher";
                return null;
            };
            begrenzung = pruefen(obergrenze);
            if (begrenzung == null) { begrenzung = m.TrainKontext > 0 ? "trainierte Länge des Modells" : "Obergrenze 256 K (Modell nennt keine Länge)"; return (int)obergrenze; }
            long unten = 0, oben = obergrenze / schritt;   // in Schritten: unten passt, oben nicht
            while (oben - unten > 1)
            {
                long mitte = (unten + oben) / 2;
                if (pruefen(mitte * schritt) == null) unten = mitte; else oben = mitte;
            }
            return (int)(unten * schritt);
        }

        static SpeicherSchaetzung Verteilen(GgufInfo m, long kontext, string kvTyp, int ngl, int moe, long puffer)
        {
            SpeicherSchaetzung s = new SpeicherSchaetzung();
            int n = m.Schichten;
            int aufGpu = Math.Min(ngl, n);          // die letzten aufGpu Schichten liegen auf der GPU
            int erste = n - aufGpu;
            s.GpuSchichten = ngl;
            s.MoeSchichten = moe;
            s.GewichteRam = m.EingabeBytes;
            for (int il = 0; il < n; il++)
            {
                long kv = KvSchicht(m, il, kontext, kvTyp);
                s.KvGesamt += kv;
                bool gpu = il >= erste;
                if (gpu) { s.GewichteGpu += m.SchichtBytes[il]; s.KvGpu += kv; } else { s.GewichteRam += m.SchichtBytes[il]; s.Ram += kv; }
                if (gpu && il >= moe) s.GewichteGpu += m.ExpertenBytes[il];
                else { s.GewichteRam += m.ExpertenBytes[il]; s.ExpertenRam += m.ExpertenBytes[il]; }
            }
            if (ngl > n) s.GewichteGpu += m.AusgabeBytes; else s.GewichteRam += m.AusgabeBytes;
            s.Rechenpuffer = aufGpu > 0 ? puffer : 0;
            s.Gpu = s.GewichteGpu + s.KvGpu + s.Rechenpuffer;
            s.Ram += s.GewichteRam + 512L * 1048576;   // Gewichte im RAM, KV der CPU-Schichten, etwas für das Programm
            return s;
        }

        // ---------------------------------------------------------------- Lesen

        static GgufInfo Lesen(string pfad)
        {
            List<string> dateien = new List<string>();
            dateien.Add(pfad);
            Match t = Teil.Match(pfad);
            if (t.Success)
            {
                int anzahl = int.Parse(t.Groups[2].Value);
                string basis = pfad.Substring(0, t.Index);
                for (int i = 2; i <= anzahl && i < 1000; i++)
                {
                    string p = basis + "-" + i.ToString("00000") + "-of-" + t.Groups[2].Value + ".gguf";
                    if (File.Exists(p)) dateien.Add(p);
                }
            }

            Dictionary<string, object> kv = new Dictionary<string, object>();
            List<KeyValuePair<string, long>> tensoren = new List<KeyValuePair<string, long>>();
            for (int i = 0; i < dateien.Count; i++)
                DateiLesen(dateien[i], i == 0 ? kv : null, tensoren);

            string arch = kv.ContainsKey("general.architecture") ? kv["general.architecture"] as string : null;
            if (arch == null) return null;
            GgufInfo m = new GgufInfo();
            m.Schichten = Zahl(kv, arch + ".block_count");
            if (m.Schichten <= 0 || m.Schichten > 10000) return null;
            m.Einbettung = Zahl(kv, arch + ".embedding_length");
            m.TrainKontext = Zahl(kv, arch + ".context_length");
            int koepfe = Zahl(kv, arch + ".attention.head_count");
            m.SchluesselLaenge = Zahl(kv, arch + ".attention.key_length");
            m.WertLaenge = Zahl(kv, arch + ".attention.value_length");
            if (m.SchluesselLaenge <= 0 && koepfe > 0) m.SchluesselLaenge = m.Einbettung / koepfe;
            if (m.WertLaenge <= 0) m.WertLaenge = m.SchluesselLaenge;
            if (kv.ContainsKey("tokenizer.ggml.tokens") && kv["tokenizer.ggml.tokens"] is long) m.Vokabular = (int)(long)kv["tokenizer.ggml.tokens"];
            if (m.Vokabular <= 0) m.Vokabular = Zahl(kv, arch + ".vocab_size");

            // KV-Köpfe je Schicht: Zahl oder Liste (0 = Schicht ohne Aufmerksamkeit)
            m.KvKoepfe = new int[m.Schichten];
            object kvk;
            long[] liste = kv.TryGetValue(arch + ".attention.head_count_kv", out kvk) ? kvk as long[] : null;
            int einheitlich = liste == null ? Zahl(kv, arch + ".attention.head_count_kv") : 0;
            if (einheitlich <= 0) einheitlich = koepfe;
            int intervall = Zahl(kv, arch + ".full_attention_interval");
            for (int il = 0; il < m.Schichten; il++)
            {
                if (liste != null) m.KvKoepfe[il] = il < liste.Length ? (int)liste[il] : 0;
                else if (intervall > 1) m.KvKoepfe[il] = (il + 1) % intervall == 0 ? einheitlich : 0;
                else m.KvKoepfe[il] = einheitlich;
            }

            m.SchichtBytes = new long[m.Schichten];
            m.ExpertenBytes = new long[m.Schichten];
            Regex block = new Regex(@"^blk\.(\d+)\.(.+)$");
            foreach (KeyValuePair<string, long> x in tensoren)
            {
                Match b = block.Match(x.Key);
                if (b.Success)
                {
                    int il = int.Parse(b.Groups[1].Value);
                    if (il < 0 || il >= m.Schichten) { m.AusgabeBytes += x.Value; continue; }
                    if (Regex.IsMatch(b.Groups[2].Value, @"^ffn_(up|down|gate|gate_up)_(ch)?exps")) m.ExpertenBytes[il] += x.Value;
                    else m.SchichtBytes[il] += x.Value;
                }
                else if (x.Key.StartsWith("token_embd")) m.EingabeBytes += x.Value;
                else m.AusgabeBytes += x.Value;
            }
            return m;
        }

        static int Zahl(Dictionary<string, object> kv, string schluessel)
        {
            object o;
            if (!kv.TryGetValue(schluessel, out o)) return 0;
            if (o is long) return (int)Math.Min(int.MaxValue, Math.Max(0, (long)o));
            return 0;
        }

        // kv == null: nur Tensoren (weitere Teile eines geteilten Modells)
        static void DateiLesen(string pfad, Dictionary<string, object> kv, List<KeyValuePair<string, long>> tensoren)
        {
            using (FileStream fs = new FileStream(pfad, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 1 << 16))
            using (BinaryReader r = new BinaryReader(fs, Encoding.UTF8))
            {
                if (r.ReadUInt32() != 0x46554747) throw new InvalidDataException("keine GGUF-Datei");   // "GGUF"
                uint version = r.ReadUInt32();
                if (version < 2) throw new InvalidDataException("GGUF zu alt");
                ulong anzahlT = r.ReadUInt64();
                ulong anzahlKv = r.ReadUInt64();
                if (anzahlT > 1000000 || anzahlKv > 1000000) throw new InvalidDataException("GGUF-Kopf unplausibel");
                long ausrichtung = 32;
                Dictionary<string, object> eigene = kv ?? new Dictionary<string, object>();
                for (ulong i = 0; i < anzahlKv; i++)
                {
                    string schluessel = Text(r);
                    uint typ = r.ReadUInt32();
                    eigene[schluessel] = Wert(r, typ);
                }
                if (eigene.ContainsKey("general.alignment") && eigene["general.alignment"] is long) ausrichtung = Math.Max(1, (long)eigene["general.alignment"]);

                string[] namen = new string[anzahlT];
                long[] versatz = new long[anzahlT];
                for (ulong i = 0; i < anzahlT; i++)
                {
                    namen[i] = Text(r);
                    uint dims = r.ReadUInt32();
                    if (dims > 8) throw new InvalidDataException("zu viele Dimensionen");
                    for (uint d = 0; d < dims; d++) r.ReadUInt64();
                    r.ReadUInt32();                        // Typ
                    versatz[i] = (long)r.ReadUInt64();
                }
                long datenStart = (fs.Position + ausrichtung - 1) / ausrichtung * ausrichtung;
                long datenEnde = fs.Length - datenStart;
                // Größe je Tensor = Abstand zum nächsten (nach Versatz sortiert)
                int[] folge = new int[anzahlT];
                for (int i = 0; i < folge.Length; i++) folge[i] = i;
                Array.Sort(folge, delegate(int a, int b) { return versatz[a].CompareTo(versatz[b]); });
                for (int j = 0; j < folge.Length; j++)
                {
                    long ende = j + 1 < folge.Length ? versatz[folge[j + 1]] : datenEnde;
                    tensoren.Add(new KeyValuePair<string, long>(namen[folge[j]], Math.Max(0, ende - versatz[folge[j]])));
                }
            }
        }

        static string Text(BinaryReader r)
        {
            ulong n = r.ReadUInt64();
            if (n > 1 << 24) throw new InvalidDataException("Text zu lang");
            return Encoding.UTF8.GetString(r.ReadBytes((int)n));
        }

        // GGUF-Typen: 0 u8, 1 i8, 2 u16, 3 i16, 4 u32, 5 i32, 6 f32, 7 bool, 8 string, 9 array, 10 u64, 11 i64, 12 f64
        // Zahlen kommen als long, Texte als string, Zahlenlisten als long[], Textlisten nur als Anzahl (long)
        static object Wert(BinaryReader r, uint typ)
        {
            switch (typ)
            {
                case 0: return (long)r.ReadByte();
                case 1: return (long)r.ReadSByte();
                case 2: return (long)r.ReadUInt16();
                case 3: return (long)r.ReadInt16();
                case 4: return (long)r.ReadUInt32();
                case 5: return (long)r.ReadInt32();
                case 6: return (double)r.ReadSingle();
                case 7: return r.ReadByte() != 0;
                case 8: return Text(r);
                case 10: return (long)r.ReadUInt64();
                case 11: return r.ReadInt64();
                case 12: return r.ReadDouble();
                case 9:
                {
                    uint t = r.ReadUInt32();
                    ulong anzahl = r.ReadUInt64();
                    if (t == 8)
                    {
                        for (ulong i = 0; i < anzahl; i++) { ulong n = r.ReadUInt64(); r.BaseStream.Seek((long)n, SeekOrigin.Current); }
                        return (long)anzahl;
                    }
                    int groesse = t == 0 || t == 1 || t == 7 ? 1 : t == 2 || t == 3 ? 2 : t == 4 || t == 5 || t == 6 ? 4 : t == 10 || t == 11 || t == 12 ? 8 : 0;
                    if (groesse == 0) { for (ulong i = 0; i < anzahl; i++) Wert(r, t); return (long)anzahl; }
                    bool ganz = t != 6 && t != 12 && t != 7;
                    if (!ganz || anzahl > 4096) { r.BaseStream.Seek((long)anzahl * groesse, SeekOrigin.Current); return (long)anzahl; }
                    long[] l = new long[anzahl];
                    for (ulong i = 0; i < anzahl; i++) l[i] = (long)Wert(r, t);
                    return l;
                }
                default: throw new InvalidDataException("Unbekannter GGUF-Typ " + typ);
            }
        }
    }
}

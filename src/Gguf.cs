// Gguf.cs
// Liest aus dem Kopf einer GGUF-Datei die Zahl der Schichten (<Architektur>.block_count).
// Danach richten sich die Höchstwerte der Regler für GPU-Schichten und MoE-Experten.
// Bei geteilten Modellen steht der Kopf in der ersten Datei.

using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace ModellStarter
{
    static class Gguf
    {
        static readonly Dictionary<string, int> merker = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);

        // 0 = unbekannt
        public static int Schichten(string pfad)
        {
            if (string.IsNullOrEmpty(pfad)) return 0;
            lock (merker)
            {
                int n;
                if (merker.TryGetValue(pfad, out n)) return n;
                try { n = Lesen(pfad); } catch { n = 0; }
                merker[pfad] = n;
                return n;
            }
        }

        static int Lesen(string pfad)
        {
            using (FileStream fs = new FileStream(pfad, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 1 << 16))
            using (BinaryReader r = new BinaryReader(fs, Encoding.UTF8))
            {
                if (r.ReadUInt32() != 0x46554747) return 0;   // "GGUF"
                uint version = r.ReadUInt32();
                if (version < 2) return 0;
                r.ReadUInt64();                                   // Anzahl Tensoren
                ulong eintraege = r.ReadUInt64();
                string arch = null;
                int schichten = 0;
                Dictionary<string, int> kandidaten = new Dictionary<string, int>();
                for (ulong i = 0; i < eintraege && i < 100000; i++)
                {
                    string schluessel = Text(r);
                    uint typ = r.ReadUInt32();
                    if (typ == 8 && schluessel == "general.architecture") { arch = Text(r); continue; }
                    if (schluessel.EndsWith(".block_count") && (typ == 4 || typ == 5 || typ == 10 || typ == 11))
                    {
                        long w = typ == 4 ? r.ReadUInt32() : typ == 5 ? r.ReadInt32() : typ == 10 ? (long)r.ReadUInt64() : r.ReadInt64();
                        kandidaten[schluessel] = (int)Math.Min(int.MaxValue, Math.Max(0, w));
                        if (arch != null && schluessel == arch + ".block_count") { schichten = kandidaten[schluessel]; break; }
                        continue;
                    }
                    Ueberspringen(r, typ);
                }
                if (schichten == 0 && arch != null) kandidaten.TryGetValue(arch + ".block_count", out schichten);
                if (schichten == 0) foreach (int v in kandidaten.Values) { schichten = v; break; }
                return schichten;
            }
        }

        static string Text(BinaryReader r)
        {
            ulong n = r.ReadUInt64();
            if (n > 1 << 20) throw new InvalidDataException("Text zu lang");
            return Encoding.UTF8.GetString(r.ReadBytes((int)n));
        }

        // GGUF-Typen: 0 u8, 1 i8, 2 u16, 3 i16, 4 u32, 5 i32, 6 f32, 7 bool, 8 string, 9 array, 10 u64, 11 i64, 12 f64
        static void Ueberspringen(BinaryReader r, uint typ)
        {
            switch (typ)
            {
                case 0: case 1: case 7: r.BaseStream.Seek(1, SeekOrigin.Current); break;
                case 2: case 3: r.BaseStream.Seek(2, SeekOrigin.Current); break;
                case 4: case 5: case 6: r.BaseStream.Seek(4, SeekOrigin.Current); break;
                case 10: case 11: case 12: r.BaseStream.Seek(8, SeekOrigin.Current); break;
                case 8: { ulong n = r.ReadUInt64(); r.BaseStream.Seek((long)n, SeekOrigin.Current); break; }
                case 9:
                {
                    uint t = r.ReadUInt32();
                    ulong anzahl = r.ReadUInt64();
                    int groesse = t == 0 || t == 1 || t == 7 ? 1 : t == 2 || t == 3 ? 2 : t == 4 || t == 5 || t == 6 ? 4 : t == 10 || t == 11 || t == 12 ? 8 : 0;
                    if (groesse > 0) r.BaseStream.Seek((long)anzahl * groesse, SeekOrigin.Current);
                    else for (ulong i = 0; i < anzahl; i++) Ueberspringen(r, t);
                    break;
                }
                default: throw new InvalidDataException("Unbekannter GGUF-Typ " + typ);
            }
        }
    }
}

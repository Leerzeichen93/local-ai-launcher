// Sqlite.cs
// Schlanker Zugriff auf SQLite (sqlite3.dll) ohne Zusatzpakete, für das Nachschlagewerk.
//   Windows: sqlite3.dll liegt neben dem Starter (lädt „PDF-Werkzeug installieren“ von sqlite.org).
//   Linux: libsqlite3.so des Systems (Paket libsqlite3-dev).
// Die Volltextsuche nutzt FTS5, das in sqlite3.dll von sqlite.org enthalten ist. Der Index liegt auf der
// Festplatte; auch sehr große Sammlungen (viele GB) brauchen kaum Arbeitsspeicher.

using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;

namespace ModellStarter
{
    class SqlDb : IDisposable
    {
        const string Dll = "sqlite3";
        [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] static extern int sqlite3_open_v2(byte[] datei, out IntPtr db, int flags, IntPtr vfs);
        [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] static extern int sqlite3_close_v2(IntPtr db);
        [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] static extern int sqlite3_prepare_v2(IntPtr db, byte[] sql, int n, out IntPtr stmt, IntPtr rest);
        [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] static extern int sqlite3_step(IntPtr stmt);
        [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] static extern int sqlite3_reset(IntPtr stmt);
        [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] static extern int sqlite3_finalize(IntPtr stmt);
        [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] static extern int sqlite3_clear_bindings(IntPtr stmt);
        [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] static extern int sqlite3_bind_text(IntPtr stmt, int i, byte[] t, int n, IntPtr frei);
        [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] static extern int sqlite3_bind_int64(IntPtr stmt, int i, long v);
        [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] static extern int sqlite3_bind_null(IntPtr stmt, int i);
        [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] static extern IntPtr sqlite3_column_text(IntPtr stmt, int i);
        [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] static extern int sqlite3_column_bytes(IntPtr stmt, int i);
        [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] static extern long sqlite3_column_int64(IntPtr stmt, int i);
        [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] static extern double sqlite3_column_double(IntPtr stmt, int i);
        [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] static extern int sqlite3_column_type(IntPtr stmt, int i);
        [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] static extern IntPtr sqlite3_errmsg(IntPtr db);
        [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] static extern long sqlite3_last_insert_rowid(IntPtr db);
        [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] static extern int sqlite3_busy_timeout(IntPtr db, int ms);
        [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] static extern IntPtr sqlite3_libversion();

        const int SQLITE_ROW = 100, SQLITE_DONE = 101;
        static readonly IntPtr Fluechtig = new IntPtr(-1);   // SQLITE_TRANSIENT

        IntPtr db;
        readonly Dictionary<string, IntPtr> vorbereitet = new Dictionary<string, IntPtr>();

        [DllImport("kernel32", CharSet = CharSet.Unicode, SetLastError = true)] static extern IntPtr LoadLibraryW(string datei);

        // Eine bestimmte sqlite3.dll laden (Windows). Danach findet DllImport sie über den Namen.
        public static bool Laden(string datei)
        {
            if (Path.DirectorySeparatorChar != '\\' || !File.Exists(datei)) return false;
            try { return LoadLibraryW(datei) != IntPtr.Zero; } catch { return false; }
        }

        // Kann die geladene Bibliothek Volltextsuche (FTS5)? null = ja, sonst Grund
        public static string Fts5Pruefen()
        {
            if (Version() == null) return "SQLite-Bibliothek nicht ladbar";
            try
            {
                using (SqlDb db = new SqlDb(":memory:", false))
                    db.Ausfuehren("CREATE VIRTUAL TABLE t USING fts5(x, tokenize='unicode61 remove_diacritics 2')");
                return null;
            }
            catch (Exception ex) { return ex.Message; }
        }

        // Version der gefundenen SQLite-Bibliothek, null = fehlt
        public static string Version()
        {
            try { return Utf8(sqlite3_libversion()); }
            catch (DllNotFoundException) { return null; }
            catch (EntryPointNotFoundException) { return null; }
            catch (BadImageFormatException) { return null; }
        }

        public SqlDb(string datei, bool nurLesen)
        {
            int flags = nurLesen ? 0x1 : (0x2 | 0x4);   // READONLY bzw. READWRITE | CREATE
            flags |= 0x8000;                             // FULLMUTEX (mehrere Threads)
            int rc = sqlite3_open_v2(Bytes(datei), out db, flags, IntPtr.Zero);
            if (rc != 0) { string m = db != IntPtr.Zero ? Utf8(sqlite3_errmsg(db)) : "Code " + rc; Dispose(); throw new Exception("Index nicht zu öffnen: " + m); }
            sqlite3_busy_timeout(db, 15000);
        }

        static byte[] Bytes(string s)
        {
            byte[] b = Encoding.UTF8.GetBytes(s ?? "");
            byte[] r = new byte[b.Length + 1];
            Buffer.BlockCopy(b, 0, r, 0, b.Length);
            return r;
        }

        static string Utf8(IntPtr p)
        {
            if (p == IntPtr.Zero) return null;
            int n = 0;
            while (Marshal.ReadByte(p, n) != 0) n++;
            byte[] b = new byte[n];
            Marshal.Copy(p, b, 0, n);
            return Encoding.UTF8.GetString(b);
        }

        string Fehlertext() { return Utf8(sqlite3_errmsg(db)); }

        IntPtr Anweisung(string sql)
        {
            IntPtr st;
            if (vorbereitet.TryGetValue(sql, out st)) { sqlite3_reset(st); sqlite3_clear_bindings(st); return st; }
            if (sqlite3_prepare_v2(db, Bytes(sql), -1, out st, IntPtr.Zero) != 0) throw new Exception("SQL: " + Fehlertext() + " (" + sql + ")");
            vorbereitet[sql] = st;
            return st;
        }

        void Binden(IntPtr st, object[] werte)
        {
            for (int i = 0; i < werte.Length; i++)
            {
                object w = werte[i];
                if (w == null) sqlite3_bind_null(st, i + 1);
                else if (w is string) { byte[] b = Encoding.UTF8.GetBytes((string)w); sqlite3_bind_text(st, i + 1, b, b.Length, Fluechtig); }
                else if (w is bool) sqlite3_bind_int64(st, i + 1, (bool)w ? 1 : 0);
                else sqlite3_bind_int64(st, i + 1, Convert.ToInt64(w));
            }
        }

        public void Ausfuehren(string sql, params object[] werte)
        {
            IntPtr st = Anweisung(sql);
            Binden(st, werte);
            int rc;
            while ((rc = sqlite3_step(st)) == SQLITE_ROW) { }
            string f = rc != SQLITE_DONE ? Fehlertext() : null;
            sqlite3_reset(st);
            if (f != null) throw new Exception("SQL: " + f);
        }

        public long LetzteId { get { return sqlite3_last_insert_rowid(db); } }

        // Zeilen lesen: Rückruf je Zeile (Spaltenzugriff über SqlZeile); false aus dem Rückruf beendet
        public void Abfrage(string sql, Func<SqlZeile, bool> zeile, params object[] werte)
        {
            IntPtr st = Anweisung(sql);
            Binden(st, werte);
            SqlZeile z = new SqlZeile(st);
            int rc;
            try
            {
                while ((rc = sqlite3_step(st)) == SQLITE_ROW) if (!zeile(z)) return;
                if (rc != SQLITE_DONE) throw new Exception("SQL: " + Fehlertext());
            }
            finally { sqlite3_reset(st); }
        }

        public long Zahl(string sql, params object[] werte)
        {
            long r = 0;
            Abfrage(sql, delegate(SqlZeile z) { r = z.Zahl(0); return false; }, werte);
            return r;
        }

        public class SqlZeile
        {
            readonly IntPtr st;
            public SqlZeile(IntPtr st) { this.st = st; }
            public string Text(int i)
            {
                IntPtr p = sqlite3_column_text(st, i);
                if (p == IntPtr.Zero) return "";
                int n = sqlite3_column_bytes(st, i);
                byte[] b = new byte[n];
                Marshal.Copy(p, b, 0, n);
                return Encoding.UTF8.GetString(b);
            }
            public long Zahl(int i) { return sqlite3_column_int64(st, i); }
            public double Kommazahl(int i) { return sqlite3_column_double(st, i); }
        }

        public void Dispose()
        {
            foreach (IntPtr st in vorbereitet.Values) { try { sqlite3_finalize(st); } catch { } }
            vorbereitet.Clear();
            if (db != IntPtr.Zero) { try { sqlite3_close_v2(db); } catch { } db = IntPtr.Zero; }
        }
    }
}

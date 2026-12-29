// ServerSteuerung.cs
// Startet und stoppt llama-server, liest die Ausgabe mit und erkennt den Status.
// Für Strata (zweite Engine) erkennt sie „bereit“ über eine Abfrage der Adresse (pruefUrl) statt über die
// Ausgabe, und sie kommt damit zurecht, dass sich das Startprogramm nach dem Start vom Server löst.
// Es läuft immer nur eine Instanz. Ein Job-Objekt sorgt dafür, dass der Server
// auch dann beendet wird, wenn der Starter abstürzt oder hart geschlossen wird.
// Beim Update des Starters lässt sie den Server los (Loslassen) und die neue Version übernimmt ihn
// (Uebernehmen); die KI läuft dabei einfach weiter.

using System;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Runtime.InteropServices;
using System.Text;

namespace ModellStarter
{
    enum ServerStatus { Aus, Laedt, Bereit, WirdBeendet, Fehler }

    class ServerSteuerung : IDisposable
    {
        readonly object sperre = new object();
        Process prozess;
        StreamWriter logDatei;
        bool stoppAngefordert;
        JobObjekt job;
        string pruefUrl, pruefSchluessel;
        bool abgekoppelt;            // Startprogramm beendet, Server läuft eigenständig weiter (Strata)
        bool uebernommen;            // von der vorigen Starter-Version übernommen (Ausgabe nicht mehr lesbar)
        bool fitAbgebrochen, gpuVoll; // für einen Tipp, wenn das Laden am Grafikspeicher scheitert
        Action stoppBefehl;          // zusätzlicher Befehl zum Beenden (z. B. strata launch --stop)
        public string Engine { get; private set; }   // "llama" oder "strata"

        public ServerStatus Status { get; private set; }
        public string ModellName { get; private set; }
        public int Port { get; private set; }
        public DateTime Startzeit { get; private set; }
        public DateTime BereitZeit { get; private set; }
        public bool Uebernommen { get { return uebernommen; } }   // lief schon vor diesem Starter
        public string LogDateiPfad { get; private set; }
        public int ProzessId { get; private set; }

        // Wird aus Hintergrund-Threads aufgerufen; die Oberfläche muss selbst in ihren Thread wechseln.
        public event Action<string> ZeileEmpfangen;
        public event Action StatusGeaendert;

        public bool Laeuft
        {
            get { return Status == ServerStatus.Laedt || Status == ServerStatus.Bereit || Status == ServerStatus.WirdBeendet; }
        }

        public ServerSteuerung()
        {
            Status = ServerStatus.Aus;
            try { if (!Plattform.IstLinux) job = new JobObjekt(); }
            catch { job = null; }
        }

        public void Starten(string exe, string argumente, string arbeitsordner, string modellName, int port, string logOrdner)
        {
            Starten(exe, argumente, arbeitsordner, modellName, port, logOrdner, "llama", null, null, null);
        }

        // pruefUrl: wird abgefragt, bis sie antwortet (dann „bereit“); stopp: zusätzlicher Befehl beim Beenden
        public void Starten(string exe, string argumente, string arbeitsordner, string modellName, int port, string logOrdner,
            string engine, string pruefUrl, string schluessel, Action stopp)
        {
            lock (sperre)
            {
                Engine = engine;
                this.pruefUrl = pruefUrl;
                pruefSchluessel = schluessel;
                stoppBefehl = stopp;
                abgekoppelt = false;
                uebernommen = false;
                fitAbgebrochen = gpuVoll = false;
                if (Laeuft) throw new InvalidOperationException("Es läuft bereits ein Server.");

                ModellName = modellName;
                Port = port;
                stoppAngefordert = false;
                Startzeit = DateTime.Now;

                // Logdatei für diesen Lauf
                try
                {
                    Directory.CreateDirectory(logOrdner);
                    LogDateiPfad = Path.Combine(logOrdner, "server_" + Startzeit.ToString("yyyy-MM-dd_HH-mm-ss") + ".log");
                    logDatei = new StreamWriter(LogDateiPfad, false, new UTF8Encoding(false));
                    logDatei.AutoFlush = true;
                }
                catch { logDatei = null; LogDateiPfad = null; }

                ProcessStartInfo psi = new ProcessStartInfo(exe, argumente);
                // Linux: SIGPIPE ignorieren (bleibt über exec erhalten). Sonst beendet sich der Server beim nächsten
                // Logeintrag, sobald der Starter für ein Update geschlossen wird und die Ausgabe-Pipe wegfällt.
                if (Plattform.IstLinux)
                    psi = new ProcessStartInfo("/bin/sh", "-c 'trap \"\" PIPE; exec \"$0\" \"$@\"' " + Plattform.Zitat(exe) + " " + argumente);
                psi.WorkingDirectory = arbeitsordner;
                psi.UseShellExecute = false;
                psi.CreateNoWindow = true;
                psi.RedirectStandardOutput = true;
                psi.RedirectStandardError = true;
                psi.StandardOutputEncoding = Encoding.UTF8;
                psi.StandardErrorEncoding = Encoding.UTF8;
                if (Plattform.IstLinux)
                {
                    // Die fertigen Linux-Pakete von llama.cpp legen ihre Bibliotheken (libllama.so, libggml-*.so) neben das Programm
                    string libs = Path.GetDirectoryName(Path.GetFullPath(exe));
                    string alt = Environment.GetEnvironmentVariable("LD_LIBRARY_PATH");
                    psi.EnvironmentVariables["LD_LIBRARY_PATH"] = string.IsNullOrEmpty(alt) ? libs : libs + ":" + alt;
                }

                // llama-server: Schlüssel über die Umgebung statt über die Kommandozeile, sonst stünde er im Log
                if (engine == "llama" && !string.IsNullOrEmpty(schluessel)) psi.EnvironmentVariables["LLAMA_API_KEY"] = schluessel;

                Process p = new Process();
                p.StartInfo = psi;
                p.EnableRaisingEvents = true;
                p.OutputDataReceived += AusgabeEmpfangen;
                p.ErrorDataReceived += AusgabeEmpfangen;
                p.Exited += ProzessBeendet;

                Melden("[Starter] Start: \"" + exe + "\" " + argumente);
                p.Start();
                prozess = p;
                ProzessId = p.Id;
                if (job != null)
                {
                    try { job.Zuordnen(p); }
                    catch { Melden("[Starter] Hinweis: Server konnte nicht an den Starter gebunden werden. Beim Absturz des Starters bitte im Task-Manager prüfen."); }
                }
                p.BeginOutputReadLine();
                p.BeginErrorReadLine();
                StatusSetzen(ServerStatus.Laedt);
                if (pruefUrl != null)
                {
                    System.Threading.Thread t = new System.Threading.Thread(Pruefen);
                    t.IsBackground = true;
                    t.Start();
                }
            }
        }

        // Fragt die Adresse ab, bis der Server antwortet (beliebige HTTP-Antwort unter 500 zählt)
        void Pruefen()
        {
            DateTime start = DateTime.Now;
            while (true)
            {
                System.Threading.Thread.Sleep(1000);
                if (Status != ServerStatus.Laedt) return;
                if (Antwortet(pruefUrl, pruefSchluessel))
                {
                    BereitZeit = DateTime.Now;
                    Melden("[Starter] Server antwortet auf " + pruefUrl);
                    StatusSetzen(ServerStatus.Bereit);
                    return;
                }
                // Abgekoppelt und nach 30 Minuten noch nichts: aufgeben
                if (abgekoppelt && (DateTime.Now - start).TotalMinutes > 30)
                {
                    Melden("[Starter] FEHLER: Der Server antwortet nicht.");
                    abgekoppelt = false;
                    StatusSetzen(ServerStatus.Fehler);
                    return;
                }
            }
        }

        public static bool Antwortet(string url, string schluessel)
        {
            try
            {
                HttpWebRequest r = (HttpWebRequest)WebRequest.Create(url);
                r.Timeout = 2000;
                r.Proxy = null;
                if (!string.IsNullOrEmpty(schluessel)) r.Headers["Authorization"] = "Bearer " + schluessel;
                using (WebResponse w = r.GetResponse()) return true;
            }
            catch (WebException ex)
            {
                HttpWebResponse h = ex.Response as HttpWebResponse;
                return h != null && (int)h.StatusCode < 500;
            }
            catch { return false; }
        }

        public void Stoppen()
        {
            Process p;
            Action extra;
            bool los;
            lock (sperre)
            {
                p = prozess;
                los = abgekoppelt;
                extra = stoppBefehl;
                if ((p == null && !los) || !Laeuft) return;
                stoppAngefordert = true;
                StatusSetzen(ServerStatus.WirdBeendet);
            }
            Melden("[Starter] Server wird beendet …");
            if (extra != null)
            {
                try { extra(); }
                catch (Exception ex) { Melden("[Starter] Fehler beim Beenden: " + ex.Message); }
            }
            if (p != null)
            {
                try { if (!p.HasExited) p.Kill(); }
                catch (Exception ex) { Melden("[Starter] Fehler beim Beenden: " + ex.Message); }
                // übernommener Server ist kein eigenes Kind: auf das Ende nicht nur über das Ereignis verlassen
                bool uebern;
                lock (sperre) uebern = uebernommen;
                if (uebern)
                {
                    try { p.WaitForExit(5000); } catch { }
                    bool fertig = false;
                    lock (sperre)
                    {
                        bool weg = true;
                        try { weg = p.HasExited; } catch { }
                        if (weg && prozess == p) { prozess = null; ProzessId = 0; fertig = true; }
                    }
                    if (fertig) { Melden("[Starter] Server beendet."); StatusSetzen(ServerStatus.Aus); }
                }
            }
            if (los)
            {
                lock (sperre) abgekoppelt = false;
                Melden("[Starter] Server beendet.");
                StatusSetzen(ServerStatus.Aus);
            }
        }

        // ---------------------------------------------------------------- Update ohne Anhalten

        // Lässt den Server los, ohne ihn zu beenden: das Job-Objekt beendet ihn beim Schließen nicht mehr,
        // Stoppen und Dispose tun danach nichts. Liefert die PID (0 bei Strata oder wenn nichts läuft).
        public int Loslassen()
        {
            lock (sperre)
            {
                int pid = 0;
                if (job != null) { try { job.BeendenBeimSchliessen(false); } catch { } }
                if (prozess != null)
                {
                    try { pid = prozess.Id; prozess.Exited -= ProzessBeendet; prozess.EnableRaisingEvents = false; } catch { }
                    prozess = null;
                }
                ProzessId = 0;
                abgekoppelt = false;
                stoppBefehl = null;
                if (logDatei != null)
                {
                    try { logDatei.WriteLine("[Starter] Der Starter wird aktualisiert, der Server läuft weiter."); logDatei.Dispose(); } catch { }
                    logDatei = null;
                }
                Status = ServerStatus.Aus;   // ohne Meldung: das Fenster schließt sich gleich
                return pid;
            }
        }

        // Übernimmt einen Server, den die vorige Version gestartet hat. pid 0 = ohne eigenen Prozess (Strata).
        // pruefUrl: Adresse, die antwortet, sobald der Server bereit ist.
        public void Uebernehmen(string engine, int pid, int port, string modellName, DateTime startzeit,
            string pruefUrl, string schluessel, Action stopp)
        {
            Process p = null;
            if (pid > 0)
            {
                p = Process.GetProcessById(pid);   // wirft, wenn es ihn nicht mehr gibt
                if (p.HasExited) throw new InvalidOperationException("Der Server läuft nicht mehr.");
            }
            lock (sperre)
            {
                if (Laeuft) throw new InvalidOperationException("Es läuft bereits ein Server.");
                Engine = engine;
                this.pruefUrl = pruefUrl;
                pruefSchluessel = schluessel;
                stoppBefehl = stopp;
                ModellName = modellName;
                Port = port;
                Startzeit = startzeit;
                stoppAngefordert = false;
                uebernommen = true;
                LogDateiPfad = null;
                logDatei = null;
                if (p != null)
                {
                    prozess = p;
                    ProzessId = p.Id;
                    abgekoppelt = false;
                    p.EnableRaisingEvents = true;
                    p.Exited += ProzessBeendet;
                    // wieder an den Starter binden, damit er bei einem Absturz nicht allein weiterläuft
                    if (job != null) { try { job.Zuordnen(p); } catch { } }
                }
                else abgekoppelt = true;
            }
            Melden("[Starter] Server von der vorigen Version übernommen (" + modellName + ", Port " + port
                + (pid > 0 ? ", PID " + pid : "") + "). Er lief während des Updates weiter. Seine Ausgabe erscheint erst nach dem nächsten Serverstart wieder hier.");
            if (Antwortet(pruefUrl, schluessel))
            {
                BereitZeit = DateTime.Now;
                StatusSetzen(ServerStatus.Bereit);
                return;
            }
            StatusSetzen(ServerStatus.Laedt);
            System.Threading.Thread t = new System.Threading.Thread(Pruefen);
            t.IsBackground = true;
            t.Start();
        }

        void AusgabeEmpfangen(object sender, DataReceivedEventArgs e)
        {
            if (e.Data == null) return;
            string zeile = e.Data;
            Melden(zeile);
            if (zeile.IndexOf("failed to fit params", StringComparison.OrdinalIgnoreCase) >= 0) fitAbgebrochen = true;
            if (zeile.IndexOf("out of memory", StringComparison.OrdinalIgnoreCase) >= 0
                || zeile.IndexOf("failed to allocate", StringComparison.OrdinalIgnoreCase) >= 0) gpuVoll = true;

            if (pruefUrl == null && Status == ServerStatus.Laedt && zeile.IndexOf("listening on", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                BereitZeit = DateTime.Now;
                StatusSetzen(ServerStatus.Bereit);
            }
        }

        void ProzessBeendet(object sender, EventArgs e)
        {
            Process p = (Process)sender;
            lock (sperre) { if (uebernommen && prozess != p) return; }   // schon in Stoppen erledigt
            int code = 0;
            try
            {
                // Kurz auf die restliche Ausgabe warten (ohne Zeitlimit könnte das hängen,
                // falls ein Unterprozess die Ausgabe noch offen hält)
                p.WaitForExit(2000);
                code = p.ExitCode;
            }
            catch { }

            bool absichtlich;
            lock (sperre) { absichtlich = stoppAngefordert; }

            // Strata: Startprogramm hat sich sauber beendet, der Server läuft eigenständig weiter
            if (!absichtlich && !uebernommen && code == 0 && pruefUrl != null && (Status == ServerStatus.Laedt || Status == ServerStatus.Bereit))
            {
                bool da = Status == ServerStatus.Bereit;
                for (int i = 0; i < 5 && !da; i++) { if (Antwortet(pruefUrl, pruefSchluessel)) da = true; else System.Threading.Thread.Sleep(1000); }
                Melden("[Starter] Das Startprogramm hat sich beendet, der Server läuft eigenständig weiter" + (da ? "." : " (lädt noch)."));
                lock (sperre)
                {
                    abgekoppelt = true;
                    if (logDatei != null) { try { logDatei.Dispose(); } catch { } logDatei = null; }
                    if (prozess == p) { prozess = null; ProzessId = 0; }
                    try { p.Dispose(); } catch { }
                }
                if (da && Status == ServerStatus.Laedt) { BereitZeit = DateTime.Now; StatusSetzen(ServerStatus.Bereit); }
                return;
            }

            if (absichtlich)
                Melden("[Starter] Server beendet.");
            else
            {
                Melden("[Starter] FEHLER: Der Server hat sich selbst beendet (Code " + code + "). Die Ursache steht meist in den roten Zeilen darüber.");
                if (gpuVoll && fitAbgebrochen)
                    Melden("[Starter] Tipp: Der Grafikspeicher hat nicht gereicht. Mit „MoE-Experten auf CPU“ verteilt llama.cpp das Modell nicht mehr selbst "
                        + "(„failed to fit params … already set by user“), alles Übrige und der ganze Kontext-Speicher (KV-Cache) wollen dann auf die Grafikkarte. "
                        + "Abhilfe im Reiter „Server“: „MoE-Experten auf CPU“ ausschalten und GPU-Schichten auf Automatisch lassen. Dann legt llama.cpp selbst so viele Experten "
                        + "in den Arbeitsspeicher, dass der eingestellte Kontext auf die Grafikkarte passt. Sonst den Kontext verkleinern.");
                else if (gpuVoll)
                    Melden("[Starter] Tipp: Der Grafikspeicher hat nicht gereicht. Im Reiter „Server“ den Kontext verkleinern, KV-Cache auf q8_0 stellen oder „MoE-Experten auf CPU“ einschalten.");
            }

            lock (sperre)
            {
                if (logDatei != null) { try { logDatei.Dispose(); } catch { } logDatei = null; }
                if (prozess == p) { prozess = null; ProzessId = 0; }
                try { p.Dispose(); } catch { }
            }

            StatusSetzen(absichtlich ? ServerStatus.Aus : ServerStatus.Fehler);
        }

        void Melden(string zeile)
        {
            lock (sperre)
            {
                if (logDatei != null) { try { logDatei.WriteLine(zeile); } catch { } }
            }
            Action<string> h = ZeileEmpfangen;
            if (h != null) h(zeile);
        }

        void StatusSetzen(ServerStatus s)
        {
            Status = s;
            Action h = StatusGeaendert;
            if (h != null) h();
        }

        // Prüft, ob schon ein Programm auf dem Port lauscht (Verbindungsversuch an 127.0.0.1).
        public static bool PortBelegt(int port)
        {
            try
            {
                using (System.Net.Sockets.TcpClient c = new System.Net.Sockets.TcpClient())
                {
                    IAsyncResult r = c.BeginConnect(IPAddress.Loopback, port, null, null);
                    if (!r.AsyncWaitHandle.WaitOne(500)) return false;   // keine Antwort: niemand lauscht
                    c.EndConnect(r);
                    return true;                                          // Verbindung angenommen: belegt
                }
            }
            catch { return false; }                                       // abgelehnt: frei
        }

        // Andere llama-server-Prozesse, die nicht von diesem Starter stammen.
        public Process[] FremdeServer()
        {
            Process[] alle = Process.GetProcessesByName("llama-server");
            int eigene = -1;
            lock (sperre) { if (prozess != null) { try { eigene = prozess.Id; } catch { } } }
            return Array.FindAll(alle, delegate(Process x) { return x.Id != eigene; });
        }

        public void Dispose()
        {
            Stoppen();
            if (job != null) job.Dispose();
        }
    }

    // Windows-Job-Objekt: alle zugeordneten Prozesse enden, wenn der Starter endet.
    // Braucht keine Adminrechte.
    class JobObjekt : IDisposable
    {
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
        static extern IntPtr CreateJobObject(IntPtr attribute, string name);

        [DllImport("kernel32.dll")]
        static extern bool SetInformationJobObject(IntPtr job, int infoKlasse, IntPtr info, uint laenge);

        [DllImport("kernel32.dll", SetLastError = true)]
        static extern bool AssignProcessToJobObject(IntPtr job, IntPtr prozess);

        [DllImport("kernel32.dll")]
        static extern bool CloseHandle(IntPtr handle);

        [StructLayout(LayoutKind.Sequential)]
        struct BasisGrenzen
        {
            public long PerProcessUserTimeLimit;
            public long PerJobUserTimeLimit;
            public uint LimitFlags;
            public UIntPtr MinimumWorkingSetSize;
            public UIntPtr MaximumWorkingSetSize;
            public uint ActiveProcessLimit;
            public UIntPtr Affinity;
            public uint PriorityClass;
            public uint SchedulingClass;
        }

        [StructLayout(LayoutKind.Sequential)]
        struct IoZaehler
        {
            public ulong A, B, C, D, E, F;
        }

        [StructLayout(LayoutKind.Sequential)]
        struct ErweiterteGrenzen
        {
            public BasisGrenzen Basis;
            public IoZaehler Io;
            public UIntPtr ProcessMemoryLimit;
            public UIntPtr JobMemoryLimit;
            public UIntPtr PeakProcessMemoryUsed;
            public UIntPtr PeakJobMemoryUsed;
        }

        const int JobObjectExtendedLimitInformation = 9;
        const uint JOB_OBJECT_LIMIT_KILL_ON_JOB_CLOSE = 0x2000;

        IntPtr handle;

        public JobObjekt()
        {
            handle = CreateJobObject(IntPtr.Zero, null);
            if (handle == IntPtr.Zero) throw new InvalidOperationException("Job-Objekt nicht erstellt.");

            ErweiterteGrenzen info = new ErweiterteGrenzen();
            info.Basis.LimitFlags = JOB_OBJECT_LIMIT_KILL_ON_JOB_CLOSE;
            int laenge = Marshal.SizeOf(typeof(ErweiterteGrenzen));
            IntPtr zeiger = Marshal.AllocHGlobal(laenge);
            try
            {
                Marshal.StructureToPtr(info, zeiger, false);
                if (!SetInformationJobObject(handle, JobObjectExtendedLimitInformation, zeiger, (uint)laenge))
                    throw new InvalidOperationException("Job-Objekt nicht eingerichtet.");
            }
            finally { Marshal.FreeHGlobal(zeiger); }
        }

        // an: Prozesse enden mit dem Starter (Normalfall); aus: sie laufen weiter (Update des Starters)
        public void BeendenBeimSchliessen(bool an)
        {
            ErweiterteGrenzen info = new ErweiterteGrenzen();
            info.Basis.LimitFlags = an ? JOB_OBJECT_LIMIT_KILL_ON_JOB_CLOSE : 0;
            int laenge = Marshal.SizeOf(typeof(ErweiterteGrenzen));
            IntPtr zeiger = Marshal.AllocHGlobal(laenge);
            try
            {
                Marshal.StructureToPtr(info, zeiger, false);
                if (!SetInformationJobObject(handle, JobObjectExtendedLimitInformation, zeiger, (uint)laenge))
                    throw new InvalidOperationException("Job-Objekt nicht geändert.");
            }
            finally { Marshal.FreeHGlobal(zeiger); }
        }

        public void Zuordnen(Process p)
        {
            if (!AssignProcessToJobObject(handle, p.Handle))
                throw new InvalidOperationException("Zuordnung fehlgeschlagen: " + Marshal.GetLastWin32Error());
        }

        public void Dispose()
        {
            if (handle != IntPtr.Zero) { CloseHandle(handle); handle = IntPtr.Zero; }
        }
    }
}

// Speicher.cs
// Misst alle 2 Sekunden im Hintergrund: RAM des Servers, RAM des Systems und VRAM.
// VRAM: NVIDIA über nvidia-smi, AMD/Intel unter Windows über die Leistungsindikatoren
// „GPU Adapter Memory“, unter Linux über /sys/class/drm (amdgpu).
// Merkt sich außerdem die Höchstwerte, z. B. während eines Benchmarks.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;

namespace ModellStarter
{
    class SpeicherMonitor : IDisposable
    {
        [StructLayout(LayoutKind.Sequential)]
        struct MEMORYSTATUSEX
        {
            public uint dwLength, dwMemoryLoad;
            public ulong ullTotalPhys, ullAvailPhys, ullTotalPageFile, ullAvailPageFile, ullTotalVirtual, ullAvailVirtual, ullAvailExtendedVirtual;
        }

        [DllImport("kernel32.dll")]
        static extern bool GlobalMemoryStatusEx(ref MEMORYSTATUSEX m);

        const double GB = 1073741824.0;
        readonly object sperre = new object();
        readonly Timer zeitgeber;
        readonly string nvidiaSmi;
        int prozessId;
        bool laeuft;
        string hersteller = "auto";          // auto, nvidia, amd, intel, keine
        PerformanceCounter[] zaehler;        // Windows: Dedicated Usage je Grafikkarte
        bool zaehlerVersucht;
        string quelle;

        // Aktuelle Werte in GB (-1 = unbekannt)
        public double ServerRam = -1, SystemRam = -1, SystemRamGesamt = -1, Vram = -1, VramGesamt = -1;
        // Höchstwerte seit dem letzten Zurücksetzen
        public double ServerRamMax = -1, SystemRamMax = -1, VramMax = -1;

        public SpeicherMonitor()
        {
            nvidiaSmi = NvidiaSmiSuchen();
            zeitgeber = new Timer(delegate { Messen(); }, null, 500, 2000);
        }

        public bool VramVerfuegbar { get { return quelle != null; } }
        public string VramQuelle { get { return quelle; } }

        public void HerstellerSetzen(string h)
        {
            lock (sperre) hersteller = string.IsNullOrEmpty(h) ? "auto" : h;
        }

        // Kann der VRAM für diese Auswahl gemessen werden? (für die Systemprüfung)
        public bool VramMoeglich(string h, out string q)
        {
            q = null;
            if (h == "keine") return false;
            if (nvidiaSmi != null && (h == "nvidia" || h == "auto" || string.IsNullOrEmpty(h))) { q = "nvidia-smi"; return true; }
            if (Plattform.IstLinux)
            {
                double b, g;
                if (SysfsLesen(out b, out g)) { q = "Linux (/sys/class/drm)"; return true; }
                return false;
            }
            try
            {
                if (PerformanceCounterCategory.Exists("GPU Adapter Memory")
                    && new PerformanceCounterCategory("GPU Adapter Memory").GetInstanceNames().Length > 0)
                { q = "Windows-Leistungsindikator „GPU Adapter Memory“"; return true; }
            }
            catch { }
            return false;
        }

        public void ProzessSetzen(int id) { lock (sperre) prozessId = id; }

        public void HoechstwerteZuruecksetzen()
        {
            lock (sperre) { ServerRamMax = ServerRam; SystemRamMax = SystemRam; VramMax = Vram; }
        }

        void Messen()
        {
            if (laeuft) return;   // vorige Messung läuft noch
            laeuft = true;
            try
            {
                double sys = -1, sysGesamt = -1;
                MEMORYSTATUSEX m = new MEMORYSTATUSEX();
                m.dwLength = (uint)Marshal.SizeOf(typeof(MEMORYSTATUSEX));
                double lg, lf;
                if (Plattform.IstLinux)
                {
                    if (Plattform.LinuxRam(out lg, out lf)) { sysGesamt = lg / GB; sys = (lg - lf) / GB; }
                }
                else try
                {
                    if (GlobalMemoryStatusEx(ref m))
                    {
                        sysGesamt = m.ullTotalPhys / GB;
                        sys = (m.ullTotalPhys - m.ullAvailPhys) / GB;
                    }
                }
                catch { }

                double server = -1;
                int id;
                lock (sperre) id = prozessId;
                if (id > 0)
                {
                    try { using (Process p = Process.GetProcessById(id)) server = p.WorkingSet64 / GB; }
                    catch { }
                }

                double vram = -1, vramGesamt = -1;
                string h;
                lock (sperre) h = hersteller;
                string q = null;
                if (h == "keine") { }
                else if (nvidiaSmi != null && (h == "nvidia" || h == "auto"))
                {
                    VramLesen(out vram, out vramGesamt);
                    if (vram >= 0) q = "nvidia-smi";
                }
                else if (Plattform.IstLinux)
                {
                    if (SysfsLesen(out vram, out vramGesamt)) q = "Linux (/sys/class/drm)";
                }
                else if (ZaehlerLesen(out vram))
                {
                    vramGesamt = GrafikInfo.VramGesamt(h == "auto" ? null : h);
                    q = "Windows-Leistungsindikator";
                }
                quelle = q;

                lock (sperre)
                {
                    ServerRam = server; SystemRam = sys; SystemRamGesamt = sysGesamt; Vram = vram; VramGesamt = vramGesamt;
                    if (server > ServerRamMax) ServerRamMax = server;
                    if (sys > SystemRamMax) SystemRamMax = sys;
                    if (vram > VramMax) VramMax = vram;
                }
            }
            finally { laeuft = false; }
        }

        void VramLesen(out double belegt, out double gesamt)
        {
            belegt = -1; gesamt = -1;
            try
            {
                ProcessStartInfo psi = new ProcessStartInfo(nvidiaSmi, "--query-gpu=memory.used,memory.total --format=csv,noheader,nounits");
                psi.UseShellExecute = false;
                psi.CreateNoWindow = true;
                psi.RedirectStandardOutput = true;
                using (Process p = Process.Start(psi))
                {
                    string aus = p.StandardOutput.ReadToEnd();
                    p.WaitForExit(3000);
                    // erste Zeile: "4812, 6144" (MiB)
                    string[] teile = aus.Trim().Split('\n')[0].Split(',');
                    double b, g;
                    if (teile.Length >= 2
                        && double.TryParse(teile[0].Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out b)
                        && double.TryParse(teile[1].Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out g))
                    {
                        belegt = b / 1024.0;
                        gesamt = g / 1024.0;
                    }
                }
            }
            catch { }
        }

        // Windows ab 10: belegter Grafikspeicher je Karte; die größte Belegung zählt
        bool ZaehlerLesen(out double belegt)
        {
            belegt = -1;
            try
            {
                if (!zaehlerVersucht)
                {
                    zaehlerVersucht = true;
                    if (PerformanceCounterCategory.Exists("GPU Adapter Memory"))
                    {
                        string[] namen = new PerformanceCounterCategory("GPU Adapter Memory").GetInstanceNames();
                        List<PerformanceCounter> l = new List<PerformanceCounter>();
                        foreach (string n in namen) l.Add(new PerformanceCounter("GPU Adapter Memory", "Dedicated Usage", n, true));
                        zaehler = l.ToArray();
                    }
                }
                if (zaehler == null || zaehler.Length == 0) return false;
                double max = -1;
                foreach (PerformanceCounter c in zaehler)
                {
                    try { double v = c.NextValue(); if (v > max) max = v; } catch { }
                }
                if (max < 0) return false;
                belegt = max / GB;
                return true;
            }
            catch { return false; }
        }

        // Linux mit amdgpu: belegter und gesamter VRAM der größten Karte
        static bool SysfsLesen(out double belegt, out double gesamt)
        {
            belegt = -1; gesamt = -1;
            try
            {
                if (!Directory.Exists("/sys/class/drm")) return false;
                foreach (string karte in Directory.GetDirectories("/sys/class/drm", "card*"))
                {
                    string u = Path.Combine(karte, "device", "mem_info_vram_used");
                    string t = Path.Combine(karte, "device", "mem_info_vram_total");
                    if (!File.Exists(u) || !File.Exists(t)) continue;
                    double bu = double.Parse(File.ReadAllText(u).Trim(), CultureInfo.InvariantCulture) / GB;
                    double bt = double.Parse(File.ReadAllText(t).Trim(), CultureInfo.InvariantCulture) / GB;
                    if (bt > gesamt) { gesamt = bt; belegt = bu; }
                }
            }
            catch { }
            return gesamt > 0;
        }

        static string NvidiaSmiSuchen()
        {
            string[] orte =
            {
                Path.Combine(Environment.SystemDirectory, "nvidia-smi.exe"),
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "NVIDIA Corporation", "NVSMI", "nvidia-smi.exe"),
                "/usr/bin/nvidia-smi",
            };
            foreach (string o in orte) if (File.Exists(o)) return o;
            string pfad = Environment.GetEnvironmentVariable("PATH") ?? "";
            foreach (string ordner in pfad.Split(Path.PathSeparator))
            {
                try
                {
                    string p = Path.Combine(ordner.Trim(), "nvidia-smi.exe");
                    if (File.Exists(p)) return p;
                    p = Path.Combine(ordner.Trim(), "nvidia-smi");
                    if (File.Exists(p)) return p;
                }
                catch { }
            }
            return null;
        }

        public static string GbText(double gb)
        {
            return gb < 0 ? "–" : gb.ToString("0.0", CultureInfo.CurrentCulture) + " GB";
        }

        public void Dispose() { zeitgeber.Dispose(); }
    }
}

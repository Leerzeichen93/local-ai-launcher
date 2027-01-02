// Aktualisierung.cs
// Updates für llama.cpp und Claude Code.
// LlamaUpdate: liest die installierte Version (llama-server --version), holt die neueste
//   Version von GitHub, lädt die passende Variante (CUDA, Vulkan, CPU, HIP, SYCL) und kopiert
//   sie in den gewählten Ordner. Die alten Programmdateien bleiben auf Wunsch als Sicherung
//   im Nachbarordner "<Ordner>-alt". Modelle und andere eigene Dateien im Ordner bleiben unberührt.
// ClaudeUpdate: liest die installierte Version (claude --version), fragt die neueste bei npm ab
//   und aktualisiert mit "claude update" bzw. dem offiziellen Installer. Liegt der gewählte Ordner
//   woanders, wird claude.exe nach der Aktualisierung dorthin kopiert.
// UpdateFenster: das Fenster "Aktualisieren" mit Ordnerwahl (Standard: Ordner der alten Version).

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Windows.Forms;
using System.Web.Script.Serialization;

namespace ModellStarter
{
    // ==================================================================== Hilfen

    static class Netz
    {
        public static void TlsEinschalten()
        {
            try { ServicePointManager.SecurityProtocol |= (SecurityProtocolType)3072; } catch { }   // TLS 1.2
        }

        public static string TextLaden(string url)
        {
            TlsEinschalten();
            HttpWebRequest r = (HttpWebRequest)WebRequest.Create(url);
            r.UserAgent = "Modell-Starter";
            r.Accept = "application/vnd.github+json, application/json";
            r.Timeout = 30000;
            using (WebResponse w = r.GetResponse())
            using (StreamReader s = new StreamReader(w.GetResponseStream(), Encoding.UTF8)) return s.ReadToEnd();
        }

        public static void Herunterladen(string url, string datei, string name, Action<string> status)
        {
            TlsEinschalten();
            HttpWebRequest r = (HttpWebRequest)WebRequest.Create(url);
            r.UserAgent = "Modell-Starter";
            r.Timeout = 60000;
            r.ReadWriteTimeout = 120000;
            using (WebResponse w = r.GetResponse())
            using (Stream ein = w.GetResponseStream())
            using (FileStream aus = File.Create(datei))
            {
                long gesamt = w.ContentLength, fertig = 0, letzte = 0;
                byte[] puffer = new byte[81920];
                int n;
                while ((n = ein.Read(puffer, 0, puffer.Length)) > 0)
                {
                    aus.Write(puffer, 0, n);
                    fertig += n;
                    if (fertig - letzte > 2 * 1048576)
                    {
                        letzte = fertig;
                        if (status != null) status("Lädt " + name + " … " + (fertig / 1048576) + " MB" + (gesamt > 0 ? " von " + (gesamt / 1048576) + " MB" : ""));
                    }
                }
            }
        }

        // Startet ein Programm ohne Fenster, sammelt die Ausgabe; -1 = Zeit abgelaufen, -2 = nicht startbar
        public static int Ausgabe(string programm, string argumente, int wartenMs, out string ausgabe)
        {
            ausgabe = "";
            try
            {
                ProcessStartInfo psi = new ProcessStartInfo(programm, argumente);
                psi.UseShellExecute = false;
                psi.CreateNoWindow = true;
                psi.RedirectStandardOutput = true;
                psi.RedirectStandardError = true;
                psi.StandardOutputEncoding = Encoding.UTF8;
                psi.StandardErrorEncoding = Encoding.UTF8;
                StringBuilder sb = new StringBuilder();
                object sperre = new object();
                using (Process p = new Process())
                {
                    p.StartInfo = psi;
                    p.OutputDataReceived += delegate(object s, DataReceivedEventArgs e) { if (e.Data != null) lock (sperre) sb.AppendLine(e.Data); };
                    p.ErrorDataReceived += delegate(object s, DataReceivedEventArgs e) { if (e.Data != null) lock (sperre) sb.AppendLine(e.Data); };
                    p.Start();
                    p.BeginOutputReadLine();
                    p.BeginErrorReadLine();
                    if (!p.WaitForExit(wartenMs))
                    {
                        try { p.Kill(); } catch { }
                        lock (sperre) ausgabe = sb.ToString();
                        return -1;
                    }
                    p.WaitForExit();
                    lock (sperre) ausgabe = sb.ToString();
                    return p.ExitCode;
                }
            }
            catch (Exception ex) { ausgabe = ex.Message; return -2; }
        }

        // Startet ein Programm sichtbar (eigenes Konsolenfenster) und wartet
        public static int Sichtbar(string programm, string argumente, int wartenMs)
        {
            try
            {
                ProcessStartInfo psi = new ProcessStartInfo(programm, argumente);
                psi.UseShellExecute = true;
                using (Process p = Process.Start(psi))
                {
                    if (!p.WaitForExit(wartenMs)) { try { p.Kill(); } catch { } return -1; }
                    return p.ExitCode;
                }
            }
            catch { return -2; }
        }

        // ZIP entpacken mit tar (ab Windows 10 eingebaut), sonst mit PowerShell
        public static bool Entpacken(string zip, string ziel)
        {
            string aus;
            if (Plattform.IstLinux)
            {
                if (zip.EndsWith(".zip", StringComparison.OrdinalIgnoreCase))
                {
                    try { ZipEntpacken(zip, ziel); return true; }
                    catch { return Ausgabe("unzip", "-o -q " + Plattform.Zitat(zip) + " -d " + Plattform.Zitat(ziel), 300000, out aus) == 0; }
                }
                return Ausgabe("tar", "-xf " + Plattform.Zitat(zip) + " -C " + Plattform.Zitat(ziel), 300000, out aus) == 0;
            }
            if (Ausgabe("tar", "-xf \"" + zip + "\" -C \"" + ziel + "\"", 300000, out aus) == 0) return true;
            return Ausgabe("powershell", "-NoProfile -ExecutionPolicy Bypass -Command \"Expand-Archive -LiteralPath '" + zip.Replace("'", "''")
                + "' -DestinationPath '" + ziel.Replace("'", "''") + "' -Force\"", 300000, out aus) == 0;
        }

        // ZIP ohne externes Programm entpacken (nur System.IO.Compression.dll)
        static void ZipEntpacken(string zip, string ziel)
        {
            string basis = Path.GetFullPath(ziel).TrimEnd('/') + "/";
            using (FileStream fs = File.OpenRead(zip))
            using (System.IO.Compression.ZipArchive a = new System.IO.Compression.ZipArchive(fs, System.IO.Compression.ZipArchiveMode.Read))
                foreach (System.IO.Compression.ZipArchiveEntry e in a.Entries)
                {
                    string pfad = Path.GetFullPath(Path.Combine(ziel, e.FullName.Replace('\\', '/')));
                    if (!pfad.StartsWith(basis)) continue;   // keine Pfade außerhalb des Ziels
                    if (e.FullName.EndsWith("/")) { Directory.CreateDirectory(pfad); continue; }
                    Directory.CreateDirectory(Path.GetDirectoryName(pfad));
                    using (Stream ein = e.Open())
                    using (FileStream aus = File.Create(pfad)) ein.CopyTo(aus);
                }
        }

        public static bool GleicherOrdner(string a, string b)
        {
            try
            {
                string x = Path.GetFullPath(a).TrimEnd('\\', '/');
                string y = Path.GetFullPath(b).TrimEnd('\\', '/');
                return string.Equals(x, y, Plattform.IstLinux ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase);
            }
            catch { return false; }
        }

        public static string LetzteZeilen(string text, int anzahl)
        {
            string[] z = (text ?? "").Replace("\r", "").Split(new char[] { '\n' }, StringSplitOptions.RemoveEmptyEntries);
            int start = Math.Max(0, z.Length - anzahl);
            return string.Join("\n", z, start, z.Length - start);
        }
    }

    // ==================================================================== llama.cpp

    class LlamaRelease
    {
        public string Tag = "";                 // z. B. b7310
        public int Nummer;                      // 7310
        public DateTime Datum;                  // Veröffentlichung (UTC)
        public readonly Dictionary<string, string> Dateien = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
    }

    static class LlamaUpdate
    {
        public const string GitHubSeite = "https://github.com/ggml-org/llama.cpp/releases";

        // Versionsnummer des llama-server im Ordner (0 = unbekannt oder nicht vorhanden)
        public static int InstallierteNummer(string ordner, out string text)
        {
            string commit;
            return InstallierteNummer(ordner, out text, out commit);
        }

        // commit: Kurzkennung des Quellstands aus „version: 1.1.1-dev (abc1234)“, sonst ""
        public static int InstallierteNummer(string ordner, out string text, out string commit)
        {
            text = "";
            commit = "";
            string exe = Path.Combine(ordner ?? "", Plattform.LlamaServer);
            if (!File.Exists(exe)) { text = "nicht installiert"; return 0; }
            string aus;
            Netz.Ausgabe(exe, "--version", 20000, out aus);
            aus = aus ?? "";
            // Build-Nummer: "b12939" irgendwo in der Ausgabe oder "version: 12939"
            Match m = Regex.Match(aus, @"\bb(\d{3,})\b");
            if (!m.Success) m = Regex.Match(aus, @"version:\s*(\d{3,})\b", RegexOptions.IgnoreCase);
            if (m.Success)
            {
                int n = int.Parse(m.Groups[1].Value);
                text = "b" + n;
                return n;
            }
            // andere Schreibweise (z. B. 1.1.1): so anzeigen, verglichen wird dann über das Dateidatum
            Match v = Regex.Match(aus, @"version:\s*([^\s]+)(\s*\(([0-9a-f]+)\))?", RegexOptions.IgnoreCase);
            if (v.Success && v.Groups[3].Success) commit = v.Groups[3].Value;
            text = (v.Success ? "Version " + v.Groups[1].Value : "vorhanden") + " vom " + ExeDatum(ordner).ToLocalTime().ToString("dd.MM.yyyy");
            return 0;
        }

        // Neuere llama-server melden statt der Build-Nummer z. B. „1.1.1-dev (abc1234)“. Dann fragt der Starter GitHub,
        // wie viele Änderungen der neueste Build weiter ist: >0 = neuer, 0 = gleich, -1 = installiert ist neuer, null = unbekannt
        public static int? AenderungenSeit(string commit, string tag)
        {
            if (string.IsNullOrEmpty(commit) || string.IsNullOrEmpty(tag) || !Regex.IsMatch(commit, "^[0-9a-f]{6,40}$")) return null;
            try
            {
                string json = Netz.TextLaden("https://api.github.com/repos/ggml-org/llama.cpp/compare/" + commit + "..." + tag);
                Dictionary<string, object> d = new JavaScriptSerializer { MaxJsonLength = int.MaxValue }.DeserializeObject(json) as Dictionary<string, object>;
                if (d == null) return null;
                string st = d.ContainsKey("status") ? d["status"] as string : null;
                if (st == "identical") return 0;
                if (st == "behind") return -1;
                if ((st == "ahead" || st == "diverged") && d.ContainsKey("ahead_by") && d["ahead_by"] is int) return (int)d["ahead_by"];
            }
            catch { }
            return null;
        }

        public static DateTime ExeDatum(string ordner)
        {
            try { return File.GetLastWriteTimeUtc(Path.Combine(ordner ?? "", Plattform.LlamaServer)); } catch { return DateTime.MinValue; }
        }

        // Welche Variante liegt im Ordner? cuda, vulkan, hip, sycl, cpu (oder "" wenn leer)
        public static string VarianteImOrdner(string ordner, out string cudaVersion)
        {
            cudaVersion = "";
            string[] dateien;
            try { dateien = Directory.GetFiles(ordner); } catch { return ""; }
            bool server = false, cuda = false, vulkan = false, hip = false, sycl = false;
            foreach (string d in dateien)
            {
                string n = Path.GetFileName(d).ToLowerInvariant();
                if (n == Plattform.LlamaServer.ToLowerInvariant()) server = true;
                if (n.StartsWith("lib")) n = n.Substring(3);   // Linux: libggml-vulkan.so
                if (n.StartsWith("ggml-cuda")) cuda = true;
                if (n.StartsWith("ggml-vulkan")) vulkan = true;
                if (n.StartsWith("ggml-hip")) hip = true;
                if (n.StartsWith("ggml-sycl")) sycl = true;
                Match m = Regex.Match(n, @"^(?:cudart|cublas)(?:64_(\d+)\.dll|\.so\.(\d+))$");   // cudart64_13.dll, libcudart.so.13
                if (m.Success) cudaVersion = m.Groups[1].Value + m.Groups[2].Value;
            }
            if (cuda) return "cuda";
            if (hip) return "hip";
            if (sycl) return "sycl";
            if (vulkan) return "vulkan";
            return server ? "cpu" : "";
        }

        public static string VarianteText(string v)
        {
            switch (v)
            {
                case "cuda": return "CUDA (NVIDIA)";
                case "vulkan": return "Vulkan (alle Grafikkarten)";
                case "hip": return "HIP (AMD Radeon)";
                case "sycl": return "SYCL (Intel)";
                case "cpu": return "Nur CPU";
                default: return "unbekannt";
            }
        }

        // „CUDA (NVIDIA)“ → „CUDA“
        public static string VarianteKurz(string v)
        {
            string t = VarianteText(v);
            int k = t.IndexOf(" (");
            return k > 0 ? t.Substring(0, k) : t;
        }

        public static string VarianteAusHersteller(string hersteller)
        {
            // Linux: CUDA nur, wenn der NVIDIA-Treiber es kann; Vulkan läuft auf allen Grafikkarten
            if (Plattform.IstLinux) return hersteller == "keine" ? "cpu" : hersteller == "nvidia" && NvidiaTreiber.CudaHoechstens > 0 ? "cuda" : "vulkan";
            return hersteller == "nvidia" ? "cuda" : hersteller == "keine" ? "cpu" : "vulkan";
        }

        // Kennzeichen der fertigen Dateien für dieses System im Dateinamen
        public static string SystemKennung { get { return Plattform.IstLinux ? "-bin-ubuntu-" : "-bin-win-"; } }
        public static string SystemName { get { return Plattform.IstLinux ? "Linux" : "Windows"; } }

        // Neueste Version mit Dateien für dieses System (Windows bzw. Linux/Ubuntu). Die fertigen Programme stehen bei llama.cpp in den
        // Builds bNNNNN (auf GitHub als "Pre-release" markiert); die Versionen v1.x.x ("Latest")
        // enthalten nur den Quellcode. Deshalb die Liste lesen statt /releases/latest.
        public static LlamaRelease Neueste()
        {
            return AusListe(Netz.TextLaden("https://api.github.com/repos/ggml-org/llama.cpp/releases?per_page=15"));
        }

        public static LlamaRelease AusListe(string json)
        {
            JavaScriptSerializer js = new JavaScriptSerializer();
            js.MaxJsonLength = int.MaxValue;
            object[] liste = js.DeserializeObject(json) as object[];
            if (liste == null) throw new Exception("GitHub hat keine lesbare Antwort geliefert.");
            LlamaRelease beste = null;
            foreach (object eintrag in liste)
            {
                Dictionary<string, object> rel = eintrag as Dictionary<string, object>;
                if (rel == null) continue;
                if (rel.ContainsKey("draft") && rel["draft"] is bool && (bool)rel["draft"]) continue;
                LlamaRelease r = new LlamaRelease();
                r.Tag = rel.ContainsKey("tag_name") ? (rel["tag_name"] as string ?? "") : "";
                Match m = Regex.Match(r.Tag, @"^b(\d+)$");
                if (m.Success) r.Nummer = int.Parse(m.Groups[1].Value);
                string datum = rel.ContainsKey("published_at") ? rel["published_at"] as string : null;
                DateTime d;
                if (datum != null && DateTime.TryParse(datum, System.Globalization.CultureInfo.InvariantCulture,
                        System.Globalization.DateTimeStyles.AdjustToUniversal | System.Globalization.DateTimeStyles.AssumeUniversal, out d)) r.Datum = d;
                object[] assets = rel.ContainsKey("assets") ? rel["assets"] as object[] : null;
                bool windows = false;
                if (assets != null)
                    foreach (object o in assets)
                    {
                        Dictionary<string, object> a = o as Dictionary<string, object>;
                        if (a == null || !a.ContainsKey("name") || !a.ContainsKey("browser_download_url")) continue;
                        string name = a["name"] as string, url = a["browser_download_url"] as string;
                        if (name == null || url == null) continue;
                        r.Dateien[name] = url;
                        if (name.IndexOf(SystemKennung, StringComparison.OrdinalIgnoreCase) >= 0) windows = true;
                    }
                if (!windows) continue;
                if (beste == null || r.Nummer > beste.Nummer || (r.Nummer == beste.Nummer && r.Datum > beste.Datum)) beste = r;
            }
            if (beste == null) throw new Exception("In den neuesten Versionen auf GitHub wurden keine " + SystemName + "-Dateien gefunden.");
            return beste;
        }

        // Welche ZIP-Dateien gehören zur Variante? Bei CUDA die zur bisherigen CUDA-Hauptversion passende,
        // sonst die neueste; dazu die passende cudart-Datei.
        public static List<string> DateienWaehlen(LlamaRelease r, string variante, string cudaVorher)
        {
            List<string> laden = new List<string>();
            if (Plattform.IstLinux)
            {
                // llama-bNNNN-bin-ubuntu-x64.tar.gz (CPU), -ubuntu-vulkan-x64, -ubuntu-rocm-7.2-x64, -ubuntu-cuda-13.5-x64
                string arch = Plattform.IstArm ? "arm64" : "x64";
                if (variante == "cuda") return CudaLinuxWaehlen(r, arch, NvidiaTreiber.CudaHoechstens);
                string art = variante == "cpu" ? "" : variante == "hip" ? @"rocm-[\d.]+-" : "vulkan-";
                string lm = @"^llama-.*-bin-ubuntu-" + art + arch + @"\.(tar\.gz|zip)$";
                foreach (string n in r.Dateien.Keys)
                    if (Regex.IsMatch(n, lm, RegexOptions.IgnoreCase)) { laden.Add(n); break; }
                return laden;
            }
            if (variante == "cuda")
            {
                string beste = null, passend = null; Version besteV = null, passendV = null;
                foreach (string n in r.Dateien.Keys)
                {
                    Match m = Regex.Match(n, @"^llama-.*-bin-win-cuda-([\d.]+)-x64\.zip$", RegexOptions.IgnoreCase);
                    if (!m.Success) continue;
                    Version v;
                    try { v = new Version(m.Groups[1].Value.Contains(".") ? m.Groups[1].Value : m.Groups[1].Value + ".0"); } catch { continue; }
                    if (besteV == null || v > besteV) { besteV = v; beste = n; }
                    if (cudaVorher.Length > 0 && v.Major.ToString() == cudaVorher && (passendV == null || v > passendV)) { passendV = v; passend = n; }
                }
                string wahl = passend ?? beste;
                if (wahl != null)
                {
                    laden.Add(wahl);
                    string cuda = Regex.Match(wahl, @"cuda-([\d.]+)-x64").Groups[1].Value;
                    foreach (string n in r.Dateien.Keys)
                        if (n.StartsWith("cudart-", StringComparison.OrdinalIgnoreCase) && n.IndexOf("-win-cuda-" + cuda + "-x64", StringComparison.OrdinalIgnoreCase) >= 0
                            && n.EndsWith(".zip", StringComparison.OrdinalIgnoreCase)) laden.Add(n);   // nicht die Ubuntu-Datei (.tar.gz)
                }
            }
            else
            {
                string muster = variante == "hip" ? @"-bin-win-(hip|rocm)[-\w.]*-x64\.zip$" : @"-bin-win-" + variante + @"-x64\.zip$";
                foreach (string n in r.Dateien.Keys)
                    if (n.StartsWith("llama-", StringComparison.OrdinalIgnoreCase) && Regex.IsMatch(n, muster, RegexOptions.IgnoreCase)) { laden.Add(n); break; }
            }
            return laden;
        }

        // Linux: neuestes CUDA-Paket, das Treiber und Karte vertragen, mit dem passenden cudart-Paket (Laufzeit von NVIDIA).
        // Nur beide zusammen: ohne cudart lädt llama.cpp CUDA nicht und rechnet still auf dem Prozessor.
        public static List<string> CudaLinuxWaehlen(LlamaRelease r, string arch, int hoechstens)
        {
            List<string> laden = new List<string>();
            Version beste = null;
            foreach (string n in r.Dateien.Keys)
            {
                Match m = Regex.Match(n, @"^llama-.*-bin-ubuntu-cuda-(\d+\.\d+)-" + arch + @"\.tar\.gz$", RegexOptions.IgnoreCase);
                if (!m.Success) continue;
                Version v = new Version(m.Groups[1].Value);
                if (v.Major > hoechstens || (beste != null && v <= beste)) continue;
                string laufzeit = null;
                foreach (string c in r.Dateien.Keys)
                    if (Regex.IsMatch(c, @"^cudart-.*-ubuntu-cuda-" + Regex.Escape(m.Groups[1].Value) + "-" + arch + @"\.tar\.gz$", RegexOptions.IgnoreCase)) { laufzeit = c; break; }
                if (laufzeit == null) continue;
                beste = v;
                laden.Clear();
                laden.Add(n);
                laden.Add(laufzeit);
            }
            return laden;
        }

        // Ordner für Downloads. Unter Linux nicht /tmp: Das liegt oft im Arbeitsspeicher, und CUDA braucht entpackt über 1 GB.
        static string Zwischenordner(string name)
        {
            if (!Plattform.IstLinux) return Path.Combine(Path.GetTempPath(), name);
            return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".cache", name);
        }

        // Linux: Sieht das frisch installierte llama-server die NVIDIA-Karte über CUDA? null = ja, sonst Hinweis.
        static string CudaTesten(string ordner)
        {
            string aus;
            int code = Netz.Ausgabe(Path.Combine(ordner, Plattform.LlamaServer), "--list-devices", 60000, out aus);
            if (code == 0 && Regex.IsMatch(aus, @"^\s*CUDA\d+\s*:", RegexOptions.Multiline)) return null;
            return "Achtung: llama-server findet die Grafikkarte über CUDA nicht. So würde nur der Prozessor rechnen. "
                + "Bitte unter „Aktualisieren …“ die Variante „Vulkan“ installieren.\nMeldung: " + Netz.LetzteZeilen(aus, 3);
        }

        // Lädt, entpackt in einen Zwischenordner und kopiert dann in den Zielordner.
        public static bool Installieren(LlamaRelease r, string variante, string cudaVorher, string ziel, bool sichern,
            Action<string> status, out string meldung)
        {
            List<string> laden = DateienWaehlen(r, variante, cudaVorher);
            if (laden.Count == 0)
            {
                meldung = "In Version " + r.Tag + " gibt es keine " + SystemName + "-Datei für " + VarianteText(variante) + ". Bitte auf " + GitHubSeite + " selbst laden.";
                return false;
            }

            string zwischen = Zwischenordner("modell-starter-update");
            string entpackt = Path.Combine(zwischen, "llama-" + r.Tag);
            try { if (Directory.Exists(zwischen)) Directory.Delete(zwischen, true); } catch { }
            Directory.CreateDirectory(entpackt);
            try
            {
                foreach (string n in laden)
                {
                    string tmp = Path.Combine(zwischen, n);
                    Netz.Herunterladen(r.Dateien[n], tmp, n, status);
                    status("Entpackt " + n + " …");
                    bool ok = Netz.Entpacken(tmp, entpackt);
                    try { File.Delete(tmp); } catch { }
                    if (!ok) { meldung = "Entpacken von " + n + " fehlgeschlagen."; return false; }
                }
                return Einspielen(entpackt, "llama.cpp " + r.Tag + " (" + string.Join(" + ", laden.ToArray()) + ")", ziel, sichern, status, out meldung);
            }
            finally
            {
                try { Directory.Delete(zwischen, true); } catch { }
            }
        }

        // Eigene ZIP-Dateien vom PC einspielen (z. B. ein selbst gebautes llama.cpp oder eine Datei aus einem Pull Request).
        // Mehrere ZIPs gehen auch, etwa llama.cpp und die passende cudart-Datei.
        public static bool AusZipInstallieren(string[] zips, string ziel, bool sichern, Action<string> status, out string meldung)
        {
            string zwischen = Zwischenordner("modell-starter-eigenes-llama");
            string entpackt = Path.Combine(zwischen, "llama");
            try { if (Directory.Exists(zwischen)) Directory.Delete(zwischen, true); } catch { }
            Directory.CreateDirectory(entpackt);
            try
            {
                List<string> namen = new List<string>();
                foreach (string z in zips)
                {
                    string n = Path.GetFileName(z);
                    namen.Add(n);
                    status("Entpackt " + n + " …");
                    if (!Netz.Entpacken(z, entpackt)) { meldung = "Entpacken von " + n + " fehlgeschlagen. Ist es eine ZIP- oder tar.gz-Datei?"; return false; }
                }
                return Einspielen(entpackt, "llama.cpp aus " + string.Join(" + ", namen.ToArray()), ziel, sichern, status, out meldung);
            }
            finally
            {
                try { Directory.Delete(zwischen, true); } catch { }
            }
        }

        // Gemeinsamer Teil: Entpacktes prüfen, alte Version sichern, Programmdateien sauber ersetzen.
        static bool Einspielen(string entpackt, string bezeichnung, string ziel, bool sichern, Action<string> status, out string meldung)
        {
            {
                // Ordner mit llama-server.exe im Entpackten suchen (manche ZIPs haben einen Unterordner)
                string quelle = null;
                if (File.Exists(Path.Combine(entpackt, Plattform.LlamaServer))) quelle = entpackt;
                else
                    foreach (string d in Directory.GetDirectories(entpackt, "*", SearchOption.AllDirectories))
                        if (File.Exists(Path.Combine(d, Plattform.LlamaServer))) { quelle = d; break; }
                if (quelle == null) { meldung = "In der Datei fehlt " + Plattform.LlamaServer + ". Bitte eine llama.cpp-Datei für " + SystemName + " wählen."; return false; }
                // cudart liegt evtl. eine Ebene höher als llama-server: alles Entpackte zusammenführen
                if (quelle != entpackt)
                    foreach (string f in Directory.GetFiles(entpackt))
                        File.Copy(f, Path.Combine(quelle, Path.GetFileName(f)), true);
                // Linux: Das cudart-Paket hat einen eigenen Unterordner, seine Bibliotheken gehören neben llama-server
                if (Plattform.IstLinux)
                    foreach (string f in Directory.GetFiles(entpackt, "lib*.so*", SearchOption.AllDirectories))
                        if (Regex.IsMatch(Path.GetFileName(f), @"^lib(cudart|cublas|cublasLt)\.so") && !Netz.GleicherOrdner(Path.GetDirectoryName(f), quelle))
                            File.Copy(f, Path.Combine(quelle, Path.GetFileName(f)), true);

                Directory.CreateDirectory(ziel);

                // Sicherung: nur die Programmdateien der alten Version (exe, dll), keine Modelle
                string sicherung = null;
                if (sichern && File.Exists(Path.Combine(ziel, Plattform.LlamaServer)))
                {
                    status("Sichert die alte Version …");
                    string text;
                    InstallierteNummer(ziel, out text);
                    DirectoryInfo eltern = Directory.GetParent(Path.GetFullPath(ziel).TrimEnd('\\', '/'));
                    sicherung = Path.Combine(eltern != null ? eltern.FullName : ziel, Path.GetFileName(Path.GetFullPath(ziel).TrimEnd('\\', '/')) + "-alt");
                    if (Directory.Exists(sicherung)) Directory.Delete(sicherung, true);
                    Directory.CreateDirectory(sicherung);
                    foreach (string f in Directory.GetFiles(ziel))
                    {
                        if (IstProgrammdatei(Path.GetFileName(f))) File.Copy(f, Path.Combine(sicherung, Path.GetFileName(f)), true);
                    }
                    File.WriteAllText(Path.Combine(sicherung, "VERSION.txt"),
                        "Sicherung von llama.cpp " + text + " aus " + ziel + ", erstellt am " + DateTime.Now.ToString("dd.MM.yyyy HH:mm") + ".\r\n"
                        + (Plattform.IstLinux
                            ? "Zurück zur alten Version: im Ordner " + ziel + " llama-* und lib*.so* löschen und diese hier hineinkopieren.\n"
                            : "Zurück zur alten Version: im Ordner " + ziel + " die .exe- und .dll-Dateien löschen und diese hier hineinkopieren.\r\n"), Encoding.UTF8);
                }

                // Alte Programmdateien, die in der neuen Version fehlen, entfernen. Sonst lädt llama-server
                // beim Wechsel z. B. von CUDA zu Vulkan weiter ggml-cuda.dll mit. Modelle und andere Dateien bleiben.
                status("Räumt alte Programmdateien weg …");
                string fehler = AlteProgrammdateienEntfernen(quelle, ziel);
                if (fehler == null)
                {
                    status("Kopiert die neue Version nach " + ziel + " …");
                    fehler = OrdnerKopieren(quelle, ziel);
                    if (fehler == null && Plattform.IstLinux) Ausfuehrbar(ziel);
                }
                if (fehler != null)
                {
                    meldung = fehler + "\n\nLäuft noch ein llama-server? Dann beenden und noch einmal „Aktualisieren“ drücken."
                        + (sicherung != null ? "\nDie alte Version liegt gesichert in " + sicherung + "." : "");
                    return false;
                }
                string cv;
                string v = VarianteImOrdner(ziel, out cv);
                string cudaHinweis = null;
                if (Plattform.IstLinux && v == "cuda") { status("Prüft, ob CUDA die Grafikkarte findet …"); cudaHinweis = CudaTesten(ziel); }
                meldung = bezeichnung + " ist installiert in\n" + ziel
                    + (v.Length > 0 ? "\n\nVariante: " + VarianteText(v) + (v == "cuda" && cv.Length > 0 ? " " + cv : "") : "")
                    + (sicherung != null ? "\n\nDie alte Version liegt als Sicherung in\n" + sicherung : "")
                    + (cudaHinweis != null ? "\n\n" + cudaHinweis : "");
                return true;
            }
        }

        // Entfernt im Zielordner (nur oberste Ebene) DLLs und llama-Programme, die die neue Version nicht mitbringt.
        // Die Sicherung (…-alt) hat sie vorher kopiert. null = ok, sonst Fehlertext.
        static string AlteProgrammdateienEntfernen(string quelle, string ziel)
        {
            HashSet<string> neu = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (string f in Directory.GetFiles(quelle)) neu.Add(Path.GetFileName(f));
            foreach (string f in Directory.GetFiles(ziel))
            {
                string n = Path.GetFileName(f);
                if (neu.Contains(n)) continue;
                if (!IstProgrammdatei(n)) continue;
                Exception letzter = null;
                for (int i = 0; i < 4; i++)
                {
                    try { File.Delete(f); letzter = null; break; }
                    catch (Exception ex) { letzter = ex; Thread.Sleep(1000); }
                }
                if (letzter != null) return n + " konnte nicht entfernt werden: " + letzter.Message;
            }
            return null;
        }

        // Gehört die Datei zu llama.cpp selbst (Programme, Bibliotheken)? Modelle und eigene Dateien nie.
        static bool IstProgrammdatei(string n)
        {
            string k = n.ToLowerInvariant();
            string e = Path.GetExtension(k);
            bool programm = k.StartsWith("llama-") || k.StartsWith("test-") || k.StartsWith("rpc-") || k.StartsWith("ggml");
            if (Plattform.IstLinux)
                return (Regex.IsMatch(k, @"^lib.*\.so(\.[\d.]+)?$")) || (programm && (e.Length == 0 || e == ".py" || e == ".sh") && !k.EndsWith(".gguf"));
            return e == ".dll" || (e == ".exe" && programm);
        }

        // Linux: Programme im Ordner ausführbar machen (aus ZIP-Dateien gehen die Rechte verloren)
        static void Ausfuehrbar(string ordner)
        {
            try
            {
                List<string> dateien = new List<string>();
                foreach (string f in Directory.GetFiles(ordner))
                {
                    string n = Path.GetFileName(f);
                    if (n.StartsWith("llama-") && Path.GetExtension(n).Length == 0 || n.StartsWith("rpc-") || n.StartsWith("test-")) dateien.Add(Plattform.Zitat(f));
                }
                if (dateien.Count == 0) return;
                string aus;
                Netz.Ausgabe("/bin/sh", "-c " + Plattform.Zitat("chmod +x " + string.Join(" ", dateien.ToArray())), 10000, out aus);
            }
            catch { }
        }

        // Kopiert alles (auch Unterordner), ersetzt vorhandene Dateien; null = ok, sonst Fehlertext
        static string OrdnerKopieren(string quelle, string ziel)
        {
            Directory.CreateDirectory(ziel);
            foreach (string f in Directory.GetFiles(quelle))
            {
                string nach = Path.Combine(ziel, Path.GetFileName(f));
                Exception letzter = null;
                for (int i = 0; i < 4; i++)
                {
                    try { File.Copy(f, nach, true); letzter = null; break; }
                    catch (Exception ex) { letzter = ex; Thread.Sleep(1000); }
                }
                if (letzter != null) return Path.GetFileName(f) + " konnte nicht ersetzt werden: " + letzter.Message;
            }
            foreach (string d in Directory.GetDirectories(quelle))
            {
                string f = OrdnerKopieren(d, Path.Combine(ziel, Path.GetFileName(d)));
                if (f != null) return f;
            }
            return null;
        }
    }

    // ==================================================================== Claude Code

    static class ClaudeUpdate
    {
        public const string Seite = "https://code.claude.com/docs/en/setup";

        // Standardort des offiziellen Installers
        public static string StandardExe
        {
            get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".local", "bin", Plattform.Claude); }
        }

        public static bool IstNpm(string exe)
        {
            string e = (exe ?? "").ToLowerInvariant();
            return e.EndsWith(".cmd") || e.Contains(Path.DirectorySeparatorChar + "npm" + Path.DirectorySeparatorChar)
                || e.Contains("node_modules");
        }

        // "2.1.30" oder "" wenn nicht vorhanden/unbekannt
        public static string Version(string exe)
        {
            if (string.IsNullOrEmpty(exe) || !File.Exists(exe)) return "";
            string aus;
            if (Plattform.IstLinux || !exe.EndsWith(".cmd", StringComparison.OrdinalIgnoreCase))
                Netz.Ausgabe(exe, "--version", 30000, out aus);
            else
                Netz.Ausgabe("cmd.exe", "/c \"\"" + exe + "\" --version\"", 30000, out aus);
            Match m = Regex.Match(aus ?? "", @"(\d+\.\d+\.\d+)");
            return m.Success ? m.Groups[1].Value : "";
        }

        public static string Neueste()
        {
            string json = Netz.TextLaden("https://registry.npmjs.org/@anthropic-ai/claude-code/latest");
            Dictionary<string, object> d = new JavaScriptSerializer().DeserializeObject(json) as Dictionary<string, object>;
            if (d == null || !d.ContainsKey("version")) throw new Exception("Keine Versionsangabe erhalten.");
            return d["version"] as string ?? "";
        }

        public static int Vergleichen(string a, string b)
        {
            System.Version x, y;
            try { x = new System.Version(a); } catch { return -1; }
            try { y = new System.Version(b); } catch { return 1; }
            return x.CompareTo(y);
        }

        // Aktualisiert (oder installiert) Claude Code; zielOrdner = wo claude.exe danach liegen soll.
        // neueExe = Pfad der aktualisierten claude.exe
        public static bool Aktualisieren(string bisherigeExe, string zielOrdner, string programmOrdner,
            Action<string> status, out string neueExe, out string meldung)
        {
            neueExe = null;
            string aus;
            bool hatBisher = File.Exists(bisherigeExe);

            // Per npm installiert und Ziel ist der npm-Ordner: mit npm aktualisieren
            if (hatBisher && IstNpm(bisherigeExe) && Netz.GleicherOrdner(Path.GetDirectoryName(bisherigeExe), zielOrdner))
            {
                status("Claude Code wird mit npm aktualisiert …");
                int c = Plattform.IstLinux
                    ? Netz.Ausgabe("bash", "-lc \"npm install -g @anthropic-ai/claude-code@latest\"", 10 * 60000, out aus)
                    : Netz.Ausgabe("cmd.exe", "/c npm install -g @anthropic-ai/claude-code@latest", 10 * 60000, out aus);
                if (c != 0) { meldung = "npm meldet einen Fehler:\n" + Netz.LetzteZeilen(aus, 8); return false; }
                neueExe = bisherigeExe;
                meldung = "Claude Code wurde mit npm aktualisiert.";
                return true;
            }

            // 1. Standard-Installation aktualisieren oder neu installieren
            string standard = StandardExe;
            bool aktualisiert = false;
            if (File.Exists(standard))
            {
                status("Claude Code wird aktualisiert („claude update“) …");
                int c = Netz.Ausgabe(standard, "update", 10 * 60000, out aus);
                aktualisiert = c == 0;
            }
            if (!aktualisiert)
            {
                status("Claude Code wird mit dem offiziellen Installer installiert …");
                if (Plattform.IstLinux)
                    Netz.Ausgabe("bash", "-lc \"curl -fsSL https://claude.ai/install.sh | bash\"", 15 * 60000, out aus);
                else
                {
                    string skript = Path.Combine(programmOrdner, "werkzeuge", "claude-code-installieren.cmd");
                    if (File.Exists(skript)) Netz.Sichtbar("cmd.exe", "/c \"\"" + skript + "\"\"", 30 * 60000);
                    else Netz.Sichtbar("cmd.exe", "/c cd /d \"%TEMP%\" && curl -fsSL https://claude.ai/install.cmd -o claude-install.cmd && call claude-install.cmd & pause", 30 * 60000);
                }
            }
            if (!File.Exists(standard))
            {
                meldung = "Claude Code wurde nach dem Aktualisieren nicht gefunden (" + standard + ").";
                return false;
            }

            // 2. In den gewählten Ordner kopieren, wenn der woanders liegt
            if (Netz.GleicherOrdner(Path.GetDirectoryName(standard), zielOrdner))
            {
                neueExe = standard;
                meldung = "Claude Code ist aktuell:\n" + standard;
                return true;
            }
            status("Kopiert claude nach " + zielOrdner + " …");
            Directory.CreateDirectory(zielOrdner);
            string ziel = Path.Combine(zielOrdner, Plattform.Claude);
            string alt = ziel + ".alt";
            try
            {
                if (File.Exists(alt)) File.Delete(alt);
                // eine laufende claude.exe lässt sich unter Windows umbenennen, aber nicht überschreiben
                if (File.Exists(ziel)) File.Move(ziel, alt);
                File.Copy(standard, ziel, true);
            }
            catch (Exception ex)
            {
                meldung = "claude konnte nicht nach " + zielOrdner + " kopiert werden: " + ex.Message
                    + "\nLäuft Claude Code noch? Dann schließen und noch einmal versuchen.";
                return false;
            }
            try { if (File.Exists(alt)) File.Delete(alt); } catch { }   // klappt nicht, solange die alte noch läuft
            if (Plattform.IstLinux) { string a2; Netz.Ausgabe("chmod", "+x \"" + ziel + "\"", 10000, out a2); }
            neueExe = ziel;
            meldung = "Claude Code ist aktualisiert und liegt in\n" + ziel;
            return true;
        }
    }

    // ==================================================================== Modell-Starter auf GitHub

    static class StarterGitHub
    {
        public const string Repo = "Leerzeichen93/local-ai-launcher";
        public const string Seite = "https://github.com/" + Repo;
        const string VersionUrl = "https://raw.githubusercontent.com/" + Repo + "/main/src/Hauptfenster.cs";
        public const string ZipUrl = "https://codeload.github.com/" + Repo + "/zip/refs/heads/main";

        // Versionsnummer der neuesten Fassung (aus src/Hauptfenster.cs im Zweig main)
        public static string Neueste()
        {
            string text;
            try { text = Netz.TextLaden(VersionUrl); }
            catch (WebException ex)
            {
                HttpWebResponse r = ex.Response as HttpWebResponse;
                if (r != null && r.StatusCode == HttpStatusCode.NotFound) throw new Exception("Repository nicht öffentlich oder nicht gefunden");
                throw;
            }
            Match m = Regex.Match(text, @"Version\s*=\s*""([^""]+)""");
            if (!m.Success) throw new Exception("keine Versionsangabe gefunden");
            return m.Groups[1].Value;
        }
    }

    // ==================================================================== Fenster

    class UpdateFenster : Form
    {
        readonly Konfiguration konfig;
        readonly Func<bool> serverLaeuft;
        readonly Action serverStoppen;

        TextBox llamaOrdner, claudeOrdner;
        ComboBox variante;
        Schalter sichern;
        Label llamaInstalliert, llamaNeu, llamaStatus, claudeInstalliert, claudeNeu, claudeStatus, status;
        Knopf llamaKnopf, llamaZipKnopf, claudeKnopf, suchen, starterKnopf, githubKnopf;
        Label starterNeu;
        string starterNeueste = "";

        LlamaRelease release;
        int llamaNummer;
        int? llamaAbstand;            // Änderungen zwischen installiertem Stand und neuestem Build (null = unbekannt)
        string llamaVariante = "", cudaVorher = "", claudeVersion = "", claudeNeueste = "";
        bool laeuft, cudaVorgeschlagen;

        public bool Geaendert;   // etwas wurde installiert: Hauptfenster soll neu einlesen
        public bool NeustartGewuenscht;   // neue Starter-Version eingespielt: Hauptfenster schließt sich, das Skript baut und startet neu

        static int S(int p) { return Design.S(p); }

        public UpdateFenster(Konfiguration k, Func<bool> serverLaeuft, Action serverStoppen)
        {
            konfig = k;
            this.serverLaeuft = serverLaeuft;
            this.serverStoppen = serverStoppen;
            LinuxAnzeige.Begleiten(this);
            Text = "Aktualisieren";
            Font = Design.Schrift(14);
            BackColor = Design.Flaeche;
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false;
            MinimizeBox = false;
            ShowInTaskbar = false;
            StartPosition = FormStartPosition.CenterParent;
            try { Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch { }

            TableLayoutPanel t = new TableLayoutPanel();
            t.ColumnCount = 1;
            t.AutoSize = true;
            t.AutoSizeMode = AutoSizeMode.GrowAndShrink;
            t.Padding = new Padding(S(28), S(24), S(28), S(20));
            t.BackColor = Design.Flaeche;

            t.Controls.Add(Design.Text("llama.cpp, Claude Code und Modell-Starter aktualisieren", 22, Design.Tinte, true));
            Label erkl = Design.Text("Der Starter fragt bei GitHub und Anthropic nach der neuesten Version. llama.cpp und Claude Code werden in den gewählten Ordner installiert, "
                + "vorgeschlagen ist der Ordner der bisherigen Version.", 13, Design.Gedaempft, false);
            erkl.MaximumSize = new Size(S(780), 0);
            erkl.Margin = new Padding(0, S(4), 0, S(8));
            t.Controls.Add(erkl);

            // ---------------- llama.cpp
            t.Controls.Add(Abschnitt("llama.cpp"));
            TableLayoutPanel l = Raster();
            llamaInstalliert = Wert(l, 0, "Installiert");
            llamaNeu = Wert(l, 1, "Neueste");
            llamaOrdner = OrdnerZeile(l, 2, "Ordner", delegate { return StandardLlamaOrdner(); }, "llama.cpp-Ordner (llama-server wird dort ersetzt)");
            llamaOrdner.TextChanged += delegate { if (!laeuft) LlamaOrdnerPruefen(); };

            Label vName = Design.Text("Variante", 14, Design.Tinte, true);
            vName.Margin = new Padding(0, S(12), S(8), 0);
            l.Controls.Add(vName, 0, 3);
            variante = Plattform.IstLinux
                ? Wahl.Liste(
                    new Wahl("auto", "Wie bisher"),
                    new Wahl("cuda", "CUDA (NVIDIA)"),
                    new Wahl("vulkan", "Vulkan (alle Grafikkarten)"),
                    new Wahl("hip", "ROCm (AMD Radeon)"),
                    new Wahl("cpu", "Nur CPU"))
                : Wahl.Liste(
                    new Wahl("auto", "Wie bisher"),
                    new Wahl("cuda", "CUDA (NVIDIA)"),
                    new Wahl("vulkan", "Vulkan (alle Grafikkarten)"),
                    new Wahl("hip", "HIP (AMD Radeon)"),
                    new Wahl("sycl", "SYCL (Intel)"),
                    new Wahl("cpu", "Nur CPU"));
            variante.Width = S(410);
            variante.Margin = new Padding(0, S(8), S(8), 0);
            Wahl.Setzen(variante, "auto");
            variante.SelectedIndexChanged += delegate { if (!laeuft) { KnoepfeBeschriften(); LlamaOrdnerPruefen(); } };
            l.Controls.Add(variante, 1, 3);
            l.SetColumnSpan(variante, 1);

            sichern = new Schalter("Alte Version als Sicherung behalten (Ordner …-alt)");
            sichern.Checked = true;
            sichern.Margin = new Padding(0, S(10), 0, 0);
            l.Controls.Add(sichern, 1, 4);
            l.SetColumnSpan(sichern, 3);

            llamaStatus = Design.Text("", 13, Design.Gedaempft, false);
            llamaStatus.MaximumSize = new Size(S(620), 0);
            llamaStatus.Margin = new Padding(0, S(8), 0, 0);
            l.Controls.Add(llamaStatus, 1, 5);
            l.SetColumnSpan(llamaStatus, 3);

            FlowLayoutPanel lk = new FlowLayoutPanel();
            lk.AutoSize = true;
            lk.BackColor = Design.Flaeche;
            lk.Margin = new Padding(0, S(12), 0, S(4));
            llamaKnopf = new Knopf("llama.cpp aktualisieren", KnopfArt.Primaer);
            llamaKnopf.Margin = new Padding(0, 0, S(8), 0);
            llamaKnopf.Click += delegate { LlamaStarten(); };
            llamaZipKnopf = new Knopf(Plattform.IstLinux ? "Eigene Datei einspielen …" : "Eigene ZIP-Datei einspielen …", KnopfArt.Sekundaer);
            llamaZipKnopf.Margin = new Padding(0);
            llamaZipKnopf.Click += delegate { LlamaZipEinspielen(); };
            lk.Controls.Add(llamaKnopf);
            lk.Controls.Add(llamaZipKnopf);
            l.Controls.Add(lk, 1, 6);
            l.SetColumnSpan(lk, 3);
            t.Controls.Add(l);

            // ---------------- Claude Code
            t.Controls.Add(Abschnitt("Claude Code"));
            TableLayoutPanel c = Raster();
            claudeInstalliert = Wert(c, 0, "Installiert");
            claudeNeu = Wert(c, 1, "Neueste");
            claudeOrdner = OrdnerZeile(c, 2, "Ordner", delegate { return StandardClaudeOrdner(); }, "Ordner, in dem " + Plattform.Claude + " liegen soll");
            claudeOrdner.TextChanged += delegate { if (!laeuft) ClaudeOrdnerPruefen(); };

            claudeStatus = Design.Text("", 13, Design.Gedaempft, false);
            claudeStatus.MaximumSize = new Size(S(620), 0);
            claudeStatus.Margin = new Padding(0, S(8), 0, 0);
            c.Controls.Add(claudeStatus, 1, 3);
            c.SetColumnSpan(claudeStatus, 3);

            claudeKnopf = new Knopf("Claude Code aktualisieren", KnopfArt.Primaer);
            claudeKnopf.Margin = new Padding(0, S(12), 0, S(4));
            claudeKnopf.Click += delegate { ClaudeStarten(); };
            c.Controls.Add(claudeKnopf, 1, 4);
            c.SetColumnSpan(claudeKnopf, 3);
            t.Controls.Add(c);

            // ---------------- Modell-Starter selbst
            t.Controls.Add(Abschnitt("Modell-Starter"));
            TableLayoutPanel m = Raster();
            Label mv = Wert(m, 0, "Installiert");
            mv.Text = "Version " + Hauptfenster.Version;
            starterNeu = Wert(m, 1, "Neueste");
            Label mh = Design.Text("Der Starter sieht auf GitHub (" + StarterGitHub.Seite + ") nach der neuesten Version, lädt sie, baut sich neu und startet wieder. "
                  + "Heruntergeladene und entpackte Dateien werden danach gelöscht. starter.ini, Freigaben, Profile, Benchmarks und Logs bleiben erhalten.", 13, Design.Gedaempft, false);
            mh.MaximumSize = new Size(S(620), 0);
            mh.Margin = new Padding(0, S(8), 0, 0);
            m.Controls.Add(mh, 1, 2);
            m.SetColumnSpan(mh, 3);
            FlowLayoutPanel mk = new FlowLayoutPanel();
            mk.AutoSize = true;
            mk.BackColor = Design.Flaeche;
            mk.Margin = new Padding(0, S(12), 0, S(4));
            githubKnopf = new Knopf("Von GitHub installieren", KnopfArt.Sekundaer);
            githubKnopf.Margin = new Padding(0, 0, S(8), 0);
            githubKnopf.Enabled = false;
            githubKnopf.Click += delegate { GitHubEinspielen(); };
            starterKnopf = new Knopf("Aus ZIP-Datei einspielen …", KnopfArt.Sekundaer);
            starterKnopf.Margin = new Padding(0);

            starterKnopf.Click += delegate { StarterEinspielen(); };
            mk.Controls.Add(githubKnopf);
            mk.Controls.Add(starterKnopf);
            m.Controls.Add(mk, 1, 3);
            m.SetColumnSpan(mk, 3);
            t.Controls.Add(m);

            // ---------------- unten
            status = Design.Text("", 14, Design.Tinte, true);
            status.MaximumSize = new Size(S(780), 0);
            status.Margin = new Padding(0, S(14), 0, 0);
            t.Controls.Add(status);

            FlowLayoutPanel knoepfe = new FlowLayoutPanel();
            knoepfe.AutoSize = true;
            knoepfe.BackColor = Design.Flaeche;
            knoepfe.Margin = new Padding(0, S(14), 0, 0);
            suchen = new Knopf("Erneut suchen", KnopfArt.Sekundaer);
            suchen.Click += delegate { Suchen(); };
            Knopf schliessen = new Knopf("Schließen", KnopfArt.Sekundaer);
            schliessen.Click += delegate { if (!laeuft) Close(); };
            knoepfe.Controls.Add(suchen);
            knoepfe.Controls.Add(schliessen);
            t.Controls.Add(knoepfe);

            Controls.Add(t);
            AutoSize = true;
            AutoSizeMode = AutoSizeMode.GrowAndShrink;
            CancelButton = schliessen;

            laeuft = true;
            llamaOrdner.Text = StandardLlamaOrdner();
            claudeOrdner.Text = StandardClaudeOrdner();
            laeuft = false;
            FormClosing += delegate(object s, FormClosingEventArgs e)
            {
                if (laeuft) { e.Cancel = true; status.Text = "Bitte warten, bis die Installation fertig ist."; }
            };
            Shown += delegate { Suchen(); };
        }

        // Standard: Ordner der bisherigen Version
        string StandardLlamaOrdner()
        {
            if (konfig.LlamaGefunden && !konfig.LlamaAusLmStudio) return konfig.LlamaOrdner;
            return Path.Combine(konfig.ProgrammOrdner, "llama");
        }

        string StandardClaudeOrdner()
        {
            if (File.Exists(konfig.ClaudeExe)) return Path.GetDirectoryName(konfig.ClaudeExe);
            return Path.GetDirectoryName(ClaudeUpdate.StandardExe);
        }

        // ---------------------------------------------------------------- Aufbau

        Control Abschnitt(string titel)
        {
            Panel p = new Panel();
            p.BackColor = Design.Flaeche;
            p.Size = new Size(S(840), S(44));
            p.Margin = new Padding(0, S(14), 0, S(2));
            Panel linie = new Panel();
            linie.BackColor = Design.Linie;
            linie.SetBounds(0, 0, S(840), 1);
            p.Controls.Add(linie);
            Label l = Design.Text(titel, 17, Design.Tinte, true);
            l.Location = new Point(0, S(12));
            p.Controls.Add(l);
            return p;
        }

        TableLayoutPanel Raster()
        {
            TableLayoutPanel r = new TableLayoutPanel();
            r.ColumnCount = 4;
            r.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, S(130)));
            r.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, S(420)));
            r.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            r.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            r.AutoSize = true;
            r.BackColor = Design.Flaeche;
            r.Margin = new Padding(0);
            return r;
        }

        Label Wert(TableLayoutPanel r, int zeile, string name)
        {
            Label n = Design.Text(name, 14, Design.Gedaempft, false);
            n.Margin = new Padding(0, S(6), S(8), 0);
            r.Controls.Add(n, 0, zeile);
            Label w = Design.Text("…", 14, Design.Tinte, true);
            w.Margin = new Padding(0, S(6), 0, 0);
            w.MaximumSize = new Size(S(640), 0);
            r.Controls.Add(w, 1, zeile);
            r.SetColumnSpan(w, 3);
            return w;
        }

        TextBox OrdnerZeile(TableLayoutPanel r, int zeile, string name, Func<string> standard, string beschreibung)
        {
            Label n = Design.Text(name, 14, Design.Tinte, true);
            n.Margin = new Padding(0, S(14), S(8), 0);
            r.Controls.Add(n, 0, zeile);
            TextBox f = new TextBox();
            f.Font = Design.Schrift(14);
            f.Width = S(410);
            f.Margin = new Padding(0, S(12), S(8), 0);
            r.Controls.Add(f, 1, zeile);
            Knopf w = new Knopf("Wählen …", KnopfArt.Sekundaer);
            w.Margin = new Padding(0, S(8), S(8), 0);
            w.Click += delegate
            {
                using (FolderBrowserDialog d = new FolderBrowserDialog())
                {
                    d.Description = beschreibung;
                    d.ShowNewFolderButton = true;
                    if (Directory.Exists(f.Text)) d.SelectedPath = f.Text;
                    if (d.ShowDialog(this) == DialogResult.OK) f.Text = d.SelectedPath;
                }
            };
            r.Controls.Add(w, 2, zeile);
            Knopf s = new Knopf("Bisheriger Ordner", KnopfArt.Sekundaer);
            s.Margin = new Padding(0, S(8), 0, 0);
            s.Click += delegate { f.Text = standard(); };
            new ToolTip().SetToolTip(s, "Den Ordner der bisherigen Version eintragen");
            r.Controls.Add(s, 3, zeile);
            return f;
        }

        // ---------------------------------------------------------------- Anzeigen

        void Ui(MethodInvoker m)
        {
            try { if (IsHandleCreated && !IsDisposed) BeginInvoke(m); } catch { }
        }

        void Status(string text)
        {
            Ui(delegate { status.ForeColor = Design.Tinte; status.Text = text; });
        }

        void Sperren(bool an)
        {
            laeuft = an;
            llamaKnopf.Enabled = claudeKnopf.Enabled = suchen.Enabled = !an;
            llamaZipKnopf.Enabled = !an;
            starterKnopf.Enabled = !an;
            githubKnopf.Enabled = !an && starterNeueste.Length > 0;
            llamaOrdner.Enabled = claudeOrdner.Enabled = variante.Enabled = sichern.Enabled = !an;
        }

        // Installierte Versionen lesen, neueste abfragen (im Hintergrund)
        void Suchen()
        {
            if (laeuft) return;
            Sperren(true);
            status.ForeColor = Design.Gedaempft;
            status.Text = "Sucht nach Updates …";
            llamaInstalliert.Text = llamaNeu.Text = claudeInstalliert.Text = claudeNeu.Text = starterNeu.Text = "…";
            string lOrdner = konfig.Absolut(llamaOrdner.Text.Trim());
            string cExe = ClaudeExeImOrdner(konfig.Absolut(claudeOrdner.Text.Trim()));
            Thread th = new Thread(delegate()
            {
                string lText; string cv = "";
                string lCommit;
                int ln = LlamaUpdate.InstallierteNummer(lOrdner, out lText, out lCommit);
                string cuda;
                string lv = LlamaUpdate.VarianteImOrdner(lOrdner, out cuda);
                string passend = LlamaUpdate.VarianteAusHersteller(GewaehlterHersteller());
                LlamaRelease rel = null; string relFehler = null;
                try { rel = LlamaUpdate.Neueste(); } catch (Exception ex) { relFehler = ex.Message; }
                int? abstand = rel != null && ln == 0 ? LlamaUpdate.AenderungenSeit(lCommit, rel.Tag) : null;
                try { cv = ClaudeUpdate.Version(cExe); } catch { }
                string cn = ""; string cFehler = null;
                try { cn = ClaudeUpdate.Neueste(); } catch (Exception ex) { cFehler = ex.Message; }
                string sn = ""; string sFehler = null;
                try { sn = StarterGitHub.Neueste(); } catch (Exception ex) { sFehler = ex.Message; }
                Ui(delegate
                {
                    starterNeueste = sn;
                    starterNeu.Text = sn.Length > 0 ? sn + (StarterNeuer ? " · neu" : ClaudeUpdate.Vergleichen(sn, Hauptfenster.Version) == 0 ? " · aktuell" : " · installiert ist neuer") : "nicht abrufbar (" + sFehler + ")";
                    release = rel; llamaNummer = ln; llamaVariante = lv; cudaVorher = cuda; llamaAbstand = abstand;
                    claudeVersion = cv; claudeNeueste = cn;
                    llamaInstalliert.Text = lText + (lv.Length > 0 ? " · " + LlamaUpdate.VarianteText(lv) + (lv == "cuda" && cuda.Length > 0 ? " " + cuda : "") : "");
                    llamaNeu.Text = rel != null ? LlamaNeuText() : "nicht abrufbar (" + relFehler + ")";
                    claudeInstalliert.Text = cv.Length > 0 ? cv + (ClaudeUpdate.IstNpm(cExe) ? " · über npm installiert" : "") : (File.Exists(cExe) ? "vorhanden, Version unbekannt" : "nicht installiert");
                    claudeNeu.Text = cn.Length > 0 ? cn : "nicht abrufbar (" + cFehler + ")";
                    // Linux: Liegt noch Vulkan da, obwohl der NVIDIA-Treiber CUDA kann, CUDA vorschlagen (liest schneller ein).
                    // Nur einmal je Fenster, damit eine eigene Wahl stehen bleibt.
                    if (Plattform.IstLinux && !cudaVorgeschlagen && lv == "vulkan" && passend == "cuda" && Wahl.Lesen(variante) == "auto"
                        && rel != null && LlamaUpdate.DateienWaehlen(rel, "cuda", "").Count > 0)
                    {
                        cudaVorgeschlagen = true;
                        Wahl.Setzen(variante, "cuda");
                    }
                    Sperren(false);
                    KnoepfeBeschriften();
                    LlamaOrdnerPruefen();
                    ClaudeOrdnerPruefen();
                    StatusZusammenfassen();
                });
            });
            th.IsBackground = true;
            th.Start();
        }

        string ClaudeExeImOrdner(string ordner)
        {
            if (File.Exists(konfig.ClaudeExe) && Netz.GleicherOrdner(Path.GetDirectoryName(konfig.ClaudeExe), ordner)) return konfig.ClaudeExe;
            string exe = Path.Combine(ordner, Plattform.Claude);
            if (!File.Exists(exe) && !Plattform.IstLinux && File.Exists(Path.Combine(ordner, "claude.cmd"))) exe = Path.Combine(ordner, "claude.cmd");
            return exe;
        }

        // „b13046 vom 07.12.2026 · 12 Änderungen neuer“: macht Neueste und Installiert vergleichbar,
        // auch wenn llama-server keine Build-Nummer meldet
        string LlamaNeuText()
        {
            string t = release.Tag + (release.Datum > DateTime.MinValue.AddDays(1) ? " vom " + release.Datum.ToLocalTime().ToString("dd.MM.yyyy") : "");
            if (release.Nummer > 0 && llamaNummer > 0)
                return t + (release.Nummer > llamaNummer ? " · " + (release.Nummer - llamaNummer) + " Builds neuer" : release.Nummer == llamaNummer ? " · aktuell" : " · installiert ist neuer");
            if (llamaAbstand.HasValue)
                return t + (llamaAbstand.Value > 0 ? " · " + llamaAbstand.Value + " Änderungen neuer als installiert" : llamaAbstand.Value == 0 ? " · aktuell" : " · installiert ist neuer");
            if (llamaInstalliert.Text.StartsWith("nicht")) return t;
            return t + (LlamaNeuer ? " · neuer (nach Datum)" : " · wohl aktuell (nach Datum)");
        }

        bool LlamaNeuer
        {
            get
            {
                if (release == null) return false;
                if (release.Nummer > 0 && llamaNummer > 0) return release.Nummer > llamaNummer;
                if (llamaAbstand.HasValue) return llamaAbstand.Value > 0;
                // Versionsnummer nicht lesbar: neuer, wenn deutlich nach dem eigenen llama-server erschienen
                DateTime eigen = LlamaUpdate.ExeDatum(konfig.Absolut(llamaOrdner.Text.Trim()));
                return eigen > DateTime.MinValue.AddDays(1) && release.Datum > eigen.AddHours(12);
            }
        }
        bool StarterNeuer { get { return starterNeueste.Length > 0 && ClaudeUpdate.Vergleichen(starterNeueste, Hauptfenster.Version) > 0; } }
        bool ClaudeNeuer { get { return claudeNeueste.Length > 0 && claudeVersion.Length > 0 && ClaudeUpdate.Vergleichen(claudeNeueste, claudeVersion) > 0; } }

        void KnoepfeBeschriften()
        {
            bool llamaFehlt = llamaNummer == 0 && llamaInstalliert.Text.StartsWith("nicht");
            llamaKnopf.Text = llamaFehlt ? "llama.cpp installieren" : LlamaNeuer ? "llama.cpp aktualisieren" : "llama.cpp neu installieren";
            string vw = Wahl.Lesen(variante);
            bool wechsel = !llamaFehlt && llamaVariante.Length > 0 && vw != "auto" && vw != llamaVariante;
            if (wechsel) llamaKnopf.Text = "Auf " + LlamaUpdate.VarianteKurz(vw) + " umstellen";
            llamaKnopf.Art = llamaFehlt || LlamaNeuer || wechsel ? KnopfArt.Primaer : KnopfArt.Sekundaer;
            llamaKnopf.Enabled = !laeuft;
            claudeKnopf.Text = claudeVersion.Length == 0 && claudeInstalliert.Text.StartsWith("nicht") ? "Claude Code installieren"
                : ClaudeNeuer || claudeVersion.Length == 0 ? "Claude Code aktualisieren" : "Claude Code neu holen";
            claudeKnopf.Art = ClaudeNeuer || claudeVersion.Length == 0 ? KnopfArt.Primaer : KnopfArt.Sekundaer;
            githubKnopf.Text = StarterNeuer ? "Version " + starterNeueste + " installieren" : "Von GitHub neu installieren";
            githubKnopf.Art = StarterNeuer ? KnopfArt.Primaer : KnopfArt.Sekundaer;
            githubKnopf.Enabled = !laeuft && starterNeueste.Length > 0;
            llamaKnopf.Invalidate(); claudeKnopf.Invalidate(); githubKnopf.Invalidate();
            llamaKnopf.PerformLayout(); claudeKnopf.PerformLayout(); githubKnopf.PerformLayout();
        }

        void StatusZusammenfassen()
        {
            List<string> teile = new List<string>();
            if (LlamaNeuer) teile.Add("llama.cpp " + release.Tag);
            if (ClaudeNeuer) teile.Add("Claude Code " + claudeNeueste);
            if (StarterNeuer) teile.Add("Modell-Starter " + starterNeueste);
            if (teile.Count > 0) { status.ForeColor = Design.AkzentText; status.Text = "Neue Version verfügbar: " + string.Join(" und ", teile.ToArray()) + "."; }
            else if (release != null && claudeNeueste.Length > 0 && !llamaInstalliert.Text.StartsWith("nicht") && claudeVersion.Length > 0) { status.ForeColor = Design.Ok; status.Text = "Alles ist auf dem neuesten Stand."; }
            else { status.ForeColor = Design.Gedaempft; status.Text = ""; }
        }

        void LlamaOrdnerPruefen()
        {
            string ordner = konfig.Absolut(llamaOrdner.Text.Trim());
            string w = Wahl.Lesen(variante);
            string v = w == "auto" ? (llamaVariante.Length > 0 ? llamaVariante : LlamaUpdate.VarianteAusHersteller(GewaehlterHersteller())) : w;
            string text;
            if (konfig.LlamaAusLmStudio && Netz.GleicherOrdner(ordner, konfig.LlamaOrdner))
                text = "Das ist der Ordner von LM Studio. Besser einen eigenen Ordner wählen, LM Studio tauscht seine Dateien bei Updates selbst aus.";
            else if (File.Exists(Path.Combine(ordner, Plattform.LlamaServer)))
                text = Plattform.IstLinux
                    ? "Ersetzt llama-server und die Bibliotheken (lib*.so) in diesem Ordner, alte Bibliotheken der bisherigen Variante werden entfernt. Modelle und andere Dateien bleiben. "
                      + "Mit „Eigene Datei einspielen …“ lässt sich auch ein llama.cpp-Paket (.tar.gz oder .zip) vom Rechner wählen."
                    : "Ersetzt llama-server und die DLLs in diesem Ordner, alte DLLs der bisherigen Variante werden entfernt. Modelle und andere Dateien bleiben. "
                    + "Mit „Eigene ZIP-Datei einspielen …“ lässt sich auch eine llama.cpp-ZIP vom PC wählen, etwa ein eigener Build.";
            else if (Directory.Exists(ordner)) text = "Hier liegt noch kein llama-server. Die neue Version wird in diesen Ordner gelegt.";
            else text = "Der Ordner wird angelegt.";
            text += " Geladen wird: " + LlamaUpdate.VarianteText(v) + ".";
            if (Plattform.IstLinux && v == "cuda")
                text += NvidiaTreiber.CudaHoechstens == 0 ? " CUDA braucht den NVIDIA-Herstellertreiber ab Version 525, gefunden wurde keiner."
                    : llamaVariante == "vulkan" ? " CUDA liest lange Eingaben auf NVIDIA-Karten meist schneller ein als Vulkan. Der Download ist deutlich größer." : "";
            if (!Netz.GleicherOrdner(ordner, konfig.LlamaOrdner)) text += " Der Starter benutzt danach diesen Ordner.";
            llamaStatus.ForeColor = Design.Gedaempft;
            llamaStatus.Text = text;
        }

        void ClaudeOrdnerPruefen()
        {
            string ordner = konfig.Absolut(claudeOrdner.Text.Trim());
            string exe = ClaudeExeImOrdner(ordner);
            string standardOrdner = Path.GetDirectoryName(ClaudeUpdate.StandardExe);
            string text;
            if (ClaudeUpdate.IstNpm(exe) && File.Exists(exe)) text = "Über npm installiert: wird mit „npm install -g“ aktualisiert.";
            else if (Netz.GleicherOrdner(ordner, standardOrdner)) text = "Standardort des offiziellen Installers. Aktualisiert wird mit „claude update“.";
            else text = "Aktualisiert die Standard-Installation (" + standardOrdner + ") und kopiert " + Plattform.Claude + " danach in diesen Ordner.";
            if (!File.Exists(konfig.ClaudeExe) || !Netz.GleicherOrdner(ordner, Path.GetDirectoryName(konfig.ClaudeExe))) text += " Der Starter benutzt danach diesen Ordner.";
            claudeStatus.ForeColor = Design.Gedaempft;
            claudeStatus.Text = text;
        }

        string GewaehlterHersteller()
        {
            string w = konfig.Grafikkarte;
            return string.IsNullOrEmpty(w) || w == "auto" ? GrafikInfo.AutoHersteller() : w;
        }

        // ---------------------------------------------------------------- llama.cpp installieren

        void LlamaStarten()
        {
            if (laeuft) return;
            if (release == null) { Hinweisfenster.Show(this, "Die neueste Version konnte nicht abgefragt werden. Bitte „Erneut suchen“ drücken.", Text, MessageBoxButtons.OK, MessageBoxIcon.Warning); return; }
            string ziel = konfig.Absolut(llamaOrdner.Text.Trim());
            if (ziel.Length == 0) return;
            string w = Wahl.Lesen(variante);
            string v = w == "auto" ? (llamaVariante.Length > 0 ? llamaVariante : LlamaUpdate.VarianteAusHersteller(GewaehlterHersteller())) : w;
            if (LlamaUpdate.DateienWaehlen(release, v, cudaVorher).Count == 0)
            {
                Hinweisfenster.Show(this, "In " + release.Tag + " gibt es keine " + LlamaUpdate.SystemName + "-Datei für " + LlamaUpdate.VarianteText(v) + ". Bitte eine andere Variante wählen.", Text, MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            if (!ServerFreigeben(ziel)) return;

            bool sicher = sichern.Checked;
            Sperren(true);
            Status("Lädt llama.cpp " + release.Tag + " …");
            LlamaRelease rel = release;
            string cuda = cudaVorher;
            LlamaImHintergrund(ziel, delegate(out string meldung) { return LlamaUpdate.Installieren(rel, v, cuda, ziel, sicher, Status, out meldung); });
        }

        delegate bool LlamaArbeit(out string meldung);

        // Eigene llama.cpp-ZIP(s) vom PC wählen und wie einen Download einspielen
        void LlamaZipEinspielen()
        {
            if (laeuft) return;
            string ziel = konfig.Absolut(llamaOrdner.Text.Trim());
            if (ziel.Length == 0) return;
            string[] zips;
            using (OpenFileDialog d = new OpenFileDialog())
            {
                d.Title = Plattform.IstLinux ? "llama.cpp-Paket wählen (.tar.gz oder .zip)" : "llama.cpp-ZIP wählen (bei CUDA auch die cudart-ZIP dazu markieren)";
                d.Filter = Plattform.IstLinux ? "llama.cpp für Linux (*.tar.gz, *.zip)|*.tar.gz;*.tgz;*.zip|Alle Dateien|*" : "llama.cpp für Windows (*.zip)|*.zip";
                d.Multiselect = true;
                string downloads = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads");
                if (Directory.Exists(downloads)) d.InitialDirectory = downloads;
                if (d.ShowDialog(this) != DialogResult.OK) return;
                zips = d.FileNames;
            }
            if (zips == null || zips.Length == 0) return;
            if (!ServerFreigeben(ziel)) return;

            bool sicher = sichern.Checked;
            Sperren(true);
            Status("Spielt " + Path.GetFileName(zips[0]) + (zips.Length > 1 ? " und " + (zips.Length - 1) + " weitere" : "") + " ein …");
            LlamaImHintergrund(ziel, delegate(out string meldung) { return LlamaUpdate.AusZipInstallieren(zips, ziel, sicher, Status, out meldung); });
        }

        // Laufende Server sperren die Dateien: Server des Starters und fremde llama-server aus dem Ordner beenden
        bool ServerFreigeben(string ziel)
        {
            if (serverLaeuft != null && serverLaeuft())
            {
                if (Hinweisfenster.Show(this, "Der Server läuft noch und muss für das Update beendet werden.\n\nJetzt beenden?", Text,
                    MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return false;
                if (serverStoppen != null) serverStoppen();
                for (int i = 0; i < 40 && serverLaeuft(); i++) { Application.DoEvents(); Thread.Sleep(100); }
            }
            Process[] andere = AndereServerImOrdner(ziel);
            if (andere.Length > 0)
            {
                if (Hinweisfenster.Show(this, "Aus diesem Ordner läuft noch " + (andere.Length == 1 ? "ein llama-server" : andere.Length + " llama-server")
                    + ", die nicht vom Starter gestartet wurden.\n\nBeenden und weitermachen?", Text, MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return false;
                foreach (Process p in andere) { try { p.Kill(); p.WaitForExit(5000); } catch { } }
            }
            return true;
        }

        void LlamaImHintergrund(string ziel, LlamaArbeit arbeit)
        {
            Thread th = new Thread(delegate()
            {
                bool ok; string meldung;
                try { ok = arbeit(out meldung); }
                catch (Exception ex) { ok = false; meldung = ex.Message; }
                Ui(delegate
                {
                    Sperren(false);
                    if (ok)
                    {
                        Geaendert = true;
                        if (!Netz.GleicherOrdner(ziel, konfig.LlamaOrdner) || !Konfiguration.IstAuto(konfig.Eintraege["llama_ordner"]))
                            konfig.Eintraege["llama_ordner"] = konfig.FuerIni(ziel);
                        konfig.PfadeBestimmen();
                        try { konfig.Speichern(); } catch { }
                        Hinweisfenster.Show(this, meldung, Text, MessageBoxButtons.OK, MessageBoxIcon.Information);
                    }
                    else if (Hinweisfenster.Show(this, meldung + "\n\nDownload-Seite im Browser öffnen?", Text, MessageBoxButtons.YesNo, MessageBoxIcon.Warning) == DialogResult.Yes)
                    {
                        try { Plattform.Oeffnen(LlamaUpdate.GitHubSeite); } catch { }
                    }
                    Suchen();
                });
            });
            th.IsBackground = true;
            th.Start();
        }

        // ---------------------------------------------------------------- Modell-Starter aus ZIP

        // Diese Dateien und Ordner gehören dem Benutzer und werden nie überschrieben
        static readonly string[] Behalten = { "starter.ini", "freigaben.ini", "zustand.ini", "profile", "logs", "benchmarks", "src-alt", "llama", "llama-alt", "templates", "nachschlagewerk", "strata.ini", "chats", "searxng", "projekte.ini", "uebergabe.ini", "netz.ini", "unsloth.ini" };

        void StarterEinspielen()
        {
            if (laeuft) return;
            string zip;
            using (OpenFileDialog d = new OpenFileDialog())
            {
                d.Title = "Neue Version des Modell-Starters wählen";
                d.Filter = Plattform.IstLinux ? "Modell-Starter (*.zip, *.tar.gz)|*.zip;*.tar.gz;*.tgz" : "Modell-Starter (*.zip)|*.zip";
                string downloads = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads");
                if (Directory.Exists(downloads)) d.InitialDirectory = downloads;
                if (d.ShowDialog(this) != DialogResult.OK) return;
                zip = d.FileName;
            }
            Einspielen(zip, false);
        }

        // neueste Fassung von GitHub laden und einspielen
        void GitHubEinspielen()
        {
            if (laeuft || starterNeueste.Length == 0) return;
            string zip = Path.Combine(Path.GetTempPath(), "modell-starter-github.zip");
            string v = starterNeueste;
            Sperren(true);
            Status("Lädt Modell-Starter " + v + " von GitHub …");
            Thread th = new Thread(delegate()
            {
                string fehler = null;
                try { Netz.Herunterladen(StarterGitHub.ZipUrl, zip, "Modell-Starter " + v, Status); }
                catch (Exception ex) { fehler = ex.Message; }
                Ui(delegate
                {
                    Sperren(false);
                    KnoepfeBeschriften();
                    if (fehler != null)
                    {
                        try { File.Delete(zip); } catch { }
                        status.ForeColor = Design.Schlecht;
                        status.Text = "Download hat nicht geklappt: " + fehler;
                        return;
                    }
                    status.Text = "";
                    Einspielen(zip, true);
                });
            });
            th.IsBackground = true;
            th.Start();
        }

        // geladen = die ZIP-Datei hat der Starter selbst heruntergeladen und löscht sie danach wieder
        void Einspielen(string zip, bool geladen)
        {
            string zwischen = Path.Combine(Path.GetTempPath(), "modell-starter-neu");
            string quelle = null, version = "?";
            Cursor = Cursors.WaitCursor;
            try
            {
                if (Directory.Exists(zwischen)) Directory.Delete(zwischen, true);
                Directory.CreateDirectory(zwischen);
                if (!Netz.Entpacken(zip, zwischen)) throw new Exception("Die ZIP-Datei ließ sich nicht entpacken.");
                if (IstStarterQuelle(zwischen)) quelle = zwischen;
                if (quelle == null)
                    foreach (string dir in Directory.GetDirectories(zwischen, "*", SearchOption.AllDirectories))
                        if (IstStarterQuelle(dir)) { quelle = dir; break; }
                if (quelle == null) throw new Exception("In der ZIP-Datei fehlt der Ordner „starter“ mit build.cmd und src.");
                Match v = Regex.Match(File.ReadAllText(Path.Combine(quelle, "src", "Hauptfenster.cs"), Encoding.UTF8), @"Version\s*=\s*""([^""]+)""");
                if (v.Success) version = v.Groups[1].Value;
            }
            catch (Exception ex)
            {
                Cursor = Cursors.Default;
                Wegraeumen(zwischen, geladen ? zip : null);
                Hinweisfenster.Show(this, ex.Message, Text, MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }
            Cursor = Cursors.Default;

            if (Hinweisfenster.Show(this, "Version " + version + " einspielen? Installiert ist " + Hauptfenster.Version + ".\n\n"
                + "Der Starter schließt sich, baut die neue Version mit " + (Plattform.IstLinux ? "build.sh" : "build.cmd") + " und startet sie wieder. Ein laufender Server und die Claude-Code-Sitzungen "
                + "laufen dabei weiter, die neue Version übernimmt sie. "
                + "Deine Einstellungen, Freigaben, Profile, Benchmarks und Logs bleiben. Klappt alles, werden die entpackten Dateien"
                + (geladen ? ", der Download" : "") + " und die Sicherung der alten Quelle (src-alt) danach gelöscht.",
                Text, MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) { Wegraeumen(zwischen, geladen ? zip : null); return; }

            string ziel = konfig.ProgrammOrdner;
            try
            {
                // alte Quelle sichern (kopieren; ersetzt wird erst, wenn der Starter zu ist)
                string src = Path.Combine(ziel, "src"), alt = Path.Combine(ziel, "src-alt");
                if (Directory.Exists(src))
                {
                    if (Directory.Exists(alt)) Directory.Delete(alt, true);
                    Kopieren(src, alt, false);
                }
            }
            catch (Exception ex)
            {
                Hinweisfenster.Show(this, "Die bisherige Quelle ließ sich nicht sichern: " + ex.Message + "\n\nEs wurde nichts verändert.", Text, MessageBoxButtons.OK, MessageBoxIcon.Error);
                return;
            }

            if (Plattform.IstLinux) { LinuxEinspielen(quelle, zwischen, geladen ? zip : null, version, ziel); return; }

            // Skript: wartet, bis dieser Starter zu ist (dann ist keine Datei mehr gesperrt), kopiert die neuen Dateien,
            // baut neu und startet die neue Version. Eigene Dateien (Behalten) werden nie überschrieben.
            string skript = Path.Combine(Path.GetTempPath(), "modell-starter-neu-bauen.cmd");
            int pid = Process.GetCurrentProcess().Id;
            List<string> xf = new List<string>(), xd = new List<string>();
            foreach (string b in Behalten)
            {
                if (b.Contains(".")) xf.Add(b);                          // Dateien (nur ganz oben vorhanden)
                else xd.Add("\"" + Path.Combine(quelle, b) + "\"");    // Ordner
            }
            xf.Add("ModellStarter.exe");
            xf.Add(".gitignore"); xf.Add(".gitattributes"); xf.Add("README.md");
            xd.Add("\"" + Path.Combine(quelle, ".github") + "\"");
            StringBuilder sb = new StringBuilder();
            sb.Append("@echo off\r\nchcp 65001 >nul\r\ntitle Modell-Starter wird aktualisiert\r\n");
            sb.Append("echo Warte, bis der Modell-Starter geschlossen ist ...\r\n");
            // höchstens etwa 30 Sekunden warten, dann hart beenden (z. B. wenn eine Rückfrage offen blieb);
            // nur den Starter selbst (ohne /T), damit Server und Claude-Code-Sitzungen weiterlaufen
            sb.Append("set /a runde=0\r\n");
            sb.Append(":warten\r\ntasklist /fi \"PID eq " + pid + "\" 2>nul | find \"" + pid + "\" >nul || goto zu\r\n");
            sb.Append("set /a runde+=1\r\nif %runde% geq 30 (echo Der Starter reagiert nicht, er wird beendet ... & taskkill /F /PID " + pid + " >nul 2>nul & ping -n 3 127.0.0.1 >nul & goto zu)\r\n");
            sb.Append("ping -n 2 127.0.0.1 >nul\r\ngoto warten\r\n:zu\r\n");
            // weitere offene Starter-Fenster (zweites Fenster, alte Version) sperren die exe ebenfalls
            sb.Append("tasklist /fi \"IMAGENAME eq ModellStarter.exe\" 2>nul | find /i \"ModellStarter.exe\" >nul && (echo Ein weiteres Starter-Fenster ist noch offen, es wird beendet ... & taskkill /F /IM ModellStarter.exe >nul 2>nul & ping -n 3 127.0.0.1 >nul)\r\n");
            sb.Append("ping -n 2 127.0.0.1 >nul\r\n");
            sb.Append("cd /d \"" + ziel + "\"\r\necho Kopiert Version " + version + " ...\r\n");
            sb.Append("if exist src\\*.cs del /q src\\*.cs\r\n");
            sb.Append("robocopy \"" + quelle + "\" \"" + ziel + "\" /E /R:5 /W:1 /NFL /NDL /NJH /NP /XF " + string.Join(" ", xf.ToArray())
                + " /XD " + string.Join(" ", xd.ToArray()) + "\r\n");
            sb.Append("if errorlevel 8 goto kopierfehler\r\n");
            sb.Append("echo Baut Version " + version + " ...\r\n");
            sb.Append("call build.cmd < nul\r\nif errorlevel 1 goto fehler\r\n");
            // aufräumen: nur, was das Update selbst angelegt hat
            sb.Append("echo Raeumt auf ...\r\n");
            sb.Append("rd /s /q \"" + zwischen + "\" 2>nul\r\n");
            if (geladen) sb.Append("del /q \"" + zip + "\" 2>nul\r\n");
            sb.Append("rd /s /q \"" + Path.Combine(ziel, "src-alt") + "\" 2>nul\r\n");
            sb.Append("for %%D in (ModellStarter websuche nachschlagewerk) do if exist \"%%D.exe.alt\" del /q \"%%D.exe.alt\" >nul 2>nul\r\n");
            sb.Append("start \"\" \"" + Path.Combine(ziel, "ModellStarter.exe") + "\"\r\n");
            sb.Append("(goto) 2>nul & del \"%~f0\"\r\n");
            sb.Append(":kopierfehler\r\necho.\r\necho Kopieren hat nicht geklappt. Die bisherige Quelle liegt in src-alt.\r\n");
            sb.Append("echo Die neue Version liegt entpackt in " + quelle + "\r\n");
            sb.Append("echo Bitte dieses Fenster abfotografieren und an Claude schicken.\r\npause\r\nexit /b 1\r\n");
            sb.Append(":fehler\r\necho.\r\necho Das Bauen hat nicht geklappt. Die bisherige Quelle liegt in src-alt.\r\n");
            sb.Append("echo Bitte dieses Fenster abfotografieren und an Claude schicken.\r\npause\r\n");
            File.WriteAllText(skript, sb.ToString(), new UTF8Encoding(false));
            try
            {
                ProcessStartInfo psi = new ProcessStartInfo("cmd.exe", "/c \"" + skript + "\"");
                psi.UseShellExecute = true;
                Process.Start(psi);
            }
            catch (Exception ex)
            {
                Hinweisfenster.Show(this, "Das Einspielen ließ sich nicht starten (" + ex.Message
                    + ").\n\nDie neue Version liegt entpackt in " + quelle + ". Bitte den Starter schließen, den Inhalt in den Starter-Ordner kopieren und build.cmd doppelklicken.", Text, MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }
            NeustartGewuenscht = true;
            Close();
        }

        // Linux: dasselbe als Bash-Skript in einem Terminalfenster. Dateien sind hier nicht gesperrt, gewartet wird
        // trotzdem, damit die neue Version erst startet, wenn die alte zu ist.
        void LinuxEinspielen(string quelle, string zwischen, string zip, string version, string ziel)
        {
            int pid = Process.GetCurrentProcess().Id;
            StringBuilder sb = new StringBuilder();
            sb.Append("echo \"Warte, bis der Modell-Starter geschlossen ist ...\"\n");
            sb.Append("for i in $(seq 30); do kill -0 " + pid + " 2>/dev/null || break; sleep 1; done\n");
            sb.Append("kill -9 " + pid + " 2>/dev/null\n");
            sb.Append("cd " + Plattform.Zitat(ziel) + " || exit 1\n");
            sb.Append("echo \"Kopiert Version " + version + " ...\"\n");
            sb.Append("rm -f src/*.cs\n");
            List<string> aus = new List<string>(Behalten);
            aus.AddRange(new string[] { "ModellStarter.exe", ".gitignore", ".gitattributes", "README.md", ".github" });
            sb.Append("behalten=\" " + string.Join(" ", aus.ToArray()) + " \"\n");
            sb.Append("shopt -s dotglob\n");
            sb.Append("for e in " + Plattform.Zitat(quelle) + "/*; do\n");
            sb.Append("  n=\"$(basename \"$e\")\"\n");
            sb.Append("  case \"$behalten\" in *\" $n \"*) [ -e \"$n\" ] && continue ;; esac\n");
            sb.Append("  cp -a \"$e\" . || { echo; echo \"Kopieren hat nicht geklappt. Die bisherige Quelle liegt in src-alt.\"; exit 1; }\n");
            sb.Append("done\n");
            sb.Append("chmod +x *.sh werkzeuge/*.sh 2>/dev/null\n");
            sb.Append("echo \"Baut Version " + version + " ...\"\n");
            sb.Append("bash build.sh --ohne-pause || { echo; echo \"Das Bauen hat nicht geklappt. Die bisherige Quelle liegt in src-alt.\"; echo \"Bitte dieses Fenster abfotografieren und an Claude schicken.\"; exit 1; }\n");
            sb.Append("echo \"Räumt auf ...\"\n");
            sb.Append("rm -rf " + Plattform.Zitat(zwischen) + "\n");
            if (zip != null) sb.Append("rm -f " + Plattform.Zitat(zip) + "\n");
            sb.Append("rm -rf src-alt\n");
            sb.Append("setsid nohup bash ./starter.sh >/dev/null 2>&1 < /dev/null &\n");
            sb.Append("sleep 2\n");
            if (Plattform.ImTerminal("Modell-Starter wird aktualisiert", sb.ToString(), ziel, false, 0) == -2)
            {
                Hinweisfenster.Show(this, "Kein Terminalprogramm gefunden. Die neue Version liegt entpackt in " + quelle
                    + ".\n\nBitte den Starter schließen, den Inhalt in den Starter-Ordner kopieren und build.sh ausführen.", Text, MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }
            NeustartGewuenscht = true;
            Close();
        }

        static void Wegraeumen(string zwischen, string zip)
        {
            try { if (Directory.Exists(zwischen)) Directory.Delete(zwischen, true); } catch { }
            if (zip != null) try { File.Delete(zip); } catch { }
        }

        static bool IstStarterQuelle(string ordner)
        {
            return File.Exists(Path.Combine(ordner, "build.cmd")) && File.Exists(Path.Combine(ordner, "src", "Hauptfenster.cs"));
        }

        static void Kopieren(string quelle, string ziel, bool oberste)
        {
            Directory.CreateDirectory(ziel);
            foreach (string f in Directory.GetFiles(quelle))
            {
                string n = Path.GetFileName(f);
                if (oberste && Array.IndexOf(Behalten, n.ToLowerInvariant()) >= 0 && File.Exists(Path.Combine(ziel, n))) continue;
                if (n.Equals("ModellStarter.exe", StringComparison.OrdinalIgnoreCase)) continue;   // läuft gerade, wird neu gebaut
                File.Copy(f, Path.Combine(ziel, n), true);
            }
            foreach (string d in Directory.GetDirectories(quelle))
            {
                string n = Path.GetFileName(d);
                if (oberste && Array.IndexOf(Behalten, n.ToLowerInvariant()) >= 0) continue;
                Kopieren(d, Path.Combine(ziel, n), false);
            }
        }

        static Process[] AndereServerImOrdner(string ordner)
        {
            List<Process> r = new List<Process>();
            try
            {
                foreach (Process p in Process.GetProcessesByName("llama-server"))
                {
                    string pfad = null;
                    try { pfad = p.MainModule.FileName; } catch { }
                    if (pfad == null || Netz.GleicherOrdner(Path.GetDirectoryName(pfad), ordner)) r.Add(p);
                }
            }
            catch { }
            return r.ToArray();
        }

        // ---------------------------------------------------------------- Claude Code

        void ClaudeStarten()
        {
            if (laeuft) return;
            string ziel = konfig.Absolut(claudeOrdner.Text.Trim());
            if (ziel.Length == 0) return;
            string bisher = ClaudeExeImOrdner(ziel);
            if (!File.Exists(bisher)) bisher = konfig.ClaudeExe;
            Sperren(true);
            Status("Claude Code wird aktualisiert …");
            string programmOrdner = konfig.ProgrammOrdner;
            Thread th = new Thread(delegate()
            {
                bool ok; string meldung, neueExe;
                try { ok = ClaudeUpdate.Aktualisieren(bisher, ziel, programmOrdner, Status, out neueExe, out meldung); }
                catch (Exception ex) { ok = false; meldung = ex.Message; neueExe = null; }
                string version = ok ? ClaudeUpdate.Version(neueExe) : "";
                Ui(delegate
                {
                    Sperren(false);
                    if (ok)
                    {
                        Geaendert = true;
                        if (!File.Exists(konfig.ClaudeExe) || !Netz.GleicherOrdner(Path.GetDirectoryName(konfig.ClaudeExe), Path.GetDirectoryName(neueExe)))
                            konfig.Eintraege["claude_exe"] = konfig.FuerIni(neueExe);
                        konfig.PfadeBestimmen();
                        try { konfig.Speichern(); } catch { }
                        Hinweisfenster.Show(this, meldung + (version.Length > 0 ? "\n\nVersion " + version : ""), Text, MessageBoxButtons.OK, MessageBoxIcon.Information);
                    }
                    else if (Hinweisfenster.Show(this, meldung + "\n\nAnleitung im Browser öffnen?", Text, MessageBoxButtons.YesNo, MessageBoxIcon.Warning) == DialogResult.Yes)
                    {
                        try { Plattform.Oeffnen(ClaudeUpdate.Seite); } catch { }
                    }
                    Suchen();
                });
            });
            th.IsBackground = true;
            th.Start();
        }
    }
}

// ProgrammSuche.cs
// Sucht bekannte Entwicklerprogramme auf dem Rechner (Android SDK, Android Studio, Java, Gradle,
// .NET, CMake, VS Code, Rust, Go, ffmpeg, Poppler) und die Programme der festen Liste (Git, Python, Node.js).
// Gesucht wird im Suchpfad (PATH), über Umgebungsvariablen (ANDROID_HOME, JAVA_HOME) und an den
// üblichen Installationsorten. Zusätzlich kann ein Ordner von Hand gewählt werden.
// Die Ordner gefundener Programme gibt der Starter Claude Code beim Start im PATH mit.

using System;
using System.Collections.Generic;
using System.IO;

namespace ModellStarter
{
    class GesuchtesProgramm
    {
        public string Schluessel, Name, Erklaerung;
        public string[] Dateien;      // Dateinamen ohne Pfad (für Suchpfad und Ordnersuche)
        public string[] Regeln;       // Bash-Regeln für die Freigabe
        public string Fest;           // Schlüssel der festen Programmzeile (Git, Python, Node) oder null
        public bool OhnePfad;         // nur Freigabe, kein Ordner für PATH (gradlew liegt im Projekt)
        public Func<List<string>> Orte;

        public GesuchtesProgramm(string schluessel, string name, string erklaerung, string[] dateien, string[] regeln, Func<List<string>> orte)
        {
            Schluessel = schluessel; Name = name; Erklaerung = erklaerung; Dateien = dateien; Regeln = regeln; Orte = orte;
        }
    }

    static class ProgrammSuche
    {
        static string Pf { get { return Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles); } }
        static string Lad { get { return Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData); } }
        static string Home { get { return Environment.GetFolderPath(Environment.SpecialFolder.UserProfile); } }

        static string E(string n) { return Plattform.IstLinux ? n : n + ".exe"; }

        static string[] Namen(params string[] n)
        {
            // unter Windows auch .exe/.cmd/.bat zulassen
            List<string> r = new List<string>();
            foreach (string x in n)
            {
                if (Plattform.IstLinux) { if (!x.Contains(".") || x.EndsWith(".sh")) r.Add(x); }
                else if (x.Contains(".")) r.Add(x);
                else { r.Add(x + ".exe"); r.Add(x + ".cmd"); r.Add(x + ".bat"); }
            }
            return r.ToArray();
        }

        public static List<string> SdkOrdner()
        {
            List<string> r = new List<string>();
            foreach (string v in new string[] { "ANDROID_HOME", "ANDROID_SDK_ROOT" })
            {
                string w = Environment.GetEnvironmentVariable(v);
                if (!string.IsNullOrEmpty(w)) r.Add(w);
            }
            r.Add(Path.Combine(Lad, "Android", "Sdk"));
            r.Add(Path.Combine(Home, "Android", "Sdk"));
            r.Add(Path.Combine(Home, "AppData", "Local", "Android", "Sdk"));
            return r;
        }

        static List<string> StudioOrdner()
        {
            List<string> r = new List<string>();
            r.Add(Path.Combine(Pf, "Android", "Android Studio"));
            r.Add(Path.Combine(Lad, "Programs", "Android Studio"));
            r.Add("/opt/android-studio");
            r.Add(Path.Combine(Home, "android-studio"));
            return r;
        }

        static List<string> Unterordner(string ordner, string muster, params string[] danach)
        {
            List<string> r = new List<string>();
            try
            {
                if (Directory.Exists(ordner))
                    foreach (string d in Directory.GetDirectories(ordner, muster))
                    {
                        string p = d;
                        foreach (string t in danach) p = Path.Combine(p, t);
                        r.Add(p);
                    }
            }
            catch { }
            r.Sort(); r.Reverse();   // höhere Versionen zuerst
            return r;
        }

        public static readonly GesuchtesProgramm[] Katalog =
        {
            new GesuchtesProgramm("g_adb", "Android: adb", "Geräte und Emulator steuern, Apps installieren (Android SDK, platform-tools).",
                Namen("adb"), new string[] { "Bash(adb *)" },
                delegate { List<string> r = new List<string>(); foreach (string s in SdkOrdner()) r.Add(Path.Combine(s, "platform-tools", E("adb"))); return r; }),
            new GesuchtesProgramm("g_emulator", "Android: Emulator", "Virtuelle Android-Geräte starten.",
                Namen("emulator"), new string[] { "Bash(emulator *)" },
                delegate { List<string> r = new List<string>(); foreach (string s in SdkOrdner()) r.Add(Path.Combine(s, "emulator", E("emulator"))); return r; }),
            new GesuchtesProgramm("g_sdkmanager", "Android: sdkmanager", "SDK-Pakete installieren (lädt aus dem Internet).",
                Namen("sdkmanager.bat", "sdkmanager"), new string[] { "Bash(sdkmanager *)" },
                delegate
                {
                    List<string> r = new List<string>();
                    foreach (string s in SdkOrdner())
                    {
                        r.Add(Path.Combine(s, "cmdline-tools", "latest", "bin", Plattform.IstLinux ? "sdkmanager" : "sdkmanager.bat"));
                        r.AddRange(Unterordner(Path.Combine(s, "cmdline-tools"), "*", "bin", Plattform.IstLinux ? "sdkmanager" : "sdkmanager.bat"));
                    }
                    return r;
                }),
            new GesuchtesProgramm("g_gradlew", "Android: Gradle-Wrapper", "Apps bauen mit gradlew im Projektordner (gradlew assembleDebug …). Wird angeboten, wenn Android Studio oder das SDK da ist.",
                new string[0], new string[] { "Bash(./gradlew *)", "Bash(gradlew *)", "Bash(gradlew.bat *)", "Bash(.\\gradlew.bat *)" },
                delegate
                {
                    List<string> r = new List<string>();
                    foreach (string s in StudioOrdner()) r.Add(Path.Combine(s, "bin", Plattform.IstLinux ? "studio.sh" : "studio64.exe"));
                    foreach (string s in SdkOrdner()) r.Add(Path.Combine(s, "platform-tools", E("adb")));
                    return r;
                }) { OhnePfad = true },
            new GesuchtesProgramm("g_studio", "Android Studio", "Die Entwicklungsumgebung selbst. Ihr Java (jbr) wird für Gradle als JAVA_HOME mitgegeben.",
                Namen("studio64.exe", "studio.sh"), new string[] { "Bash(studio64 *)", "Bash(studio.sh *)" },
                delegate { List<string> r = new List<string>(); foreach (string s in StudioOrdner()) r.Add(Path.Combine(s, "bin", Plattform.IstLinux ? "studio.sh" : "studio64.exe")); return r; }),
            new GesuchtesProgramm("g_java", "Java", "java und javac (JDK), z. B. von Android Studio, Adoptium oder Oracle.",
                Namen("java"), new string[] { "Bash(java *)", "Bash(javac *)" },
                delegate
                {
                    List<string> r = new List<string>();
                    string jh = Environment.GetEnvironmentVariable("JAVA_HOME");
                    if (!string.IsNullOrEmpty(jh)) r.Add(Path.Combine(jh, "bin", E("java")));
                    string imPfad = Plattform.ImSuchpfad(E("java"));
                    if (imPfad != null && imPfad.IndexOf("Oracle\\Java\\javapath", StringComparison.OrdinalIgnoreCase) < 0) r.Add(imPfad);
                    foreach (string s in StudioOrdner()) r.Add(Path.Combine(s, "jbr", "bin", E("java")));
                    foreach (string h in new string[] { "Java", "Eclipse Adoptium", "Microsoft", "Zulu", "Amazon Corretto" })
                        r.AddRange(Unterordner(Path.Combine(Pf, h), "*", "bin", E("java")));
                    r.AddRange(Unterordner("/usr/lib/jvm", "*", "bin", "java"));
                    return r;
                }),
            new GesuchtesProgramm("g_gradle", "Gradle", "Gradle ohne Wrapper (falls installiert).",
                Namen("gradle"), new string[] { "Bash(gradle *)" }, delegate { return new List<string>(); }),
            new GesuchtesProgramm("g_dotnet", ".NET", "dotnet build, dotnet run …",
                Namen("dotnet"), new string[] { "Bash(dotnet *)" },
                delegate { List<string> r = new List<string>(); r.Add(Path.Combine(Pf, "dotnet", E("dotnet"))); r.Add(Path.Combine(Home, ".dotnet", E("dotnet"))); return r; }),
            new GesuchtesProgramm("g_cmake", "CMake", "C/C++-Projekte bauen.",
                Namen("cmake"), new string[] { "Bash(cmake *)" },
                delegate { List<string> r = new List<string>(); r.Add(Path.Combine(Pf, "CMake", "bin", E("cmake"))); return r; }),
            new GesuchtesProgramm("g_code", "Visual Studio Code", "Dateien in VS Code öffnen (code datei.txt).",
                Namen("code.cmd", "code"), new string[] { "Bash(code *)" },
                delegate
                {
                    List<string> r = new List<string>();
                    r.Add(Path.Combine(Lad, "Programs", "Microsoft VS Code", "bin", "code.cmd"));
                    r.Add(Path.Combine(Pf, "Microsoft VS Code", "bin", "code.cmd"));
                    return r;
                }),
            new GesuchtesProgramm("g_cargo", "Rust (cargo)", "Rust-Projekte bauen und starten.",
                Namen("cargo"), new string[] { "Bash(cargo *)", "Bash(rustc *)" },
                delegate { List<string> r = new List<string>(); r.Add(Path.Combine(Home, ".cargo", "bin", E("cargo"))); return r; }),
            new GesuchtesProgramm("g_go", "Go", "Go-Programme bauen und starten.",
                Namen("go"), new string[] { "Bash(go *)" },
                delegate { List<string> r = new List<string>(); r.Add(Path.Combine(Pf, "Go", "bin", E("go"))); r.Add("/usr/local/go/bin/go"); return r; }),
            new GesuchtesProgramm("g_ffmpeg", "ffmpeg", "Videos und Ton umwandeln.",
                Namen("ffmpeg"), new string[] { "Bash(ffmpeg *)" }, delegate { return new List<string>(); }),
            new GesuchtesProgramm("g_poppler", "Poppler (PDF-Werkzeuge)", "PDFs umwandeln: pdftotext (Text), pdftohtml (HTML mit Gestaltung), pdftoppm (Seiten als Bilder), pdfinfo, pdfimages, pdfunite, pdfseparate. "
                + "Wird im Reiter Gedächtnis unter „Nachschlagewerk“ mit „PDF-Werkzeug installieren“ nach werkzeuge\\poppler geladen.",
                Namen("pdftotext"), new string[] { "Bash(pdftotext *)", "Bash(pdftohtml *)", "Bash(pdftoppm *)", "Bash(pdftocairo *)", "Bash(pdfinfo *)",
                    "Bash(pdfimages *)", "Bash(pdffonts *)", "Bash(pdfunite *)", "Bash(pdfseparate *)", "Bash(pdfattach *)", "Bash(pdfdetach *)" },
                delegate
                {
                    List<string> r = new List<string>();
                    string p = Bibliothek.PdftotextFinden(AppDomain.CurrentDomain.BaseDirectory.TrimEnd('\\', '/'));
                    if (p != null) r.Add(p);
                    return r;
                }),

            // Programme der festen Liste: nur der Ordner für PATH, die Stufe steht oben
            new GesuchtesProgramm("g_git", "Git", "", Namen("git"), new string[0],
                delegate { List<string> r = new List<string>(); r.Add(Path.Combine(Pf, "Git", "cmd", E("git"))); r.Add(Path.Combine(Lad, "Programs", "Git", "cmd", E("git"))); return r; }) { Fest = "p_git" },
            new GesuchtesProgramm("g_python", "Python", "", Namen("python"), new string[0],
                delegate { List<string> r = new List<string>(); string p = Aufgabenpaket.PythonFinden(); if (p != null && Path.IsPathRooted(p)) r.Add(p); r.AddRange(Unterordner(Path.Combine(Lad, "Programs", "Python"), "Python3*", E("python"))); return r; }) { Fest = "p_python" },
            new GesuchtesProgramm("g_node", "Node.js", "", Namen("node"), new string[0],
                delegate { List<string> r = new List<string>(); r.Add(Path.Combine(Pf, "nodejs", E("node"))); return r; }) { Fest = "p_node" },
        };

        // Sucht alle Programme; Ergebnis: Schlüssel -> vollständiger Pfad
        public static Dictionary<string, string> Suchen()
        {
            Dictionary<string, string> r = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (GesuchtesProgramm p in Katalog)
            {
                string gefunden = null;
                try
                {
                    foreach (string ort in p.Orte()) if (File.Exists(ort)) { gefunden = ort; break; }
                    if (gefunden == null)
                        foreach (string d in p.Dateien) { string s = Plattform.ImSuchpfad(d); if (s != null) { gefunden = s; break; } }
                }
                catch { }
                if (gefunden != null) r[p.Schluessel] = Path.GetFullPath(gefunden);
            }
            return r;
        }

        // Sucht in einem gewählten Ordner (bis 5 Ebenen tief) nach den bekannten Programmen
        public static Dictionary<string, string> InOrdnerSuchen(string ordner)
        {
            Dictionary<string, string> r = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            Dictionary<string, GesuchtesProgramm> namen = new Dictionary<string, GesuchtesProgramm>(StringComparer.OrdinalIgnoreCase);
            foreach (GesuchtesProgramm p in Katalog) foreach (string d in p.Dateien) if (!namen.ContainsKey(d)) namen[d] = p;
            Queue<KeyValuePair<string, int>> warte = new Queue<KeyValuePair<string, int>>();
            warte.Enqueue(new KeyValuePair<string, int>(ordner, 0));
            int besucht = 0;
            while (warte.Count > 0 && besucht < 5000)
            {
                KeyValuePair<string, int> e = warte.Dequeue();
                besucht++;
                try
                {
                    foreach (string f in Directory.GetFiles(e.Key))
                    {
                        GesuchtesProgramm p;
                        if (namen.TryGetValue(Path.GetFileName(f), out p) && !r.ContainsKey(p.Schluessel)) r[p.Schluessel] = f;
                    }
                    if (e.Value < 5)
                        foreach (string d in Directory.GetDirectories(e.Key))
                        {
                            string n = Path.GetFileName(d).ToLowerInvariant();
                            if (n == "node_modules" || n == ".git" || n == "system-images") continue;
                            warte.Enqueue(new KeyValuePair<string, int>(d, e.Value + 1));
                        }
                }
                catch { }
            }
            // Android Studio oder SDK gefunden: Gradle-Wrapper anbieten
            if ((r.ContainsKey("g_studio") || r.ContainsKey("g_adb")) && !r.ContainsKey("g_gradlew"))
                r["g_gradlew"] = r.ContainsKey("g_studio") ? r["g_studio"] : r["g_adb"];
            return r;
        }

        public static GesuchtesProgramm Eintrag(string schluessel)
        {
            foreach (GesuchtesProgramm p in Katalog) if (p.Schluessel == schluessel) return p;
            return null;
        }
    }
}

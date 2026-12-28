// Konfiguration.cs
// Liest die Pfade aus starter.ini (liegt neben ModellStarter.exe).
// "auto" oder ein leerer Eintrag: Der Starter sucht selbst, ausgehend von
// seinem eigenen Ordner. Relative Pfade gelten ab dem Ordner des Starters.
// So läuft der Ordner "starter" auf jedem Rechner, wenn er neben oder in
// dem llama.cpp-Ordner liegt.

using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace ModellStarter
{
    class Konfiguration
    {
        public string ProgrammOrdner;
        public string LlamaOrdner = "";
        public string ModelleOrdner = "";
        public string VorlagenOrdner = "";
        public string ClaudeExe = "";
        public string ClaudeDaten = "";
        public string VibeExe = "";
        public string VibeDaten = "";
        public string ProjekteOrdner = "";
        public int Port = 8080;
        public string Grafikkarte = "";      // leer = noch nicht gewählt; auto, nvidia, amd, intel, keine
        public bool InstallationAngeboten;   // Systemprüfung mit Installations-Angebot wurde schon einmal gezeigt

        // Was in starter.ini steht ("auto" oder Pfad), für den Ordner-Dialog
        public readonly Dictionary<string, string> Eintraege = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        public string LlamaServerExe { get { return Path.Combine(LlamaOrdner, Plattform.LlamaServer); } }
        public bool LlamaGefunden { get { return File.Exists(LlamaServerExe); } }
        public string LogOrdner { get { return Path.Combine(ProgrammOrdner, "logs"); } }
        public string IniPfad { get { return Path.Combine(ProgrammOrdner, "starter.ini"); } }
        public string StandardVorlage { get { return Path.Combine(VorlagenOrdner, "chat_template.jinja"); } }

        // Ordner über dem Starter (bei …\ki\starter also …\ki)
        public string Basis { get { DirectoryInfo d = Directory.GetParent(ProgrammOrdner); return d != null ? d.FullName : ProgrammOrdner; } }

        public static readonly string[] Schluessel = { "llama_ordner", "modelle_ordner", "vorlagen_ordner", "claude_exe", "claude_daten", "vibe_exe", "vibe_daten", "projekte_ordner" };

        public static Konfiguration Laden()
        {
            Konfiguration k = new Konfiguration();
            k.ProgrammOrdner = AppDomain.CurrentDomain.BaseDirectory.TrimEnd('\\', '/');
            Dictionary<string, string> werte = IniDatei.Lesen(k.IniPfad);
            foreach (string s in Schluessel)
            {
                string w;
                k.Eintraege[s] = werte.TryGetValue(s, out w) && w.Length > 0 ? w : "auto";
            }
            string pw; int p;
            if (werte.TryGetValue("port", out pw) && int.TryParse(pw, out p) && p > 0 && p < 65536) k.Port = p;
            string gk;
            if (werte.TryGetValue("grafikkarte", out gk)) k.Grafikkarte = gk.Trim().ToLowerInvariant();
            k.InstallationAngeboten = werte.TryGetValue("installation_angeboten", out gk) && gk.Trim() == "ja";
            // Ordner auf einen anderen Rechner kopiert: Grafikkarte neu wählen und Fehlendes wieder anbieten
            string rechner;
            if (werte.TryGetValue("rechner", out rechner) && !string.Equals(rechner.Trim(), Environment.MachineName, StringComparison.OrdinalIgnoreCase))
            {
                k.Grafikkarte = "";
                k.InstallationAngeboten = false;
            }
            k.PfadeBestimmen();
            return k;
        }

        public static bool IstAuto(string w) { return w == null || w.Trim().Length == 0 || w.Trim().Equals("auto", StringComparison.OrdinalIgnoreCase); }

        // Pfade aus den Einträgen berechnen (auto = suchen)
        public void PfadeBestimmen()
        {
            LlamaOrdner = Wert("llama_ordner", LlamaSuchen);
            ModelleOrdner = Wert("modelle_ordner", ModelleSuchen);
            VorlagenOrdner = Wert("vorlagen_ordner", VorlagenSuchen);
            ClaudeExe = Wert("claude_exe", ClaudeSuchen);
            ClaudeDaten = Wert("claude_daten", delegate { return Path.Combine(Basis, "claude-daten"); });
            VibeExe = Wert("vibe_exe", VibeSuchen);
            VibeDaten = Wert("vibe_daten", delegate { return Path.Combine(Basis, "vibe-daten"); });
            ProjekteOrdner = Wert("projekte_ordner", delegate { return Path.Combine(Basis, "projekte"); });
        }

        delegate string Sucher();

        string Wert(string schluessel, Sucher suchen)
        {
            string w = Eintraege[schluessel];
            if (IstAuto(w)) return suchen();
            return Absolut(w);
        }

        public string Absolut(string pfad)
        {
            pfad = Environment.ExpandEnvironmentVariables(pfad.Trim().Trim('"'));
            try { return Path.GetFullPath(Path.IsPathRooted(pfad) ? pfad : Path.Combine(ProgrammOrdner, pfad)); }
            catch { return pfad; }
        }

        // Pfad für starter.ini: relativ zum Starter, wenn er auf demselben Laufwerk liegt
        public string FuerIni(string pfad)
        {
            try
            {
                string voll = Path.GetFullPath(pfad);
                if (!string.Equals(Path.GetPathRoot(voll), Path.GetPathRoot(ProgrammOrdner), StringComparison.OrdinalIgnoreCase)) return voll;
                char tr = Path.DirectorySeparatorChar;
                Uri von = new Uri(ProgrammOrdner.TrimEnd(tr) + tr);
                string rel = Uri.UnescapeDataString(von.MakeRelativeUri(new Uri(voll)).ToString()).Replace('/', tr);
                return rel.Length == 0 ? "." : rel.TrimEnd(tr);
            }
            catch { return pfad; }
        }

        // ------------------------------------------------------------ automatische Suche

        // Ordner in der Nähe des Starters: eigener Ordner, Ordner darüber und deren Unterordner
        List<string> Umgebung()
        {
            List<string> l = new List<string>();
            Hinzu(l, ProgrammOrdner);
            Hinzu(l, Basis);
            Hinzu(l, Path.Combine(Basis, "llama"));
            Hinzu(l, Path.Combine(Basis, "llama.cpp"));
            foreach (string wurzel in new string[] { Basis, ProgrammOrdner })
                try { foreach (string d in Directory.GetDirectories(wurzel)) Hinzu(l, d); } catch { }
            return l;
        }

        static void Hinzu(List<string> l, string d)
        {
            if (!Directory.Exists(d)) return;
            foreach (string x in l) if (string.Equals(x, d, StringComparison.OrdinalIgnoreCase)) return;
            l.Add(d);
        }

        string LlamaSuchen()
        {
            List<string> orte = Umgebung();
            foreach (string d in orte)
                if (File.Exists(Path.Combine(d, Plattform.LlamaServer))) return d;
            // llama.cpp selbst gebaut: build\bin\Release (Windows) oder build/bin (Linux)
            foreach (string d in orte)
            {
                foreach (string b in new string[] { Path.Combine(d, "build", "bin", "Release"), Path.Combine(d, "build", "bin"), Path.Combine(d, "bin") })
                    if (File.Exists(Path.Combine(b, Plattform.LlamaServer))) return b;
            }
            // entpackter Release-Ordner eine Ebene tiefer, z. B. llama\llama-b1234-bin-ubuntu-x64\build\bin
            foreach (string d in orte)
            {
                string[] unter;
                try { unter = Directory.GetDirectories(d); } catch { continue; }
                foreach (string u in unter)
                    foreach (string b in new string[] { u, Path.Combine(u, "build", "bin"), Path.Combine(u, "bin") })
                        if (File.Exists(Path.Combine(b, Plattform.LlamaServer))) return b;
            }
            string imPfad = ImSuchpfad(Plattform.LlamaServer);
            if (imPfad != null) return Path.GetDirectoryName(imPfad);
            string weiter = LlamaWeiterSuchen();
            if (weiter != null) return weiter;
            return Path.Combine(ProgrammOrdner, "llama");   // hierhin installiert die Systemprüfung
        }

        // Übliche Orte auf dem ganzen Rechner: X:\ki\llama, X:\llama.cpp, Desktop, Downloads,
        // WinGet, Scoop und zuletzt das llama-server aus LM Studio
        string LlamaWeiterSuchen()
        {
            List<string> orte = new List<string>();
            string profil = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            string lokal = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            List<string> wurzeln = new List<string>();
            foreach (DriveInfo d in DriveInfo.GetDrives())
                try { if (d.DriveType == DriveType.Fixed && d.IsReady) wurzeln.Add(d.RootDirectory.FullName); } catch { }
            if (Plattform.IstLinux) wurzeln = new List<string> { profil, "/opt" };
            foreach (string w in wurzeln)
                foreach (string n in new string[] { "ki", "KI", "Ki", "AI", "ai", "" })
                    foreach (string l in new string[] { "llama", "llama.cpp", "llamacpp", "llama-cpp" })
                        Hinzu(orte, Path.Combine(Path.Combine(w, n), l));
            foreach (string u in new string[] { "Desktop", "Downloads", "Documents", "Dokumente" })
            {
                string basis = Path.Combine(profil, u);
                try
                {
                    foreach (string d in Directory.GetDirectories(basis))
                    {
                        string name = Path.GetFileName(d).ToLowerInvariant();
                        if (name.Contains("llama") || name == "ki" || name == "ai") { Hinzu(orte, d); try { foreach (string x in Directory.GetDirectories(d)) Hinzu(orte, x); } catch { } }
                    }
                }
                catch { }
            }
            Hinzu(orte, Path.Combine(lokal, "Microsoft", "WinGet", "Links"));
            try
            {
                foreach (string d in Directory.GetDirectories(Path.Combine(lokal, "Microsoft", "WinGet", "Packages"), "ggml.llamacpp*")) Hinzu(orte, d);
            }
            catch { }
            Hinzu(orte, Path.Combine(profil, "scoop", "apps", "llama.cpp", "current"));

            foreach (string d in orte)
                foreach (string b in new string[] { d, Path.Combine(d, "build", "bin", "Release"), Path.Combine(d, "build", "bin"), Path.Combine(d, "bin") })
                    if (File.Exists(Path.Combine(b, Plattform.LlamaServer))) return b;
            return LmStudioLlama();
        }

        // LM Studio bringt ab 0.4 ein eigenes llama-server mit. Bevorzugt die zur Grafikkarte passende,
        // neueste Version (CUDA für NVIDIA, Vulkan sonst, CPU ohne Grafikkarte).
        public string LmStudioLlama()
        {
            string ordner = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".lmstudio", "extensions", "backends");
            string[] backends;
            try { backends = Directory.GetDirectories(ordner, "llama.cpp-*"); } catch { return null; }
            string wunsch = Grafikkarte == "nvidia" ? "cuda" : Grafikkarte == "keine" ? "" : "vulkan";
            string bester = null; Version besteVersion = null; int besteGuete = -1;
            foreach (string b in backends)
            {
                if (!File.Exists(Path.Combine(b, Plattform.LlamaServer))) continue;
                string name = Path.GetFileName(b).ToLowerInvariant();
                int guete = wunsch.Length > 0 ? (name.Contains(wunsch) ? 2 : (name.Contains("cuda") || name.Contains("vulkan") || name.Contains("rocm")) ? 0 : 1)
                                              : (name.Contains("cuda") || name.Contains("vulkan") || name.Contains("rocm")) ? 0 : 2;
                Version v = new Version(0, 0);
                System.Text.RegularExpressions.Match m = System.Text.RegularExpressions.Regex.Match(name, @"(\d+)\.(\d+)\.(\d+)$");
                if (m.Success) v = new Version(int.Parse(m.Groups[1].Value), int.Parse(m.Groups[2].Value), int.Parse(m.Groups[3].Value));
                if (guete > besteGuete || (guete == besteGuete && v > besteVersion)) { bester = b; besteVersion = v; besteGuete = guete; }
            }
            return bester;
        }

        public bool LlamaAusLmStudio
        {
            get { return LlamaOrdner.IndexOf(Path.Combine(".lmstudio", "extensions"), StringComparison.OrdinalIgnoreCase) >= 0; }
        }

        string ModelleSuchen()
        {
            List<string> kandidaten = new List<string>();
            foreach (string name in new string[] { "modelle", "models", "Modelle", "gguf" })
            {
                Hinzu(kandidaten, Path.Combine(Basis, name));
                Hinzu(kandidaten, Path.Combine(ProgrammOrdner, name));
                Hinzu(kandidaten, Path.Combine(LlamaOrdner, name));
            }
            foreach (string d in kandidaten) if (HatGguf(d)) return d;
            // dann der Modellordner von LM Studio (so wie in LM Studio eingestellt)
            string lm = LmStudioModellordner();
            if (lm != null && HatGguf(lm)) return lm;
            // sonst: erster Ordner neben dem Starter, in dem .gguf-Dateien liegen
            foreach (string d in Umgebung())
                if (!string.Equals(d, ProgrammOrdner, StringComparison.OrdinalIgnoreCase) && HatGguf(d)) return d;
            // weitere übliche Orte: X:\ki\models, X:\ki\modelle
            List<string> weitere = new List<string>();
            foreach (DriveInfo dr in DriveInfo.GetDrives())
            {
                try
                {
                    if (dr.DriveType != DriveType.Fixed || !dr.IsReady) continue;
                    foreach (string n in new string[] { "ki", "KI", "Ki", "AI", "ai" })
                        foreach (string m in new string[] { "models", "Models", "modelle", "Modelle" })
                            Hinzu(weitere, Path.Combine(Path.Combine(dr.RootDirectory.FullName, n), m));
                }
                catch { }
            }
            string profil = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            Hinzu(weitere, Path.Combine(profil, ".lmstudio", "models"));
            Hinzu(weitere, Path.Combine(profil, ".cache", "lm-studio", "models"));
            foreach (string d in weitere) if (HatGguf(d)) return d;
            if (kandidaten.Count > 0) return kandidaten[0];
            return Path.Combine(Basis, "modelle");
        }

        // Modellordner aus den LM-Studio-Einstellungen (settings.json, Eintrag downloadsFolder),
        // sonst der Standardordner von LM Studio. null, wenn es keinen gibt.
        public static string LmStudioModellordner()
        {
            string profil = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            string einstellungen = Path.Combine(profil, ".lmstudio", "settings.json");
            try
            {
                if (File.Exists(einstellungen))
                {
                    System.Web.Script.Serialization.JavaScriptSerializer js = new System.Web.Script.Serialization.JavaScriptSerializer();
                    Dictionary<string, object> d = js.DeserializeObject(File.ReadAllText(einstellungen, Encoding.UTF8)) as Dictionary<string, object>;
                    object o;
                    if (d != null && d.TryGetValue("downloadsFolder", out o) && o is string && Directory.Exists((string)o)) return (string)o;
                }
            }
            catch { }
            foreach (string p in new string[] { Path.Combine(profil, ".lmstudio", "models"), Path.Combine(profil, ".cache", "lm-studio", "models") })
                if (Directory.Exists(p)) return p;
            return null;
        }

        // .gguf im Ordner oder bis zu zwei Ebenen darunter (LM Studio: models\anbieter\modell\*.gguf)
        static bool HatGguf(string d) { return HatGguf(d, 2); }

        static bool HatGguf(string d, int tiefe)
        {
            try
            {
                if (!Directory.Exists(d)) return false;
                if (Directory.GetFiles(d, "*.gguf").Length > 0) return true;
                if (tiefe > 0)
                    foreach (string u in Directory.GetDirectories(d))
                        if (HatGguf(u, tiefe - 1)) return true;
            }
            catch { }
            return false;
        }

        string VorlagenSuchen()
        {
            foreach (string d in new string[] { Path.Combine(Basis, "templates"), Path.Combine(Basis, "vorlagen"),
                                                Path.Combine(ProgrammOrdner, "templates"), Path.Combine(LlamaOrdner, "templates") })
                if (Directory.Exists(d)) return d;
            return Path.Combine(Basis, "templates");
        }

        string ClaudeSuchen()
        {
            string profil = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            string standard = Path.Combine(profil, ".local", "bin", Plattform.Claude);
            if (File.Exists(standard)) return standard;
            string imPfad = ImSuchpfad(Plattform.Claude);
            if (imPfad != null) return imPfad;
            if (!Plattform.IstLinux)
            {
                string npm = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "npm", "claude.cmd");
                if (File.Exists(npm)) return npm;
                string lokal = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
                foreach (string p in new string[] {
                    Path.Combine(lokal, "Microsoft", "WinGet", "Links", "claude.exe"),
                    Path.Combine(lokal, "Programs", "claude", "claude.exe"),
                    Path.Combine(lokal, "Programs", "claude-code", "claude.exe"),
                    Path.Combine(profil, ".claude", "local", "claude.exe"),
                    Path.Combine(profil, ".claude", "local", "claude.cmd") })
                    if (File.Exists(p)) return p;
            }
            return standard;
        }

        // Mistral Vibe: uv legt den Befehl nach ~/.local/bin, das Programm selbst in seinen Werkzeugordner
        string VibeSuchen()
        {
            string profil = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            string standard = Path.Combine(profil, ".local", "bin", Plattform.Vibe);
            if (File.Exists(standard)) return standard;
            string imPfad = ImSuchpfad(Plattform.Vibe);
            if (imPfad != null) return imPfad;
            string uv = Plattform.IstLinux
                ? Path.Combine(profil, ".local", "share", "uv", "tools", "mistral-vibe", "bin", Plattform.Vibe)
                : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "uv", "tools", "mistral-vibe", "Scripts", Plattform.Vibe);
            return File.Exists(uv) ? uv : standard;
        }

        static string ImSuchpfad(string datei) { return Plattform.ImSuchpfad(datei); }

        // Einträge in starter.ini schreiben (Kommentare bleiben erhalten)
        public void Speichern()
        {
            Dictionary<string, string> neu = new Dictionary<string, string>(Eintraege, StringComparer.OrdinalIgnoreCase);
            neu["port"] = Port.ToString();
            if (!string.IsNullOrEmpty(Grafikkarte)) neu["grafikkarte"] = Grafikkarte;
            if (InstallationAngeboten) neu["installation_angeboten"] = "ja";
            neu["rechner"] = Environment.MachineName;
            IniDatei.Schreiben(IniPfad, neu);
        }
    }

    // Einfache Textdatei im Format schluessel=wert.
    // Zeilen, die mit # oder ; beginnen, sind Kommentare.
    static class IniDatei
    {
        public static Dictionary<string, string> Lesen(string pfad)
        {
            Dictionary<string, string> werte = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            if (!File.Exists(pfad)) return werte;
            foreach (string roh in File.ReadAllLines(pfad, Encoding.UTF8))
            {
                string zeile = roh.Trim();
                if (zeile.Length == 0 || zeile.StartsWith("#") || zeile.StartsWith(";")) continue;
                int gleich = zeile.IndexOf('=');
                if (gleich <= 0) continue;
                werte[zeile.Substring(0, gleich).Trim()] = zeile.Substring(gleich + 1).Trim();
            }
            return werte;
        }
    
        // Werte setzen: vorhandene Zeilen ersetzen, fehlende anhängen
        public static void Schreiben(string pfad, Dictionary<string, string> werte)
        {
            List<string> zeilen = new List<string>();
            if (File.Exists(pfad)) zeilen.AddRange(File.ReadAllLines(pfad, Encoding.UTF8));
            HashSet<string> erledigt = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            for (int i = 0; i < zeilen.Count; i++)
            {
                string z = zeilen[i].Trim();
                if (z.Length == 0 || z.StartsWith("#") || z.StartsWith(";")) continue;
                int gleich = z.IndexOf('=');
                if (gleich <= 0) continue;
                string s = z.Substring(0, gleich).Trim();
                if (werte.ContainsKey(s)) { zeilen[i] = s + "=" + werte[s]; erledigt.Add(s); }
            }
            foreach (KeyValuePair<string, string> w in werte)
                if (!erledigt.Contains(w.Key)) zeilen.Add(w.Key + "=" + w.Value);
            File.WriteAllLines(pfad, zeilen.ToArray(), new UTF8Encoding(false));
        }
    }
}

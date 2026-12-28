// Heimnetz.cs
// Freigabe des Modellservers (llama-server) im Heimnetz, damit Claude Code auf einem anderen Rechner
// mit dem Modell auf diesem Rechner arbeiten kann (dort: werkzeuge/claude-lokal).
//   - Standard: aus. Dann lauscht der Server wie bisher nur auf 127.0.0.1.
//   - An: --host 0.0.0.0, aber nie ohne Zugangsschlüssel. Der Schlüssel geht über die Umgebungsvariable
//     LLAMA_API_KEY an den Server und steht dadurch weder in der Kommandozeile noch im Log.
//   - Windows-Firewall: Eingangsregel nur für private Netze und nur für das eigene Teilnetz.
//   - Freigegeben wird nur der Modellserver, nicht der Starter (Terminal, Werkzeuge, Dateien).
// Einstellungen in netz.ini neben dem Starter (gilt für alle Modelle).

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;

namespace ModellStarter
{
    class Heimnetz
    {
        public const string RegelName = "Modell-Starter Heimnetz";

        public bool An;
        public string Schluessel = "";
        public string FirewallExe = "";      // llama-server, für den die Firewallregel zuletzt eingerichtet wurde

        readonly string pfad;

        public Heimnetz(Konfiguration k)
        {
            pfad = Path.Combine(k.ProgrammOrdner, "netz.ini");
            Dictionary<string, string> w = IniDatei.Lesen(pfad);
            string s;
            if (w.TryGetValue("schluessel", out s)) Schluessel = s;
            if (w.TryGetValue("firewall_exe", out s)) FirewallExe = s;
            An = w.TryGetValue("heimnetz", out s) && s == "ja";
            if (An && Schluessel.Length == 0) { Schluessel = NeuerSchluessel(); try { Speichern(); } catch { } }
        }

        // Schlüssel, den ein jetzt gestarteter Server verlangt (null = keine Freigabe, kein Schlüssel)
        public string AktiverSchluessel { get { return An ? Schluessel : null; } }

        public void Einschalten(bool an)
        {
            if (an && Schluessel.Length == 0) Schluessel = NeuerSchluessel();
            An = an;
            Speichern();
        }

        public void SchluesselErneuern()
        {
            Schluessel = NeuerSchluessel();
            Speichern();
        }

        public void Speichern()
        {
            if (!File.Exists(pfad))
                File.WriteAllText(pfad, "# Freigabe des Modellservers im Heimnetz. Den Schlüssel nicht weitergeben.\r\n", new UTF8Encoding(false));
            Dictionary<string, string> w = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            w["heimnetz"] = An ? "ja" : "nein";
            w["schluessel"] = Schluessel;
            w["firewall_exe"] = FirewallExe;
            IniDatei.Schreiben(pfad, w);
        }

        // 25 Zeichen in Fünfergruppen, gut abzutippen: ohne 0/o, 1/l/i und u. 30 Zeichen je Stelle, rund 122 Bit.
        public static string NeuerSchluessel()
        {
            const string zeichen = "23456789abcdefghjkmnpqrstvwxyz";
            StringBuilder sb = new StringBuilder();
            byte[] b = new byte[1];
            using (RandomNumberGenerator z = RandomNumberGenerator.Create())
            {
                int n = 0;
                while (n < 25)
                {
                    z.GetBytes(b);
                    if (b[0] >= 240) continue;       // 240 = 8 * 30, sonst wären manche Zeichen häufiger
                    if (n > 0 && n % 5 == 0) sb.Append('-');
                    sb.Append(zeichen[b[0] % 30]);
                    n++;
                }
            }
            return sb.ToString();
        }

        // Diese Zusatzparameter vertragen sich nicht mit der Freigabe: ein eigener Schlüssel würde den des Starters
        // ersetzen, und die eingebauten Werkzeuge ließen andere Rechner hier Befehle ausführen.
        public static string VerboteneParameter(string weitere)
        {
            string[] verboten = { "--api-key", "--api-key-file", "--tools", "--agent", "--ui-mcp-proxy", "--webui-mcp-proxy", "--ssl-key-file", "--ssl-cert-file" };
            foreach (string t in weitere.Split(new char[] { ' ', '\t', '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries))
                foreach (string v in verboten)
                    if (t == v || t.StartsWith(v + "=")) return v;
            return null;
        }

        // IPv4-Adressen im Heimnetz: nur Verbindungen mit Router (lässt virtuelle Netze von WSL, Hyper-V usw. weg)
        public static List<string> Adressen()
        {
            List<string> l = new List<string>();
            try
            {
                foreach (NetworkInterface n in NetworkInterface.GetAllNetworkInterfaces())
                {
                    if (n.OperationalStatus != OperationalStatus.Up || n.NetworkInterfaceType == NetworkInterfaceType.Loopback) continue;
                    IPInterfaceProperties p = n.GetIPProperties();
                    bool router = false;
                    foreach (GatewayIPAddressInformation g in p.GatewayAddresses)
                        if (g.Address.AddressFamily == AddressFamily.InterNetwork && !g.Address.Equals(IPAddress.Any)) router = true;
                    if (!router) continue;
                    foreach (UnicastIPAddressInformation u in p.UnicastAddresses)
                        if (u.Address.AddressFamily == AddressFamily.InterNetwork && !l.Contains(u.Address.ToString())) l.Add(u.Address.ToString());
                }
            }
            catch { }
            return l;
        }

        // ------------------------------------------------------------ Windows: Firewall und Netzwerkprofil

        // Gibt es die Regel noch, und gilt sie für dieses llama-server? (dauert etwas, im Hintergrund aufrufen)
        public bool FirewallEingerichtet(string exe)
        {
            if (!string.Equals(FirewallExe, exe, StringComparison.OrdinalIgnoreCase)) return false;
            string aus;
            return Netz.Ausgabe("netsh.exe", "advfirewall firewall show rule name=\"" + RegelName + "\"", 10000, out aus) == 0;
        }

        // Befehle für die Firewall. Zuerst fallen die bisherigen Eingangsregeln für genau dieses llama-server weg:
        // Wer die Windows-Nachfrage einmal abgelehnt hat, hat eine Sperrregel, und die ginge jeder Erlaubnis vor.
        public static string FirewallBefehl(string exe)
        {
            string fw = "netsh advfirewall firewall ";
            return fw + "delete rule name=\"" + RegelName + "\" & "
                + fw + "delete rule name=all dir=in program=\"" + exe + "\" & "
                + fw + "add rule name=\"" + RegelName + "\" dir=in action=allow protocol=TCP program=\"" + exe + "\" profile=private remoteip=localsubnet";
        }

        // Richtet die Regel ein; Windows fragt dabei nach Administratorrechten. Liefert null oder eine Fehlermeldung.
        public string FirewallEinrichten(string exe)
        {
            if (!File.Exists(exe)) return "llama-server wurde nicht gefunden:\n" + exe;
            if (exe.IndexOf('%') >= 0) return "Der Ordner von llama-server enthält ein %-Zeichen, damit kommt die Firewall-Einrichtung nicht zurecht:\n" + exe;
            try
            {
                ProcessStartInfo psi = new ProcessStartInfo("cmd.exe", "/s /c \"" + FirewallBefehl(exe) + "\"");
                psi.UseShellExecute = true;
                psi.Verb = "runas";
                psi.WindowStyle = ProcessWindowStyle.Hidden;
                using (Process p = Process.Start(psi))
                {
                    if (!p.WaitForExit(60000)) return "Die Firewall-Einrichtung antwortet nicht.";
                    if (p.ExitCode != 0) return "Windows hat die Firewallregel nicht angenommen (Code " + p.ExitCode + ").";
                }
            }
            catch (System.ComponentModel.Win32Exception ex)
            {
                return ex.NativeErrorCode == 1223 ? "Abgebrochen: Ohne die Administratorfreigabe kann der Starter die Firewallregel nicht anlegen." : ex.Message;
            }
            FirewallExe = exe;
            Speichern();
            return null;
        }

        // Ist eine Verbindung als öffentliches Netz eingestuft? Dort greift die Regel nicht. (im Hintergrund aufrufen)
        public static bool NetzOeffentlich()
        {
            string aus;
            int code = Netz.Ausgabe("powershell.exe", "-NoProfile -NonInteractive -Command \"Get-NetConnectionProfile | ForEach-Object { [int]$_.NetworkCategory }\"", 20000, out aus);
            if (code != 0) return false;
            foreach (string z in aus.Split('\n')) if (z.Trim() == "0") return true;   // 0 = Public, 1 = Private, 2 = Domäne
            return false;
        }
    }
}

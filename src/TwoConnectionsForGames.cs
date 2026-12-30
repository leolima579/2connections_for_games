// 2Connections For Games
// Routes selected programs (games) through a USB-tethered phone while the rest of the PC
// keeps using Wi-Fi. Shield Mode = games always on the phone; Parachute Mode = phone on
// standby, games switch over only when the Wi-Fi internet drops.
//
// Build: build.bat (uses the C# compiler that ships with Windows / .NET Framework 4.x).
// The code is kept C# 5 compatible for that compiler.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Windows.Forms;

[assembly: System.Reflection.AssemblyTitle("2Connections For Games")]
[assembly: System.Reflection.AssemblyProduct("2Connections For Games")]
[assembly: System.Reflection.AssemblyVersion("1.0.0.0")]

namespace TwoConnectionsForGames
{
    static class Program
    {
        [STAThread]
        static void Main()
        {
            bool created;
            using (var m = new System.Threading.Mutex(true, "2ConnectionsForGames_SingleInstance", out created))
            {
                if (!created)
                {
                    L.Lang = Config.Load().Lang;
                    MessageBox.Show(L.T("2Connections For Games is already running (look for its icon next to the clock).",
                                        "O 2Connections For Games já está aberto (procure o ícone perto do relógio)."),
                        "2Connections For Games", MessageBoxButtons.OK, MessageBoxIcon.Information);
                    return;
                }
                Application.EnableVisualStyles();
                Application.SetCompatibleTextRenderingDefault(false);
                Application.Run(new MainForm());
            }
        }
    }

    // ------------------------------------------------------------------ modelos

    class AdapterInfo
    {
        public string Id, Name, Desc, Ip, Gateway;
        public int Index;
        public bool Wireless;
        public string Key { get { return Id + "|" + Index + "|" + Ip + "|" + Gateway; } }
    }

    class TcpConn
    {
        public int Pid, State, RemotePort;
        public IPAddress Local, Remote;
        public uint RawLocal, RawLocalPort, RawRemote, RawRemotePort;
        public string Key { get { return Pid + "|" + RawLocal + ":" + RawLocalPort + "|" + RawRemote + ":" + RawRemotePort; } }
    }

    class ConnView
    {
        public string Name, Remote, Local;
        public int Port, Pid;
        public TcpConn Raw;
    }

    /// Consumo de um cliente (um processo / uma janela) pela internet do celular.
    class ClientUsage
    {
        public int Pid;
        public string Name, Title;
        public DateTime First, LastSeen;
        public long Total;
        public double RatePerSec;
        public bool Alive;
        public readonly Queue<KeyValuePair<DateTime, long>> Samples = new Queue<KeyValuePair<DateTime, long>>();

        public void Add(DateTime now, long bytes, double seconds)
        {
            Total += bytes;
            RatePerSec = seconds > 0 ? bytes / seconds : 0;
            Samples.Enqueue(new KeyValuePair<DateTime, long>(now, bytes));
            while (Samples.Count > 0 && (now - Samples.Peek().Key).TotalSeconds > 3600) Samples.Dequeue();
        }

        public long Since(DateTime now, double seconds)
        {
            long sum = 0;
            foreach (var s in Samples) if ((now - s.Key).TotalSeconds <= seconds) sum += s.Value;
            return sum;
        }
    }

    /// Total que passou pelo adaptador do celular, guardado por dia.
    class UsageStore
    {
        public readonly Dictionary<string, long> ByDay = new Dictionary<string, long>();
        static string FilePath { get { return Path.Combine(Config.Dir, "consumo.txt"); } }

        public static UsageStore Load()
        {
            var u = new UsageStore();
            try
            {
                if (File.Exists(FilePath))
                    foreach (var line in File.ReadAllLines(FilePath))
                    {
                        var p = line.Split('=');
                        long v;
                        if (p.Length == 2 && long.TryParse(p[1], out v)) u.ByDay[p[0].Trim()] = v;
                    }
            }
            catch { }
            return u;
        }

        public void Add(long bytes)
        {
            string day = DateTime.Now.ToString("yyyy-MM-dd");
            long cur;
            ByDay.TryGetValue(day, out cur);
            ByDay[day] = cur + bytes;
        }

        public long Today { get { long v; ByDay.TryGetValue(DateTime.Now.ToString("yyyy-MM-dd"), out v); return v; } }

        public long Month
        {
            get
            {
                string m = DateTime.Now.ToString("yyyy-MM");
                return ByDay.Where(kv => kv.Key.StartsWith(m)).Sum(kv => kv.Value);
            }
        }

        public void Save()
        {
            try
            {
                Directory.CreateDirectory(Config.Dir);
                File.WriteAllLines(FilePath, ByDay.OrderBy(kv => kv.Key).Select(kv => kv.Key + "=" + kv.Value).ToArray());
            }
            catch { }
        }

        public static string Fmt(double bytes)
        {
            string[] u = { "B", "KB", "MB", "GB", "TB" };
            int i = 0;
            while (bytes >= 1024 && i < u.Length - 1) { bytes /= 1024; i++; }
            return (i == 0 ? bytes.ToString("0") : bytes.ToString(bytes >= 100 ? "0" : "0.0")) + " " + u[i];
        }
    }

    class AdapterItem
    {
        public string Id, Text;
        public override string ToString() { return Text; }
    }

    // ------------------------------------------------------------------ rede

    static class NetUtil
    {
        static readonly string[] PhoneHints = { "remote ndis", "rndis", "android", "apple mobile device",
            "iphone", "ipad", "usb ethernet", "mobile usb", "tether", "modem" };
        static readonly string[] VirtualHints = { "virtualbox", "vmware", "hyper-v", "virtual", "tap-",
            "tap adapter", "wireguard", "openvpn", "tailscale", "zerotier", "hamachi", "loopback",
            "miniport", "npcap", "vpn", "wintun", "bluetooth" };

        static bool Has(string s, string[] hints)
        {
            s = (s ?? "").ToLowerInvariant();
            foreach (var h in hints) if (s.Contains(h)) return true;
            return false;
        }

        public static bool LooksPhone(AdapterInfo a) { return Has(a.Desc, PhoneHints); }

        public static bool LooksVirtual(AdapterInfo a)
        {
            return !Has(a.Desc, PhoneHints) && (Has(a.Desc, VirtualHints) || Has(a.Name, VirtualHints));
        }

        /// Adaptadores ativos que têm IPv4 e gateway (ou seja, que dão acesso à internet).
        public static List<AdapterInfo> GetAdapters()
        {
            var list = new List<AdapterInfo>();
            foreach (var ni in NetworkInterface.GetAllNetworkInterfaces())
            {
                try
                {
                    if (ni.OperationalStatus != OperationalStatus.Up) continue;
                    if (ni.NetworkInterfaceType == NetworkInterfaceType.Loopback ||
                        ni.NetworkInterfaceType == NetworkInterfaceType.Tunnel) continue;
                    var props = ni.GetIPProperties();
                    IPv4InterfaceProperties v4 = null;
                    try { v4 = props.GetIPv4Properties(); } catch { }
                    if (v4 == null) continue;

                    string gw = null;
                    foreach (var g in props.GatewayAddresses)
                        if (g.Address.AddressFamily == AddressFamily.InterNetwork && !g.Address.Equals(IPAddress.Any))
                        { gw = g.Address.ToString(); break; }
                    if (gw == null) continue;

                    string ip = null;
                    foreach (var u in props.UnicastAddresses)
                        if (u.Address.AddressFamily == AddressFamily.InterNetwork)
                        { ip = u.Address.ToString(); break; }
                    if (ip == null) continue;

                    var a = new AdapterInfo();
                    a.Id = ni.Id; a.Name = ni.Name; a.Desc = ni.Description;
                    a.Ip = ip; a.Gateway = gw; a.Index = v4.Index;
                    a.Wireless = ni.NetworkInterfaceType == NetworkInterfaceType.Wireless80211;
                    list.Add(a);
                }
                catch { }
            }
            return list;
        }

        public static bool IsPublic(IPAddress ip)
        {
            var b = ip.GetAddressBytes();
            if (b.Length != 4) return false;
            if (b[0] == 0 || b[0] == 10 || b[0] == 127 || b[0] >= 224) return false;
            if (b[0] == 169 && b[1] == 254) return false;
            if (b[0] == 172 && b[1] >= 16 && b[1] <= 31) return false;
            if (b[0] == 192 && b[1] == 168) return false;
            if (b[0] == 100 && b[1] >= 64 && b[1] <= 127) return false;
            return true;
        }

        [DllImport("iphlpapi.dll", SetLastError = true)]
        static extern uint GetExtendedTcpTable(IntPtr pTcpTable, ref int dwOutBufLen, bool sort,
            int ipVersion, int tblClass, uint reserved);

        /// Tabela TCP IPv4 com o PID dono de cada conexão.
        public static List<TcpConn> GetTcp()
        {
            var result = new List<TcpConn>();
            int size = 0;
            GetExtendedTcpTable(IntPtr.Zero, ref size, false, 2 /*AF_INET*/, 5 /*OWNER_PID_ALL*/, 0);
            IntPtr buf = Marshal.AllocHGlobal(size + 4096);
            try
            {
                size += 4096;
                if (GetExtendedTcpTable(buf, ref size, false, 2, 5, 0) != 0) return result;
                int n = Marshal.ReadInt32(buf);
                IntPtr row = IntPtr.Add(buf, 4);
                for (int i = 0; i < n; i++)
                {
                    var c = new TcpConn();
                    c.RawLocal = (uint)Marshal.ReadInt32(row, 4);
                    c.RawLocalPort = (uint)Marshal.ReadInt32(row, 8);
                    c.RawRemote = (uint)Marshal.ReadInt32(row, 12);
                    c.RawRemotePort = (uint)Marshal.ReadInt32(row, 16);
                    c.State = Marshal.ReadInt32(row, 0);
                    c.Local = new IPAddress((long)(uint)Marshal.ReadInt32(row, 4));
                    c.Remote = new IPAddress((long)(uint)Marshal.ReadInt32(row, 12));
                    int p = Marshal.ReadInt32(row, 16);
                    c.RemotePort = ((p & 0xFF) << 8) | ((p >> 8) & 0xFF);
                    c.Pid = Marshal.ReadInt32(row, 20);
                    result.Add(c);
                    row = IntPtr.Add(row, 24);
                }
            }
            finally { Marshal.FreeHGlobal(buf); }
            return result;
        }

        // ---- estatísticas por conexão TCP (bytes enviados/recebidos), precisa de administrador

        [StructLayout(LayoutKind.Sequential)]
        struct MIB_TCPROW { public uint State, LocalAddr, LocalPort, RemoteAddr, RemotePort; }

        [DllImport("iphlpapi.dll")]
        static extern uint SetPerTcpConnectionEStats(ref MIB_TCPROW row, int estatsType, IntPtr rw,
            uint rwVersion, uint rwSize, uint offset);

        [DllImport("iphlpapi.dll")]
        static extern uint GetPerTcpConnectionEStats(ref MIB_TCPROW row, int estatsType,
            IntPtr rw, uint rwVersion, uint rwSize, IntPtr ros, uint rosVersion, uint rosSize,
            IntPtr rod, uint rodVersion, uint rodSize);

        const int TcpConnectionEstatsData = 1;
        const int RodSize = 96; // TCP_ESTATS_DATA_ROD_v0

        static MIB_TCPROW ToRow(TcpConn c)
        {
            var r = new MIB_TCPROW();
            r.State = (uint)c.State;
            r.LocalAddr = c.RawLocal; r.LocalPort = c.RawLocalPort;
            r.RemoteAddr = c.RawRemote; r.RemotePort = c.RawRemotePort;
            return r;
        }

        /// Liga a contagem de bytes para a conexão (conta a partir de agora).
        public static bool EnableStats(TcpConn c)
        {
            var row = ToRow(c);
            IntPtr rw = Marshal.AllocHGlobal(1);
            try
            {
                Marshal.WriteByte(rw, 1);
                return SetPerTcpConnectionEStats(ref row, TcpConnectionEstatsData, rw, 0, 1, 0) == 0;
            }
            finally { Marshal.FreeHGlobal(rw); }
        }

        /// Bytes trafegados na conexão desde que a contagem foi ligada, já com uma estimativa
        /// dos cabeçalhos IP/TCP (40 bytes por pacote), ou -1 se não deu para ler.
        public static long ReadStats(TcpConn c)
        {
            var row = ToRow(c);
            IntPtr rod = Marshal.AllocHGlobal(RodSize);
            IntPtr rw = Marshal.AllocHGlobal(8);
            try
            {
                for (int i = 0; i < RodSize; i++) Marshal.WriteByte(rod, i, 0);
                Marshal.WriteInt64(rw, 0, 0);
                uint r = GetPerTcpConnectionEStats(ref row, TcpConnectionEstatsData, rw, 0, 1,
                    IntPtr.Zero, 0, 0, rod, 0, RodSize);
                // sem a coleta ligada o Windows devolve lixo nos contadores
                if (r != 0 || Marshal.ReadByte(rw) == 0) return -1;
                long bytesOut = Marshal.ReadInt64(rod, 0);
                long bytesIn = Marshal.ReadInt64(rod, 16);
                long segsOut = Marshal.ReadInt64(rod, 32);
                long segsIn = Marshal.ReadInt64(rod, 40);
                return bytesOut + bytesIn + (segsOut + segsIn) * 40;
            }
            finally { Marshal.FreeHGlobal(rod); Marshal.FreeHGlobal(rw); }
        }

        /// Contador total de bytes (enviados + recebidos) do adaptador, ou -1.
        public static long AdapterBytes(string id)
        {
            foreach (var ni in NetworkInterface.GetAllNetworkInterfaces())
            {
                if (ni.Id != id) continue;
                try { var s = ni.GetIPStatistics(); return s.BytesReceived + s.BytesSent; }
                catch { return -1; }
            }
            return -1;
        }

        // ---- teste de internet saindo por um IP de origem específico (a placa Wi-Fi)

        [DllImport("iphlpapi.dll", SetLastError = true)]
        static extern IntPtr IcmpCreateFile();

        [DllImport("iphlpapi.dll")]
        static extern bool IcmpCloseHandle(IntPtr h);

        [DllImport("iphlpapi.dll", SetLastError = true)]
        static extern uint IcmpSendEcho2Ex(IntPtr h, IntPtr ev, IntPtr apc, IntPtr ctx, uint src, uint dst,
            byte[] data, ushort size, IntPtr options, IntPtr reply, uint replySize, uint timeout);

        static uint IpToUint(string ip) { return BitConverter.ToUInt32(IPAddress.Parse(ip).GetAddressBytes(), 0); }

        /// Ping saindo pelo IP de origem informado. Retorna o tempo em ms ou -1.
        public static long PingFrom(string src, string dst, int timeoutMs)
        {
            IntPtr h = IcmpCreateFile();
            if (h == IntPtr.Zero || h == new IntPtr(-1)) return -1;
            IntPtr reply = Marshal.AllocHGlobal(512);
            try
            {
                var data = new byte[32];
                uint n = IcmpSendEcho2Ex(h, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, IpToUint(src), IpToUint(dst),
                    data, (ushort)data.Length, IntPtr.Zero, reply, 512, (uint)timeoutMs);
                if (n == 0) return -1;
                if (Marshal.ReadInt32(reply, 4) != 0) return -1; // Status != IP_SUCCESS
                return (uint)Marshal.ReadInt32(reply, 8);
            }
            catch { return -1; }
            finally
            {
                Marshal.FreeHGlobal(reply);
                IcmpCloseHandle(h);
            }
        }

        /// Conexão TCP saindo pelo IP de origem (para redes que bloqueiam ping). Retorna ms ou -1.
        public static long TcpFrom(string src, string dst, int port, int timeoutMs)
        {
            var sw = Stopwatch.StartNew();
            try
            {
                using (var s = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp))
                {
                    s.Bind(new IPEndPoint(IPAddress.Parse(src), 0));
                    var ar = s.BeginConnect(IPAddress.Parse(dst), port, null, null);
                    if (!ar.AsyncWaitHandle.WaitOne(timeoutMs)) return -1;
                    s.EndConnect(ar);
                    return sw.ElapsedMilliseconds;
                }
            }
            catch { return -1; }
        }

        public static int Run(string file, string args, out string output)
        {
            var psi = new ProcessStartInfo(file, args);
            psi.UseShellExecute = false;
            psi.CreateNoWindow = true;
            psi.RedirectStandardOutput = true;
            psi.RedirectStandardError = true;
            try
            {
                var enc = Encoding.GetEncoding(CultureInfo.CurrentCulture.TextInfo.OEMCodePage);
                psi.StandardOutputEncoding = enc;
                psi.StandardErrorEncoding = enc;
            }
            catch { }
            using (var p = Process.Start(psi))
            {
                string o = p.StandardOutput.ReadToEnd();
                string e = p.StandardError.ReadToEnd();
                p.WaitForExit(20000);
                output = (o + " " + e).Trim();
                return p.ExitCode;
            }
        }

        static string Netsh { get { return Path.Combine(Environment.SystemDirectory, "netsh.exe"); } }
        static string PowerShell { get { return Path.Combine(Environment.SystemDirectory, @"WindowsPowerShell\v1.0\powershell.exe"); } }

        public static int RunPs(string script, out string output)
        {
            string enc = Convert.ToBase64String(Encoding.Unicode.GetBytes("$ProgressPreference='SilentlyContinue'; " + script));
            return Run(PowerShell, "-NoProfile -NonInteractive -ExecutionPolicy Bypass -EncodedCommand " + enc, out output);
        }

        public static bool AddRoute(string ip, int ifIndex, string gw, out string output)
        {
            string ignored;
            DeleteRoute(ip, ifIndex, gw, out ignored);
            return Run(Netsh, string.Format("interface ipv4 add route prefix={0}/32 interface={1} nexthop={2} metric=1 store=active",
                ip, ifIndex, gw), out output) == 0;
        }

        public static bool DeleteRoute(string ip, int ifIndex, string gw, out string output)
        {
            return Run(Netsh, string.Format("interface ipv4 delete route prefix={0}/32 interface={1} nexthop={2} store=active",
                ip, ifIndex, gw), out output) == 0;
        }

        /// Retorna "Enabled|25" (métrica automática?|valor) ou null.
        public static string GetMetric(int ifIndex)
        {
            string o;
            RunPs(string.Format("$i = Get-NetIPInterface -InterfaceIndex {0} -AddressFamily IPv4 -ErrorAction Stop; " +
                "Write-Output ('METRIC=' + [string]$i.AutomaticMetric + '|' + [string]$i.InterfaceMetric)", ifIndex), out o);
            var m = Regex.Match(o, @"METRIC=(\w+)\|(\d+)");
            return m.Success ? m.Groups[1].Value + "|" + m.Groups[2].Value : null;
        }

        public static bool SetMetric(int ifIndex, int metric, out string output)
        {
            return Run(Netsh, string.Format("interface ipv4 set interface interface={0} metric={1}", ifIndex, metric), out output) == 0;
        }

        public static bool RestoreMetric(int ifIndex, string original, out string output)
        {
            output = "";
            if (string.IsNullOrEmpty(original)) return false;
            var parts = original.Split('|');
            string script;
            if (parts[0].Equals("Enabled", StringComparison.OrdinalIgnoreCase))
                script = string.Format("Set-NetIPInterface -InterfaceIndex {0} -AddressFamily IPv4 -AutomaticMetric Enabled -ErrorAction Stop", ifIndex);
            else
                script = string.Format("Set-NetIPInterface -InterfaceIndex {0} -AddressFamily IPv4 -InterfaceMetric {1} -ErrorAction Stop", ifIndex, parts.Length > 1 ? parts[1] : "25");
            return RunPs(script, out output) == 0;
        }
    }

    // ------------------------------------------------------------------ configuração

    class Config
    {
        public HashSet<string> Targets = new HashSet<string>();   // nomes de processo (minúsculo)
        public HashSet<string> Decided = new HashSet<string>();   // já marcados/desmarcados pelo usuário
        public Dictionary<string, HashSet<string>> Ips = new Dictionary<string, HashSet<string>>();
        public bool AutoActivate = true;
        public string Mode = "escudo";        // "escudo" ou "paraquedas"
        public int FailThreshold = 2;         // falhas seguidas para considerar o Wi-Fi caído
        public int RecoverSeconds = 20;       // segundos de Wi-Fi estável para voltar
        public bool Paraquedas { get { return Mode == "paraquedas"; } }
        public List<string> Suggestions = new List<string>();  // nomes que aparecem primeiro na lista
        public bool AutoMark = true;                            // marcar sugeridos sozinho
        public static readonly string[] DefaultSuggestions = { "Medivia", "Tibia", "PokeXGames" };

        public string Lang = "en";            // "en" (padrão), "pt", "es" ou "pl"

        static string AppData { get { return Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData); } }

        public static string Dir
        {
            get { return Path.Combine(AppData, "2ConnectionsForGames"); }
        }

        static string FilePath { get { return Path.Combine(Dir, "config.txt"); } }

        public static Config Load()
        {
            var c = new Config();
            try
            {
                bool sugInit = false;
                if (!File.Exists(FilePath)) { c.Suggestions.AddRange(DefaultSuggestions); return c; }
                foreach (var raw in File.ReadAllLines(FilePath, Encoding.UTF8))
                {
                    if (raw.StartsWith("suggestinit=")) { sugInit = true; continue; }
                    if (raw.StartsWith("suggest="))
                    {
                        string s = raw.Substring(8).Trim();
                        if (s.Length > 0 && !c.Suggestions.Any(x => x.Equals(s, StringComparison.OrdinalIgnoreCase)))
                            c.Suggestions.Add(s);
                        continue;
                    }
                    if (raw.StartsWith("automark=")) { c.AutoMark = raw.EndsWith("1"); continue; }
                    int eq = raw.IndexOf('=');
                    if (eq < 0) continue;
                    string k = raw.Substring(0, eq).Trim(), v = raw.Substring(eq + 1).Trim();
                    int num;
                    if (k == "auto") c.AutoActivate = v == "1";
                    else if (k == "lang") c.Lang = L.Norm(v);
                    else if (k == "mode") c.Mode = v == "paraquedas" ? "paraquedas" : "escudo";
                    else if (k == "fails" && int.TryParse(v, out num)) c.FailThreshold = Math.Max(1, Math.Min(10, num));
                    else if (k == "recover" && int.TryParse(v, out num)) c.RecoverSeconds = Math.Max(5, Math.Min(300, num));
                    else if (k == "target") c.Targets.Add(v);
                    else if (k == "decided") c.Decided.Add(v);
                    else if (k == "ip")
                    {
                        int bar = v.IndexOf('|');
                        if (bar > 0) c.AddIp(v.Substring(0, bar), v.Substring(bar + 1));
                    }
                }
                if (!sugInit) c.Suggestions.AddRange(DefaultSuggestions);
            }
            catch { }
            return c;
        }

        public bool AddIp(string name, string ip)
        {
            HashSet<string> set;
            if (!Ips.TryGetValue(name, out set)) { set = new HashSet<string>(); Ips[name] = set; }
            return set.Add(ip);
        }

        public void Save()
        {
            try
            {
                Directory.CreateDirectory(Dir);
                var sb = new StringBuilder();
                sb.AppendLine("auto=" + (AutoActivate ? "1" : "0"));
                sb.AppendLine("lang=" + Lang);
                sb.AppendLine("mode=" + Mode);
                sb.AppendLine("fails=" + FailThreshold);
                sb.AppendLine("recover=" + RecoverSeconds);
                sb.AppendLine("automark=" + (AutoMark ? "1" : "0"));
                sb.AppendLine("suggestinit=1");
                foreach (var s in Suggestions) sb.AppendLine("suggest=" + s);
                foreach (var t in Targets) sb.AppendLine("target=" + t);
                foreach (var d in Decided) sb.AppendLine("decided=" + d);
                foreach (var kv in Ips) foreach (var ip in kv.Value) sb.AppendLine("ip=" + kv.Key + "|" + ip);
                File.WriteAllText(FilePath, sb.ToString(), Encoding.UTF8);
            }
            catch { }
        }
    }

    // ------------------------------------------------------------------ monitor do Wi-Fi

    /// Testa a internet saindo pela placa Wi-Fi, numa thread separada (1 teste por segundo).
    class HealthMonitor
    {
        readonly object l = new object();
        string src;
        int fails;
        long rtt = -1;
        DateTime okSince = DateTime.MinValue;

        public string Source { set { lock (l) src = value; } }

        public void Start()
        {
            var t = new System.Threading.Thread(Loop);
            t.IsBackground = true;
            t.Start();
        }

        void Loop()
        {
            while (true)
            {
                string s;
                lock (l) s = src;
                long r = -1;
                if (s != null)
                {
                    r = NetUtil.PingFrom(s, "1.1.1.1", 700);
                    if (r < 0) r = NetUtil.PingFrom(s, "8.8.8.8", 700);
                    if (r < 0) r = NetUtil.TcpFrom(s, "1.1.1.1", 443, 900); // redes que bloqueiam ping
                }
                lock (l)
                {
                    if (r >= 0)
                    {
                        if (okSince == DateTime.MinValue) okSince = DateTime.Now;
                        fails = 0;
                        rtt = r;
                    }
                    else
                    {
                        fails++;
                        rtt = -1;
                        okSince = DateTime.MinValue;
                    }
                }
                System.Threading.Thread.Sleep(r >= 0 ? 1000 : 250);
            }
        }

        public void Snapshot(out int f, out long r, out DateTime since)
        {
            lock (l) { f = fails; r = rtt; since = okSince; }
        }
    }

    // ------------------------------------------------------------------ idioma

    /// Textos em inglês (padrão), português, espanhol (Venezuela) ou polonês.
    /// As chamadas continuam T(inglês, português); espanhol e polonês vêm de Translations.cs,
    /// procurados pelo texto em inglês (se faltar, mostra o inglês).
    static class L
    {
        public static string Lang = "en";
        public static bool Pt { get { return Lang == "pt"; } }

        public static string Norm(string code)
        {
            code = (code ?? "").Trim().ToLowerInvariant();
            return code == "pt" || code == "es" || code == "pl" ? code : "en";
        }

        public static string T(string en, string pt)
        {
            if (Lang == "en") return en;
            if (Lang == "pt") return pt;
            return Translations.Get(Lang, en);
        }
    }

    // ------------------------------------------------------------------ tema escuro

    static class Theme
    {
        public static readonly Color Bg = Color.FromArgb(22, 23, 26);
        public static readonly Color Surface = Color.FromArgb(31, 33, 37);
        public static readonly Color SurfaceHi = Color.FromArgb(40, 43, 49);
        public static readonly Color Input = Color.FromArgb(24, 26, 29);
        public static readonly Color Border = Color.FromArgb(52, 56, 63);
        public static readonly Color Text = Color.FromArgb(228, 230, 234);
        public static readonly Color Dim = Color.FromArgb(146, 153, 163);
        public static readonly Color Accent = Color.FromArgb(88, 150, 255);
        public static readonly Color Green = Color.FromArgb(70, 190, 100);
        public static readonly Color Orange = Color.FromArgb(232, 165, 60);
        public static readonly Color Red = Color.FromArgb(240, 90, 86);
        public static readonly Color BtnGreen = Color.FromArgb(33, 128, 62);
        public static readonly Color BtnRed = Color.FromArgb(170, 45, 45);
        public static readonly Color Selected = Color.FromArgb(33, 46, 68);

        [DllImport("uxtheme.dll", CharSet = CharSet.Unicode)]
        static extern int SetWindowTheme(IntPtr h, string app, string id);

        [DllImport("dwmapi.dll")]
        static extern int DwmSetWindowAttribute(IntPtr h, int attr, ref int val, int size);

        [DllImport("user32.dll")]
        static extern IntPtr SendMessage(IntPtr h, int msg, IntPtr w, IntPtr l);

        public static void DarkTitleBar(IntPtr h)
        {
            try
            {
                int on = 1;
                if (DwmSetWindowAttribute(h, 20, ref on, 4) != 0) DwmSetWindowAttribute(h, 19, ref on, 4);
            }
            catch { }
        }

        /// Barras de rolagem e partes nativas no estilo escuro do Windows.
        public static void DarkControl(Control c)
        {
            EventHandler apply = delegate { try { SetWindowTheme(c.Handle, "DarkMode_Explorer", null); } catch { } };
            if (c.IsHandleCreated) apply(c, EventArgs.Empty); else c.HandleCreated += apply;
        }

        public static void DarkListView(ListView lv)
        {
            lv.BackColor = Surface;
            lv.ForeColor = Text;
            lv.BorderStyle = BorderStyle.None;
            EventHandler apply = delegate
            {
                try
                {
                    SetWindowTheme(lv.Handle, "DarkMode_Explorer", null);
                    IntPtr hdr = SendMessage(lv.Handle, 0x101F /*LVM_GETHEADER*/, IntPtr.Zero, IntPtr.Zero);
                    if (hdr != IntPtr.Zero) SetWindowTheme(hdr, "DarkMode_ItemsView", null);
                    new HeaderTextPainter(lv);
                }
                catch { }
            };
            if (lv.IsHandleCreated) apply(lv, EventArgs.Empty); else lv.HandleCreated += apply;
        }

        [DllImport("gdi32.dll")] static extern int SetTextColor(IntPtr hdc, int color);

        [StructLayout(LayoutKind.Sequential)]
        struct NMHDR { public IntPtr hwndFrom; public IntPtr idFrom; public int code; }

        [StructLayout(LayoutKind.Sequential)]
        struct NMCUSTOMDRAW { public NMHDR hdr; public int dwDrawStage; public IntPtr hdc; }

        /// Paints the column header captions (Program / Window / Status) in light text:
        /// the dark header theme otherwise draws them almost black on dark gray.
        sealed class HeaderTextPainter : NativeWindow
        {
            readonly IntPtr header;
            readonly int color;
            public HeaderTextPainter(ListView lv)
            {
                header = SendMessage(lv.Handle, 0x101F /*LVM_GETHEADER*/, IntPtr.Zero, IntPtr.Zero);
                color = ColorTranslator.ToWin32(Theme.Text);
                AssignHandle(lv.Handle);
                lv.HandleDestroyed += delegate { ReleaseHandle(); };
            }
            protected override void WndProc(ref Message m)
            {
                if (m.Msg == 0x004E /*WM_NOTIFY*/)
                {
                    var nm = (NMCUSTOMDRAW)Marshal.PtrToStructure(m.LParam, typeof(NMCUSTOMDRAW));
                    if (nm.hdr.hwndFrom == header && nm.hdr.code == -12 /*NM_CUSTOMDRAW*/)
                    {
                        if (nm.dwDrawStage == 0x1 /*CDDS_PREPAINT*/) { m.Result = (IntPtr)0x20; /*CDRF_NOTIFYITEMDRAW*/ return; }
                        if (nm.dwDrawStage == 0x10001 /*CDDS_ITEMPREPAINT*/)
                        {
                            SetTextColor(nm.hdc, color);
                            m.Result = IntPtr.Zero; /*CDRF_DODEFAULT*/
                            return;
                        }
                    }
                }
                base.WndProc(ref m);
            }
        }

        static int Clamp(int v) { return v < 0 ? 0 : (v > 255 ? 255 : v); }

        /// Textura bem sutil: ruído fino + linhas diagonais quase invisíveis.
        public static Bitmap MakeTexture()
        {
            const int n = 160;
            var bmp = new Bitmap(n, n);
            var rnd = new Random(7);
            for (int y = 0; y < n; y++)
                for (int x = 0; x < n; x++)
                {
                    int v = rnd.Next(-2, 3);
                    if ((x + y) % 10 == 0) v += 3;
                    bmp.SetPixel(x, y, Color.FromArgb(Clamp(Bg.R + v), Clamp(Bg.G + v), Clamp(Bg.B + v + 1)));
                }
            return bmp;
        }

        public static GraphicsPath Round(RectangleF r, float rad)
        {
            var p = new GraphicsPath();
            float d = rad * 2;
            if (d <= 0 || d > r.Width || d > r.Height) { p.AddRectangle(r); return p; }
            p.AddArc(r.X, r.Y, d, d, 180, 90);
            p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
            p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
            p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
            p.CloseFigure();
            return p;
        }

        public static Button MakeButton()
        {
            var b = new Button();
            b.FlatStyle = FlatStyle.Flat;
            b.UseVisualStyleBackColor = false;
            b.BackColor = SurfaceHi;
            b.ForeColor = Text;
            b.FlatAppearance.BorderColor = Border;
            b.FlatAppearance.MouseOverBackColor = Color.FromArgb(52, 56, 63);
            b.FlatAppearance.MouseDownBackColor = Color.FromArgb(62, 67, 75);
            b.Cursor = Cursors.Hand;
            return b;
        }
    }

    // ------------------------------------------------------------------ controles desenhados

    /// Painel com cantos arredondados (deixa a textura do fundo aparecer se Fill tiver transparência).
    class Card : Panel
    {
        public Color Fill = Theme.Surface;
        public Color Edge = Theme.Border;
        public int Radius = 10;

        public Card()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer |
                     ControlStyles.ResizeRedraw | ControlStyles.SupportsTransparentBackColor, true);
            BackColor = Color.Transparent;
            AutoSizeMode = AutoSizeMode.GrowAndShrink;
        }

        /// Coloca o conteúdo respeitando o Padding (o Panel só aplica Padding em filhos com Dock).
        public void Put(Control inner)
        {
            inner.Location = new Point(Padding.Left, Padding.Top);
            Controls.Add(inner);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            var r = new RectangleF(0.5f, 0.5f, Width - 1.5f, Height - 1.5f);
            using (var path = Theme.Round(r, Radius))
            using (var b = new SolidBrush(Fill))
            using (var p = new Pen(Edge))
            {
                g.FillPath(b, path);
                g.DrawPath(p, path);
            }
            base.OnPaint(e);
        }
    }

    /// Botão de aba (as abas são desenhadas aqui para combinar com o tema escuro).
    class TabButton : Control
    {
        bool selected, hover;
        public bool Selected { get { return selected; } set { selected = value; Invalidate(); } }

        public TabButton()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer |
                     ControlStyles.ResizeRedraw | ControlStyles.SupportsTransparentBackColor, true);
            BackColor = Color.Transparent;
            Cursor = Cursors.Hand;
            Font = new Font("Segoe UI", 10F, FontStyle.Bold);
            Margin = new Padding(0, 0, 4, 0);
            AutoSize = true;
        }

        public override Size GetPreferredSize(Size proposedSize)
        {
            var s = TextRenderer.MeasureText(Text, Font);
            return new Size(s.Width + Font.Height * 2, Font.Height * 2 + 4);
        }

        protected override void OnTextChanged(EventArgs e)
        {
            base.OnTextChanged(e);
            if (Parent != null) Parent.PerformLayout();
            Invalidate();
        }

        protected override void OnMouseEnter(EventArgs e) { hover = true; Invalidate(); base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { hover = false; Invalidate(); base.OnMouseLeave(e); }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            var r = new RectangleF(0.5f, 0.5f, Width - 1.5f, Height - 1.5f);
            if (selected || hover)
                using (var path = Theme.Round(r, 7))
                using (var b = new SolidBrush(selected ? Theme.Surface : Color.FromArgb(200, 32, 34, 38)))
                    g.FillPath(b, path);
            TextRenderer.DrawText(g, Text, Font, new Rectangle(0, 0, Width, Height - 2),
                selected || hover ? Theme.Text : Theme.Dim,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
            if (selected)
                using (var b = new SolidBrush(Theme.Accent))
                    g.FillRectangle(b, Font.Height * 0.8f, Height - 3, Width - Font.Height * 1.6f, 3);
        }
    }

    static class Flags
    {
        public static void Brazil(Graphics g, Rectangle r)
        {
            using (var b = new SolidBrush(Color.FromArgb(0, 156, 59))) g.FillRectangle(b, r);
            float mx = r.Width * 0.09f, my = r.Height * 0.13f;
            var pts = new[] {
                new PointF(r.X + r.Width / 2f, r.Y + my),
                new PointF(r.Right - mx, r.Y + r.Height / 2f),
                new PointF(r.X + r.Width / 2f, r.Bottom - my),
                new PointF(r.X + mx, r.Y + r.Height / 2f) };
            using (var b = new SolidBrush(Color.FromArgb(255, 223, 0))) g.FillPolygon(b, pts);
            float d = r.Height * 0.5f;
            var c = new RectangleF(r.X + (r.Width - d) / 2f, r.Y + (r.Height - d) / 2f, d, d);
            using (var b = new SolidBrush(Color.FromArgb(0, 39, 118))) g.FillEllipse(b, c);
            var state = g.Save();
            using (var clip = new GraphicsPath())
            {
                clip.AddEllipse(c);
                g.SetClip(clip, CombineMode.Intersect);
            }
            using (var p = new Pen(Color.White, Math.Max(1f, r.Height * 0.07f)))
                g.DrawArc(p, c.X - d * 0.35f, c.Y + d * 0.3f, d * 1.7f, d * 1.5f, 200, 140);
            g.Restore(state);
        }

        public static void UK(Graphics g, Rectangle r)
        {
            var state = g.Save();
            g.SetClip(r, CombineMode.Intersect);
            using (var b = new SolidBrush(Color.FromArgb(1, 33, 105))) g.FillRectangle(b, r);
            float h = r.Height;
            using (var w = new Pen(Color.White, h * 0.22f))
            {
                g.DrawLine(w, r.Left, r.Top, r.Right, r.Bottom);
                g.DrawLine(w, r.Right, r.Top, r.Left, r.Bottom);
            }
            using (var red = new Pen(Color.FromArgb(200, 16, 46), h * 0.08f))
            {
                g.DrawLine(red, r.Left, r.Top, r.Right, r.Bottom);
                g.DrawLine(red, r.Right, r.Top, r.Left, r.Bottom);
            }
            float cw = h * 0.34f;
            g.FillRectangle(Brushes.White, r.X + (r.Width - cw) / 2f, r.Y, cw, h);
            g.FillRectangle(Brushes.White, r.X, r.Y + (h - cw) / 2f, r.Width, cw);
            float rw = h * 0.2f;
            using (var red = new SolidBrush(Color.FromArgb(200, 16, 46)))
            {
                g.FillRectangle(red, r.X + (r.Width - rw) / 2f, r.Y, rw, h);
                g.FillRectangle(red, r.X, r.Y + (h - rw) / 2f, r.Width, rw);
            }
            g.Restore(state);
        }

        /// Estrela de cinco pontas centrada em (cx, cy).
        static void Star(Graphics g, Brush b, float cx, float cy, float outer)
        {
            float inner = outer * 0.4f;
            var pts = new PointF[10];
            for (int i = 0; i < 10; i++)
            {
                double a = -Math.PI / 2 + i * Math.PI / 5;
                float rad = i % 2 == 0 ? outer : inner;
                pts[i] = new PointF(cx + (float)(Math.Cos(a) * rad), cy + (float)(Math.Sin(a) * rad));
            }
            g.FillPolygon(b, pts);
        }

        public static void Venezuela(Graphics g, Rectangle r)
        {
            float h = r.Height, s = h / 3f;
            using (var b = new SolidBrush(Color.FromArgb(255, 204, 0))) g.FillRectangle(b, r.X, r.Y, r.Width, s + 0.5f);
            using (var b = new SolidBrush(Color.FromArgb(0, 36, 125))) g.FillRectangle(b, r.X, r.Y + s, r.Width, s + 0.5f);
            using (var b = new SolidBrush(Color.FromArgb(207, 20, 43))) g.FillRectangle(b, r.X, r.Y + 2 * s, r.Width, h - 2 * s);
            // arco de 8 estrelas brancas no centro da faixa azul
            float cx = r.X + r.Width / 2f, cy = r.Y + h * 0.80f, rad = h * 0.36f;
            float star = Math.Max(0.9f, h * 0.055f);
            for (int i = 0; i < 8; i++)
            {
                double a = (205 + i * (130.0 / 7)) * Math.PI / 180;
                Star(g, Brushes.White, cx + (float)(Math.Cos(a) * rad), cy + (float)(Math.Sin(a) * rad), star);
            }
        }

        public static void Poland(Graphics g, Rectangle r)
        {
            float half = r.Height / 2f;
            using (var b = new SolidBrush(Color.FromArgb(244, 244, 244))) g.FillRectangle(b, r.X, r.Y, r.Width, half + 0.5f);
            using (var b = new SolidBrush(Color.FromArgb(220, 20, 60))) g.FillRectangle(b, r.X, r.Y + half, r.Width, r.Height - half);
            // borda sutil na metade branca para não sumir no fundo escuro
            using (var p = new Pen(Color.FromArgb(70, 0, 0, 0))) g.DrawLine(p, r.X, r.Y + half, r.Right, r.Y + half);
            using (var p = new Pen(Color.FromArgb(60, 0, 0, 0))) g.DrawRectangle(p, r.X, r.Y, r.Width - 1, half);
        }
    }

    /// Bandeira clicável para trocar o idioma.
    class FlagButton : Control
    {
        public readonly string Code;
        readonly Action<Graphics, Rectangle> draw;
        bool selected, hover;
        public bool Selected { get { return selected; } set { selected = value; Invalidate(); } }

        public FlagButton(string code, Action<Graphics, Rectangle> draw)
        {
            Code = code;
            this.draw = draw;
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer |
                     ControlStyles.ResizeRedraw | ControlStyles.SupportsTransparentBackColor, true);
            BackColor = Color.Transparent;
            Cursor = Cursors.Hand;
            Size = new Size(36, 26);
            Margin = new Padding(6, 0, 0, 0);
        }

        protected override void OnMouseEnter(EventArgs e) { hover = true; Invalidate(); base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { hover = false; Invalidate(); base.OnMouseLeave(e); }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            var r = new Rectangle(2, 2, Width - 5, Height - 5);
            using (var path = Theme.Round(r, 3))
            {
                var st = g.Save();
                g.SetClip(path, CombineMode.Intersect);
                draw(g, r);
                if (!selected)
                    using (var dim = new SolidBrush(Color.FromArgb(hover ? 50 : 120, 0, 0, 0))) g.FillRectangle(dim, r);
                g.Restore(st);
                using (var p = new Pen(selected ? Theme.Accent : Theme.Border, selected ? 2f : 1f)) g.DrawPath(p, path);
            }
        }
    }

    // ------------------------------------------------------------------ janela

    class ProgSorter : System.Collections.IComparer
    {
        public int Compare(object x, object y)
        {
            var a = (ListViewItem)x; var b = (ListViewItem)y;
            int c = b.Checked.CompareTo(a.Checked);
            if (c != 0) return c;
            return string.Compare(a.Text, b.Text, StringComparison.OrdinalIgnoreCase);
        }
    }

    class MainForm : Form
    {
        const int PhoneMetric = 500;
        const string AppName = "2Connections For Games";

        readonly Config cfg = Config.Load();
        readonly List<Action> texts = new List<Action>();   // reaplicados ao trocar o idioma
        float dpi = 1f;

        // programas e sugestões
        readonly HashSet<string> iconTried = new HashSet<string>();
        readonly Dictionary<string, ListViewItem> progItems = new Dictionary<string, ListViewItem>();
        ImageList imgProg;
        ListViewGroup grpSug, grpOther;
        Font boldProgFont;
        ListBox lstSug;
        TextBox txtSug;
        CheckBox chkAutoMark;

        // paraquedas
        readonly HealthMonitor health = new HealthMonitor();
        bool failoverOn;
        int drops;
        DateTime lastDrop;
        RadioButton rbEscudo, rbPara;
        Card cardEscudo, cardPara;
        Label lblHealth, lblDrops;
        NumericUpDown numFails, numRecover;

        // rede
        readonly HashSet<string> baseline = new HashSet<string>();
        readonly Dictionary<int, string> metricOriginal = new Dictionary<int, string>();
        readonly HashSet<string> routed = new HashSet<string>();
        readonly HashSet<string> failed = new HashSet<string>();
        List<ConnView> conns = new List<ConnView>();
        AdapterInfo phone, mainNet;
        string lastPhoneKey = "", forcedAdapterId, adapterSig = "", connSig = "", lastError = "";
        int routedIfIndex; string routedGw;
        bool active, busy, suppress, reallyClose, trayTipShown;
        int tickCount;

        // consumo
        readonly UsageStore usageStore = UsageStore.Load();
        readonly Dictionary<int, ClientUsage> clients = new Dictionary<int, ClientUsage>();
        readonly Dictionary<string, long> connLast = new Dictionary<string, long>();
        DateTime lastAccount = DateTime.MinValue;
        long adapterLast = -1;
        string adapterLastKey = "";
        double phoneRate;
        bool statsWarned;
        Label lblUsage;
        ListView lvUse;
        Font boldUseFont;

        // interface
        System.Windows.Forms.Timer timer;
        Label lblPhone, lblPhoneDetail, lblMain, lblState, lblHint;
        ComboBox cmbAdapter;
        ListView lvProg, lvConn;
        Button btnToggle;
        CheckBox chkAuto;
        TextBox txtLog;
        NotifyIcon tray;
        FlagButton flagEn, flagEs, flagPt, flagPl;
        readonly List<TabButton> tabButtons = new List<TabButton>();
        readonly List<Control> tabPages = new List<Control>();

        static readonly Color Green = Theme.Green;
        static readonly Color Orange = Theme.Orange;
        static readonly Color Red = Theme.Red;

        static string T(string en, string pt) { return L.T(en, pt); }

        public MainForm()
        {
            L.Lang = cfg.Lang;
            AutoScaleMode = AutoScaleMode.Dpi;
            AutoScaleDimensions = new SizeF(96F, 96F);
            Text = AppName;
            Font = new Font("Segoe UI", 9.5F);
            ForeColor = Theme.Text;
            BackColor = Theme.Bg;
            BackgroundImage = Theme.MakeTexture();
            BackgroundImageLayout = ImageLayout.Tile;
            DoubleBuffered = true;
            Size = new Size(1010, 820);   // espaço para os textos mais longos (espanhol/polonês)
            using (var g = CreateGraphics()) dpi = g.DpiX / 96f;
            MinimumSize = new Size(760, 640);
            StartPosition = FormStartPosition.CenterScreen;
            Icon = MakeIcon();

            BuildUi();

            tray = new NotifyIcon();
            tray.Icon = Icon;
            tray.Text = AppName;
            tray.Visible = true;
            var menu = new ContextMenu();
            var miOpen = menu.MenuItems.Add("", delegate { ShowFromTray(); });
            var miExit = menu.MenuItems.Add("", delegate { reallyClose = true; Close(); });
            Bind(() => miOpen.Text = T("Open", "Abrir"));
            Bind(() => miExit.Text = T("Exit (turns everything back to Wi-Fi)", "Sair (volta tudo para o Wi-Fi)"));
            tray.ContextMenu = menu;
            tray.DoubleClick += delegate { ShowFromTray(); };

            timer = new System.Windows.Forms.Timer();
            timer.Interval = 2000;
            timer.Tick += delegate { Tick(); };

            Load += OnLoad;
            Shown += delegate { EqualizeCards(); };
            Resize += delegate
            {
                if (WindowState == FormWindowState.Minimized)
                {
                    Hide();
                    if (!trayTipShown)
                    {
                        trayTipShown = true;
                        tray.ShowBalloonTip(3000, AppName,
                            T("Still running here. Double-click the icon to open.",
                              "Continuo funcionando aqui. Clique duas vezes no ícone para abrir."), ToolTipIcon.Info);
                    }
                }
            };
            FormClosing += OnClosing;
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            Theme.DarkTitleBar(Handle);
        }

        // ---------------------------------------------------------- textos / idioma

        void Bind(Action a) { a(); texts.Add(a); }
        void Tx(Control c, string en, string pt) { Bind(() => c.Text = T(en, pt)); }
        void Tx(ColumnHeader c, string en, string pt) { Bind(() => c.Text = T(en, pt)); }

        void SetLanguage(string code)
        {
            code = L.Norm(code);
            if (L.Lang == code) return;
            L.Lang = code;
            cfg.Lang = code;
            cfg.Save();
            ApplyLanguageSmoothly(delegate
            {
                SuspendLayout();
                foreach (var a in texts) a();
                adapterSig = "";
                connSig = "";
                flagEn.Selected = code == "en";
                flagEs.Selected = code == "es";
                flagPt.Selected = code == "pt";
                flagPl.Selected = code == "pl";
                UpdateToggle();
                UpdatePhone();
                UpdateStatusUi();
                UpdateUsageUi();
                UpdateModeUi();
                RefreshPrograms();
                ResumeLayout(true);
                EqualizeCards();
                PerformLayout();
            });
            Log(T("Language: English", "Idioma: Português"));
        }

        // ---- troca de idioma sem "glitch"
        // Sem isso, cada texto trocado redesenha em cascata os painéis transparentes e a janela
        // aparece se montando aos pedaços. Aqui o desenho fica congelado (WM_SETREDRAW) enquanto
        // tudo muda, e depois a janela inteira é redesenhada uma vez só, num buffer único
        // (WS_EX_COMPOSITED ligado só durante esse redesenho).

        [DllImport("user32.dll")]
        static extern IntPtr SendMessage(IntPtr h, int msg, IntPtr w, IntPtr l);

        [DllImport("user32.dll")]
        static extern bool RedrawWindow(IntPtr h, IntPtr rect, IntPtr rgn, uint flags);

        [DllImport("user32.dll", EntryPoint = "GetWindowLong")]
        static extern int GetWindowLong32(IntPtr h, int index);

        [DllImport("user32.dll", EntryPoint = "SetWindowLong")]
        static extern int SetWindowLong32(IntPtr h, int index, int value);

        const int WM_SETREDRAW = 0x000B;
        const int GWL_EXSTYLE = -20;
        const int WS_EX_COMPOSITED = 0x02000000;
        const uint RDW_INVALIDATE = 0x0001, RDW_ERASE = 0x0004, RDW_ALLCHILDREN = 0x0080,
                   RDW_UPDATENOW = 0x0100, RDW_FRAME = 0x0400;

        void ApplyLanguageSmoothly(Action apply)
        {
            if (!IsHandleCreated || !Visible) { apply(); return; }
            Cursor = Cursors.WaitCursor;
            SendMessage(Handle, WM_SETREDRAW, IntPtr.Zero, IntPtr.Zero);
            try { apply(); }
            finally
            {
                int ex = GetWindowLong32(Handle, GWL_EXSTYLE);
                SetWindowLong32(Handle, GWL_EXSTYLE, ex | WS_EX_COMPOSITED);
                SendMessage(Handle, WM_SETREDRAW, new IntPtr(1), IntPtr.Zero);
                RedrawWindow(Handle, IntPtr.Zero, IntPtr.Zero,
                    RDW_INVALIDATE | RDW_ERASE | RDW_ALLCHILDREN | RDW_UPDATENOW | RDW_FRAME);
                SetWindowLong32(Handle, GWL_EXSTYLE, ex);
                Cursor = Cursors.Default;
            }
        }

        string ModeName { get { return cfg.Paraquedas ? T("Parachute", "Paraquedas") : T("Shield", "Escudo"); } }

        // ---------------------------------------------------------- construção da interface

        int S(int v) { return (int)Math.Round(v * dpi); }

        static Icon MakeIcon()
        {
            var bmp = new Bitmap(32, 32);
            using (var g = Graphics.FromImage(bmp))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.Clear(Color.Transparent);
                using (var b = new SolidBrush(Theme.Accent)) g.FillEllipse(b, 1, 1, 30, 30);
                using (var p = new Pen(Color.White, 3))
                {
                    p.EndCap = LineCap.ArrowAnchor;
                    g.DrawLine(p, 8, 11, 24, 11);
                    g.DrawLine(p, 24, 21, 8, 21);
                }
            }
            return Icon.FromHandle(bmp.GetHicon());
        }

        static Label MakeLabel(Color color, float size, FontStyle style)
        {
            var l = new Label();
            l.AutoSize = true;
            l.ForeColor = color;
            l.BackColor = Color.Transparent;
            l.Font = new Font("Segoe UI", size, style);
            return l;
        }

        Label TLabel(string en, string pt, Color color, float size, FontStyle style)
        {
            var l = MakeLabel(color, size, style);
            Tx(l, en, pt);
            return l;
        }

        Label RowLabel(string en, string pt)
        {
            var l = TLabel(en, pt, Theme.Text, 9.5F, FontStyle.Regular);
            l.Margin = new Padding(3, 7, 3, 0);
            return l;
        }

        static FlowLayoutPanel MakeFlow(FlowDirection dir)
        {
            var f = new FlowLayoutPanel();
            f.AutoSize = true;
            f.WrapContents = false;
            f.FlowDirection = dir;
            f.BackColor = Color.Transparent;
            return f;
        }

        static FlowLayoutPanel MakeRow(params Control[] items)
        {
            var f = MakeFlow(FlowDirection.LeftToRight);
            f.Margin = new Padding(0, 4, 0, 4);
            foreach (var c in items) f.Controls.Add(c);
            return f;
        }

        static TableLayoutPanel MakeTable(int cols, int rows)
        {
            var t = new TableLayoutPanel();
            t.Dock = DockStyle.Fill;
            t.ColumnCount = cols;
            t.RowCount = rows;
            t.BackColor = Color.Transparent;
            return t;
        }

        Button TButton(string en, string pt)
        {
            var b = Theme.MakeButton();
            Tx(b, en, pt);
            return b;
        }

        static void DoubleBuffer(Control c)
        {
            var p = typeof(Control).GetProperty("DoubleBuffered",
                System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
            if (p != null) p.SetValue(c, true, null);
        }

        ListView MakeListView()
        {
            var lv = new ListView();
            lv.Dock = DockStyle.Fill;
            lv.View = View.Details;
            lv.FullRowSelect = true;
            lv.Font = new Font("Segoe UI", 10F);
            Theme.DarkListView(lv);
            DoubleBuffer(lv);
            return lv;
        }

        void BuildUi()
        {
            var root = MakeTable(1, 4);
            root.Padding = new Padding(12);
            root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            root.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            root.RowStyles.Add(new RowStyle(SizeType.Absolute, 112));
            Controls.Add(root);

            // ---- topo: estado do celular, idioma e botão principal
            var header = new Card();
            header.Fill = Color.FromArgb(215, 31, 33, 37);   // deixa a textura aparecer de leve
            header.Dock = DockStyle.Fill;
            header.AutoSize = true;
            header.Padding = new Padding(16, 12, 16, 12);
            header.Margin = new Padding(0, 0, 0, 10);

            var top = MakeTable(2, 1);
            top.AutoSize = true;
            top.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            top.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));

            var info = MakeFlow(FlowDirection.TopDown);
            info.Dock = DockStyle.Fill;
            var brand = MakeLabel(Theme.Accent, 9F, FontStyle.Bold);
            brand.Text = AppName.ToUpperInvariant();
            brand.Margin = new Padding(3, 0, 3, 6);
            lblPhone = MakeLabel(Orange, 13F, FontStyle.Bold);
            lblPhoneDetail = MakeLabel(Theme.Dim, 9F, FontStyle.Regular);
            lblMain = MakeLabel(Theme.Text, 9F, FontStyle.Regular);
            lblMain.Margin = new Padding(3, 5, 3, 0);
            lblHint = MakeLabel(Orange, 9.5F, FontStyle.Bold);
            lblHint.Margin = new Padding(3, 6, 3, 0);
            info.Controls.Add(brand);
            info.Controls.Add(lblPhone);
            info.Controls.Add(lblPhoneDetail);
            info.Controls.Add(lblMain);
            info.Controls.Add(lblHint);

            var act = MakeFlow(FlowDirection.TopDown);
            act.Anchor = AnchorStyles.Top | AnchorStyles.Right;

            var flags = MakeFlow(FlowDirection.LeftToRight);
            flags.Anchor = AnchorStyles.Right;
            flags.Margin = new Padding(0, 0, 0, 8);
            var lang = MakeLabel(Theme.Dim, 8.5F, FontStyle.Regular);
            lang.Margin = new Padding(0, 6, 2, 0);
            Tx(lang, "Language", "Idioma");
            flagEn = new FlagButton("en", Flags.UK);
            flagEs = new FlagButton("es", Flags.Venezuela);
            flagPt = new FlagButton("pt", Flags.Brazil);
            flagPl = new FlagButton("pl", Flags.Poland);
            var tip = new ToolTip();
            tip.SetToolTip(flagEn, "English");
            tip.SetToolTip(flagEs, "Español");
            tip.SetToolTip(flagPt, "Português");
            tip.SetToolTip(flagPl, "Polski");
            flags.Controls.Add(lang);
            foreach (var fb in new[] { flagEn, flagEs, flagPt, flagPl })
            {
                var f = fb;
                f.Selected = f.Code == L.Lang;
                f.Click += delegate { SetLanguage(f.Code); };
                flags.Controls.Add(f);
            }

            btnToggle = new Button();
            btnToggle.Size = new Size(260, 46);
            btnToggle.FlatStyle = FlatStyle.Flat;
            btnToggle.UseVisualStyleBackColor = false;
            btnToggle.FlatAppearance.BorderSize = 0;
            btnToggle.ForeColor = Color.White;
            btnToggle.Font = new Font("Segoe UI", 11F, FontStyle.Bold);
            btnToggle.Cursor = Cursors.Hand;
            btnToggle.Margin = new Padding(3, 0, 3, 0);
            btnToggle.Click += delegate { if (active) StopSeparation(true); else StartSeparation(); };
            lblState = MakeLabel(Theme.Dim, 10F, FontStyle.Bold);
            lblState.Margin = new Padding(3, 7, 3, 0);
            chkAuto = new CheckBox();
            chkAuto.AutoSize = true;
            chkAuto.BackColor = Color.Transparent;
            chkAuto.ForeColor = Theme.Text;
            Tx(chkAuto, "Start automatically when the phone connects", "Ativar sozinho quando o celular conectar");
            chkAuto.Checked = cfg.AutoActivate;
            chkAuto.CheckedChanged += delegate { cfg.AutoActivate = chkAuto.Checked; cfg.Save(); };
            act.Controls.Add(flags);
            act.Controls.Add(btnToggle);
            act.Controls.Add(lblState);
            act.Controls.Add(chkAuto);

            top.Controls.Add(info, 0, 0);
            top.Controls.Add(act, 1, 0);
            header.Controls.Add(top);
            root.Controls.Add(header, 0, 0);

            // ---- abas
            var strip = MakeFlow(FlowDirection.LeftToRight);
            strip.Margin = new Padding(0, 0, 0, 0);
            root.Controls.Add(strip, 0, 1);

            var content = new Card();
            content.Dock = DockStyle.Fill;
            content.Padding = new Padding(12);
            content.Margin = new Padding(0, 0, 0, 0);
            root.Controls.Add(content, 0, 2);

            AddTab(strip, content, "Programs", "Programas", BuildProgramsPage());
            AddTab(strip, content, "Mode", "Modo", BuildModePage());
            AddTab(strip, content, "Data usage", "Consumo", BuildUsagePage());
            AddTab(strip, content, "Connections", "Conexões", BuildConnPage());
            AddTab(strip, content, "Suggestions", "Sugestões", BuildSuggestPage());
            SelectTab(0);

            // ---- log
            var logCard = new Card();
            logCard.Fill = Color.FromArgb(20, 21, 24);
            logCard.Dock = DockStyle.Fill;
            logCard.Padding = new Padding(10, 8, 6, 8);
            logCard.Margin = new Padding(0, 10, 0, 0);
            txtLog = new TextBox();
            txtLog.Dock = DockStyle.Fill;
            txtLog.Multiline = true;
            txtLog.ReadOnly = true;
            txtLog.ScrollBars = ScrollBars.Vertical;
            txtLog.BorderStyle = BorderStyle.None;
            txtLog.BackColor = Color.FromArgb(20, 21, 24);
            txtLog.ForeColor = Color.FromArgb(170, 178, 188);
            txtLog.Font = new Font("Consolas", 9F);
            Theme.DarkControl(txtLog);
            logCard.Controls.Add(txtLog);
            root.Controls.Add(logCard, 0, 3);

            UpdateToggle();
            UpdateModeUi();
        }

        void AddTab(FlowLayoutPanel strip, Control host, string en, string pt, Control page)
        {
            var b = new TabButton();
            Tx(b, en, pt);
            int index = tabButtons.Count;
            b.Click += delegate { SelectTab(index); };
            strip.Controls.Add(b);
            tabButtons.Add(b);
            page.Dock = DockStyle.Fill;
            page.Visible = false;
            host.Controls.Add(page);
            tabPages.Add(page);
        }

        void SelectTab(int index)
        {
            for (int i = 0; i < tabPages.Count; i++)
            {
                tabButtons[i].Selected = i == index;
                tabPages[i].Visible = i == index;
            }
        }

        static Panel NewPage()
        {
            var p = new Panel();
            p.BackColor = Color.Transparent;
            return p;
        }

        // ---- Programas
        Control BuildProgramsPage()
        {
            var page = NewPage();
            var t = MakeTable(1, 3);
            t.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            t.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            t.RowStyles.Add(new RowStyle(SizeType.AutoSize));

            var head = TLabel("Check the programs that should use the phone's internet.",
                              "Marque os programas que devem usar a internet do celular.", Theme.Dim, 9.5F, FontStyle.Regular);
            head.Margin = new Padding(3, 0, 3, 8);

            imgProg = new ImageList();
            imgProg.ColorDepth = ColorDepth.Depth32Bit;
            imgProg.ImageSize = new Size(S(24), S(24));
            imgProg.Images.Add("_default", SystemIcons.Application.ToBitmap());

            lvProg = MakeListView();
            lvProg.CheckBoxes = true;
            lvProg.HideSelection = true;
            lvProg.ShowGroups = true;
            lvProg.SmallImageList = imgProg;
            Tx(lvProg.Columns.Add("", S(240)), "Program", "Programa");
            Tx(lvProg.Columns.Add("", S(440)), "Window", "Janela");
            Tx(lvProg.Columns.Add("", S(110)), "Status", "Situação");
            grpSug = new ListViewGroup("sug", "");
            grpOther = new ListViewGroup("other", "");
            lvProg.Groups.Add(grpSug);
            lvProg.Groups.Add(grpOther);
            lvProg.ListViewItemSorter = new ProgSorter();
            lvProg.ItemChecked += OnProgChecked;
            boldProgFont = new Font(lvProg.Font, FontStyle.Bold);

            var btnRefresh = TButton("Refresh list", "Atualizar lista");
            btnRefresh.AutoSize = true;
            btnRefresh.Margin = new Padding(0, 10, 0, 0);
            btnRefresh.Click += delegate { RefreshPrograms(); };

            t.Controls.Add(head, 0, 0);
            t.Controls.Add(lvProg, 0, 1);
            t.Controls.Add(btnRefresh, 0, 2);
            page.Controls.Add(t);
            return page;
        }

        // ---- Modo
        Control BuildModePage()
        {
            var page = NewPage();
            var flow = MakeFlow(FlowDirection.TopDown);
            flow.Dock = DockStyle.Fill;
            flow.AutoSize = false;
            flow.AutoScroll = true;
            Theme.DarkControl(flow);

            rbEscudo = MakeModeCard(flow, out cardEscudo, "Shield Mode", "Modo Escudo",
                "Checked games ALWAYS use the phone's internet.\n" +
                "Wi-Fi can fluctuate all it wants: the game won't notice.",
                "Os jogos marcados usam SEMPRE a internet do celular.\n" +
                "O Wi-Fi pode oscilar à vontade que o jogo não sente.");
            rbPara = MakeModeCard(flow, out cardPara, "Parachute Mode", "Modo Paraquedas",
                "The phone stays on standby, using no data.\n" +
                "If the Wi-Fi internet drops, checked games switch to the phone instantly\n" +
                "and go back to Wi-Fi once it is stable again.",
                "O celular fica de reserva, sem gastar dados.\n" +
                "Se a internet do Wi-Fi cair, os jogos marcados passam na hora para o celular\n" +
                "e voltam para o Wi-Fi quando ele estabilizar.");
            rbEscudo.Checked = !cfg.Paraquedas;
            rbPara.Checked = cfg.Paraquedas;
            rbEscudo.CheckedChanged += delegate { if (rbEscudo.Checked) SetMode("escudo"); };
            rbPara.CheckedChanged += delegate { if (rbPara.Checked) SetMode("paraquedas"); };

            // ajustes do paraquedas
            var settings = new Card();
            settings.Fill = Theme.SurfaceHi;
            settings.AutoSize = true;
            settings.Padding = new Padding(14, 10, 18, 12);
            settings.Margin = new Padding(3, 6, 3, 3);
            var gt = MakeFlow(FlowDirection.TopDown);
            var gTitle = TLabel("Parachute settings", "Ajustes do Paraquedas", Theme.Dim, 9F, FontStyle.Bold);
            gTitle.Margin = new Padding(3, 0, 3, 6);
            lblHealth = MakeLabel(Theme.Dim, 10.5F, FontStyle.Bold);
            lblDrops = MakeLabel(Theme.Dim, 9F, FontStyle.Regular);
            lblDrops.Margin = new Padding(3, 2, 3, 8);

            numFails = new NumericUpDown();
            numFails.Minimum = 1; numFails.Maximum = 10; numFails.Width = 55;
            numFails.Value = cfg.FailThreshold;
            numFails.BackColor = Theme.Input; numFails.ForeColor = Theme.Text;
            numFails.BorderStyle = BorderStyle.FixedSingle;
            numFails.ValueChanged += delegate { cfg.FailThreshold = (int)numFails.Value; cfg.Save(); };
            numRecover = new NumericUpDown();
            numRecover.Minimum = 5; numRecover.Maximum = 300; numRecover.Width = 65;
            numRecover.Value = cfg.RecoverSeconds;
            numRecover.BackColor = Theme.Input; numRecover.ForeColor = Theme.Text;
            numRecover.BorderStyle = BorderStyle.FixedSingle;
            numRecover.ValueChanged += delegate { cfg.RecoverSeconds = (int)numRecover.Value; cfg.Save(); };
            Theme.DarkControl(numFails);
            Theme.DarkControl(numRecover);

            var note = TLabel(
                "When the parachute opens, the game may disconnect once (the old connection was on the Wi-Fi that dropped).\n" +
                "Log in again and it will go through the phone. Switching back to Wi-Fi does not drop the game:\n" +
                "it stays on the phone until you log in again.",
                "Quando o paraquedas abre, o jogo pode desconectar uma vez (a conexão antiga estava no Wi-Fi que caiu).\n" +
                "Ao logar de novo, ele já entra pelo celular. Na volta para o Wi-Fi o jogo não cai:\n" +
                "ele continua no celular até você relogar.", Theme.Dim, 9F, FontStyle.Italic);
            note.Margin = new Padding(3, 8, 3, 0);

            gt.Controls.Add(gTitle);
            gt.Controls.Add(lblHealth);
            gt.Controls.Add(lblDrops);
            gt.Controls.Add(MakeRow(RowLabel("Consider Wi-Fi down after", "Considerar o Wi-Fi caído depois de"), numFails,
                                    RowLabel("failed checks in a row (1 check per second)", "testes seguidos sem resposta (1 teste por segundo)")));
            gt.Controls.Add(MakeRow(RowLabel("Go back to Wi-Fi after", "Voltar para o Wi-Fi depois de"), numRecover,
                                    RowLabel("seconds of stable Wi-Fi", "segundos com o Wi-Fi estável")));
            gt.Controls.Add(note);
            settings.Put(gt);
            flow.Controls.Add(settings);

            cmbAdapter = new ComboBox();
            cmbAdapter.DropDownStyle = ComboBoxStyle.DropDownList;
            cmbAdapter.FlatStyle = FlatStyle.Flat;
            cmbAdapter.BackColor = Theme.Input;
            cmbAdapter.ForeColor = Theme.Text;
            cmbAdapter.Width = 480;
            cmbAdapter.Items.Add(new AdapterItem { Id = null, Text = T("Automatic (detect)", "Automático (detectar sozinho)") });
            cmbAdapter.SelectedIndex = 0;
            cmbAdapter.SelectedIndexChanged += delegate
            {
                if (suppress) return;
                var it = cmbAdapter.SelectedItem as AdapterItem;
                forcedAdapterId = it == null ? null : it.Id;
                Tick();
            };
            var rowA = MakeRow(RowLabel("Phone adapter:", "Adaptador do celular:"), cmbAdapter);
            rowA.Margin = new Padding(0, 14, 0, 0);
            flow.Controls.Add(rowA);

            page.Controls.Add(flow);
            return page;
        }

        RadioButton MakeModeCard(Control parent, out Card card, string titleEn, string titlePt, string descEn, string descPt)
        {
            var c = new Card();
            c.AutoSize = true;
            c.Padding = new Padding(14, 10, 28, 12);
            c.Margin = new Padding(3, 3, 3, 10);
            c.Cursor = Cursors.Hand;
            var inner = MakeFlow(FlowDirection.TopDown);
            var rb = new RadioButton();
            rb.AutoSize = true;
            rb.BackColor = Color.Transparent;
            rb.ForeColor = Theme.Text;
            rb.Font = new Font("Segoe UI", 12.5F, FontStyle.Bold);
            Tx(rb, titleEn, titlePt);
            var d = TLabel(descEn, descPt, Color.FromArgb(185, 190, 198), 9.5F, FontStyle.Regular);
            d.Margin = new Padding(22, 2, 3, 0);
            EventHandler pick = delegate { rb.Checked = true; };
            d.Click += pick;
            c.Click += pick;
            inner.Click += pick;
            inner.Controls.Add(rb);
            inner.Controls.Add(d);
            c.Put(inner);
            parent.Controls.Add(c);
            card = c;
            return rb;
        }

        /// Os dois cartões de modo com a mesma largura.
        void EqualizeCards()
        {
            if (cardEscudo == null) return;
            cardEscudo.MinimumSize = Size.Empty;
            cardPara.MinimumSize = Size.Empty;
            int w = Math.Max(cardEscudo.PreferredSize.Width, cardPara.PreferredSize.Width);
            cardEscudo.MinimumSize = new Size(w, 0);
            cardPara.MinimumSize = new Size(w, 0);
        }

        void SetMode(string mode)
        {
            if (cfg.Mode == mode) { UpdateModeUi(); return; }
            cfg.Mode = mode;
            cfg.Save();
            // os cartões ficam em painéis diferentes, então o "grupo" dos radios é feito aqui
            rbEscudo.Checked = mode == "escudo";
            rbPara.Checked = mode == "paraquedas";
            failoverOn = false;
            Log(mode == "paraquedas"
                ? T("Parachute Mode selected: the phone stays on standby and only kicks in if the Wi-Fi drops.",
                    "Modo Paraquedas escolhido: celular fica de reserva e só entra se o Wi-Fi cair.")
                : T("Shield Mode selected: games always go through the phone.",
                    "Modo Escudo escolhido: jogos sempre pelo celular."));
            UpdateToggle();
            UpdateModeUi();
            Tick();
        }

        // ---- Consumo
        Control BuildUsagePage()
        {
            var page = NewPage();
            var t = MakeTable(1, 2);
            t.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            t.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            lblUsage = MakeLabel(Theme.Text, 9.5F, FontStyle.Bold);
            lblUsage.Margin = new Padding(3, 7, 14, 3);
            var btnReset = TButton("Reset clients", "Zerar clientes");
            btnReset.AutoSize = true;
            btnReset.Click += delegate
            {
                clients.Clear();
                Log(T("Per-client counters reset (today/month totals are kept).",
                      "Contagem por cliente zerada (o total de hoje/mês continua)."));
                UpdateUsageUi();
            };
            var row = MakeRow(lblUsage, btnReset);
            row.Margin = new Padding(0, 0, 0, 8);
            lvUse = MakeListView();
            Tx(lvUse.Columns.Add("", S(250)), "Client (window)", "Cliente (janela)");
            Tx(lvUse.Columns.Add("", S(60)), "PID", "PID");
            Tx(lvUse.Columns.Add("", S(90), HorizontalAlignment.Right), "Now", "Agora");
            Tx(lvUse.Columns.Add("", S(125), HorizontalAlignment.Right), "Last minute", "Último minuto");
            Tx(lvUse.Columns.Add("", S(135), HorizontalAlignment.Right), "Last hour", "Última hora");
            Tx(lvUse.Columns.Add("", S(145), HorizontalAlignment.Right), "Avg per hour", "Média por hora");
            Tx(lvUse.Columns.Add("", S(95), HorizontalAlignment.Right), "Total", "Total");
            t.Controls.Add(row, 0, 0);
            t.Controls.Add(lvUse, 0, 1);
            page.Controls.Add(t);
            return page;
        }

        // ---- Conexões
        Control BuildConnPage()
        {
            var page = NewPage();
            lvConn = MakeListView();
            Tx(lvConn.Columns.Add("", S(200)), "Program", "Programa");
            Tx(lvConn.Columns.Add("", S(210)), "Server", "Servidor");
            Tx(lvConn.Columns.Add("", S(410)), "Route", "Saindo por");
            page.Controls.Add(lvConn);
            return page;
        }

        // ---- Sugestões
        Control BuildSuggestPage()
        {
            var page = NewPage();
            var t = MakeTable(2, 2);
            t.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            t.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            t.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            t.RowStyles.Add(new RowStyle(SizeType.Percent, 100));

            var head = TLabel(
                "Programs whose name or window title contains one of these names show up first\n" +
                "in the Programs tab, under \"★ Suggested\".",
                "Programas cujo nome ou título da janela contenha um destes nomes aparecem primeiro\n" +
                "na aba Programas, no grupo \"★ Sugeridos\".", Theme.Dim, 9.5F, FontStyle.Regular);
            head.Margin = new Padding(3, 0, 3, 10);
            t.Controls.Add(head, 0, 0);
            t.SetColumnSpan(head, 2);

            lstSug = new ListBox();
            lstSug.Dock = DockStyle.Fill;
            lstSug.Font = new Font("Segoe UI", 12F);
            lstSug.IntegralHeight = false;
            lstSug.BorderStyle = BorderStyle.None;
            lstSug.BackColor = Theme.Surface;
            lstSug.ForeColor = Theme.Text;
            lstSug.DrawMode = DrawMode.OwnerDrawFixed;
            lstSug.ItemHeight = S(36);
            lstSug.DrawItem += DrawSuggestion;
            Theme.DarkControl(lstSug);
            var listCard = new Card();
            listCard.Dock = DockStyle.Fill;
            listCard.Fill = Theme.Surface;
            listCard.Padding = new Padding(1, 6, 1, 6);
            listCard.Controls.Add(lstSug);
            t.Controls.Add(listCard, 0, 1);

            var side = MakeFlow(FlowDirection.TopDown);
            side.Padding = new Padding(12, 0, 0, 0);
            txtSug = new TextBox();
            txtSug.Width = 240;
            txtSug.Font = new Font("Segoe UI", 10.5F);
            txtSug.BackColor = Theme.Input;
            txtSug.ForeColor = Theme.Text;
            txtSug.BorderStyle = BorderStyle.FixedSingle;
            txtSug.KeyDown += (s, e) => { if (e.KeyCode == Keys.Enter) { e.SuppressKeyPress = true; AddSuggestion(); } };
            var btnAdd = TButton("Add", "Adicionar");
            btnAdd.Size = new Size(240, 34);
            btnAdd.Click += delegate { AddSuggestion(); };
            var btnDel = TButton("Remove selected", "Remover selecionado");
            btnDel.Size = new Size(240, 34);
            btnDel.Margin = new Padding(3, 18, 3, 3);
            btnDel.Click += delegate
            {
                var s = lstSug.SelectedItem as string;
                if (s == null) return;
                cfg.Suggestions.Remove(s);
                SuggestionsChanged(T("Suggestion removed: ", "Sugestão removida: ") + s);
            };
            var btnDef = TButton("Restore defaults", "Restaurar padrão");
            btnDef.Size = new Size(240, 34);
            btnDef.Click += delegate
            {
                foreach (var s in Config.DefaultSuggestions)
                    if (!cfg.Suggestions.Any(x => x.Equals(s, StringComparison.OrdinalIgnoreCase))) cfg.Suggestions.Add(s);
                SuggestionsChanged(T("Default suggestions restored.", "Sugestões padrão restauradas."));
            };
            chkAutoMark = new CheckBox();
            chkAutoMark.AutoSize = true;
            chkAutoMark.BackColor = Color.Transparent;
            chkAutoMark.ForeColor = Theme.Text;
            Tx(chkAutoMark, "Check suggested programs\nautomatically when opened", "Marcar sugeridos sozinho\nquando forem abertos");
            chkAutoMark.Checked = cfg.AutoMark;
            chkAutoMark.Margin = new Padding(3, 18, 3, 3);
            chkAutoMark.CheckedChanged += delegate { cfg.AutoMark = chkAutoMark.Checked; cfg.Save(); };

            side.Controls.Add(RowLabel("New name:", "Novo nome:"));
            side.Controls.Add(txtSug);
            side.Controls.Add(btnAdd);
            side.Controls.Add(btnDel);
            side.Controls.Add(btnDef);
            side.Controls.Add(chkAutoMark);
            t.Controls.Add(side, 1, 1);

            page.Controls.Add(t);
            FillSuggestions();
            return page;
        }

        void DrawSuggestion(object sender, DrawItemEventArgs e)
        {
            if (e.Index < 0) return;
            bool sel = (e.State & DrawItemState.Selected) != 0;
            var bg = sel ? Theme.Selected : (e.Index % 2 == 0 ? Theme.Surface : Color.FromArgb(35, 37, 42));
            using (var b = new SolidBrush(bg)) e.Graphics.FillRectangle(b, e.Bounds);
            if (sel) using (var b = new SolidBrush(Theme.Accent)) e.Graphics.FillRectangle(b, e.Bounds.X, e.Bounds.Y, S(3), e.Bounds.Height);
            string text = (string)lstSug.Items[e.Index];
            var r = e.Bounds;
            TextRenderer.DrawText(e.Graphics, "★", e.Font, new Rectangle(r.X + S(10), r.Y, S(24), r.Height),
                Color.FromArgb(240, 180, 40), TextFormatFlags.VerticalCenter | TextFormatFlags.Left);
            TextRenderer.DrawText(e.Graphics, text, e.Font, new Rectangle(r.X + S(40), r.Y, r.Width - S(44), r.Height),
                Theme.Text, TextFormatFlags.VerticalCenter | TextFormatFlags.Left);
        }

        void FillSuggestions()
        {
            lstSug.BeginUpdate();
            lstSug.Items.Clear();
            foreach (var s in cfg.Suggestions) lstSug.Items.Add(s);
            lstSug.EndUpdate();
        }

        void AddSuggestion()
        {
            string s = (txtSug.Text ?? "").Trim();
            if (s.Length == 0) return;
            txtSug.Clear();
            if (cfg.Suggestions.Any(x => x.Equals(s, StringComparison.OrdinalIgnoreCase))) return;
            cfg.Suggestions.Add(s);
            SuggestionsChanged(T("Suggestion added: ", "Sugestão adicionada: ") + s);
        }

        void SuggestionsChanged(string log)
        {
            cfg.Save();
            FillSuggestions();
            Log(log);
            RefreshPrograms();
        }

        void ShowFromTray()
        {
            Show();
            WindowState = FormWindowState.Normal;
            base.Activate();
            BringToFront();
        }

        void Log(string msg)
        {
            string line = DateTime.Now.ToString("HH:mm:ss") + "  " + msg;
            txtLog.AppendText(line + Environment.NewLine);
            try
            {
                Directory.CreateDirectory(Config.Dir);
                File.AppendAllText(Path.Combine(Config.Dir, "log.txt"),
                    DateTime.Now.ToString("yyyy-MM-dd ") + line + Environment.NewLine, Encoding.UTF8);
            }
            catch { }
        }

        void UpdateToggle()
        {
            if (active)
            {
                btnToggle.Text = "■  " + (cfg.Paraquedas ? T("Stop Parachute", "Desativar Paraquedas")
                                                         : T("Stop Shield", "Desativar Escudo"));
                btnToggle.BackColor = Theme.BtnRed;
                btnToggle.FlatAppearance.MouseOverBackColor = Color.FromArgb(195, 58, 58);
            }
            else
            {
                btnToggle.Text = "▶  " + (cfg.Paraquedas ? T("Start Parachute", "Ativar Paraquedas")
                                                         : T("Start Shield", "Ativar Escudo"));
                btnToggle.BackColor = Theme.BtnGreen;
                btnToggle.FlatAppearance.MouseOverBackColor = Color.FromArgb(42, 150, 75);
            }
        }

        // ---------------------------------------------------------- paraquedas

        /// Escudo: rotas sempre. Paraquedas: rotas só enquanto o Wi-Fi está caído.
        bool RoutesWanted { get { return active && (!cfg.Paraquedas || failoverOn); } }

        void UpdateFailover()
        {
            if (!active || !cfg.Paraquedas) { failoverOn = false; return; }

            int fails; long rtt; DateTime okSince;
            health.Snapshot(out fails, out rtt, out okSince);
            var now = DateTime.Now;
            bool wifiDown = mainNet == null || fails >= cfg.FailThreshold;
            bool wifiStable = mainNet != null && fails == 0 && okSince != DateTime.MinValue &&
                              (now - okSince).TotalSeconds >= cfg.RecoverSeconds;

            if (!failoverOn && wifiDown)
            {
                failoverOn = true;
                drops++;
                lastDrop = now;
                failed.Clear();
                Log(T("PARACHUTE OPEN: the Wi-Fi internet dropped. Moving games to the phone.",
                      "PARAQUEDAS ABERTO: a internet do Wi-Fi caiu. Jogos passando para o celular."));
                if (phone == null) Log(T("Warning: the phone is not connected, there is nowhere to go!",
                                         "Atenção: o celular não está conectado, não há para onde ir!"));
                tray.ShowBalloonTip(4000, T("Parachute open", "Paraquedas aberto"),
                    phone != null ? T("Wi-Fi dropped. Games moved to the phone's internet.",
                                      "O Wi-Fi caiu. Os jogos passaram para a internet do celular.")
                                  : T("Wi-Fi dropped, but the phone is not connected.",
                                      "O Wi-Fi caiu, mas o celular não está conectado."),
                    ToolTipIcon.Warning);
            }
            else if (failoverOn && wifiStable)
            {
                failoverOn = false;
                Log(T("Wi-Fi is stable again: parachute closed. New connections go back to Wi-Fi " +
                      "(a game already connected stays on the phone until you log in again).",
                      "Wi-Fi estável de novo: paraquedas fechado. Novas conexões voltam para o Wi-Fi " +
                      "(o jogo já conectado continua no celular até relogar)."));
                tray.ShowBalloonTip(3000, T("Parachute closed", "Paraquedas fechado"),
                    T("Wi-Fi is back and stable.", "O Wi-Fi voltou e está estável."), ToolTipIcon.Info);
            }
        }

        void UpdateModeUi()
        {
            if (cardEscudo == null) return;
            cardEscudo.Fill = cfg.Paraquedas ? Theme.Surface : Theme.Selected;
            cardEscudo.Edge = cfg.Paraquedas ? Theme.Border : Theme.Accent;
            cardPara.Fill = cfg.Paraquedas ? Theme.Selected : Theme.Surface;
            cardPara.Edge = cfg.Paraquedas ? Theme.Accent : Theme.Border;
            cardEscudo.Invalidate(true);
            cardPara.Invalidate(true);

            int fails; long rtt; DateTime okSince;
            health.Snapshot(out fails, out rtt, out okSince);
            string w; Color c;
            if (mainNet == null) { w = T("✖  Wi-Fi disconnected", "✖  Wi-Fi desconectado"); c = Red; }
            else if (fails >= cfg.FailThreshold)
            { w = string.Format(T("✖  Wi-Fi has no internet ({0} failed checks)", "✖  Wi-Fi sem internet ({0} testes sem resposta)"), fails); c = Red; }
            else if (fails > 0)
            { w = string.Format(T("⚠  Wi-Fi unstable ({0} failed check(s))", "⚠  Wi-Fi instável ({0} teste(s) sem resposta)"), fails); c = Orange; }
            else if (rtt >= 0) { w = T("✔  Wi-Fi online", "✔  Wi-Fi com internet") + "  ·  " + rtt + " ms"; c = Green; }
            else { w = T("Checking Wi-Fi...", "Testando o Wi-Fi..."); c = Theme.Dim; }

            if (cfg.Paraquedas && active)
                w += failoverOn ? T("      Parachute: OPEN (games on the phone)", "      Paraquedas: ABERTO (jogos no celular)")
                                : T("      Parachute: standby", "      Paraquedas: em espera");
            lblHealth.Text = w;
            lblHealth.ForeColor = c;
            lblDrops.Text = T("Drops detected this session: ", "Quedas detectadas nesta sessão: ") + drops +
                            (drops > 0 ? T("  ·  last at ", "  ·  última às ") + lastDrop.ToString("HH:mm:ss") : "");
        }

        // ---------------------------------------------------------- ciclo

        void OnLoad(object sender, EventArgs e)
        {
            foreach (var a in NetUtil.GetAdapters()) baseline.Add(a.Id);
            Log(AppName + " " + T("started", "iniciado") + " (" +
                (cfg.Paraquedas ? T("Parachute Mode", "Modo Paraquedas") : T("Shield Mode", "Modo Escudo")) + "). " +
                T("Settings in ", "Configuração em ") + Config.Dir);
            health.Start();
            RefreshPrograms();
            Tick();
            timer.Start();
        }

        void Tick()
        {
            if (busy) return;
            busy = true;
            try
            {
                UpdatePhone();
                health.Source = mainNet != null ? mainNet.Ip : null;
                ScanConnections();
                UpdateFailover();
                if (RoutesWanted) ApplyRoutes();
                else if (routed.Count > 0) RemoveAllRoutes(true);
                AccountUsage();
                UpdateStatusUi();
                UpdateUsageUi();
                UpdateModeUi();
                if (++tickCount % 3 == 0) RefreshPrograms();
                lastError = "";
            }
            catch (Exception ex)
            {
                if (ex.Message != lastError) { lastError = ex.Message; Log(T("Error: ", "Erro: ") + ex.Message); }
            }
            finally { busy = false; }
        }

        void UpdatePhone()
        {
            var adapters = NetUtil.GetAdapters();

            // lista do combo
            string sig = string.Join(";", adapters.Select(a => a.Id + a.Ip).ToArray());
            if (sig != adapterSig)
            {
                adapterSig = sig;
                suppress = true;
                cmbAdapter.BeginUpdate();
                cmbAdapter.Items.Clear();
                cmbAdapter.Items.Add(new AdapterItem { Id = null, Text = T("Automatic (detect)", "Automático (detectar sozinho)") });
                int sel = 0;
                foreach (var a in adapters)
                {
                    int i = cmbAdapter.Items.Add(new AdapterItem { Id = a.Id, Text = a.Name + " — " + a.Desc + " (" + a.Ip + ")" });
                    if (a.Id == forcedAdapterId) sel = i;
                }
                cmbAdapter.SelectedIndex = sel;
                cmbAdapter.EndUpdate();
                suppress = false;
            }

            AdapterInfo found = null;
            if (forcedAdapterId != null)
                found = adapters.FirstOrDefault(a => a.Id == forcedAdapterId);
            else
                found = adapters.FirstOrDefault(a => !a.Wireless && NetUtil.LooksPhone(a))
                     ?? adapters.FirstOrDefault(a => !a.Wireless && !baseline.Contains(a.Id) && !NetUtil.LooksVirtual(a));

            mainNet = adapters.Where(a => found == null || a.Id != found.Id)
                              .OrderByDescending(a => a.Wireless).FirstOrDefault();

            string key = found == null ? "" : found.Key;
            if (key == lastPhoneKey) { phone = found; return; }

            // mudou: celular conectou, desconectou ou trocou de IP/gateway
            if (phone != null)
            {
                Log(found == null ? T("Phone disconnected. Programs go back to Wi-Fi.", "Celular desconectado. Os programas voltam a usar o Wi-Fi.")
                                  : T("Phone connection changed, rebuilding routes.", "Conexão do celular mudou, refazendo as rotas."));
                RemoveAllRoutes(false);
            }
            phone = found;
            lastPhoneKey = key;
            failed.Clear();

            if (phone != null)
            {
                Log(T("Phone detected: ", "Celular detectado: ") + phone.Desc + " (IP " + phone.Ip + ", gateway " + phone.Gateway + ")");
                if (!metricOriginal.ContainsKey(phone.Index))
                {
                    string orig = NetUtil.GetMetric(phone.Index);
                    if (orig != null) metricOriginal[phone.Index] = orig;
                }
                string o;
                if (NetUtil.SetMetric(phone.Index, PhoneMetric, out o))
                    Log(T("Phone set as secondary connection: the rest of the PC stays on Wi-Fi.",
                          "Celular colocado como conexão secundária: o resto do PC continua no Wi-Fi."));
                else
                    Log(T("Warning: could not change the phone's priority: ", "Aviso: não consegui ajustar a prioridade do celular: ") + o);

                if (!active && cfg.AutoActivate && cfg.Targets.Count > 0)
                {
                    Log(T("Starting automatically (option checked).", "Ativando sozinho (opção marcada)."));
                    StartSeparation();
                }
            }
        }

        void ScanConnections()
        {
            var names = new Dictionary<int, string>();
            foreach (var p in Process.GetProcesses())
            {
                try { names[p.Id] = p.ProcessName; } catch { }
                finally { p.Dispose(); }
            }

            var list = new List<ConnView>();
            bool changed = false;
            foreach (var c in NetUtil.GetTcp())
            {
                if (c.State != 5 /*ESTABLISHED*/ && c.State != 2 /*SYN_SENT*/) continue;
                string name;
                if (!names.TryGetValue(c.Pid, out name)) continue;
                string key = name.ToLowerInvariant();
                if (!cfg.Targets.Contains(key)) continue;
                if (!NetUtil.IsPublic(c.Remote)) continue;
                string rip = c.Remote.ToString();
                if (cfg.AddIp(key, rip))
                {
                    changed = true;
                    Log(T("New server for ", "Servidor novo de ") + name + ": " + rip + ":" + c.RemotePort);
                }
                var v = new ConnView();
                v.Name = name; v.Remote = rip; v.Port = c.RemotePort; v.Local = c.Local.ToString();
                v.Pid = c.Pid; v.Raw = c;
                list.Add(v);
            }
            if (changed) cfg.Save();
            conns = list;
        }

        // ---------------------------------------------------------- consumo

        static string WindowTitle(int pid, string fallback)
        {
            try
            {
                using (var p = Process.GetProcessById(pid))
                {
                    string t = p.MainWindowTitle;
                    return string.IsNullOrEmpty(t) ? fallback : t;
                }
            }
            catch { return fallback; }
        }

        void AccountUsage()
        {
            var now = DateTime.Now;
            double dt = lastAccount == DateTime.MinValue ? 0 : (now - lastAccount).TotalSeconds;
            lastAccount = now;

            // total real do adaptador do celular (tudo que passou por ele)
            if (phone != null)
            {
                long cur = NetUtil.AdapterBytes(phone.Id);
                if (cur >= 0)
                {
                    if (adapterLastKey != phone.Key || adapterLast < 0)
                    {
                        adapterLastKey = phone.Key;
                        adapterLast = cur;
                        phoneRate = 0;
                    }
                    else
                    {
                        long d = cur >= adapterLast ? cur - adapterLast : cur;
                        adapterLast = cur;
                        usageStore.Add(d);
                        phoneRate = dt > 0 ? d / dt : 0;
                    }
                }
            }
            else
            {
                phoneRate = 0;
                adapterLast = -1;
            }
            if (tickCount % 15 == 0) usageStore.Save();

            // por cliente: soma as conexões TCP de cada processo que estão saindo pelo celular
            var delta = new Dictionary<int, long>();
            var seen = new HashSet<string>();
            if (phone != null)
            {
                foreach (var c in conns)
                {
                    if (c.Raw == null || c.Raw.State != 5 || c.Local != phone.Ip) continue;
                    string key = c.Raw.Key;
                    seen.Add(key);
                    long last;
                    if (!connLast.TryGetValue(key, out last))
                    {
                        if (!NetUtil.EnableStats(c.Raw) && !statsWarned)
                        {
                            statsWarned = true;
                            Log(T("Warning: Windows did not allow per-connection counting; per-client usage may stay at zero.",
                                  "Aviso: o Windows não liberou a contagem por conexão; o consumo por cliente pode ficar zerado."));
                        }
                        last = 0;
                        connLast[key] = 0;
                    }
                    if (!clients.ContainsKey(c.Pid))
                    {
                        var u = new ClientUsage();
                        u.Pid = c.Pid;
                        u.Name = c.Name;
                        u.First = now;
                        u.Title = WindowTitle(c.Pid, c.Name);
                        clients[c.Pid] = u;
                        Log(T("Counting data usage for: ", "Contando consumo de: ") + u.Title + " (PID " + u.Pid + ")");
                    }
                    long acc;
                    delta.TryGetValue(c.Pid, out acc);
                    long now2 = NetUtil.ReadStats(c.Raw);
                    if (now2 >= 0)
                    {
                        long d = now2 >= last ? now2 - last : now2;
                        connLast[key] = now2;
                        acc += d;
                    }
                    else NetUtil.EnableStats(c.Raw); // tenta ligar a contagem de novo
                    delta[c.Pid] = acc;
                }
            }
            foreach (var k in connLast.Keys.ToList())
                if (!seen.Contains(k)) connLast.Remove(k);

            foreach (var u in clients.Values)
            {
                long d;
                u.Alive = delta.TryGetValue(u.Pid, out d);
                if (u.Alive)
                {
                    u.LastSeen = now;
                    if (tickCount % 5 == 0) u.Title = WindowTitle(u.Pid, u.Name);
                }
                u.Add(now, d, dt);
            }
        }

        void UpdateUsageUi()
        {
            var now = DateTime.Now;
            string totals = T("today ", "hoje ") + UsageStore.Fmt(usageStore.Today) + "  ·  " +
                            T("this month ", "este mês ") + UsageStore.Fmt(usageStore.Month);
            lblUsage.Text = phone == null
                ? T("Phone disconnected", "Celular desconectado") + "  ·  " + totals
                : T("Phone (measured at the adapter):  now ", "Celular (total medido no adaptador):  agora ") +
                  UsageStore.Fmt(phoneRate) + "/s  ·  " + totals;

            lvUse.BeginUpdate();
            lvUse.Items.Clear();
            double sRate = 0, sAvg = 0;
            long sMin = 0, sHour = 0, sTotal = 0;
            foreach (var u in clients.Values.OrderByDescending(x => x.Alive).ThenByDescending(x => x.Total))
            {
                double el = (now - u.First).TotalSeconds;
                double avg = el >= 60 ? u.Total / el * 3600 : -1;
                double rate = u.Alive ? u.RatePerSec : 0;
                long min = u.Since(now, 60), hour = u.Since(now, 3600);
                var it = new ListViewItem(new[] {
                    u.Title + (u.Alive ? "" : T("  (closed)", "  (fechado)")),
                    u.Pid.ToString(),
                    UsageStore.Fmt(rate) + "/s",
                    UsageStore.Fmt(min),
                    UsageStore.Fmt(hour),
                    avg >= 0 ? UsageStore.Fmt(avg) : T("calculating...", "calculando..."),
                    UsageStore.Fmt(u.Total) });
                if (!u.Alive) it.ForeColor = Theme.Dim;
                lvUse.Items.Add(it);
                sRate += rate; sMin += min; sHour += hour; sTotal += u.Total;
                if (avg >= 0) sAvg += avg;
            }
            if (clients.Count == 0)
            {
                var it = new ListViewItem(new[] { T("No clients on the phone", "Nenhum cliente no celular"), "", "", "", "", "", "" });
                it.ForeColor = Theme.Dim;
                lvUse.Items.Add(it);
            }
            else if (clients.Count > 1)
            {
                var it = new ListViewItem(new[] { T("All clients", "Todos os clientes"), "",
                    UsageStore.Fmt(sRate) + "/s", UsageStore.Fmt(sMin), UsageStore.Fmt(sHour),
                    UsageStore.Fmt(sAvg), UsageStore.Fmt(sTotal) });
                if (boldUseFont == null) boldUseFont = new Font(lvUse.Font, FontStyle.Bold);
                it.Font = boldUseFont;
                lvUse.Items.Add(it);
            }
            lvUse.EndUpdate();
        }

        // ---------------------------------------------------------- separação

        void StartSeparation()
        {
            if (cfg.Targets.Count == 0)
            {
                MessageBox.Show(this, T("Check at least one program in the Programs tab.", "Marque pelo menos um programa na aba Programas."),
                    AppName, MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }
            active = true;
            failoverOn = false;
            failed.Clear();
            UpdateToggle();
            string progs = string.Join(", ", cfg.Targets.ToArray());
            Log(cfg.Paraquedas
                ? T("Parachute Mode on for: ", "Modo Paraquedas ativado para: ") + progs +
                  T(". Phone on standby until the Wi-Fi drops.", ". Celular em espera até o Wi-Fi cair.")
                : T("Shield Mode on for: ", "Modo Escudo ativado para: ") + progs);
            if (phone == null) Log(T("Waiting for the phone to be connected via USB...", "Aguardando o celular ser conectado no USB..."));
            UpdateFailover();
            if (RoutesWanted) ApplyRoutes();
            UpdateStatusUi();
            UpdateModeUi();
        }

        void StopSeparation(bool log)
        {
            active = false;
            failoverOn = false;
            RemoveAllRoutes(true);
            UpdateToggle();
            UpdateModeUi();
            if (log) Log(cfg.Paraquedas ? T("Parachute off. Everything is back on Wi-Fi.", "Paraquedas desativado. Tudo voltou para o Wi-Fi.")
                                        : T("Shield off. Everything is back on Wi-Fi.", "Escudo desativado. Tudo voltou para o Wi-Fi."));
            UpdateStatusUi();
        }

        void ApplyRoutes()
        {
            if (phone == null) return;
            var desired = new HashSet<string>();
            foreach (var t in cfg.Targets)
            {
                HashSet<string> set;
                if (cfg.Ips.TryGetValue(t, out set)) foreach (var ip in set) desired.Add(ip);
            }

            foreach (var ip in routed.ToList())
            {
                if (desired.Contains(ip)) continue;
                string o;
                NetUtil.DeleteRoute(ip, routedIfIndex, routedGw, out o);
                routed.Remove(ip);
                Log(T("Route removed: ", "Rota removida: ") + ip);
            }

            foreach (var ip in desired)
            {
                if (routed.Contains(ip) || failed.Contains(ip)) continue;
                string o;
                if (NetUtil.AddRoute(ip, phone.Index, phone.Gateway, out o))
                {
                    routed.Add(ip);
                    routedIfIndex = phone.Index;
                    routedGw = phone.Gateway;
                    Log(T("Route created: ", "Rota criada: ") + ip + T(" → phone", " → celular"));
                }
                else
                {
                    failed.Add(ip);
                    Log(T("Failed to create route for ", "Falha ao criar rota para ") + ip + ": " + o);
                }
            }
        }

        void RemoveAllRoutes(bool log)
        {
            foreach (var ip in routed.ToList())
            {
                string o;
                NetUtil.DeleteRoute(ip, routedIfIndex, routedGw, out o);
            }
            if (log && routed.Count > 0) Log(string.Format(T("{0} route(s) removed.", "{0} rota(s) removida(s)."), routed.Count));
            routed.Clear();
        }

        void UpdateStatusUi()
        {
            if (phone == null)
            {
                lblPhone.Text = T("●  Connect your phone via USB and turn on USB tethering",
                                  "●  Conecte o celular no USB e ative a Ancoragem USB");
                lblPhone.ForeColor = Orange;
                lblPhoneDetail.Text = T(
                    "Android: Settings › Connections › Mobile Hotspot and Tethering › USB tethering\n" +
                    "iPhone: Settings › Personal Hotspot › Allow Others to Join (requires Apple Devices / iTunes)",
                    "Android: Configurações › Conexões › Roteador Wi-Fi e ancoragem › Ancoragem USB\n" +
                    "iPhone: Ajustes › Acesso Pessoal › Permitir Outras Conexões (precisa do app Dispositivos Apple / iTunes)");
            }
            else
            {
                lblPhone.Text = T("●  Phone connected", "●  Celular conectado");
                lblPhone.ForeColor = Green;
                lblPhoneDetail.Text = phone.Name + " — " + phone.Desc + "\nIP " + phone.Ip + "   ·   gateway " + phone.Gateway;
            }
            lblMain.Text = mainNet != null
                ? T("Rest of the PC uses:  ", "Resto do PC sai por:  ") + mainNet.Name + " — " + mainNet.Desc + " (" + mainNet.Ip + ")"
                : T("Rest of the PC: no other connection found (if Wi-Fi drops, everything uses the phone)",
                    "Resto do PC: nenhuma outra conexão encontrada (se o Wi-Fi cair, tudo usa o celular)");

            int viaPhone = 0, needRelog = 0;
            var rows = new List<KeyValuePair<string[], Color>>();
            foreach (var c in conns)
            {
                string via; Color col;
                if (phone != null && c.Local == phone.Ip)
                {
                    via = cfg.Paraquedas && !failoverOn ? T("Phone (log in again to return to Wi-Fi)", "Celular (relogue para voltar ao Wi-Fi)")
                                                        : T("Phone ✔", "Celular ✔");
                    col = Green;
                    viaPhone++;
                }
                else if (routed.Contains(c.Remote))
                {
                    via = T("Wi-Fi: log out and back in to the game", "Wi-Fi: deslogue e logue de novo no jogo");
                    col = Orange;
                    needRelog++;
                }
                else
                {
                    col = Theme.Dim;
                    if (!active) via = T("Wi-Fi (off)", "Wi-Fi (desativado)");
                    else via = cfg.Paraquedas && !failoverOn ? T("Wi-Fi (Parachute on standby)", "Wi-Fi (Paraquedas em espera)")
                                                             : T("Wi-Fi (creating route...)", "Wi-Fi (criando rota...)");
                }
                rows.Add(new KeyValuePair<string[], Color>(new[] { c.Name, c.Remote + ":" + c.Port, via }, col));
            }

            string sig = string.Join("\n", rows.Select(r => string.Join("|", r.Key)).ToArray()) + L.Lang;
            if (sig != connSig)
            {
                connSig = sig;
                lvConn.BeginUpdate();
                lvConn.Items.Clear();
                foreach (var r in rows)
                {
                    var it = new ListViewItem(r.Key);
                    it.UseItemStyleForSubItems = false;
                    it.SubItems[2].ForeColor = r.Value;
                    lvConn.Items.Add(it);
                }
                if (rows.Count == 0)
                {
                    var it = new ListViewItem(new[] { "—", "", T("No connections from checked programs right now",
                                                                 "Nenhuma conexão dos programas marcados agora") });
                    it.ForeColor = Theme.Dim;
                    lvConn.Items.Add(it);
                }
                lvConn.EndUpdate();
            }

            string trayText;
            if (!active)
            {
                lblState.Text = T("Off", "Desativado");
                lblState.ForeColor = Theme.Dim;
                trayText = AppName + T(": off", ": desativado");
            }
            else if (phone == null)
            {
                lblState.Text = T("On: waiting for the phone", "Ativo: aguardando o celular");
                lblState.ForeColor = Orange;
                trayText = AppName + T(": waiting for phone", ": aguardando celular");
            }
            else if (!cfg.Paraquedas)
            {
                lblState.Text = T("Shield on: ", "Escudo ativo: ") + routed.Count + T(" server(s) via phone", " servidor(es) no celular");
                lblState.ForeColor = Green;
                trayText = T("Shield on (", "Escudo ativo (") + routed.Count + T(" routes)", " rotas)");
            }
            else if (failoverOn)
            {
                lblState.Text = T("Parachute OPEN: games on the phone", "Paraquedas ABERTO: jogos no celular");
                lblState.ForeColor = Orange;
                trayText = T("Parachute OPEN", "Paraquedas ABERTO");
            }
            else
            {
                lblState.Text = T("Parachute on standby: games on Wi-Fi", "Paraquedas em espera: jogos no Wi-Fi");
                lblState.ForeColor = Green;
                trayText = T("Parachute on standby", "Paraquedas em espera");
            }

            if (needRelog > 0)
            {
                lblHint.Text = failoverOn
                    ? T("⚠  Wi-Fi dropped: if the game disconnected, log in again (it will now go through the phone).",
                        "⚠  O Wi-Fi caiu: se o jogo desconectou, logue de novo (agora ele entra pelo celular).")
                    : string.Format(T("⚠  {0} connection(s) started before the route existed. Log out and back in to the game.",
                                      "⚠  {0} conexão(ões) começaram antes da rota existir. Deslogue e logue de novo no jogo."), needRelog);
                lblHint.ForeColor = Orange;
            }
            else
            {
                lblHint.Text = RoutesWanted && phone != null && viaPhone > 0
                    ? T("All good: the game is using the phone's internet.", "Tudo certo: o jogo está usando a internet do celular.") : "";
                lblHint.ForeColor = Green;
            }

            tray.Text = trayText.Length > 63 ? trayText.Substring(0, 63) : trayText;
        }

        // ---------------------------------------------------------- lista de programas

        static readonly HashSet<string> Browsers = new HashSet<string>(StringComparer.OrdinalIgnoreCase) {
            "chrome", "msedge", "firefox", "opera", "opera_gx", "brave", "vivaldi", "iexplore", "msedgewebview2" };

        bool IsSuggested(string name, string title)
        {
            // navegador com uma aba "Medivia wiki" não é o jogo: para eles, só o nome do programa conta
            if (Browsers.Contains(name ?? "")) title = "";
            foreach (var s in cfg.Suggestions)
            {
                if (s.Length == 0) continue;
                if ((name ?? "").IndexOf(s, StringComparison.OrdinalIgnoreCase) >= 0) return true;
                if ((title ?? "").IndexOf(s, StringComparison.OrdinalIgnoreCase) >= 0) return true;
            }
            return false;
        }

        void RefreshPrograms()
        {
            var running = new Dictionary<string, KeyValuePair<string, string>>(); // chave -> (nome, título)
            int self = Process.GetCurrentProcess().Id;
            foreach (var p in Process.GetProcesses())
            {
                try
                {
                    if (p.Id == self) continue;
                    string t = p.MainWindowTitle;
                    if (string.IsNullOrEmpty(t)) continue;
                    string key = p.ProcessName.ToLowerInvariant();
                    if (running.ContainsKey(key)) continue;
                    running[key] = new KeyValuePair<string, string>(p.ProcessName, t);
                    if (!iconTried.Contains(key))
                    {
                        iconTried.Add(key);
                        try
                        {
                            using (var ico = Icon.ExtractAssociatedIcon(p.MainModule.FileName))
                                if (ico != null) imgProg.Images.Add(key, ico.ToBitmap());
                        }
                        catch { }
                    }
                }
                catch { }
                finally { p.Dispose(); }
            }

            bool cfgChanged = false;
            if (cfg.AutoMark)
            {
                foreach (var kv in running)
                {
                    if (cfg.Decided.Contains(kv.Key) || !IsSuggested(kv.Value.Key, kv.Value.Value)) continue;
                    cfg.Targets.Add(kv.Key);
                    cfg.Decided.Add(kv.Key);
                    cfgChanged = true;
                    Log(T("Suggested program found: ", "Sugerido encontrado: ") + kv.Value.Key + " (" + kv.Value.Value + "). " +
                        T("Checked automatically.", "Marcado automaticamente."));
                }
            }
            if (cfgChanged) cfg.Save();

            var keys = new HashSet<string>(running.Keys);
            foreach (var t in cfg.Targets) keys.Add(t);

            suppress = true;
            lvProg.BeginUpdate();
            try
            {
                foreach (var k in progItems.Keys.ToList())
                {
                    if (keys.Contains(k)) continue;
                    lvProg.Items.Remove(progItems[k]);
                    progItems.Remove(k);
                }
                int nSug = 0, nOther = 0;
                foreach (var k in keys)
                {
                    KeyValuePair<string, string> info;
                    bool isRunning = running.TryGetValue(k, out info);
                    string display = isRunning ? info.Key : k;
                    string title = isRunning ? info.Value : "";
                    bool sug = IsSuggested(display, title);
                    if (sug) nSug++; else nOther++;

                    ListViewItem it;
                    if (!progItems.TryGetValue(k, out it))
                    {
                        it = new ListViewItem(new[] { display, "", "" });
                        it.Tag = k;
                        it.UseItemStyleForSubItems = false;
                        progItems[k] = it;
                        lvProg.Items.Add(it);
                    }
                    if (it.Text != display) it.Text = display;
                    if (it.SubItems[1].Text != title) it.SubItems[1].Text = title;
                    string status = isRunning ? T("●  running", "●  aberto") : T("closed", "fechado");
                    if (it.SubItems[2].Text != status) it.SubItems[2].Text = status;
                    it.SubItems[1].ForeColor = Theme.Dim;
                    it.SubItems[2].ForeColor = isRunning ? Green : Theme.Dim;
                    it.ForeColor = isRunning ? Theme.Text : Theme.Dim;
                    string img = imgProg.Images.ContainsKey(k) ? k : "_default";
                    if (it.ImageKey != img) it.ImageKey = img;
                    var grp = sug ? grpSug : grpOther;
                    if (it.Group != grp) it.Group = grp;
                    bool chk = cfg.Targets.Contains(k);
                    if (it.Checked != chk) it.Checked = chk;
                    var f = chk ? boldProgFont : lvProg.Font;
                    if (it.Font != f) it.Font = f;
                }
                grpSug.Header = T("★  Suggested (", "★  Sugeridos (") + nSug + ")";
                grpOther.Header = T("Other programs (", "Outros programas (") + nOther + ")";
                lvProg.Sort();
            }
            finally
            {
                lvProg.EndUpdate();
                suppress = false;
            }
        }

        void OnProgChecked(object sender, ItemCheckedEventArgs e)
        {
            if (suppress) return;
            string key = e.Item.Tag as string;
            if (key == null) return;
            cfg.Decided.Add(key);
            e.Item.Font = e.Item.Checked ? boldProgFont : lvProg.Font;
            if (e.Item.Checked)
            {
                cfg.Targets.Add(key);
                Log(T("Checked: ", "Marcado: ") + e.Item.Text);
            }
            else
            {
                cfg.Targets.Remove(key);
                Log(T("Unchecked: ", "Desmarcado: ") + e.Item.Text);
            }
            cfg.Save();
            if (active)
            {
                ApplyRoutes();
                UpdateStatusUi();
            }
        }

        // ---------------------------------------------------------- saída

        void OnClosing(object sender, FormClosingEventArgs e)
        {
            if (!reallyClose && e.CloseReason == CloseReason.UserClosing && active)
            {
                var r = MessageBox.Show(this,
                    (cfg.Paraquedas ? T("Parachute is on. Closing puts everything back on Wi-Fi.",
                                        "Paraquedas está ativo. Se fechar, tudo volta para o Wi-Fi.")
                                    : T("Shield is on. Closing puts everything back on Wi-Fi.",
                                        "Escudo está ativo. Se fechar, tudo volta para o Wi-Fi.")) + "\n\n" +
                    T("Yes: close anyway\n" +
                      "No: minimize next to the clock (keeps working)",
                      "Sim: fechar mesmo assim\n" +
                      "Não: minimizar para perto do relógio (continua funcionando)"),
                    AppName, MessageBoxButtons.YesNoCancel, MessageBoxIcon.Question);
                if (r == DialogResult.No)
                {
                    e.Cancel = true;
                    WindowState = FormWindowState.Minimized;
                    return;
                }
                if (r == DialogResult.Cancel) { e.Cancel = true; return; }
            }

            timer.Stop();
            usageStore.Save();
            try
            {
                if (active) StopSeparation(true); else RemoveAllRoutes(false);
                foreach (var kv in metricOriginal)
                {
                    string o;
                    NetUtil.RestoreMetric(kv.Key, kv.Value, out o);
                }
            }
            catch { }
            tray.Visible = false;
            tray.Dispose();
        }
    }
}

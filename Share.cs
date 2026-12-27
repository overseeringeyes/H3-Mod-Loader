// Share.cs: the host answers friends directly, PC to PC. Everything is encrypted, and the link carries the host's certificate, so only the host can answer.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Authentication;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace H3ModLoader
{
    public class Ask { public int v = 1; public string key = "", want = "", sha = "", name = ""; public long from; }
    public class Answer { public bool ok; public string error = ""; public long length; }

    static class Wire
    {
        public const int MaxLine = 4096;
        public static async Task<T> In<T>(Task<T> t, int ms, Action stop)
        {
            if (await Task.WhenAny(t, Task.Delay(ms)) != t) { stop(); var _ = t.ContinueWith(x => x.Exception, TaskContinuationOptions.OnlyOnFaulted); throw new IOException("no answer"); }
            return await t;
        }
        public static async Task In(Task t, int ms, Action stop) { await In(t.ContinueWith(x => { x.GetAwaiter().GetResult(); return 0; }), ms, stop); }
        public static async Task<string> Line(Stream s, int ms, Action stop)
        {
            var m = new MemoryStream(); var b = new byte[1];
            while (m.Length < MaxLine) { int n = await In(s.ReadAsync(b, 0, 1), ms, stop); if (n == 0) return null; if (b[0] == 10) return Encoding.UTF8.GetString(m.ToArray()); m.WriteByte(b[0]); }
            throw new IOException("line too long");
        }
        public static async Task Send(Stream s, object o, int ms, Action stop) { var b = Encoding.UTF8.GetBytes(Store.Json.Serialize(o) + "\n"); await In(s.WriteAsync(b, 0, b.Length), ms, stop); }
    }

    public static class Net
    {
        /// <summary>Home networks and the VPNs friends use (Tailscale, ZeroTier, Radmin, Hamachi).</summary>
        public static bool Near(IPAddress a)
        {
            if (a.IsIPv4MappedToIPv6) a = a.MapToIPv4(); if (IPAddress.IsLoopback(a)) return true; var b = a.GetAddressBytes();
            if (b.Length == 16) return a.IsIPv6LinkLocal || (b[0] & 0xFE) == 0xFC;
            return b[0] == 10 || b[0] == 172 && b[1] >= 16 && b[1] < 32 || b[0] == 192 && b[1] == 168 || b[0] == 169 && b[1] == 254 || b[0] == 100 && b[1] >= 64 && b[1] < 128 || b[0] == 25 || b[0] == 26;
        }
        public static List<IPAddress> Mine()
        {
            var l = new List<IPAddress>();
            foreach (var n in NetworkInterface.GetAllNetworkInterfaces())
            {
                if (n.OperationalStatus != OperationalStatus.Up || n.NetworkInterfaceType == NetworkInterfaceType.Loopback || Regex.IsMatch(n.Description, "Hyper-V|VirtualBox|VMware|WSL", RegexOptions.IgnoreCase)) continue;
                foreach (var u in n.GetIPProperties().UnicastAddresses) if (u.Address.AddressFamily == AddressFamily.InterNetwork && Near(u.Address) && u.Address.GetAddressBytes()[0] != 169) l.Add(u.Address);
            }
            return l.Distinct().OrderBy(a => a.GetAddressBytes()[0] == 192 ? 0 : 1).ToList();
        }
    }

    public class Visitor { public string name = "", pack = "", where = "", doing = ""; public DateTime at; }

    public class Host : IDisposable
    {
        public Func<string, PackList> List;                    // key -> what is in that pack (null: no such link)
        public Func<string, string, string> FileOf;            // key, checksum -> file on this PC (only files that are in the pack now)
        public bool Internet;                                  // let people in from outside the home network / VPN
        public event Action<Visitor> Seen;
        public string Cert { get; private set; }
        X509Certificate2 cert; TcpListener door; readonly Dictionary<string, List<DateTime>> wrong = new Dictionary<string, List<DateTime>>(); readonly Dictionary<string, int> open = new Dictionary<string, int>(); int total;

        public Host(string dir)
        {
            var f = Path.Combine(dir, "host.key"); byte[] pfx = null;
            try { if (File.Exists(f)) { pfx = ProtectedData.Unprotect(File.ReadAllBytes(f), null, DataProtectionScope.CurrentUser); cert = Open(pfx); } } catch { cert = null; }
            if (cert == null)
            {
                using (var rsa = RSA.Create()) { rsa.KeySize = 2048; var q = new CertificateRequest("CN=H3 Mod Loader", rsa, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1); using (var c = q.CreateSelfSigned(DateTimeOffset.UtcNow.AddDays(-2), DateTimeOffset.UtcNow.AddYears(30))) pfx = c.Export(X509ContentType.Pfx, ""); }
                File.WriteAllBytes(f, ProtectedData.Protect(pfx, null, DataProtectionScope.CurrentUser)); cert = Open(pfx);
            }
            Cert = Print(cert);
        }
        static X509Certificate2 Open(byte[] pfx) { return new X509Certificate2(pfx, "", X509KeyStorageFlags.UserKeySet); }
        public static string Print(X509Certificate c) { using (var h = SHA256.Create()) return Sum.Hex(h.ComputeHash(c.GetRawCertData())); }

        public bool Running { get { return door != null; } }
        public int Port { get { return door == null ? 0 : ((IPEndPoint)door.LocalEndpoint).Port; } }
        public void Start(IPAddress bind, int port) { Stop(); var d = new TcpListener(bind, port); d.Start(20); door = d; var _ = Loop(d); }
        public void Stop() { var d = door; door = null; if (d != null) try { d.Stop(); } catch { } }
        public void Dispose() { Stop(); if (cert != null) cert.Dispose(); }

        async Task Loop(TcpListener d)
        {
            while (door == d)
            {
                TcpClient c; try { c = await d.AcceptTcpClientAsync(); } catch { if (door == d) { await Task.Delay(200); continue; } return; }
                var _ = Task.Run(() => Serve(c));
            }
        }
        bool Enter(IPAddress a, string ip)
        {
            if (!Internet && !Net.Near(a)) return false;
            lock (wrong)
            {
                List<DateTime> w; if (wrong.TryGetValue(ip, out w)) { w.RemoveAll(t => t < DateTime.UtcNow.AddMinutes(-10)); if (w.Count >= 5) return false; }
                int n; open.TryGetValue(ip, out n); if (n >= 6 || total >= 24) return false; open[ip] = n + 1; total++; return true;
            }
        }
        async Task Serve(TcpClient c)
        {
            string ip = "?"; bool inside = false;
            try
            {
                var a = ((IPEndPoint)c.Client.RemoteEndPoint).Address; if (a.IsIPv4MappedToIPv6) a = a.MapToIPv4(); ip = a.ToString(); if (!(inside = Enter(a, ip))) return;
                c.NoDelay = true;
                using (var s = new SslStream(c.GetStream(), false))
                {
                    await Wire.In(s.AuthenticateAsServerAsync(cert, false, SslProtocols.Tls12, false), 10000, c.Close);
                    while (true)
                    {
                        var line = await Wire.Line(s, 45000, c.Close); if (line == null) return;
                        Ask q; try { q = Store.Json.Deserialize<Ask>(line); } catch { return; } if (q == null) return;
                        var list = q.key != null && q.key.Length == 32 ? List(q.key) : null;
                        if (list == null) { lock (wrong) { List<DateTime> w; if (!wrong.TryGetValue(ip, out w)) wrong[ip] = w = new List<DateTime>(); w.Add(DateTime.UtcNow); } await Wire.Send(s, new Answer { error = "link" }, 10000, c.Close); return; }
                        var v = new Visitor { name = Link.Clean(q.name), pack = list.name, where = ip, at = DateTime.Now };
                        if (q.want == "list")
                        {
                            var b = Encoding.UTF8.GetBytes(Store.Json.Serialize(list)); await Wire.Send(s, new Answer { ok = true, length = b.Length }, 10000, c.Close); await Wire.In(s.WriteAsync(b, 0, b.Length), 30000, c.Close); v.doing = "checked for updates"; Tell(v);
                        }
                        else if (q.want == "file")
                        {
                            var f = FileOf(q.key, q.sha ?? ""); if (f == null || !File.Exists(f)) { await Wire.Send(s, new Answer { error = "changed" }, 10000, c.Close); continue; }
                            using (var r = new FileStream(f, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 1 << 16))
                            {
                                if (q.from < 0 || q.from > r.Length) q.from = 0; r.Position = q.from; long left = r.Length - q.from; await Wire.Send(s, new Answer { ok = true, length = left }, 10000, c.Close); v.doing = "is getting " + Path.GetFileNameWithoutExtension(f); Tell(v);
                                var b = new byte[1 << 16]; while (left > 0) { int n = await r.ReadAsync(b, 0, (int)Math.Min(b.Length, left)); if (n == 0) { c.Close(); return; } await Wire.In(s.WriteAsync(b, 0, n), 60000, c.Close); left -= n; }
                            }
                        }
                        else return;
                    }
                }
            }
            catch { }
            finally { if (inside) lock (wrong) { open[ip]--; total--; } try { c.Close(); } catch { } }
        }
        void Tell(Visitor v) { var e = Seen; if (e != null) try { e(v); } catch { } }
    }

    public class Friend : IDisposable   // one connection to a host
    {
        TcpClient c; SslStream s; FriendPack p; string me; public string At = "";
        public static async Task<Friend> Open(FriendPack p, string me)
        {
            var tries = p.addrs.Take(10).Select(a => One(p, me, a)).ToList(); string why = "";
            while (tries.Count > 0)
            {
                var t = await Task.WhenAny(tries); tries.Remove(t);
                try { var f = await t; foreach (var o in tries) { var _ = o.ContinueWith(x => { if (x.Status == TaskStatus.RanToCompletion) x.Result.Dispose(); else { var e = x.Exception; } }); } return f; }
                catch (AuthenticationException) { why = "Another PC answered at this address. Ask the host for a new link."; }
                catch { }
            }
            throw new IOException(why != "" ? why : "The host isn't reachable. Their loader has to be open with sharing on, and you both need the same network or VPN (or they allow the internet).");
        }
        static async Task<Friend> One(FriendPack p, string me, string addr)
        {
            var a = Link.Address(addr); if (a == null) throw new IOException("address"); var c = new TcpClient(); SslStream s = null;
            try
            {
                await Wire.In(c.ConnectAsync(a.Value.Key, a.Value.Value), 6000, c.Close); c.NoDelay = true;
                s = new SslStream(c.GetStream(), false, (o, cert, chain, e) => cert != null && Host.Print(cert) == p.cert);   // only the host from the link
                await Wire.In(s.AuthenticateAsClientAsync("H3 Mod Loader", null, SslProtocols.Tls12, false), 10000, c.Close); return new Friend { c = c, s = s, p = p, me = me, At = addr };
            }
            catch { if (s != null) s.Dispose(); c.Close(); throw; }
        }
        async Task<Answer> Send(Ask q)
        {
            q.key = p.key; q.name = me; await Wire.Send(s, q, 15000, c.Close); var l = await Wire.Line(s, 60000, c.Close); if (l == null) throw new IOException("The host closed the connection."); var a = Store.Json.Deserialize<Answer>(l);
            if (!a.ok) throw new IOException(a.error == "link" ? "This link doesn't work any more. Ask the host for a new one." : a.error == "changed" ? "changed" : "The host said no."); return a;
        }
        public async Task<PackList> List()
        {
            var a = await Send(new Ask { want = "list" }); if (a.length < 2 || a.length > 4 << 20) throw new IOException("The host sent nonsense."); var b = new byte[a.length]; int n = 0;
            while (n < b.Length) { int k = await Wire.In(s.ReadAsync(b, n, b.Length - n), 60000, c.Close); if (k == 0) throw new IOException("The connection broke off."); n += k; }
            var l = Store.Json.Deserialize<PackList>(Encoding.UTF8.GetString(b)); Check(l); return l;
        }
        public static void Check(PackList l)   // nothing a host sends is trusted
        {
            if (l == null || l.files == null || l.files.Count > 400) throw new IOException("The host sent a list that isn't right."); long all = 0; var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var f in l.files)
            {
                if (f == null || !Names.Good(f.name) || !seen.Add(f.name) || f.sha == null || !Regex.IsMatch(f.sha, "^[0-9a-f]{64}$") || f.size < 1 || f.size > 2L << 30) throw new IOException("The host sent a list that isn't right."); all += f.size; f.title = Link.Clean(f.title); f.version = Link.Clean(f.version);
            }
            if (all > 20L << 30) throw new IOException("The pack is bigger than 20 GB."); l.name = Link.Clean(l.name); l.game = Link.Clean(l.game); l.rev = Link.Clean(l.rev); l.addrs = (l.addrs ?? new List<string>()).Where(a => Link.Address(a) != null).Take(8).ToList();
        }
        public async Task Get(PackFile f, string to, Action<long> got, CancellationToken stop)
        {
            long have = File.Exists(to) ? new FileInfo(to).Length : 0; if (have > f.size) { File.Delete(to); have = 0; }
            if (have < f.size)
            {
                var a = await Send(new Ask { want = "file", sha = f.sha, from = have }); if (a.length != f.size - have) throw new IOException("changed");
                using (var w = new FileStream(to, FileMode.Append, FileAccess.Write))
                {
                    var b = new byte[1 << 16]; long left = a.length; got(have);
                    while (left > 0) { stop.ThrowIfCancellationRequested(); int n = await Wire.In(s.ReadAsync(b, 0, (int)Math.Min(b.Length, left)), 60000, c.Close); if (n == 0) throw new IOException("The connection broke off."); await w.WriteAsync(b, 0, n); left -= n; have += n; got(have); }
                }
            }
            if (await Task.Run(() => Sum.Fresh(to)) != f.sha) { File.Delete(to); throw new IOException(f.title + " arrived damaged. It will be fetched again."); }
            var bad = await Task.Run(() => ModInfo.CheckFile(to)); if (bad != null) { File.Delete(to); throw new IOException(f.title + " was turned down: " + bad + "."); }
        }
        public void Dispose() { try { s.Dispose(); } catch { } try { c.Close(); } catch { } }
    }

    public static class Updater
    {
        /// <summary>Makes the friend's copy the same as the host's. Returns true when something changed.</summary>
        public static async Task<bool> Update(FriendPack p, string me, Action<string, double> say, CancellationToken stop)
        {
            using (var h = await Friend.Open(p, me))
            {
                var l = await h.List(); var dir = Store.FriendDir(p); Directory.CreateDirectory(dir);
                var have = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase); foreach (var f in Directory.GetFiles(dir, "*.mustard")) have[Path.GetFileName(f)] = await Task.Run(() => Sum.Of(f));
                var need = l.files.Where(f => !have.ContainsKey(f.name) || have[f.name] != f.sha).ToList(); var gone = have.Keys.Where(k => !l.files.Any(f => string.Equals(f.name, k, StringComparison.OrdinalIgnoreCase))).ToList();
                bool news = need.Count + gone.Count > 0 || p.rev != l.rev; long all = Math.Max(1, need.Sum(f => f.size)), done = 0; var part = Path.Combine(dir, "incoming"); Directory.CreateDirectory(part);
                if (new DriveInfo(Path.GetPathRoot(Path.GetFullPath(dir))).AvailableFreeSpace < all + (200L << 20)) throw new IOException("Not enough space on this PC: " + Say.Mb(all) + " needed.");
                foreach (var f in need)
                {
                    var to = Path.Combine(part, f.sha + ".part"); var same = have.FirstOrDefault(x => x.Value == f.sha).Key; if (same != null && !File.Exists(to)) File.Copy(Path.Combine(dir, same), to);
                    await h.Get(f, to, n => say("Getting " + (f.title != "" ? f.title : f.name), (done + n) / (double)all), stop); done += f.size;
                }
                foreach (var f in need) { var to = Path.Combine(dir, f.name); if (File.Exists(to)) File.Delete(to); File.Move(Path.Combine(part, f.sha + ".part"), to); }   // everything is here and checked: now swap
                foreach (var k in gone) File.Delete(Path.Combine(dir, k));
                foreach (var f in Directory.GetFiles(part, "*.part")) try { File.Delete(f); } catch { }
                p.name = l.name; p.rev = l.rev; p.files = l.files; p.kept = l.kept; p.game = l.game; p.lastOk = DateTime.Now.ToString("yyyy-MM-dd HH:mm"); p.addrs = new[] { h.At }.Concat(l.addrs).Concat(p.addrs).Distinct().Take(10).ToList(); return news;
            }
        }
    }

    /// <summary>Asks the home router to let friends in (UPnP), only when "friends over the internet" is on.</summary>
    public static class Router
    {
        class Gate { public string url, type; public IPAddress me; }
        public static IPEndPoint Search = new IPEndPoint(IPAddress.Parse("239.255.255.250"), 1900);
        public static Func<IEnumerable<IPAddress>> From = () => Net.Mine().Where(a => a.GetAddressBytes()[0] != 100 && a.GetAddressBytes()[0] != 25 && a.GetAddressBytes()[0] != 26);   // not through a VPN
        static async Task<Gate> Find()
        {
            foreach (var ip in From())
                using (var u = new UdpClient(new IPEndPoint(ip, 0)))
                {
                    foreach (var st in new[] { "urn:schemas-upnp-org:device:InternetGatewayDevice:1", "urn:schemas-upnp-org:device:InternetGatewayDevice:2" }) { var b = Encoding.ASCII.GetBytes("M-SEARCH * HTTP/1.1\r\nHOST: 239.255.255.250:1900\r\nMAN: \"ssdp:discover\"\r\nMX: 2\r\nST: " + st + "\r\n\r\n"); try { await u.SendAsync(b, b.Length, Search); } catch { } }
                    var until = DateTime.UtcNow.AddSeconds(3);
                    while (DateTime.UtcNow < until)
                    {
                        var t = u.ReceiveAsync(); if (await Task.WhenAny(t, Task.Delay(until - DateTime.UtcNow > TimeSpan.Zero ? until - DateTime.UtcNow : TimeSpan.Zero)) != t) { var _ = t.ContinueWith(x => x.Exception); break; }
                        if (!Net.Near(t.Result.RemoteEndPoint.Address)) continue; var m = Regex.Match(Encoding.ASCII.GetString(t.Result.Buffer), @"^LOCATION:\s*(http://\S+)", RegexOptions.IgnoreCase | RegexOptions.Multiline); if (!m.Success) continue;
                        Uri loc; if (!Uri.TryCreate(m.Groups[1].Value, UriKind.Absolute, out loc) || loc.Host != t.Result.RemoteEndPoint.Address.ToString()) continue;   // only the router itself
                        try { var x = await Http(loc, null, null); var s = Regex.Match(x, @"<serviceType>\s*(urn:schemas-upnp-org:service:WAN(?:IP|PPP)Connection:\d)\s*</serviceType>.*?<controlURL>\s*(.*?)\s*</controlURL>", RegexOptions.Singleline); if (s.Success) { var c = new Uri(loc, s.Groups[2].Value); if (c.Host == loc.Host) return new Gate { url = c.ToString(), type = s.Groups[1].Value, me = ip }; } } catch { }
                    }
                }
            return null;
        }
        static async Task<string> Http(Uri u, string action, string body)
        {
            var r = (HttpWebRequest)WebRequest.Create(u); r.Proxy = null; r.AllowAutoRedirect = false; if (body != null) { r.Method = "POST"; r.ContentType = "text/xml; charset=\"utf-8\""; r.Headers["SOAPAction"] = action; var b = Encoding.UTF8.GetBytes(body); using (var s = await r.GetRequestStreamAsync()) s.Write(b, 0, b.Length); }
            var t = r.GetResponseAsync(); if (await Task.WhenAny(t, Task.Delay(5000)) != t) { r.Abort(); var _ = t.ContinueWith(x => x.Exception); throw new IOException("router"); }
            using (var a = await t) using (var s = new StreamReader(a.GetResponseStream())) { var c = new char[400000]; int n = await s.ReadBlockAsync(c, 0, c.Length); return new string(c, 0, n); }
        }
        static Task<string> Do(Gate g, string name, string args) { return Http(new Uri(g.url), "\"" + g.type + "#" + name + "\"", "<?xml version=\"1.0\"?><s:Envelope xmlns:s=\"http://schemas.xmlsoap.org/soap/envelope/\" s:encodingStyle=\"http://schemas.xmlsoap.org/soap/encoding/\"><s:Body><u:" + name + " xmlns:u=\"" + g.type + "\">" + args + "</u:" + name + "></s:Body></s:Envelope>"); }
        /// <summary>The address friends can use from outside, or a reason why it doesn't work.</summary>
        public static async Task<KeyValuePair<string, string>> Open(int port)
        {
            try
            {
                var g = await Find(); if (g == null) return new KeyValuePair<string, string>(null, "Your router doesn't open doors by itself.");
                var ip = Regex.Match(await Do(g, "GetExternalIPAddress", ""), @"<NewExternalIPAddress>\s*([0-9.]+)").Groups[1].Value; IPAddress a; if (!IPAddress.TryParse(ip, out a) || Net.Near(a)) return new KeyValuePair<string, string>(null, "Your internet provider shares one address between several homes.");
                Func<int, string> ask = time => "<NewRemoteHost></NewRemoteHost><NewExternalPort>" + port + "</NewExternalPort><NewProtocol>TCP</NewProtocol><NewInternalPort>" + port + "</NewInternalPort><NewInternalClient>" + g.me + "</NewInternalClient><NewEnabled>1</NewEnabled><NewPortMappingDescription>H3 Mod Loader</NewPortMappingDescription><NewLeaseDuration>" + time + "</NewLeaseDuration>";
                bool ok; try { await Do(g, "AddPortMapping", ask(86400)); ok = true; } catch (WebException) { ok = false; } if (!ok) await Do(g, "AddPortMapping", ask(0));   // closes by itself after a day; some routers only know "for ever"
                return new KeyValuePair<string, string>(ip, null);
            }
            catch { return new KeyValuePair<string, string>(null, "Your router said no."); }
        }
        public static async Task Close(int port) { try { var g = await Find(); if (g != null) await Do(g, "DeletePortMapping", "<NewRemoteHost></NewRemoteHost><NewExternalPort>" + port + "</NewExternalPort><NewProtocol>TCP</NewProtocol>"); } catch { } }
    }
}

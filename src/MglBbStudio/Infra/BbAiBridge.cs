using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using Autodesk.Revit.UI;
using MglBb.Core;

namespace MglBb.Infra
{
    /// <summary>
    /// «AI гүүр» — Claude (MCP сервер <c>tools/bb-ai/bb_mcp.py</c>) ББ Студийн typed хэрэгслийг дуудах локал HTTP.
    /// <list type="bullet">
    /// <item>АНХДАГЧААР УНТРААЛТТАЙ — ribbon-ы «AI гүүр» товчоор асаана / унтраана (Revit асахад юу ч сонсохгүй).</item>
    /// <item>Зөвхөн 127.0.0.1; асах бүрт шинэ токен <c>%APPDATA%\MGL\BbStudio\ai-bridge.json</c>-д (унтраахад устгана); Host цагаан жагсаалт; CORS байхгүй.</item>
    /// <item>Дурын код ажиллуулахгүй — зөвхөн <see cref="MglBb.Ai.BbAiTools"/>-ийн нэрлэсэн хэрэгслүүд.  Нэг удаад нэг хэрэгсэл, Revit-ийн thread дээр (ExternalEvent).</item>
    /// </list>
    /// </summary>
    internal static class BbAiBridge
    {
        public const int BasePort = 5007;
        private const int WaitMs = 60 * 60 * 1000;   // том загварт арматур + зураг удаан (GATEWAY C ≈ 27 мин)

        private static TcpListener _listener;
        private static Thread _thread;
        private static ExternalEvent _event;
        private static readonly Handler _handler = new Handler();
        private static readonly object _gate = new object();
        private static string _token;
        public static int Port { get; private set; }
        public static bool Running { get { return _listener != null; } }
        public static string InfoPath { get { return Path.Combine(Paths.Root, "ai-bridge.json"); } }
        public static string LogPath { get { return Path.Combine(Paths.Root, "ai-bridge.log"); } }

        /// <summary>Revit-ийн API контекстод (ExternalCommand) дуудна.</summary>
        public static void Start()
        {
            if (Running) return;
            if (_event == null) _event = ExternalEvent.Create(_handler);
            _token = BbAiHttp.NewToken();
            for (int p = BasePort; p < BasePort + 20; p++)
            {
                try
                {
                    var l = new TcpListener(IPAddress.Loopback, p);
                    l.Start();
                    _listener = l; Port = p;
                    break;
                }
                catch (SocketException) { }
            }
            if (_listener == null) throw new InvalidOperationException("127.0.0.1:" + BasePort + "…" + (BasePort + 19) + " порт бүгд эзэлсэн.");
            File.WriteAllText(InfoPath, BbJson.Write(new Dictionary<string, object>
            {
                { "port", Port }, { "token", _token }, { "pid", Process.GetCurrentProcess().Id }, { "issued_at", DateTime.Now.ToString("o") },
            }, false), new UTF8Encoding(false));
            _thread = new Thread(Loop) { IsBackground = true, Name = "MGL BB AI bridge" };
            _thread.Start();
            Log("start port " + Port);
        }

        public static void Stop()
        {
            TcpListener l = _listener;
            _listener = null;
            try { l?.Stop(); } catch { }
            // Өөр Revit (өөр процесс эсвэл энэ процессын өөр гүүр) дараа нь асаасан бол түүний файлыг устгахгүй — сүүлд асаасан нь хүчинтэй.
            try
            {
                if (File.Exists(InfoPath) && l != null)
                {
                    object info = BbJson.Parse(File.ReadAllText(InfoPath));
                    if ((int)BbJson.Num(info, "pid", -1) == Process.GetCurrentProcess().Id && (int)BbJson.Num(info, "port", -1) == Port) File.Delete(InfoPath);
                }
            }
            catch { }
            _token = null;
            Log("stop");
        }

        private static void Loop()
        {
            while (true)
            {
                TcpListener l = _listener;
                if (l == null) return;
                TcpClient c;
                try { c = l.AcceptTcpClient(); }
                catch { return; }
                // Холболт бүр тусдаа (health-ийг урт хэрэгсэл хаахгүй); хэрэгсэл өөрөө _gate-ээр дараалалд.
                var t = new Thread(() => Serve(c)) { IsBackground = true };
                t.Start();
            }
        }

        private static void Serve(TcpClient c)
        {
            using (c)
            {
                try
                {
                    c.ReceiveTimeout = 15000; c.SendTimeout = 15000;
                    NetworkStream s = c.GetStream();
                    BbAiHttp.Request req = ReadHead(s, out byte[] leftover);
                    if (req == null) { Send(s, 400, BbAiHttp.Error("bad request")); return; }
                    if (!BbAiHttp.HostAllowed(req.Host)) { Send(s, 400, BbAiHttp.Error("bad host")); return; }
                    if (req.Method == "GET" && req.Path == "/health")
                    {
                        Send(s, 200, BbJson.Write(new Dictionary<string, object> { { "ok", true }, { "app", "MGL BB Studio" }, { "busy", _handler.Busy } }, false));
                        return;
                    }
                    if (!BbAiHttp.TokenOk(req.Authorization, _token)) { Send(s, 401, BbAiHttp.Error("token")); return; }
                    if (req.Path != "/tool") { Send(s, 404, BbAiHttp.Error("not found")); return; }
                    if (req.Method != "POST") { Send(s, 405, BbAiHttp.Error("POST only")); return; }
                    if (req.ContentLength > BbAiHttp.MaxBody) { Send(s, 413, BbAiHttp.Error("too large")); return; }
                    string body = ReadBody(s, leftover, req.ContentLength);
                    object parsed;
                    try { parsed = BbJson.Parse(body); } catch (Exception ex) { Send(s, 400, BbAiHttp.Error("json: " + ex.Message)); return; }
                    string name = BbJson.Str(parsed, "name");
                    Dictionary<string, object> args = BbJson.Obj(parsed, "args") ?? new Dictionary<string, object>();
                    if (string.IsNullOrEmpty(name)) { Send(s, 400, BbAiHttp.Error("name")); return; }
                    if (!Monitor.TryEnter(_gate)) { Send(s, 409, BbAiHttp.Error("Өөр хэрэгсэл ажиллаж байна — дуусахыг хүлээнэ үү.")); return; }
                    try
                    {
                        c.SendTimeout = WaitMs;
                        string res = _handler.Call(_event, name, args, WaitMs);
                        Send(s, res == null ? 504 : 200, res ?? BbAiHttp.Error("Revit хариу өгсөнгүй (цонх нээлттэй эсвэл завгүй байж магадгүй)."));
                    }
                    finally { Monitor.Exit(_gate); }
                }
                catch (Exception ex) { Log("serve " + ex.Message); }
            }
        }

        private static BbAiHttp.Request ReadHead(NetworkStream s, out byte[] leftover)
        {
            leftover = new byte[0];
            var buf = new List<byte>(1024);
            var one = new byte[4096];
            while (buf.Count < 16384)
            {
                int n = s.Read(one, 0, one.Length);
                if (n <= 0) return null;
                for (int i = 0; i < n; i++) buf.Add(one[i]);
                for (int i = 3; i < buf.Count; i++)
                    if (buf[i - 3] == 13 && buf[i - 2] == 10 && buf[i - 1] == 13 && buf[i] == 10)
                    {
                        string head = Encoding.ASCII.GetString(buf.ToArray(), 0, i - 3);
                        leftover = buf.GetRange(i + 1, buf.Count - i - 1).ToArray();
                        return BbAiHttp.ParseHead(head);
                    }
            }
            return null;
        }

        private static string ReadBody(NetworkStream s, byte[] leftover, int length)
        {
            var body = new byte[length];
            int got = Math.Min(leftover.Length, length);
            Buffer.BlockCopy(leftover, 0, body, 0, got);
            while (got < length)
            {
                int n = s.Read(body, got, length - got);
                if (n <= 0) break;
                got += n;
            }
            return Encoding.UTF8.GetString(body, 0, got);
        }

        private static void Send(NetworkStream s, int status, string json)
        {
            byte[] b = BbAiHttp.Response(status, json);
            s.Write(b, 0, b.Length);
            s.Flush();
        }

        internal static void Log(string line)
        {
            try { File.AppendAllText(LogPath, DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + " " + line + Environment.NewLine, new UTF8Encoding(false)); } catch { }
        }

        /// <summary>Revit-ийн thread дээр нэг хэрэгсэл.</summary>
        private sealed class Handler : IExternalEventHandler
        {
            private string _name, _result;
            private Dictionary<string, object> _args;
            private ManualResetEventSlim _done;
            public volatile bool Busy;

            public string Call(ExternalEvent ev, string name, Dictionary<string, object> args, int waitMs)
            {
                _name = name; _args = args; _result = null;
                _done = new ManualResetEventSlim(false);
                ExternalEventRequest r = ev.Raise();
                if (r != ExternalEventRequest.Accepted && r != ExternalEventRequest.Pending) return BbAiHttp.Error("Revit хүсэлтийг хүлээж авсангүй: " + r);
                return _done.Wait(waitMs) ? _result : null;
            }

            public void Execute(UIApplication app)
            {
                Busy = true;
                var sw = Stopwatch.StartNew();
                try { _result = MglBb.Ai.BbAiTools.Run(app, _name, _args); }
                catch (Exception ex) { _result = BbAiHttp.Error(ex.GetType().Name + ": " + ex.Message); }
                finally
                {
                    Busy = false;
                    Log(_name + " " + sw.ElapsedMilliseconds + " ms");
                    _done?.Set();
                }
            }

            public string GetName() { return "MGL BB AI bridge"; }
        }
    }
}

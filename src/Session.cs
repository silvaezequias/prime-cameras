// Conexão com cada gravador. Cada um tem a própria fila de trabalho: um gravador lento não segura os outros nem a tela.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Runtime.Remoting.Messaging;
using System.Runtime.Remoting.Proxies;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace PrimeCameras
{
    public static class Sdk
    {
        static readonly object gate = new object();
        static bool ready;
        static Net.LinkCallback lost, back;   // guardados para o coletor não apagar

        public static void Prepare() { Win.SetDllDirectory(SimNext.Folder); }

        public static void Start()
        {
            lock (gate)
            {
                if (ready) return;
                if (SimNext.Folder == "") throw new InvalidOperationException("Instale o SIM Next: o app usa os componentes de vídeo dele.");
                var sw = Stopwatch.StartNew();
                lost = (login, ip, port, user) => Session.Find(login, s => s.LinkLost());
                back = (login, ip, port, user) => Session.Find(login, s => s.LinkBack());
                if (!Net.CLIENT_InitEx(lost, IntPtr.Zero, IntPtr.Zero)) throw new InvalidOperationException("Não foi possível iniciar o componente de rede.");
                Net.CLIENT_SetAutoReconnect(back, IntPtr.Zero);
                var p = new NetParam { WaitTime = 8000, ConnectTime = 5000, ConnectTryNum = 1, SearchRecordTime = 8000 };
                Net.CLIENT_SetNetworkParam(ref p);
                ready = true;
                Log.Write("sdk", "pronto em " + sw.ElapsedMilliseconds + " ms");
            }
        }
    }

    // Túnel da Intelbras Cloud, pela classe pública da biblioteca P2P do SIM Next.
    public static class Cloud
    {
        static readonly object gate = new object();
        static object adapter;
        static MethodInfo add, del, query;

        // Os serviços que a biblioteca pede (telemetria e ajustes do SIM Next) não existem aqui: respondem vazio.
        class Empty : RealProxy
        {
            public Empty(Type t) : base(t) { }
            public override IMessage Invoke(IMessage m)
            {
                var c = (IMethodCallMessage)m;
                var r = ((MethodInfo)c.MethodBase).ReturnType;
                object v = r != typeof(void) && r.IsValueType ? Activator.CreateInstance(r) : null;
                return new ReturnMessage(v, null, 0, c.LogicalCallContext, c);
            }
        }

        static void Init()
        {
            lock (gate)
            {
                if (adapter != null) return;
                AppDomain.CurrentDomain.AssemblyResolve += (s, e) =>
                {
                    var p = Path.Combine(SimNext.Folder, new AssemblyName(e.Name).Name + ".dll");
                    return File.Exists(p) ? Assembly.LoadFrom(p) : null;
                };
                var type = Assembly.LoadFrom(Path.Combine(SimNext.Folder, "SIMNext.P2PSDK.dll")).GetType("SIMNext.P2PSDK.VVEyeAdapter", true);
                var ctor = type.GetConstructors()[0];
                add = type.GetMethod("AddSDKPort");
                del = type.GetMethod("DeleteSDKPort");
                adapter = ctor.Invoke(ctor.GetParameters().Select(p => new Empty(p.ParameterType).GetTransparentProxy()).ToArray());
            }
        }

        public static int Open(long id, string serial, int remotePort)
        {
            Init();
            var l = new TcpListener(IPAddress.Loopback, 0);
            l.Start();
            int local = ((IPEndPoint)l.LocalEndpoint).Port;
            l.Stop();
            return Convert.ToInt32(add.Invoke(adapter, new object[] { id, serial, (ushort)remotePort, (ushort)local }));
        }
        // O gravador está ligado e registrado na nuvem?
        public static bool Registered(string serial)
        {
            if (query == null)
            {
                var a = AppDomain.CurrentDomain.GetAssemblies().FirstOrDefault(x => x.GetName().Name == "Libt2uWrapper");
                var t = a == null ? null : a.GetType("Libt2uWrapper.Libt2u");
                query = t == null ? null : t.GetMethod("t2u_query");
            }
            return query != null && Convert.ToInt32(query.Invoke(null, new object[] { serial })) == 1;
        }
        public static void Close(long id, int port)
        {
            try { if (adapter != null) del.Invoke(adapter, new object[] { id, (ushort)port }); }
            catch (TargetInvocationException e) { Log.Write("nuvem", e.InnerException.Message); }
        }
    }

    public enum Link { Off, Connecting, Online, Failed }

    public class Segment { public DateTime Start, End; public bool Event; }

    public class Session
    {
        static readonly List<Session> all = new List<Session>();
        static long counter;
        public static SynchronizationContext Ui;
        public static event Action<Session> Changed;

        public readonly Device Device;
        public Link State;
        public string Error = "";
        public bool AuthProblem;
        public IntPtr Login;
        public string Route = "";
        readonly long id = Interlocked.Increment(ref counter);
        readonly Queue<Action> jobs = new Queue<Action>();
        bool closed;
        int tunnel, failures;
        volatile bool linkDown;
        Timer retry;

        public Session(Device d)
        {
            Device = d;
            lock (all) all.Add(this);
            new Thread(Work) { IsBackground = true, Name = "gravador " + d.Name }.Start();
        }

        public static void Find(IntPtr login, Action<Session> action)
        {
            Session s;
            lock (all) s = all.FirstOrDefault(x => x.Login == login);
            if (s != null) action(s);
        }

        void Work()
        {
            while (true)
            {
                Action job;
                lock (jobs) { while (jobs.Count == 0) Monitor.Wait(jobs); job = jobs.Dequeue(); }
                if (job == null) return;
                try { job(); }
                catch (Exception e) { Log.Write(Device.Name, e.ToString()); }
            }
        }
        public void Post(Action job) { lock (jobs) { jobs.Enqueue(job); Monitor.Pulse(jobs); } }

        void Set(Link state, string error)
        {
            State = state;
            Error = error;
            Log.Write(Device.Name, state + (error == "" ? "" : ": " + error) + (state == Link.Online ? " por " + Route : ""));
            Ui.Post(_ => { if (Changed != null) Changed(this); }, null);
        }

        // Ao abrir o app: uma senha já recusada não é repetida, porque cada tentativa conta para o bloqueio da conta.
        public void Start()
        {
            if (!string.IsNullOrEmpty(Device.Secret) && Device.Refused == Device.Secret) { AuthProblem = true; Set(Link.Failed, "Senha recusada. Clique para corrigir"); }
            else Connect();
        }
        public void Connect() { failures = 0; AuthProblem = false; State = Link.Connecting; Post(DoConnect); }

        public void Close()
        {
            closed = true;
            lock (all) all.Remove(this);
            Post(Drop);
            Post(null);
        }
        public void Close2(Action done) { closed = true; Post(() => { try { Drop(); } finally { done(); } }); }

        void Drop()
        {
            if (retry != null) { retry.Dispose(); retry = null; }
            var l = Login;
            Login = IntPtr.Zero;
            if (l != IntPtr.Zero && !Simulated) Net.CLIENT_Logout(l);
            if (tunnel != 0) { Cloud.Close(id, tunnel); tunnel = 0; }
        }

        // Só tenta de novo sozinho quando o problema é de rede. Repetir senha errada bloqueia a conta no gravador.
        void RetryIn(int seconds) { if (closed) return; if (retry != null) retry.Dispose(); retry = new Timer(_ => Post(DoConnect), null, seconds * 1000, Timeout.Infinite); }

        void DoConnect()
        {
            if (closed) return;
            Drop();
            linkDown = false;
            Set(Link.Connecting, "");
            if (Simulated) { Simulate(); return; }
            var sw = Stopwatch.StartNew();
            string error;
            try
            {
                var password = Device.Password;
                if (password == "") { AuthProblem = true; Set(Link.Failed, "Informe a senha"); return; }
                Sdk.Start();
                // Rede local e nuvem ao mesmo tempo. A rede local tem preferência se responder logo.
                bool cloud = Device.Cloud && Device.Serial != "";
                var direct = Device.Host == "" ? null : Task.Run(() => Reach(Device.Host, Device.Port, cloud ? 900 : 5000));
                var open = cloud ? Task.Run(() => Cloud.Open(id, Device.Serial, Device.Port)) : null;
                bool local = direct != null && direct.Result;
                if (open != null) { try { tunnel = open.Result; } catch (AggregateException e) { Log.Write(Device.Name, "nuvem: " + e.GetBaseException().Message); } }
                if (local) { Route = "rede local"; error = SignIn(Device.Host, Device.Port, Net.CapTcp, password); }
                else if (tunnel > 0)
                {
                    Route = "Intelbras Cloud";
                    error = SignIn("127.0.0.1", tunnel, Net.CapP2P, password);
                    if (error != null && !AuthProblem) error = SignIn("127.0.0.1", tunnel, Net.CapTcp, password);
                }
                else error = !cloud ? "Não respondeu na rede" : Cloud.Registered(Device.Serial) ? "A nuvem não completou a conexão" : "Desligado ou sem internet";
            }
            catch (Exception e) { error = e.GetBaseException().Message; }
            if (error == null)
            {
                failures = 0;
                Device.Refused = null;
                Log.Write(Device.Name, "login em " + sw.ElapsedMilliseconds + " ms");
                Set(Link.Online, "");
                return;
            }
            if (AuthProblem) Device.Refused = Device.Secret;
            Set(Link.Failed, error);
            if (!AuthProblem) RetryIn(Math.Min(60, 5 << Math.Min(4, failures++)));
        }

        static bool Reach(string host, int port, int ms)
        {
            using (var c = new TcpClient())
            {
                try { return c.ConnectAsync(host, port).Wait(ms) && c.Connected; }
                catch (AggregateException) { return false; }
            }
        }

        string SignIn(string ip, int port, int cap, string password)
        {
            int code = 0;
            DeviceInfo info;
            if (Device.Compat)
            {
                info = new DeviceInfo();
                Login = Net.CLIENT_LoginEx2(ip, (ushort)port, Device.User, password, cap, IntPtr.Zero, ref info, ref code);
            }
            else
            {
                var i = new LoginIn { Ip = ip, Port = port, User = Device.User, Password = password, SpecCap = cap };
                i.Size = (uint)Marshal.SizeOf(typeof(LoginIn));
                var o = new LoginOut();
                o.Size = (uint)Marshal.SizeOf(typeof(LoginOut));
                Login = Net.CLIENT_LoginWithHighLevelSecurity(ref i, ref o);
                code = o.Error;
                info = o.Info;
            }
            if (Login == IntPtr.Zero)
            {
                int last = Net.CLIENT_GetLastError();
                Log.Write(Device.Name, "login recusado: código " + code + ", SDK 0x" + last.ToString("X8"));
                switch (code)
                {
                    case 1: AuthProblem = true; return "Senha incorreta" + (info.LeftLogTimes > 0 ? " (restam " + info.LeftLogTimes + " tentativas)" : "");
                    case 2: AuthProblem = true; return "Usuário não existe";
                    case 4: return "Usuário já está conectado";
                    case 5: AuthProblem = true; return "Conta bloqueada no gravador. Aguarde e tente de novo";
                    case 6: AuthProblem = true; return "Este computador está bloqueado no gravador";
                    case 7: return "Gravador ocupado";
                    case 10: return "Limite de usuários conectados no gravador";
                    default: return "Sem resposta do gravador";
                }
            }
            LoadNames(info.Channels);
            return null;
        }

        void LoadNames(int count)
        {
            if (count <= 0 || count > 256) return;
            const int each = 32;
            var buffer = Marshal.AllocHGlobal(each * 256);
            var names = new List<string>();
            try
            {
                int n = 0;
                if (Net.CLIENT_QueryChannelName(Login, buffer, each * 256, ref n, 4000))
                    for (int i = 0; i < Math.Min(n, count); i++)
                    {
                        var b = new byte[each];
                        Marshal.Copy(buffer + i * each, b, 0, each);
                        int len = Array.IndexOf(b, (byte)0);
                        names.Add(Encoding.Default.GetString(b, 0, len < 0 ? each : len).Trim());
                    }
            }
            finally { Marshal.FreeHGlobal(buffer); }
            // Completa só o que falta: os nomes importados do SIM Next valem mais.
            var list = new List<string>(Device.Channels);
            for (int i = 0; i < count; i++)
            {
                if (list.Count <= i) list.Add("");
                if (list[i] == "" && i < names.Count) list[i] = names[i];
            }
            Device.Channels = list;
        }

        public void LinkLost()
        {
            if (closed || Simulated) return;
            linkDown = true;
            Set(Link.Connecting, "Reconectando");
            // O SDK reconecta sozinho em quedas curtas. Se demorar, refaz tudo, inclusive o túnel.
            Post(() => { if (retry != null) retry.Dispose(); retry = new Timer(_ => Post(() => { if (linkDown) DoConnect(); }), null, 20000, Timeout.Infinite); });
        }
        public void LinkBack() { linkDown = false; if (!closed) Set(Link.Online, ""); }

        // Gravações de um dia. Deve rodar na fila do gravador.
        public List<Segment> Records(int channel, DateTime day)
        {
#if SIMULA
            if (Device.Name.Contains("LENTO")) Thread.Sleep(9000);
#endif
            if (Simulated) return SimRecords(day, channel);
            var list = new List<Segment>();
            var a = new NetTime(day.Date);
            var b = new NetTime(day.Date.AddSeconds(86399));
            int size = Marshal.SizeOf(typeof(RecordFile)), max = 4000;
            var buffer = Marshal.AllocHGlobal(size * max);
            try
            {
                foreach (int stream in new[] { 1, 0 })   // 1 = imagem principal, 0 = qualquer uma
                {
                    int mode = stream, n = 0;
                    Net.CLIENT_SetDeviceMode(Login, Net.ModeRecordStream, ref mode);
                    if (!Net.CLIENT_QueryRecordFile(Login, channel, 0, ref a, ref b, IntPtr.Zero, buffer, size * max, ref n, 8000, false))
                    {
                        Log.Write(Device.Name, "busca de gravações: 0x" + Net.CLIENT_GetLastError().ToString("X8"));
                        continue;
                    }
                    for (int i = 0; i < Math.Min(n, max); i++)
                    {
                        var r = (RecordFile)Marshal.PtrToStructure(buffer + i * size, typeof(RecordFile));
                        var s = r.Start.ToDate();
                        var e = r.End.ToDate();
                        if (s == null || e == null || e <= s) continue;
                        list.Add(new Segment { Start = s.Value < day.Date ? day.Date : s.Value, End = e.Value > day.Date.AddDays(1) ? day.Date.AddDays(1) : e.Value, Event = r.Type == 1 || r.Type == 2 });
                    }
                    if (list.Count > 0) break;
                }
            }
            finally { Marshal.FreeHGlobal(buffer); }
            return list.OrderBy(s => s.Start).ToList();
        }

        public void Ptz(int channel, uint command, int p1, int p2, int p3, bool stop)
        {
            if (Simulated) return;
            Post(() => { if (Login != IntPtr.Zero && !Net.CLIENT_DHPTZControlEx2(Login, channel, command, p1, p2, p3, stop, IntPtr.Zero)) Log.Write(Device.Name, "ptz 0x" + Net.CLIENT_GetLastError().ToString("X8")); });
        }

#if SIMULA
        // Só na versão de testes: todo gravador é um arquivo .dav.
        public static readonly string SimFile = Environment.GetEnvironmentVariable("PRIMECAMERAS_SIMULA");
        public static bool Simulated { get { return SimFile != null; } }
        void Simulate()
        {
            Sdk.Start();
            Thread.Sleep(300);
            if (Device.Name.Contains("FALHA")) { AuthProblem = true; Set(Link.Failed, "Senha incorreta"); return; }
            Login = (IntPtr)id; Route = "simulação"; Set(Link.Online, "");
        }
        static List<Segment> SimRecords(DateTime d, int channel)
        {
            Thread.Sleep(200);
            d = d.Date;
            if (channel == 3) return new List<Segment> { new Segment { Start = d, End = d.AddHours(10).AddSeconds(20) }, new Segment { Start = d.AddHours(10).AddSeconds(50), End = d.AddHours(18) } };
            return new List<Segment> { new Segment { Start = d, End = d.AddHours(7.5) }, new Segment { Start = d.AddHours(7.5), End = d.AddHours(9), Event = true }, new Segment { Start = d.AddHours(9), End = d.AddHours(11.8) }, new Segment { Start = d.AddHours(12), End = d.AddHours(12.5), Event = true }, new Segment { Start = d.AddHours(12.5), End = d.AddHours(18) } };
        }
#else
        const bool Simulated = false;
        void Simulate() { }
        static List<Segment> SimRecords(DateTime d, int channel) { return null; }
#endif
    }
}

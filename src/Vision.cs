// Leitura das imagens gravadas e redes neurais, usadas pela busca de pessoas e objetos.
// Tudo roda neste computador, com o motor de IA que já vem no Windows 10 (1809) e 11. Nenhuma imagem sai daqui nem vai para o disco.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Threading;

namespace PrimeCameras
{
    // Uma imagem do gravador (brilho, depois azul e vermelho com metade do tamanho).
    public class Frame
    {
        public int W, H;
        public DateTime Time;
        public byte[] Data;

        // Da imagem que está na tela.
        public static Frame From(Bitmap b, DateTime time)
        {
            int w = b.Width & ~1, h = b.Height & ~1;
            var f = new Frame { W = w, H = h, Time = time, Data = new byte[w * h * 3 / 2] };
            var d = b.LockBits(new Rectangle(0, 0, w, h), ImageLockMode.ReadOnly, PixelFormat.Format24bppRgb);
            var row = new byte[w * 3];
            for (int y = 0; y < h; y++)
            {
                Marshal.Copy(d.Scan0 + y * d.Stride, row, 0, row.Length);
                for (int x = 0; x < w; x++)
                {
                    int bl = row[x * 3], g = row[x * 3 + 1], r = row[x * 3 + 2];
                    f.Data[y * w + x] = (byte)((66 * r + 129 * g + 25 * bl + 128 >> 8) + 16);
                    if ((x & 1) == 0 && (y & 1) == 0)
                    {
                        int k = w * h + y / 2 * (w / 2) + x / 2;
                        f.Data[k + w * h / 4] = (byte)((112 * r - 94 * g - 18 * bl + 128 >> 8) + 128);
                        f.Data[k] = (byte)((-38 * r - 74 * g + 112 * bl + 128 >> 8) + 128);
                    }
                }
            }
            b.UnlockBits(d);
            return f;
        }
        // Copia uma área, em pixels, para uma imagem comum.
        public Bitmap Cut(RectangleF r, int w, int h)
        {
            var px = Pixels(r, w, h);
            var b = new Bitmap(w, h, PixelFormat.Format24bppRgb);
            var d = b.LockBits(new Rectangle(0, 0, w, h), ImageLockMode.WriteOnly, b.PixelFormat);
            for (int y = 0; y < h; y++) Marshal.Copy(px, y * w * 3, d.Scan0 + y * d.Stride, w * 3);
            b.UnlockBits(d);
            return b;
        }
        // Azul, verde e vermelho. Cada ponto é a média de quatro, para não serrilhar ao diminuir.
        public byte[] Pixels(RectangleF r, int w, int h)
        {
            var o = new byte[w * h * 3];
            float sx = r.Width / w, sy = r.Height / h;
            int cw = W / 2, u0 = W * H, v0 = u0 + cw * (H / 2), k = 0;
            for (int y = 0; y < h; y++)
            {
                int ya = Limit((int)(r.Y + (y + 0.25f) * sy), H), yb = Limit((int)(r.Y + (y + 0.75f) * sy), H), yc = Math.Min(H / 2 - 1, (ya + yb) / 4);
                for (int x = 0; x < w; x++, k += 3)
                {
                    int xa = Limit((int)(r.X + (x + 0.25f) * sx), W), xb = Limit((int)(r.X + (x + 0.75f) * sx), W), xc = Math.Min(cw - 1, (xa + xb) / 4);
                    int l = (Data[ya * W + xa] + Data[ya * W + xb] + Data[yb * W + xa] + Data[yb * W + xb]) / 4;
                    int c = 298 * (l - 16) + 128, u = Data[u0 + yc * cw + xc] - 128, v = Data[v0 + yc * cw + xc] - 128;
                    o[k] = Byte(c + 516 * u); o[k + 1] = Byte(c - 100 * u - 208 * v); o[k + 2] = Byte(c + 409 * v);
                }
            }
            return o;
        }
        // Só o brilho, em um quadrado pequeno.
        public float[] Gray(RectangleF r, int w, int h)
        {
            var o = new float[w * h];
            for (int y = 0; y < h; y++)
                for (int x = 0; x < w; x++)
                {
                    int sum = 0;
                    for (int j = 0; j < 3; j++) for (int i = 0; i < 3; i++) sum += Data[Limit((int)(r.Y + (y + (j + 0.5f) / 3) * r.Height / h), H) * W + Limit((int)(r.X + (x + (i + 0.5f) / 3) * r.Width / w), W)];
                    o[y * w + x] = sum / 9f;
                }
            return o;
        }
        static int Limit(int v, int max) { return v < 0 ? 0 : v >= max ? max - 1 : v; }
        static byte Byte(int v) { v >>= 8; return (byte)(v < 0 ? 0 : v > 255 ? 255 : v); }
    }

    // De onde vêm as imagens: uma câmera do gravador ou um arquivo .dav.
    public class Source
    {
        public Session Session;
        public int Channel;
        public string File;
        public string Name { get { return File != null ? Path.GetFileNameWithoutExtension(File) : Session.Device.Name + " · " + Session.Device.ChannelName(Channel); } }
    }

    // Lê só as imagens completas do vídeo (em geral uma a cada 2 s) e ignora as intermediárias: custa uma fração de assistir.
    public class FrameReader
    {
        class Piece { public byte[] Data; public DateTime Time; public int Stamp; }
        readonly Queue<Piece> pieces = new Queue<Piece>();
        readonly Queue<Frame> frames = new Queue<Frame>();
        readonly Dictionary<int, DateTime> times = new Dictionary<int, DateTime>();
        readonly Source source;
        readonly DateTime from, to;
        readonly double step;
        readonly Func<bool> stop;
        byte[] rest = new byte[0];
        DateTime wanted;
        volatile bool ended, closing;
        long lastData;
        public string Error;
        public DateTime Reached;        // até onde o vídeo já foi lido

        FrameReader(Source s, DateTime from, DateTime to, double step, Func<bool> stop) { source = s; this.from = from; this.to = to; this.step = step; this.stop = stop; wanted = from; }

        // Chama "each" para cada imagem, na ordem. Devolve um aviso quando não dá para ler. "light" prefere a imagem secundária.
        public static string Read(Source s, DateTime from, DateTime to, double step, bool light, Func<bool> stop, Func<Frame, bool> each)
        {
            foreach (int stream in s.File != null || Fake ? new[] { 0 } : light ? new[] { 2, 1, 0 } : new[] { 1, 0 })
            {
                var r = new FrameReader(s, from, to, step, stop);
                int n = r.Run(stream, each);
                if (n > 0 || stop()) return null;
                if (r.Error != null && stream == 0) return r.Error;
            }
            return null;
        }
#if SIMULA
        static readonly bool Fake = Session.Simulated;
#else
        const bool Fake = false;
#endif

        int Run(int stream, Func<Frame, bool> each)
        {
            int port, count = 0;
            if (!Play.PLAY_GetFreePort(out port)) { Error = "Não foi possível abrir o vídeo"; return 0; }
            var handle = IntPtr.Zero;
            Play.DecodeCallback decoded = (int p, IntPtr buffer, int size, ref FrameInfo i, IntPtr user, int r) =>
            {
                if (i.Type != 3 || size < i.Width * i.Height * 3 / 2) return;
                var f = new Frame { W = i.Width, H = i.Height, Data = new byte[i.Width * i.Height * 3 / 2] };
                Marshal.Copy(buffer, f.Data, 0, f.Data.Length);
                lock (frames)
                {
                    if (!times.TryGetValue(i.Stamp, out f.Time)) return;
                    while (frames.Count > 2 && !closing) Monitor.Wait(frames, 100);
                    frames.Enqueue(f);
                    Monitor.PulseAll(frames);
                }
            };
            Net.DataCallback data = (h, type, buffer, size, user) => closing || type != 0 || Take(buffer, (int)size) ? 1 : 0;
            // O fim chega como posição especial.
            Net.PosCallback pos = (h, total, done, user) => { if (done == uint.MaxValue || done == uint.MaxValue - 1) ended = true; };
            Thread feeder = null, file = null;
            try
            {
                Play.PLAY_SetStreamOpenMode(port, 0);
                if (!Play.PLAY_OpenStream(port, IntPtr.Zero, 0, 8u << 20)) { Error = "Não foi possível abrir o vídeo"; return 0; }
                Play.PLAY_SetDecCallBackEx(port, decoded, IntPtr.Zero);
                Play.PLAY_Play(port, IntPtr.Zero);
                lastData = Environment.TickCount;
                if (source.File != null || Fake) { file = new Thread(ReadFile) { IsBackground = true, Priority = ThreadPriority.BelowNormal }; file.Start(); }
                else if ((handle = Open(stream, data, pos)) == IntPtr.Zero) { Error = Error ?? "O gravador não abriu esta gravação"; return 0; }
                feeder = new Thread(() => Feed(port)) { IsBackground = true, Priority = ThreadPriority.BelowNormal };
                feeder.Start();
                int idle = Environment.TickCount;
                while (!stop())
                {
                    Frame f = null;
                    lock (frames)
                    {
                        if (frames.Count == 0) Monitor.Wait(frames, 100);
                        if (frames.Count > 0) { f = frames.Dequeue(); Monitor.PulseAll(frames); }
                    }
                    if (f == null)
                    {
                        bool empty;
                        lock (pieces) empty = pieces.Count == 0;
                        if (!empty) { idle = Environment.TickCount; if (feeder.IsAlive) continue; }
                        int wait = Environment.TickCount - idle;
                        if (ended && wait > 1500) break;
                        if (wait > (count > 0 ? 6000 : 12000)) { if (count == 0) Error = "O gravador não enviou imagens"; break; }
                        continue;
                    }
                    idle = Environment.TickCount;
                    if (f.Time >= to) break;
                    count++;
                    Reached = f.Time;
                    if (!each(f)) break;
                    idle = Environment.TickCount;
                }
            }
            finally
            {
                closing = true;
                lock (frames) Monitor.PulseAll(frames);
                lock (pieces) Monitor.PulseAll(pieces);
                if (handle != IntPtr.Zero) using (var shut = new ManualResetEvent(false)) { source.Session.Post(() => { try { Net.CLIENT_StopPlayBack(handle); } finally { shut.Set(); } }); shut.WaitOne(8000); }
                if (feeder != null) feeder.Join(3000);
                if (file != null) file.Join(3000);
                Play.PLAY_Stop(port);
                Play.PLAY_CloseStream(port);
                Play.PLAY_ReleasePort(port);
                GC.KeepAlive(decoded); GC.KeepAlive(data); GC.KeepAlive(pos);
            }
            return count;
        }
        IntPtr Open(int stream, Net.DataCallback data, Net.PosCallback pos)
        {
            var handle = IntPtr.Zero;
            var s = source.Session;
            using (var ready = new ManualResetEvent(false))
            {
                s.Post(() =>
                {
                    try
                    {
                        if (s.Login == IntPtr.Zero) { Error = "Sem conexão com o gravador"; return; }
                        int mode = stream;
                        Net.CLIENT_SetDeviceMode(s.Login, Net.ModeRecordStream, ref mode);
                        var p = new PlaybackIn { Start = new NetTime(from), Stop = new NetTime(to), Pos = pos, Data = data, WaitTime = 8000 };
                        var o = new PlaybackOut();
                        handle = Net.CLIENT_PlayBackByTimeEx2(s.Login, source.Channel, ref p, ref o);
                    }
                    finally { ready.Set(); }
                });
                ready.WaitOne();
            }
            return handle;
        }

        // Separa os quadros "DHAV" e guarda só as imagens completas. Falso = fila cheia, mande de novo.
        bool Take(IntPtr buffer, int size)
        {
            lock (pieces) if (pieces.Count > 5) return false;
            var b = new byte[rest.Length + size];
            Buffer.BlockCopy(rest, 0, b, 0, rest.Length);
            Marshal.Copy(buffer, b, rest.Length, size);
            Split(b);
            return true;
        }
        static bool Head(byte[] b, int p) { return b[p] == 'D' && b[p + 1] == 'H' && b[p + 2] == 'A' && b[p + 3] == 'V'; }
        void Split(byte[] b)
        {
            int p = 0;
            while (p + 24 <= b.Length)
            {
                if (!Head(b, p)) { p++; continue; }
                int n = BitConverter.ToInt32(b, p + 12);
                if (n < 24 || n > 8 << 20) { p += 4; continue; }
                if (p + n > b.Length) break;
                if (b[p + 4] == 0xFD)
                {
                    uint d = BitConverter.ToUInt32(b, p + 16);
                    int stamp = BitConverter.ToUInt16(b, p + 20);
                    DateTime? t = new NetTime { Year = 2000 + (d >> 26), Month = d >> 22 & 15, Day = d >> 17 & 31, Hour = d >> 12 & 31, Minute = d >> 6 & 63, Second = d & 63 }.ToDate();
                    if (t != null) Add(b, p, n, Shift(t.Value), stamp);
                }
                p += n;
            }
            rest = new byte[b.Length - p];
            Buffer.BlockCopy(b, p, rest, 0, rest.Length);
        }
        void Add(byte[] b, int p, int n, DateTime t, int stamp)
        {
            if (t >= to) { ended = true; }
            else if (t < wanted) return;
            wanted = t.AddSeconds(step - 0.5);
            var d = new byte[n];
            Buffer.BlockCopy(b, p, d, 0, n);
            lock (frames) times[stamp] = t;
            lock (pieces) { pieces.Enqueue(new Piece { Data = d, Time = t, Stamp = stamp }); Monitor.PulseAll(pieces); }
        }
        void Feed(int port)
        {
            while (!closing)
            {
                Piece x;
                lock (pieces)
                {
                    if (pieces.Count == 0) { Monitor.Wait(pieces, 100); continue; }
                    x = pieces.Peek();
                }
                var pin = GCHandle.Alloc(x.Data, GCHandleType.Pinned);
                try { while (!closing && !Play.PLAY_InputData(port, pin.AddrOfPinnedObject(), (uint)x.Data.Length)) Thread.Sleep(5); }
                finally { pin.Free(); }
                lock (pieces) if (pieces.Count > 0) pieces.Dequeue();
            }
        }

        // --- Arquivos .dav ---
        TimeSpan shift;
        bool shifted;
        DateTime Shift(DateTime t)
        {
            // Na versão de testes, a hora do arquivo vira a hora pedida.
            if (source.File != null) return t;
            if (!Fake) return t;
            if (!shifted) { shifted = true; shift = from - t; }
            return t + shift;
        }
        void ReadFile()
        {
            var path = source.File;
#if SIMULA
            if (path == null) path = Session.SimFile;
#endif
            try
            {
                var b = new byte[256 << 10];
                var pin = GCHandle.Alloc(b, GCHandleType.Pinned);
                try
                {
                    using (var f = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                    {
                        if (source.File != null) Jump(f);
                        int n;
                        while (!closing && !ended && (n = f.Read(b, 0, b.Length)) > 0) while (!closing && !Take(pin.AddrOfPinnedObject(), n)) Thread.Sleep(10);
                    }
                }
                finally { pin.Free(); }
            }
            catch (IOException e) { Error = e.Message; }
            ended = true;
        }
        // Acha por tentativas o ponto do arquivo onde começa o horário pedido, sem ler tudo.
        void Jump(FileStream f)
        {
            long a = 0, z = f.Length;
            while (z - a > 4 << 20)
            {
                long mid = (a + z) / 2;
                var t = TimeAt(f, mid);
                if (t != null && t < from.AddSeconds(-2)) a = mid; else z = mid;
            }
            f.Position = a;
        }
        static DateTime? TimeAt(FileStream f, long at)
        {
            var b = new byte[2 << 20];
            f.Position = at;
            int n = f.Read(b, 0, b.Length);
            for (int p = 0; p + 24 < n; p++)
            {
                if (!Head(b, p)) continue;
                uint d = BitConverter.ToUInt32(b, p + 16);
                var t = new NetTime { Year = 2000 + (d >> 26), Month = d >> 22 & 15, Day = d >> 17 & 31, Hour = d >> 12 & 31, Minute = d >> 6 & 63, Second = d & 63 }.ToDate();
                if (t != null) return t;
            }
            return null;
        }
    }

    public class Found { public RectangleF Box; public float Score; }

    // As duas redes: uma acha pessoas na imagem, a outra transforma cada pessoa em 512 números que podem ser comparados.
    public class Vision
    {
        static readonly object gate = new object();
        static Vision one;
        static string problem;
        public static string Problem { get { return problem; } }
        object people, looks;        // guardados como "object" para o app abrir mesmo em um Windows sem o motor de IA
        public int DetectMs = 60, LookMs = 80;   // medidos neste computador

        public static Vision Get()
        {
            lock (gate)
            {
                if (one != null || problem != null) return one;
                try { var v = new Vision(); v.Load(); one = v; }
                catch (Exception e) { Log.Write("reconhecimento", e.ToString()); problem = "O reconhecimento de pessoas precisa do Windows 10 versão 1809 ou mais novo."; }
                return one;
            }
        }
        [MethodImpl(MethodImplOptions.NoInlining)]
        void Load()
        {
            Network.Unpack("licencas.txt");
            people = new Network("detector.onnx");
            looks = new Network("pessoa.onnx");
            // Aquece e mede: a primeira vez é sempre mais lenta.
            var f = new Frame { W = 640, H = 360, Data = new byte[640 * 360 * 3 / 2] };
            for (int i = 0; i < 2; i++)
            {
                var w = Stopwatch.StartNew(); Find(f, new RectangleF(0, 0, 640, 360)); DetectMs = Math.Max(1, (int)w.ElapsedMilliseconds);
                w.Restart(); Look(f, new RectangleF(0, 0, 100, 200)); LookMs = Math.Max(1, (int)w.ElapsedMilliseconds);
            }
            Log.Write("reconhecimento", "pronto: " + DetectMs + " ms por imagem, " + LookMs + " ms por pessoa");
        }

        // "fine" olha a imagem em duas metades: acha pessoas mais distantes, com o dobro do trabalho.
        public List<Found> People(Frame f, bool fine)
        {
            var all = new List<Found>();
            if (fine && f.W > f.H * 1.3) { all.AddRange(Find(f, new RectangleF(0, 0, f.H, f.H))); all.AddRange(Find(f, new RectangleF(f.W - f.H, 0, f.H, f.H))); }
            else all.AddRange(Find(f, new RectangleF(0, 0, f.W, f.H)));
            var keep = new List<Found>();
            foreach (var x in all.OrderByDescending(q => q.Score)) if (!keep.Any(k => Same(k.Box, x.Box))) keep.Add(x);
            return keep;
        }
        // Mesma pessoa: caixas muito sobrepostas, ou uma quase toda dentro da outra (cortada pela divisa das metades).
        static bool Same(RectangleF a, RectangleF b)
        {
            var i = RectangleF.Intersect(a, b);
            float s = i.Width * i.Height, x = a.Width * a.Height, y = b.Width * b.Height;
            return s > 0.45f * (x + y - s) || s > 0.75f * Math.Min(x, y);
        }
        public static float Overlap(RectangleF a, RectangleF b) { var i = RectangleF.Intersect(a, b); float s = i.Width * i.Height; return s / Math.Max(1, a.Width * a.Height + b.Width * b.Height - s); }

        List<Found> Find(Frame f, RectangleF area)
        {
            const int N = 416;
            float k = Math.Min(N / area.Width, N / area.Height);
            int w = Math.Min(N, (int)(area.Width * k)), h = Math.Min(N, (int)(area.Height * k));
            var px = f.Pixels(area, w, h);
            // A rede recebe a imagem em quatro partes intercaladas, com o que sobra em cinza.
            var x = new float[12 * 208 * 208];
            for (int i = 0; i < x.Length; i++) x[i] = 114;
            for (int y = 0; y < h; y++)
                for (int c = 0; c < w; c++)
                {
                    int part = (y & 1) + (c & 1) * 2, at = (y >> 1) * 208 + (c >> 1), p = (y * w + c) * 3;
                    for (int q = 0; q < 3; q++) x[(part * 3 + q) * 43264 + at] = px[p + q];
                }
            var o = ((Network)people).Run(x, 1, 12, 208, 208);
            var list = new List<Found>();
            int row = 0;
            foreach (int s in new[] { 8, 16, 32 })
                for (int gy = 0; gy < N / s; gy++)
                    for (int gx = 0; gx < N / s; gx++, row += 85)
                    {
                        float score = o[row + 4] * o[row + 5];
                        if (score < 0.3f) continue;
                        float cx = (o[row] + gx) * s / k, cy = (o[row + 1] + gy) * s / k, bw = (float)Math.Exp(o[row + 2]) * s / k, bh = (float)Math.Exp(o[row + 3]) * s / k;
                        list.Add(new Found { Score = score, Box = RectangleF.Intersect(new RectangleF(area.X + cx - bw / 2, area.Y + cy - bh / 2, bw, bh), new RectangleF(0, 0, f.W, f.H)) });
                    }
            return list;
        }

        static readonly float[] mean = { 0.485f, 0.456f, 0.406f }, dev = { 0.229f, 0.224f, 0.225f };
        public float[] Look(Frame f, RectangleF box)
        {
            const int W = 128, H = 256;
            var px = f.Pixels(box, W, H);
            var x = new float[3 * W * H];
            for (int i = 0; i < W * H; i++) for (int c = 0; c < 3; c++) x[c * W * H + i] = (px[i * 3 + 2 - c] / 255f - mean[c]) / dev[c];
            var o = ((Network)looks).Run(x, 1, 3, H, W);
            double n = 0;
            foreach (var v in o) n += v * v;
            float m = (float)(1 / Math.Sqrt(Math.Max(1e-9, n)));
            for (int i = 0; i < o.Length; i++) o[i] *= m;
            return o;
        }
        public static float[] Mean(List<float[]> list)
        {
            if (list.Count == 1) return list[0];
            var o = new float[list[0].Length];
            foreach (var x in list) for (int i = 0; i < o.Length; i++) o[i] += x[i];
            float n = (float)Math.Sqrt(Alike(o, o));
            for (int i = 0; i < o.Length; i++) o[i] /= Math.Max(1e-6f, n);
            return o;
        }
        public static float Alike(float[] a, float[] b) { float s = 0; for (int i = 0; i < a.Length; i++) s += a[i] * b[i]; return s; }
    }

    [ComImport, Guid("5B0D3235-4DBA-4D44-865E-8F1D0E4FD04D"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IMemoryBytes { void GetBuffer(out IntPtr data, out uint size); }

    // Uma rede no motor de IA do Windows, usando só o processador.
    class Network
    {
        readonly Windows.AI.MachineLearning.LearningModelSession session;
        readonly string input, output;
        // O motor só abre arquivos: o modelo sai do programa para a pasta de dados.
        public static string Unpack(string name)
        {
            var path = Path.Combine(Config.Folder, name);
            using (var s = Assembly.GetExecutingAssembly().GetManifestResourceStream(name))
                if (!File.Exists(path) || new FileInfo(path).Length != s.Length) { Directory.CreateDirectory(Config.Folder); using (var f = File.Create(path)) s.CopyTo(f); }
            return path;
        }
        public Network(string name)
        {
            var path = Unpack(name);
            var model = Windows.AI.MachineLearning.LearningModel.LoadFromFilePath(path);
            input = model.InputFeatures[0].Name;
            output = model.OutputFeatures[0].Name;
            session = new Windows.AI.MachineLearning.LearningModelSession(model, new Windows.AI.MachineLearning.LearningModelDevice(Windows.AI.MachineLearning.LearningModelDeviceKind.Cpu));
        }
        public float[] Run(float[] x, params long[] shape)
        {
            lock (session)
            {
                var b = new Windows.AI.MachineLearning.LearningModelBinding(session);
                var t = Windows.AI.MachineLearning.TensorFloat.CreateFromArray(shape, x);
                b.Bind(input, t);
                var r = session.Evaluate(b, "");
                var y = (Windows.AI.MachineLearning.TensorFloat)r.Outputs[output];
                object m = y.CreateReference();
                IntPtr p; uint n;
                ((IMemoryBytes)m).GetBuffer(out p, out n);
                var o = new float[n / 4];
                Marshal.Copy(p, o, 0, o.Length);
                // Sem isto a memória só voltaria quando o coletor passasse.
                foreach (var c in new object[] { m, y, r, t, b }) Marshal.ReleaseComObject(c);
                return o;
            }
        }
    }
}

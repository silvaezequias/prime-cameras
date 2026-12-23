// Busca nas gravações: onde uma pessoa aparece, quem deixou e quem levou um objeto. Uma busca por vez, em segundo plano,
// com limite de uso do computador. O resultado é uma lista de prováveis, para uma pessoa conferir. Fica só na memória.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;

namespace PrimeCameras
{
    public enum Effort { Light, Normal, Fast }
    public enum SearchKind { Person, Left, Taken }

    // Segura a busca quando o computador está ocupado, com pouca memória ou na bateria.
    public class Limiter
    {
        [DllImport("kernel32")] static extern bool GetSystemTimes(out long idle, out long kernel, out long user);
        [StructLayout(LayoutKind.Sequential)] struct Memory { public int Length, Load; public ulong Total, Free, a, b, c, d, e; }
        [DllImport("kernel32")] static extern bool GlobalMemoryStatusEx(ref Memory m);
        static Memory Now() { var m = new Memory { Length = Marshal.SizeOf(typeof(Memory)) }; GlobalMemoryStatusEx(ref m); return m; }

        public readonly Effort Effort;
        long idle, total;
        int measured = Environment.TickCount;
        double pause = 0.5;           // descanso para cada unidade de trabalho
        public volatile string Holding = "";
        public Limiter(Effort e) { Effort = e; pause = e == Effort.Light ? 2 : e == Effort.Normal ? 0.6 : 0; Load(); }

        // Quanto do processador pode ficar ocupado, somando os outros programas.
        int Cap { get { var e = Battery ? Effort.Light : Effort; return e == Effort.Light ? 40 : e == Effort.Normal ? 65 : 92; } }
        public static bool Battery { get { return SystemInformation.PowerStatus.PowerLineStatus == PowerLineStatus.Offline; } }
        public static double Gigabytes { get { return Now().Total / 1073741824.0; } }
        int Load()
        {
            long i, k, u;
            GetSystemTimes(out i, out k, out u);
            long all = k + u - total, free = i - idle;
            idle = i; total = k + u;
            return all <= 0 ? 0 : (int)(100 - 100 * free / all);
        }
        public void Rest(int worked, Func<bool> stop)
        {
            if (Environment.TickCount - measured > 1000)
            {
                measured = Environment.TickCount;
                int load = Load();
                pause = load > Cap ? Math.Min(12, pause * 1.4 + 0.1) : load < Cap - 12 ? Math.Max(Effort == Effort.Light ? 1 : 0, pause * 0.8 - 0.02) : pause;
            }
            int ms = (int)Math.Min(3000, worked * pause);
            if (ms > 0) Thread.Sleep(ms);
            while (!stop() && Now().Free < 350UL << 20) { Holding = "Esperando memória livre"; Thread.Sleep(1000); }
            Holding = "";
        }

        // O que este computador aguenta.
        public static Effort Advised { get { var v = Vision.Get(); return Environment.ProcessorCount <= 2 || Gigabytes < 4.5 || Battery || v != null && v.DetectMs > 140 ? Effort.Light : Effort.Normal; } }
        public static bool Allowed(Effort e) { var v = Vision.Get(); int ms = v == null ? 0 : v.DetectMs; return e == Effort.Light || e == Effort.Normal && ms < 350 || e == Effort.Fast && ms < 200 && Environment.ProcessorCount > 2 && Gigabytes > 4.5; }
        public static double Step(Effort e) { return e == Effort.Light ? 6 : e == Effort.Normal ? 4 : 2; }
        // Horas de gravação por busca, somando as câmeras.
        public static double Hours(Effort e) { return e == Effort.Light ? 6 : e == Effort.Normal ? 24 : 48; }
        // Tempo de processamento, em segundos. A rede do gravador pode demorar mais.
        public static double Estimate(Effort e, double hours)
        {
            var v = Vision.Get();
            if (v == null) return 0;
            double frame = 45 + v.DetectMs * (e == Effort.Fast ? 2 : 1) + v.LookMs * 1.5;
            return hours * 3600 / Step(e) * frame / 1000 * (e == Effort.Light ? 2.5 : e == Effort.Normal ? 1.4 : 1);
        }
    }

    public class SearchPlan
    {
        public SearchKind Kind;
        public List<Source> Sources = new List<Source>();
        public DateTime At, From, To;
        public RectangleF Area;          // de 0 a 1 na imagem
        public float[] Look;
        public List<float[]> Others = new List<float[]>();   // quem estava na mesma imagem: com certeza não é a pessoa
        public Effort Effort;
        public string Title;
    }

    // Uma aparição: a mesma pessoa, seguida, na mesma câmera.
    public class Sighting
    {
        public Source Source;
        public DateTime First, Last, Best;
        public RectangleF Box;
        public Bitmap Thumb;
        public float Score, Clear;
        public string Note = "";
        public bool Confirmed, IsObject;
        internal readonly List<float[]> Looks = new List<float[]>();
        internal DateTime Looked;
    }

    public class Search
    {
        public const float Maybe = 0.62f, Likely = 0.75f, Very = 0.82f;
        const int Most = 1200;
        public readonly SearchPlan Plan;
        public readonly object Gate = new object();
        readonly List<Sighting> all = new List<Sighting>();
        readonly List<float[]> yes = new List<float[]>(), no = new List<float[]>();
        readonly Limiter limiter;
        volatile bool cancelled;
        public volatile bool Paused, Done;
        public volatile string Status = "Preparando…";
        public volatile int Percent;
        public volatile int Version;
        public Bitmap Target;
        public DateTime? Event;          // quando o objeto apareceu ou sumiu
        readonly List<string> problems = new List<string>();

        public Search(SearchPlan p, Bitmap target)
        {
            Plan = p;
            Target = target;
            limiter = new Limiter(p.Effort);
            if (p.Look != null) yes.Add(p.Look);
            no.AddRange(p.Others);
        }
        public void Start()
        {
            Log.Write("busca", (Plan.Kind == SearchKind.Person ? "pessoa" : "objeto") + " em " + Plan.Sources.Count + " câmera(s), " + Plan.From.ToString("dd/MM HH:mm") + " a " + Plan.To.ToString("dd/MM HH:mm"));
            new Thread(() =>
            {
                string end = null;
                try { end = Plan.Kind == SearchKind.Person ? Person() : Thing(); }
                catch (Exception e) { Log.Write("busca", e.ToString()); end = "A busca parou por um erro. Tente de novo."; }
                Status = end;
                Percent = 100;
                Done = true;
                Version++;
            }) { IsBackground = true, Priority = ThreadPriority.Lowest, Name = "busca" }.Start();
        }
        public void Cancel() { cancelled = true; }
        bool Stop() { while (Paused && !cancelled) Thread.Sleep(100); return cancelled; }
        public string Holding { get { return Paused ? "Em pausa" : limiter.Holding; } }

        // --- Pessoa ---
        string Person()
        {
            var v = Vision.Get();
            if (v == null) return Vision.Problem;
            double span = Math.Max(1, (Plan.To - Plan.From).TotalSeconds);
            for (int i = 0; i < Plan.Sources.Count && !cancelled; i++)
            {
                var s = Plan.Sources[i];
                int index = i;
                var at = Plan.From;
                string error = null;
                bool any = false;
                // Se o vídeo parar no meio, continua de onde estava.
                for (int tries = 0; tries < 6 && at < Plan.To && !cancelled; tries++)
                {
                    var active = new List<Sighting>();
                    float[] before = null;
                    var reached = at;
                    error = FrameReader.Read(s, at, Plan.To, Limiter.Step(Plan.Effort), Plan.Effort != Effort.Fast, Stop, f =>
                    {
                        any = true;
                        reached = f.Time;
                        var w = Stopwatch.StartNew();
                        Percent = (int)Math.Min(99, 100 * (index + (f.Time - Plan.From).TotalSeconds / span) / Plan.Sources.Count);
                        Status = s.Name + ", " + f.Time.ToString("HH:mm");
                        // Cena parada: nada a procurar.
                        var small = f.Gray(new RectangleF(0, 0, f.W, f.H), 32, 18);
                        if (before == null || Moved(before, small)) { before = small; Look(v, s, f, active); }
                        limiter.Rest((int)w.ElapsedMilliseconds + 30, Stop);
                        return !cancelled;
                    });
                    if (reached <= at) break;
                    at = reached.AddSeconds(2);
                    if ((Plan.To - at).TotalSeconds < 15) break;
                }
                if (!any && !cancelled) problems.Add(s.Name + (error == null ? "" : " (" + error.ToLowerInvariant() + ")"));
                Version++;
            }
            int n = Results().Count;
            return (cancelled ? "Busca interrompida. " : "") + (n == 0 ? "Ninguém parecido encontrado." : n == 1 ? "1 provável aparição." : n + " prováveis aparições.") + (problems.Count > 0 ? " Sem vídeo: " + string.Join(", ", problems) + "." : "");
        }
        static bool Moved(float[] a, float[] b) { int n = 0; for (int i = 0; i < a.Length; i++) if (Math.Abs(a[i] - b[i]) > 9) n++; return n >= 2; }

        void Look(Vision v, Source s, Frame f, List<Sighting> active)
        {
            var seen = v.People(f, Plan.Effort == Effort.Fast).Where(x => x.Score > 0.4f && x.Box.Height > f.H * 0.09f).ToList();
            active.RemoveAll(t => (f.Time - t.Last).TotalSeconds > 13);
            var free = new List<Sighting>(active);
            foreach (var x in seen)
            {
                if (cancelled) return;
                var t = free.OrderByDescending(q => Vision.Overlap(q.Box, x.Box)).FirstOrDefault();
                if (t != null && Vision.Overlap(t.Box, x.Box) < 0.45f) t = null;
                // Quem continua no mesmo lugar não precisa ser comparado toda hora.
                if (t != null && (f.Time - t.Looked).TotalSeconds < 12) { free.Remove(t); t.Box = x.Box; t.Last = f.Time; continue; }
                var look = v.Look(f, x.Box);
                if (t != null && t.Looks.Max(q => Vision.Alike(q, look)) < 0.6f) t = null;   // outra pessoa ocupou o lugar
                lock (Gate)
                {
                    if (t == null)
                    {
                        // Andou entre uma imagem e outra: continua a mesma aparição se for muito parecida.
                        t = free.FirstOrDefault(q => q.Looks.Any(l => Vision.Alike(l, look) > 0.84f));
                    }
                    if (t == null) { t = new Sighting { Source = s, First = f.Time }; all.Add(t); active.Add(t); }
                    else free.Remove(t);
                    t.Box = x.Box; t.Last = t.Looked = f.Time;
                    if (t.Looks.Count < 5) t.Looks.Add(look); else t.Looks[1 + (int)(f.Time.Ticks / 10000000 % 4)] = look;
                    float one = yes.Max(q => Vision.Alike(q, look));
                    if (t.Thumb == null || one > t.Clear) { t.Best = f.Time; t.Clear = one; t.Thumb = Shape(f, x.Box); }
                    t.Score = Rate(t);
                    if (all.Count > Most) { var drop = all.Where(q => !q.Confirmed && !active.Contains(q)).OrderBy(q => q.Score).Take(200).ToList(); foreach (var d in drop) all.Remove(d); }
                }
            }
            Version++;
        }
        static Bitmap Shape(Frame f, RectangleF b)
        {
            // Mesma proporção da miniatura, com a pessoa inteira.
            const int W = 60, H = 104;
            float h = Math.Max(b.Height, b.Width * H / W) * 1.06f, w = h * W / H;
            return f.Cut(new RectangleF(b.X + b.Width / 2 - w / 2, b.Y + b.Height / 2 - h / 2, w, h), W, H);
        }
        // Pela média das imagens da aparição: uma imagem ruim sozinha não decide.
        float Rate(Sighting s)
        {
            if (s.Confirmed) return 1;
            var look = Vision.Mean(s.Looks);
            float a = yes.Max(q => Vision.Alike(q, look));
            return no.Count > 0 && no.Max(q => Vision.Alike(q, look)) > a ? 0 : a;
        }
        // Cada confirmação ensina a busca: a lista inteira é reavaliada na hora, sem ler os vídeos de novo.
        public void Teach(Sighting s, bool right)
        {
            lock (Gate)
            {
                if (s.Looks.Count == 0) { if (!right) all.Remove(s); Version++; return; }
                if (right) { s.Confirmed = true; yes.Add(Vision.Mean(s.Looks)); }
                else { no.Add(Vision.Mean(s.Looks)); all.Remove(s); }
                foreach (var x in all) x.Score = Rate(x);
            }
            Version++;
        }
        public List<Sighting> Results()
        {
            lock (Gate)
            {
                if (Plan.Kind != SearchKind.Person) return all.Where(x => x.Thumb != null).OrderByDescending(x => x.IsObject).ThenByDescending(x => x.Score).ToList();
                var list = all.Where(x => x.Thumb != null && (x.Confirmed || x.Score >= Maybe)).OrderByDescending(x => x.Score).ToList();
                // As parecidas, e as três melhores de cada câmera: de outro ângulo a mesma pessoa pontua menos.
                var best = new HashSet<Sighting>(list.GroupBy(x => x.Source).SelectMany(g => g.Take(3)));
                // Com mais exemplos confirmados as notas sobem para todos, então a exigência também sobe.
                float bar = Likely + Math.Min(0.08f, 0.04f * (yes.Count - 1));
                return list.Where(x => x.Confirmed || x.Score >= bar || best.Contains(x)).Take(60).ToList();
            }
        }

        // --- Objeto ---
        // Compara a área marcada com ela mesma em outros horários. Dobra a distância até ficar diferente e depois divide ao meio:
        // acha o momento em um dia inteiro com umas 20 leituras curtas, em vez de assistir a tudo.
        string Thing()
        {
            var s = Plan.Sources[0];
            int dir = Plan.Kind == SearchKind.Left ? -1 : 1, reads = 0;
            var now = Sample(s, Plan.At);
            if (now == null) return "Não foi possível ler a gravação neste horário.";
            Func<DateTime, bool?> same = t =>
            {
                Status = "Conferindo " + t.ToString("HH:mm:ss");
                Percent = Math.Min(80, ++reads * 4);
                var x = Sample(s, t);
                return x == null ? (bool?)null : Alike(now, x);
            };
            DateTime near = Plan.At, bound = dir < 0 ? Plan.From : Plan.To;
            DateTime? far = null;
            double d = 15;
            while (!Stop())
            {
                var t = Plan.At.AddSeconds(dir * d);
                bool last = dir < 0 ? t <= bound : t >= bound;
                if (last) t = bound;
                var r = same(t);
                // Alguém passando na frente não conta: confirma um pouco adiante.
                if (r == false && (last || same(t.AddSeconds(dir * 12)) != true)) { far = t; break; }
                if (r == true) near = t;
                if (last) break;
                d = Math.Min(d * 2, d + 1800);
            }
            if (cancelled) return "Busca interrompida.";
            if (far == null) return dir < 0 ? "O objeto já estava lá desde " + near.ToString("dd/MM HH:mm") + ". Aumente o período." : "O objeto continuou lá até " + near.ToString("dd/MM HH:mm") + ". Aumente o período.";
            while (Math.Abs((far.Value - near).TotalSeconds) > 24 && !Stop())
            {
                var mid = near.AddSeconds((far.Value - near).TotalSeconds / 2);
                if (same(mid) == true) near = mid; else far = mid;
            }
            // Perto do momento, olha todas as imagens e escolhe o ponto que melhor separa "com" e "sem" o objeto.
            var a = (dir < 0 ? far.Value : near).AddSeconds(-14);
            var b = (dir < 0 ? near : far.Value).AddSeconds(16);
            var marks = new List<KeyValuePair<DateTime, bool>>();
            FrameReader.Read(s, a, b, 0, false, Stop, f => { marks.Add(new KeyValuePair<DateTime, bool>(f.Time, Alike(now, Patch(f)))); limiter.Rest(30, Stop); return !cancelled; });
            if (cancelled) return "Busca interrompida.";
            if (marks.Count < 2) return "Não foi possível ler a gravação perto do momento.";
            int cut = Enumerable.Range(1, marks.Count - 1).OrderBy(k => marks.Where((m, i) => m.Value != (i >= k == dir < 0)).Count()).First();
            var when = marks[cut].Key;
            Event = when;
            Percent = 85;
            Status = "Vendo quem estava por perto…";
            var found = new List<Sighting>();
            var v = Vision.Get();
            Bitmap picture = null;
            FrameReader.Read(s, when.AddSeconds(-13), when.AddSeconds(8), 0, false, Stop, f =>
            {
                if (picture == null || f.Time <= when.AddSeconds(dir < 0 ? 1 : -1)) picture = Shape(f, Area(f));
                if (v != null) Near(v, s, f, when, found);
                limiter.Rest(v == null ? 30 : 300, Stop);
                return !cancelled;
            });
            lock (Gate)
            {
                all.Add(new Sighting { Source = s, First = when, Last = when, Best = when, Thumb = picture, IsObject = true, Note = dir < 0 ? "O objeto apareceu" : "O objeto sumiu", Score = 2 });
                foreach (var x in found.OrderByDescending(q => q.Score).Take(5)) { x.Note = x == found.OrderByDescending(q => q.Score).First() ? "Mais perto do objeto" : "Estava por perto"; all.Add(x); }
            }
            return (dir < 0 ? "Apareceu" : "Sumiu") + " em " + when.ToString("dd/MM") + " às " + when.ToString("HH:mm:ss") + "." + (v == null ? " " + Vision.Problem : found.Count == 0 ? " Ninguém visível por perto." : "");
        }
        RectangleF Area(Frame f) { return new RectangleF(Plan.Area.X * f.W, Plan.Area.Y * f.H, Plan.Area.Width * f.W, Plan.Area.Height * f.H); }
        void Near(Vision v, Source s, Frame f, DateTime when, List<Sighting> found)
        {
            var area = Area(f);
            foreach (var x in v.People(f, true).Where(q => q.Score > 0.4f))
            {
                // Distância entre a pessoa e o objeto, medida em alturas dela.
                float dx = Math.Max(0, Math.Max(area.X - x.Box.Right, x.Box.X - area.Right)), dy = Math.Max(0, Math.Max(area.Y - x.Box.Bottom, x.Box.Y - area.Bottom));
                float far = (float)Math.Sqrt(dx * dx + dy * dy) / Math.Max(1, x.Box.Height);
                if (far > 0.6f || cancelled) continue;
                float score = (float)(Math.Exp(-far * 5) * Math.Exp(-Math.Abs((f.Time - when).TotalSeconds) / 6));
                var look = v.Look(f, x.Box);
                var t = found.OrderByDescending(q => q.Looks.Max(l => Vision.Alike(l, look))).FirstOrDefault();
                if (t != null && t.Looks.Max(l => Vision.Alike(l, look)) < 0.74f) t = null;
                if (t == null) { t = new Sighting { Source = s, First = f.Time }; found.Add(t); }
                t.Last = f.Time;
                if (t.Looks.Count < 5) t.Looks.Add(look);
                if (score > t.Score) { t.Score = score; t.Best = f.Time; t.Box = x.Box; t.Thumb = Shape(f, x.Box); }
            }
        }
        const int Side = 28;
        float[] Patch(Frame f) { return f.Gray(Area(f), Side, Side); }
        // O valor do meio de algumas imagens seguidas: quem só passa na frente some da conta.
        float[] Sample(Source s, DateTime t)
        {
            var list = new List<float[]>();
            FrameReader.Read(s, t, t.AddSeconds(12), 0, false, Stop, f => { list.Add(Patch(f)); return list.Count < 5; });
            limiter.Rest(120, Stop);
            if (list.Count == 0) return null;
            var o = new float[Side * Side];
            for (int i = 0; i < o.Length; i++) { var v = list.Select(x => x[i]).OrderBy(x => x).ToList(); o[i] = v[v.Count / 2]; }
            return o;
        }
        // Compara o desenho da área, sem se importar com a luz ter mudado.
        public static bool Alike(float[] a, float[] b)
        {
            float ma = a.Average(), mb = b.Average();
            double ab = 0, aa = 0, bb = 0;
            for (int i = 0; i < a.Length; i++) { float x = a[i] - ma, y = b[i] - mb; ab += x * y; aa += x * x; bb += y * y; }
            double sa = Math.Sqrt(aa / a.Length), sb = Math.Sqrt(bb / a.Length);
            if (sa < 5 && sb < 5) return Math.Abs(ma - mb) < 14;
            return ab / Math.Sqrt(Math.Max(1e-6, aa * bb)) > 0.72 && Math.Abs(ma - mb) < 45;
        }
    }

    // Painel ao lado do vídeo: andamento e prováveis aparições.
    public class SearchPanel : Base
    {
        Search search;
        int scroll, shown = -1, hot = -1, part;
        List<Sighting> items = new List<Sighting>();
        Rectangle bar;
        readonly Btn close, pause, stop;
        public event Action<Sighting> Go, Follow;
        public event Action Closed;

        public SearchPanel()
        {
            BackColor = Theme.Bg;
            close = new Btn("", Glyph.Close, "Fechar a busca", () => Closed());
            pause = new Btn("Pausar", null, null, () => { search.Paused = !search.Paused; Tick(); });
            stop = new Btn("Parar", null, "Parar e ficar com o que já foi achado", () => { search.Cancel(); Tick(); });
            Controls.AddRange(new Control[] { close, pause, stop });
        }
        public Search Search { get { return search; } set { search = value; scroll = 0; shown = -1; items = new List<Sighting>(); Tick(); } }
        int Head { get { return Theme.S(search != null && search.Done ? 104 : 148); } }
        int CardH { get { return Theme.S(124); } }
        protected override void OnLayout(LayoutEventArgs e)
        {
            base.OnLayout(e);
            if (stop == null) return;
            close.Location = new Point(Width - close.Width - Theme.S(8), Theme.S(8));
            pause.Location = new Point(Theme.S(12), Theme.S(104));
            stop.Location = new Point(pause.Right + Theme.S(8), pause.Top);
        }
        public void Tick()
        {
            if (search == null) return;
            pause.Visible = stop.Visible = !search.Done;
            pause.Label(search.Paused ? "Continuar" : "Pausar");
            if (shown != search.Version) { shown = search.Version; items = search.Results(); Scroll(0); }
            Invalidate();
        }
        void Scroll(int by) { scroll = Math.Max(0, Math.Min(Math.Max(0, items.Count * CardH - (Height - Head)), scroll + by)); }
        protected override void OnMouseWheel(MouseEventArgs e) { Scroll(-e.Delta / 120 * Theme.S(90)); Invalidate(); }
        Rectangle Card(int i) { return new Rectangle(Theme.S(8), Head + i * CardH - scroll, Width - Theme.S(16), CardH - Theme.S(8)); }
        // Partes do cartão: 1 = confirmar, 2 = descartar (ou procurar a pessoa, na busca de objeto).
        Rectangle Action(int i, int n)
        {
            var c = Card(i);
            int x = c.X + Theme.S(76), w = (c.Right - Theme.S(8) - x - Theme.S(6)) / 2;
            if (search.Plan.Kind != SearchKind.Person) return n == 1 ? new Rectangle(x, c.Bottom - Theme.S(34), w * 2 + Theme.S(6), Theme.S(26)) : Rectangle.Empty;
            return new Rectangle(n == 1 ? x : x + w + Theme.S(6), c.Bottom - Theme.S(34), w, Theme.S(26));
        }
        protected override void OnMouseMove(MouseEventArgs e)
        {
            hot = -1; part = 0;
            if (e.Y > Head) for (int i = 0; i < items.Count; i++) if (Card(i).Contains(e.Location)) { hot = i; if (!items[i].IsObject) part = Action(i, 1).Contains(e.Location) ? 1 : Action(i, 2).Contains(e.Location) ? 2 : 0; }
            Cursor = hot >= 0 ? Cursors.Hand : Cursors.Default;
            Invalidate();
            base.OnMouseMove(e);
        }
        protected override void OnMouseLeave(EventArgs e) { hot = -1; base.OnMouseLeave(e); }
        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);
            if (e.Button != MouseButtons.Left || hot < 0 || hot >= items.Count) return;
            var s = items[hot];
            if (part == 0) { if (Go != null) Go(s); return; }
            if (search.Plan.Kind != SearchKind.Person) { if (Follow != null) Follow(s); return; }
            if (part == 1 && s.Confirmed) return;
            search.Teach(s, part == 1);
            Tick();
        }
        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.Clear(Theme.Bg);
            if (search == null) return;
            for (int i = 0; i < items.Count; i++)
            {
                var c = Card(i);
                if (c.Bottom < Head || c.Y > Height) continue;
                var s = items[i];
                Theme.FillRound(g, i == hot ? Theme.FillHover : Theme.Fill, c, Theme.S(8));
                g.DrawImage(s.Thumb, new Rectangle(c.X + Theme.S(8), c.Y + Theme.S(8), Theme.S(58), c.Height - Theme.S(16)));
                int x = c.X + Theme.S(76), w = c.Right - x - Theme.S(8);
                bool one = s.Last <= s.First.AddSeconds(1);
                Theme.Write(g, s.IsObject || s.Note != "" ? s.Note : s.Confirmed ? "Confirmada por você" : s.Score >= Search.Very ? "Muito parecida" : s.Score >= Search.Likely ? "Parecida" : "Talvez", Theme.Bold, Theme.Text, new Rectangle(x, c.Y + Theme.S(7), w, Theme.S(20)), TextFormatFlags.NoPadding);
                Theme.Write(g, s.Source.Name, Theme.Small, Theme.Muted, new Rectangle(x, c.Y + Theme.S(29), w, Theme.S(18)), TextFormatFlags.NoPadding);
                Theme.Write(g, s.First.ToString("dd/MM  HH:mm:ss") + (one || s.IsObject ? "" : " a " + s.Last.ToString("HH:mm:ss")), Theme.SmallBold, Theme.Text, new Rectangle(x, c.Y + Theme.S(48), w, Theme.S(18)), TextFormatFlags.NoPadding);
                if (s.IsObject) continue;
                bool person = search.Plan.Kind == SearchKind.Person;
                if (person && s.Confirmed) continue;
                for (int n = 1; n <= (person ? 2 : 1); n++)
                {
                    var r = Action(i, n);
                    bool on = i == hot && part == n;
                    Theme.FillRound(g, on ? Theme.Ink : Theme.Bg, r, Theme.S(6));
                    Theme.Write(g, !person ? "Procurar esta pessoa" : n == 1 ? "É a pessoa" : "Não é", Theme.SmallBold, on ? Theme.OnInk : Theme.Text, r, TextFormatFlags.HorizontalCenter | TextFormatFlags.NoPadding);
                }
            }
            // O cabeçalho cobre os cartões que rolam por baixo dele.
            using (var b = new SolidBrush(Theme.Bg)) g.FillRectangle(b, 0, 0, Width, Head);
            using (var p = new Pen(Theme.Rule)) g.DrawLine(p, 0, 0, 0, Height);
            int left = Theme.S(12);
            if (search.Target != null) { g.DrawImage(search.Target, new Rectangle(left, Theme.S(10), Theme.S(40), Theme.S(40))); left += Theme.S(50); }
            Theme.Write(g, search.Plan.Title, Theme.Bold, Theme.Text, new Rectangle(left, Theme.S(8), close.Left - left - Theme.S(4), Theme.S(22)), TextFormatFlags.NoPadding);
            Theme.Write(g, "São sugestões: confira a imagem", Theme.Small, Theme.Muted, new Rectangle(left, Theme.S(30), close.Left - left - Theme.S(4), Theme.S(18)), TextFormatFlags.NoPadding);
            var hold = search.Holding;
            TextRenderer.DrawText(g, hold != "" && !search.Done ? hold : search.Status, Theme.Small, new Rectangle(Theme.S(12), Theme.S(58), Width - Theme.S(24), Theme.S(search.Done ? 44 : 20)), Theme.Text, TextFormatFlags.NoPrefix | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPadding | (search.Done ? TextFormatFlags.WordBreak : TextFormatFlags.Default));
            if (!search.Done)
            {
                bar = new Rectangle(Theme.S(12), Theme.S(86), Width - Theme.S(24), Theme.S(6));
                Theme.FillRound(g, Theme.Fill, bar, Theme.S(3));
                if (search.Percent > 0) Theme.FillRound(g, Theme.Ink, new RectangleF(bar.X, bar.Y, Math.Max(bar.Height, bar.Width * search.Percent / 100f), bar.Height), Theme.S(3));
            }
        }
    }

    // O que procurar, onde, em que período e quanto do computador usar.
    public class SearchDialog : Sheet
    {
        public readonly SearchPlan Plan;
        readonly Segmented kind, place, period, effort;
        readonly Label placeCap, note;
        readonly List<KeyValuePair<string, List<Source>>> places;
        readonly bool person;
        readonly Btn go;
        static readonly double[] spans = { 0.25, 1, 3, 24 };

        public SearchDialog(SearchPlan plan, Bitmap picture, bool person, List<KeyValuePair<string, List<Source>>> places) : base("Buscar nas gravações", "", 470)
        {
            Plan = plan;
            this.person = person;
            this.places = places;
            int top = Y;
            Add(new PictureBox { Image = picture, SizeMode = PictureBoxSizeMode.Zoom, Size = new Size(Theme.S(96), Theme.S(96)), BackColor = Theme.Fill }, 14);
            var hint = new Label { ForeColor = Theme.Muted, AutoSize = true, MaximumSize = new Size(W - Theme.S(112), 0), Location = new Point(Theme.S(24 + 108), top), Text = person ? "O app compara roupa, corpo e cores, não o rosto. Uniformes iguais confundem: use a lista como pista e confirme na imagem." : Vision.Problem ?? "Não há uma pessoa nesta área, então a busca é pelo objeto. Marque bem junto dele." };
            Controls.Add(hint);
            Caption("O que procurar");
            kind = Add(new Segmented("Onde a pessoa andou", "Quem deixou", "Quem levou"), 14);
            kind.Index = person ? 0 : 1;
            kind.Picked += i => Update2();
            placeCap = Caption("Câmeras");
            place = Add(new Segmented(places.Select(p => p.Key).ToArray()), 14);
            place.Picked += i => Update2();
            Caption("Período");
            period = Add(new Segmented("15 min", "1 hora", "3 horas", "O dia todo"), 14);
            period.Index = person ? 0 : 1;
            period.Picked += i => Update2();
            Caption("Uso do computador");
            effort = Add(new Segmented("Leve", "Normal", "Rápido"), 8);
            effort.Index = (int)Limiter.Advised;
            // Já abre com o gravador inteiro, se couber no limite do modo.
            for (int i = Math.Min(places.Count, 3) - 1; person && i > 0; i--) if (places[i].Value.Count * 0.5 <= Limiter.Hours((Effort)effort.Index)) { place.Index = i; break; }
            effort.Picked += i => Update2();
            note = Add(new Label { ForeColor = Theme.Muted, AutoSize = false, Size = new Size(W, Theme.S(58)) }, 8);
            Y = note.Bottom + Theme.S(8);
            go = new Btn("Buscar", Glyph.Search, null, () => DialogResult = DialogResult.OK) { Primary = true, Location = new Point(Theme.S(24), Y) };
            var cancel = new Btn("Cancelar", null, null, () => DialogResult = DialogResult.Cancel) { Location = new Point(go.Right + Theme.S(8), Y) };
            Controls.Add(go);
            Controls.Add(cancel);
            Y += go.Height + Theme.S(12);
            Finish();
            KeyPreview = true;
            KeyDown += (s, e) => { if (e.KeyCode == Keys.Escape) DialogResult = DialogResult.Cancel; };
            Update2();
        }
        void Update2()
        {
            if (!person && kind.Index == 0) { kind.Index = 1; }
            bool who = kind.Index == 0;
            Plan.Kind = (SearchKind)kind.Index;
            place.Enabled = who;
            placeCap.ForeColor = who ? Theme.Text : Theme.Muted;
            Plan.Sources = places[who ? place.Index : 0].Value;
            // "O dia todo" é o dia da imagem; os outros são em volta dela, ou só antes ou depois quando é objeto.
            double h = spans[period.Index];
            var day = Plan.At.Date;
            Plan.From = h == 24 ? day : Plan.Kind == SearchKind.Taken ? Plan.At : Plan.At.AddHours(-h);
            Plan.To = h == 24 ? day.AddDays(1) : Plan.Kind == SearchKind.Left ? Plan.At : Plan.At.AddHours(h);
            var now = DateTime.Now.AddSeconds(-20);
            if (Plan.To > now && Plan.At <= now) Plan.To = now;
            var e = (Effort)effort.Index;
            string text = "", trouble = null;
            if (!Limiter.Allowed(e)) trouble = "Este computador não aguenta esse modo sem travar. Escolha um mais leve.";
            Plan.Effort = e;
            if (who)
            {
                double hours = (Plan.To - Plan.From).TotalHours * Plan.Sources.Count;
                if (hours > Limiter.Hours(e)) trouble = trouble ?? "São " + hours.ToString("0") + " horas de vídeo, e este modo aceita até " + Limiter.Hours(e) + ". Reduza as câmeras ou o período.";
                double sec = Limiter.Estimate(e, hours);
                text = "Leva cerca de " + (sec < 90 ? "1 minuto" : sec < 5400 ? Math.Ceiling(sec / 60) + " minutos" : (sec / 3600).ToString("0.0") + " horas") + ", ou mais se a conexão com o gravador for lenta. Dá para continuar usando o app.";
            }
            else text = "Costuma levar poucos minutos, mesmo no dia todo. Dá para continuar usando o app.";
            if (Limiter.Battery) text += " Na bateria, usa o modo Leve.";
            note.Text = trouble ?? text;
            note.ForeColor = trouble == null ? Theme.Muted : Theme.Text;
            note.Font = trouble == null ? Theme.Body : Theme.Bold;
            go.Enabled = trouble == null;
        }
    }
}

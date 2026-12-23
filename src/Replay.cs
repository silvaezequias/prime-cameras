// Gravações de uma ou várias câmeras. Câmeras no mesmo relógio andam juntas; mexer só em algumas dá a elas um relógio próprio.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Windows.Forms;

namespace PrimeCameras
{
    // O que a linha do tempo precisa saber de cada câmera.
    public class Lane
    {
        public string Name = "", Message = "";
        public DateTime Origin = DateTime.Today, Now = DateTime.Today;
        public List<Segment> Segments = new List<Segment>();
        public bool Selected = true;
        public double Offset { get { return (Now - Origin).TotalSeconds; } }
    }

    public class PlayClock { public DateTime Now; public float Speed = 1; public bool Paused, Stepped; }

    public class Track : Lane
    {
        public Session Session;
        public int Channel = -1;
        public string File;
        public ReplayBox Box;
        public PlayClock Clock;
        public bool Searching, NeedCue, Idle, Lost, Lagging;
        public DateTime? Next;          // próximo trecho gravado, quando não há nada agora
        public DateTime RetryAt, SearchStart;
        public bool Full;               // esta câmera deve usar a imagem principal
        public bool Waiting { get { return Searching && (DateTime.UtcNow - SearchStart).TotalSeconds < 4; } }
        public int Query;
        DateTime? second;
        double part, stuck;

        public Playback Video { get { return Box.Video; } }
        public string Cam { get { return Session == null ? "" : Session.Device.Id + ":" + Channel; } }
        public bool Has(DateTime t) { return Segments.Any(s => s.Start <= t && t < s.End); }
        public Segment After(DateTime t) { return Segments.FirstOrDefault(s => s.Start > t); }
        public double Stuck { get { return stuck; } }
        public void ResetEstimate() { second = null; part = stuck = 0; Lagging = false; }

        // O gravador informa a hora em segundos inteiros. A fração vem do tempo passado desde a última troca.
        public DateTime? Where(double real)
        {
            var now = Video.Actual;
            if (now == null || now != second) { second = now; part = 0; if (now != null) stuck = 0; else stuck += real; return now; }
            if (!Video.Paused && !Video.Held) { part = Math.Min(0.95, part + real * Video.Speed); stuck += real; }
            return now.Value.AddSeconds(part);
        }
    }

    public class ReplayGrid : Panel
    {
        public const int Limit = 16;
        public readonly List<Track> Tracks = new List<Track>();
        readonly Stack<ReplayBox> spare = new Stack<ReplayBox>();
        readonly Stopwatch watch = Stopwatch.StartNew();
        double lastTick;
        List<Track> undo;
        DateTime undoAt;
        bool fill = true;
        public Track Main, Big;
        public string Hint = "";
        public event Action Changed;     // seleção, zoom, pausa
        public event Action Arranged;    // entrou ou saiu câmera
        public event Action FullScreen;

        public ReplayGrid() { BackColor = Color.Black; DoubleBuffered = true; }
        public bool Fill { get { return fill; } set { fill = value; foreach (var t in Tracks) { t.Box.Fill = value; t.Box.Place(); } } }
        public bool Many { get { return Tracks.Count > 1; } }
        public List<Track> Selected { get { return Tracks.Where(t => t.Selected).ToList(); } }
        public bool Together { get { return Tracks.Select(t => t.Clock).Distinct().Count() < 2; } }
        void Notify() { if (Changed != null) Changed(); }

        // --- Quem está na tela ---
        Track Add(Session s, int channel, string file, PlayClock clock)
        {
            ReplayBox box;
            if (spare.Count > 0) box = spare.Pop();
            else
            {
                box = new ReplayBox();
                var b = box;
                box.Clicked += add => { var t = Tracks.FirstOrDefault(x => x.Box == b); if (t != null) Pick(t, add); };
                box.Expand += () => { var t = Tracks.FirstOrDefault(x => x.Box == b); if (t != null) Toggle(t); };
                box.ViewChanged += Notify;
                Controls.Add(box);
            }
            box.Fill = fill;
            var track = new Track { Session = s, Channel = channel, File = file, Clock = clock, Box = box };
            Tracks.Add(track);
            box.Open(h => file != null ? new Playback(file, h) : new Playback(s, channel, h), "");
            track.Video.SetSpeed(clock.Speed);
            track.Video.Paused = clock.Paused;
            return track;
        }
        void Drop(Track t)
        {
            t.Query++;
            t.Box.Mark = null;
            t.Box.CloseVideo();
            t.Box.Cover("");
            // Fica guardado: o vídeo dele ainda pode estar fechando em segundo plano.
            t.Box.Visible = false;
            spare.Push(t.Box);
            Tracks.Remove(t);
            if (Big == t) Big = null;
            undo = null;
        }
        void Settle()
        {
            if (Main == null || !Tracks.Contains(Main)) Main = Tracks.FirstOrDefault(t => t.Selected) ?? Tracks.FirstOrDefault();
            if (Main != null && !Tracks.Any(t => t.Selected)) foreach (var t in Tracks) t.Selected = true;
            bool several = Tracks.Select(t => t.Session).Distinct().Count() > 1;
            foreach (var t in Tracks)
            {
                if (t.Session != null) t.Name = (several || !Many ? t.Session.Device.Name + " · " : "") + t.Session.Device.ChannelName(t.Channel);
                t.Box.Title = t.Name;
            }
            Arrange();
            if (Arranged != null) Arranged();
            Notify();
        }
        public void Clear() { foreach (var t in Tracks.ToArray()) Drop(t); Main = null; Invalidate(); }
        public void Close() { foreach (var t in Tracks) t.Box.CloseVideo(); }

        // Troca tudo o que está na tela por estas câmeras, no mesmo horário.
        public void Open(IEnumerable<KeyValuePair<Session, int>> cams, DateTime at, float speed)
        {
            Clear();
            var clock = new PlayClock { Now = at, Speed = speed };
            foreach (var c in cams.Take(Limit)) Add(c.Key, c.Value, null, clock);
            Settle();
            Seek(Tracks.ToList(), at);
        }
        public string OpenFile(string path, float speed)
        {
            Clear();
            var t = Add(null, -1, path, new PlayClock { Speed = speed });
            var error = t.Video.Error;
            if (error != null) { Clear(); return error; }
            t.Name = Path.GetFileNameWithoutExtension(path);
            t.Video.SetSpeed(speed);
            Settle();
            return null;
        }
        public Track Find(Session s, int channel) { return Tracks.FirstOrDefault(t => t.Session == s && t.Channel == channel); }
        // Entra no mesmo relógio da câmera principal, sem parar as outras.
        public bool Join(Session s, int channel)
        {
            if (Tracks.Count >= Limit) return false;
            if (Tracks.Any(t => t.File != null)) Clear();
            var clock = Main != null ? Main.Clock : new PlayClock { Now = DateTime.Now.AddMinutes(-2) };
            var track = Add(s, channel, null, clock);
            track.Selected = Tracks.Count == 1 || Tracks.Where(t => t != track).All(t => t.Selected);
            Settle();
            Load(track, clock.Now);
            return true;
        }
        public void Leave(Track t) { Drop(t); Settle(); }
        public void LeaveAll(Session s) { foreach (var t in Tracks.Where(x => x.Session == s).ToArray()) Drop(t); Settle(); }

        // --- Seleção ---
        public void Pick(Track t, bool add)
        {
            if (!Many) return;
            undo = Selected;
            undoAt = DateTime.UtcNow;
            if (add)
            {
                if (!t.Selected || Tracks.Count(x => x.Selected) > 1) t.Selected = !t.Selected;
                Main = t.Selected ? t : Tracks.First(x => x.Selected);
            }
            else
            {
                bool alone = t.Selected && Tracks.Count(x => x.Selected) == 1;
                foreach (var x in Tracks) x.Selected = alone || x == t;
                Main = t;
            }
            Show();
        }
        public void PickAll() { foreach (var t in Tracks) t.Selected = true; Show(); }
        void Show() { foreach (var t in Tracks) t.Box.Selected = Many && t.Selected; Notify(); }
        void Toggle(Track t)
        {
            if (t.Box.Mark != null) return;
            if (!Many) { if (FullScreen != null) FullScreen(); return; }
            // O primeiro clique do clique duplo mexeu na seleção: volta como estava.
            if (undo != null && (DateTime.UtcNow - undoAt).TotalSeconds < 1) foreach (var x in Tracks) x.Selected = undo.Contains(x);
            Big = Big == null ? t : null;
            Main = t;
            Arrange();
            // Ampliada, a câmera passa para a imagem principal.
            if (Big == t && t.Video.Light && !t.Idle && !t.Lost && !t.Searching) Cue(t, t.Clock.Now);
            Show();
        }
        // Próximo arrasto ou clique marca uma área para a busca, em vez de dar zoom.
        public void Marking(Action<Track, RectangleF> done)
        {
            foreach (var x in Tracks) { var t = x; if (done == null) t.Box.Mark = null; else t.Box.Mark = r => done(t, r); }
        }
        public bool Shrink() { if (Big == null) return false; Big = null; Arrange(); return true; }

        public void Arrange()
        {
            if (Width < 10 || Height < 10) return;
            int n = Tracks.Count, cols = 1;
            // Escolhe as colunas que deixam as imagens maiores, em 16:9.
            double best = 0;
            for (int c = 1; c <= n; c++)
            {
                int rows = (n + c - 1) / c;
                double w = Math.Min((double)Width / c, (double)Height / rows * 16 / 9);
                if (w > best + 0.5) { best = w; cols = c; }
            }
            int lines = Math.Max(1, (n + cols - 1) / cols);
            SuspendLayout();
            for (int i = 0; i < n; i++)
            {
                int c = i % cols, r = i / cols;
                var b = Tracks[i].Box;
                b.Bounds = Big != null ? ClientRectangle : Rectangle.FromLTRB(Width * c / cols, Height * r / lines, Width * (c + 1) / cols, Height * (r + 1) / lines);
                b.Visible = Big == null || Big == Tracks[i];
                b.Selected = Many && Tracks[i].Selected;
            }
            ResumeLayout();
            Invalidate();
        }
        protected override void OnResize(EventArgs e) { base.OnResize(e); Arrange(); }
        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            if (Tracks.Count == 0) Theme.Write(e.Graphics, Hint, Theme.Bold, Color.White, ClientRectangle, TextFormatFlags.HorizontalCenter);
        }

        // --- Comandos: valem para as câmeras selecionadas ---
        // Devolve um relógio só para estas câmeras. As que ficam de fora seguem no relógio antigo.
        PlayClock Take(List<Track> set)
        {
            var clock = set[0].Clock;
            if (set.All(t => t.Clock == clock) && Tracks.All(t => t.Clock != clock || set.Contains(t))) return clock;
            var mine = new PlayClock { Now = clock.Now, Speed = clock.Speed, Paused = clock.Paused };
            foreach (var t in set)
            {
                t.Clock = mine;
                if (t.Video.Speed != mine.Speed) t.Video.SetSpeed(mine.Speed);
                if (t.Video.Paused != mine.Paused) t.Video.SetPaused(mine.Paused);
            }
            return mine;
        }
        IEnumerable<List<Track>> Groups() { return Selected.OrderBy(t => t == Main ? 0 : 1).GroupBy(t => t.Clock).Select(g => g.ToList()).ToList(); }

        public void Seek(List<Track> set, DateTime at)
        {
            if (set.Count == 0) return;
            if (Main != null && set.Remove(Main)) set.Insert(0, Main);
            if (set[0].File != null) { set[0].Video.Seek(at); set[0].Clock.Now = set[0].Now = at; return; }
            var clock = Take(set);
            clock.Now = at;
            foreach (var t in set)
            {
                t.NeedCue = true;
                if (t.Origin != at.Date || t.Segments.Count == 0 && !t.Searching) Load(t, at); else t.Now = at;
            }
            Start(clock);
        }
        // Posição na régua do dia. Câmeras em dias diferentes vão ao mesmo horário, cada uma no seu dia.
        public void SeekOffset(double seconds) { foreach (var day in Selected.GroupBy(t => t.Origin).ToList()) Seek(day.ToList(), day.Key.AddSeconds(seconds)); }
        public void Skip(double seconds) { foreach (var g in Groups()) Seek(g, g[0].Clock.Now.AddSeconds(seconds)); }
        public void Align() { if (Main != null) { foreach (var t in Tracks) t.Selected = true; Seek(Tracks.ToList(), Main.Clock.Now); Show(); } }
        public void Pause(bool on)
        {
            foreach (var g in Groups()) { var c = Take(g); c.Paused = on; foreach (var t in g) t.Video.SetPaused(on); }
            Notify();
        }
        public void Speed(float speed)
        {
            foreach (var g in Groups()) { var c = Take(g); c.Speed = speed; foreach (var t in g) t.Video.SetSpeed(speed); }
            Notify();
        }
        public void Step()
        {
            foreach (var g in Groups()) { var c = Take(g); c.Paused = c.Stepped = true; foreach (var t in g) if (!t.Idle) t.Video.Step(); }
            Notify();
        }
        public void Recover(Session s) { foreach (var t in Tracks.Where(x => x.Session == s && (x.Lost || x.Video.Error != null)).ToArray()) { t.Lost = false; Load(t, t.Clock.Now); } }

        // --- Busca das gravações do dia ---
        void Load(Track t, DateTime at)
        {
            int mine = ++t.Query;
            t.Searching = t.NeedCue = true;
            t.SearchStart = DateTime.UtcNow;
            t.Lost = false;
            t.Origin = at.Date;
            t.Now = at;
            t.Segments = new List<Segment>();
            t.Message = "Procurando gravações…";
            var s = t.Session; int ch = t.Channel;
            s.Post(() =>
            {
                List<Segment> found = null;
                try { if (s.Login != IntPtr.Zero) found = s.Records(ch, at); }
                finally
                {
                    Session.Ui.Post(_ =>
                    {
                        if (mine != t.Query || !Tracks.Contains(t)) return;
                        t.Searching = false;
                        t.Segments = found ?? new List<Segment>();
                        t.Message = found == null ? "Sem conexão com o gravador" : found.Count == 0 ? "Nenhuma gravação neste dia" : "";
                        t.Lost = found == null;
                        t.RetryAt = DateTime.MaxValue;   // volta quando o gravador reconectar
                        Start(t.Clock);
                    }, null);
                }
            });
        }
        // Começa quando as buscas do grupo terminam, para abrirem juntas. Um gravador lento não segura os outros: entra depois.
        void Start(PlayClock clock)
        {
            var all = Tracks.Where(t => t.Clock == clock).ToList();
            if (all.Any(t => t.Waiting)) return;
            var fresh = all.Where(t => t.NeedCue && !t.Searching).ToList();
            if (fresh.Count == 0) return;
            // Se ninguém gravou nessa hora, vai para o próximo trecho de qualquer uma, ou para o fim do último.
            if (fresh.Count == all.Count && !all.Any(t => t.Has(clock.Now)))
            {
                var next = all.Select(t => t.After(clock.Now)).Where(s => s != null).OrderBy(s => s.Start).FirstOrDefault();
                var last = all.SelectMany(t => t.Segments).OrderBy(s => s.End).LastOrDefault();
                if (next != null) clock.Now = next.Start;
                else if (last != null) { var back = last.End.AddMinutes(-2); clock.Now = back < last.Start ? last.Start : back; }
            }
            foreach (var t in fresh) Cue(t, clock.Now);
        }
        void Cue(Track t, DateTime at)
        {
            t.NeedCue = false;
            t.ResetEstimate();
            t.Now = at;
            if (t.Lost && t.RetryAt == DateTime.MaxValue) { Rest(t, t.Message); return; }
            t.Lost = false;
            var next = t.After(at);
            t.Next = next == null ? (DateTime?)null : next.Start;
            if (!t.Has(at)) { Rest(t, t.Segments.Count == 0 ? t.Message : "Sem gravação neste horário"); return; }
            t.Idle = false;
            t.Box.Cover("");
            t.Video.Light = !t.Full && Big != t && Tracks.Count(x => x.Session == t.Session) > 4;
            t.Video.Seek(at);
        }
        void Rest(Track t, string why)
        {
            if (!t.Idle || t.Video.Loading) t.Video.Stop();
            t.Idle = true;
            t.Box.Cover(why == "" ? "Sem gravação neste horário" : why);
        }

        // --- Relógio: chamado várias vezes por segundo ---
        public void Tick()
        {
            double now = watch.Elapsed.TotalSeconds, real = Math.Min(0.3, now - lastTick);
            lastTick = now;
            foreach (var t in Tracks) t.Box.Tick();
            foreach (var g in Tracks.GroupBy(t => t.Clock).ToList())
            {
                if (g.Count() == 1) Single(g.First()); else Group(g.Key, g.ToList(), real);
                foreach (var t in g) if (!t.Searching) t.Now = g.Key.Now;
            }
        }
        // Uma câmera sozinha não espera ninguém: o relógio segue o vídeo.
        void Single(Track t)
        {
            var v = t.Video;
            if (t.File != null)
            {
                if (t.Segments.Count == 0 && v.FileStart != default(DateTime))
                {
                    t.Origin = v.FileStart;
                    t.Segments.Add(new Segment { Start = t.Origin, End = t.Origin.AddSeconds(v.Player.FileLength) });
                    if (Arranged != null) Arranged();
                }
                t.Clock.Now = v.Position;
                return;
            }
            if (t.Searching || t.NeedCue) return;
            v.Hold(false);
            if (t.Idle) return;
            t.Box.Cover(v.Error ?? "");
            if (v.Error == null) t.Clock.Now = v.Position;
        }
        void Group(PlayClock c, List<Track> all, double real)
        {
            if (all.Any(t => t.NeedCue && !t.Searching)) Start(c);
            bool wait = all.Any(t => t.Waiting) || all.All(t => t.Searching);
            double room = Math.Max(1, c.Speed);
            var ahead = new List<DateTime>();
            bool playing = false;
            foreach (var t in all)
            {
                if (t.Searching || t.NeedCue) continue;
                var v = t.Video;
                if (t.Lost) { if (DateTime.UtcNow >= t.RetryAt && !c.Paused) Cue(t, c.Now); else if (t.RetryAt != DateTime.MaxValue && t.Next != null) ahead.Add(t.Next.Value); continue; }
                if (t.Idle)
                {
                    if (t.Next == null) continue;
                    if (c.Now >= t.Next.Value.AddSeconds(-2 * room)) Cue(t, t.Next.Value); else ahead.Add(t.Next.Value);
                    continue;
                }
                if (v.Error != null) { Lose(t, v.Error); continue; }
                if (c.Paused) { t.Box.Cover(""); playing = true; continue; }
                var at = t.Where(real);
                if (at == null)
                {
                    if (v.Target > c.Now.AddSeconds(0.1)) { ahead.Add(v.Target); continue; }
                    playing = wait = true;
                    if (t.Stuck > 15) Lose(t, "Sem resposta do gravador");
                    continue;
                }
                double gap = (at.Value - c.Now).TotalSeconds;
                // Chegou ao fim de um trecho e parou: procura o próximo.
                var part = t.Segments.LastOrDefault(s => s.Start <= at.Value);
                if (t.Stuck > 1 && part != null && at.Value > part.End.AddSeconds(-2 * room)) { Cue(t, part.End > c.Now ? part.End : c.Now); continue; }
                if (t.Stuck > 12) { Lose(t, "Sem resposta do gravador"); continue; }
                // Muito à frente: o gravador pulou um buraco. Espera as outras chegarem lá.
                bool hole = gap > 30 || gap > 5 * room && !t.Has(c.Now);
                t.Box.Cover(hole ? "Sem gravação neste horário" : "");
                if (hole) ahead.Add(at.Value); else playing = true;
                v.Hold(gap > (v.Held ? 0.02 : 0.25) * room);
                t.Lagging = gap < (t.Lagging ? -0.1 : -0.35) * room;
                wait |= t.Lagging;
            }
            if (c.Paused)
            {
                // Quadro a quadro: o relógio acompanha a imagem, para retomar sem espera.
                if (c.Stepped) foreach (var t in all) if (!t.Idle && t.Video.Actual > c.Now) c.Now = t.Video.Actual.Value;
                return;
            }
            c.Stepped = false;
            if (!playing && !wait)
            {
                // Ninguém tem imagem agora: pula o buraco, ou para no fim do dia.
                if (ahead.Count > 0) { var to = ahead.Min(); if (to > c.Now) c.Now = to; }
                else if (all.All(t => t.Idle && !t.Lost)) { c.Paused = true; foreach (var t in all) t.Video.Paused = true; Notify(); }
                return;
            }
            if (!wait) c.Now = c.Now.AddSeconds(real * c.Speed);
        }
        // Uma câmera com problema não segura as outras. Tenta de novo sozinha.
        void Lose(Track t, string why)
        {
            Log.Write(t.Session.Device.Name, "gravação da câmera " + (t.Channel + 1) + ": " + why);
            t.Video.Stop();
            t.Lost = true;
            if (t.Video.Light) t.Full = true;   // talvez não haja imagem secundária gravada
            t.RetryAt = DateTime.UtcNow.AddSeconds(15);
            t.Box.Cover(why);
        }
    }
}

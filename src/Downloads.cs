// Downloads em MP4, em segundo plano. Os gravadores só entregam .dav; a conversão segue o método do
// "Conversor DAV para MP4" e usa o ffmpeg instalado com ele: copia o vídeo H.264 sem perda, recodifica os demais.
// Duas filas: enquanto um trecho é convertido, o próximo já vai sendo baixado.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Windows.Forms;

namespace PrimeCameras
{
    public enum JobState { Waiting, Downloading, WaitingConvert, Converting, Done, Failed }

    public class Job
    {
        public Session Session;      // vazio quando é só converter um arquivo do computador
        public int Channel;
        public DateTime From, To;
        public string Source;        // o .dav a converter
        public string Title;
        public volatile JobState State;
        public volatile int Percent;
        public volatile bool Cancelled;
        public string Error, Result;
        internal Process Tool;
        public bool Active { get { return State != JobState.Done && State != JobState.Failed; } }
    }

    public class Downloads
    {
        public readonly List<Job> Jobs = new List<Job>();   // só a tela mexe nesta lista
        readonly Queue<Job> toDownload = new Queue<Job>(), toConvert = new Queue<Job>();
        public event Action Changed;
        public event Action<Job> Finished;
        static readonly string Ffmpeg = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), @"Programs\Conversor DAV para MP4\ffmpeg.exe");
        public static readonly string Folder = Environment.GetEnvironmentVariable("PRIMECAMERAS_VIDEOS") ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyVideos), "Prime Câmeras");

        public Downloads()
        {
            Worker(toDownload, Download);
            Worker(toConvert, Convert);
        }
        public bool Busy { get { return Jobs.Any(j => j.Active); } }

        void Worker(Queue<Job> queue, Action<Job> work)
        {
            new Thread(() =>
            {
                while (true)
                {
                    Job j;
                    lock (queue) { while (queue.Count == 0) Monitor.Wait(queue); j = queue.Dequeue(); }
                    if (j.Cancelled) continue;
                    try { work(j); }
                    catch (Exception e) { Log.Write("download", e.ToString()); End(j, JobState.Failed, e.Message); }
                }
            }) { IsBackground = true, Name = "downloads" }.Start();
        }
        static void Push(Queue<Job> q, Job j) { lock (q) { q.Enqueue(j); Monitor.Pulse(q); } }
        void Notify() { if (Changed != null) Changed(); }
        void End(Job j, JobState state, string error)
        {
            if (j.Cancelled) return;
            j.Error = error;
            j.State = state;
            Session.Ui.Post(_ => { if (j.Cancelled) return; Notify(); if (Finished != null) Finished(j); }, null);
        }

        // --- Chamados pela tela ---
        public void Add(Job j)
        {
            Jobs.Insert(0, j);
            Queue(j);
        }
        void Queue(Job j)
        {
            j.Percent = 0;
            if (j.Session != null) { j.State = JobState.Waiting; Push(toDownload, j); }
            else { j.State = JobState.WaitingConvert; Push(toConvert, j); }
            Notify();
        }
        public void Retry(Job j)
        {
            Jobs.Remove(j);
            Add(new Job { Session = j.Session, Channel = j.Channel, From = j.From, To = j.To, Title = j.Title, Source = j.Session == null ? j.Source : null });
        }
        public void Remove(Job j)
        {
            j.Cancelled = true;
            lock (j) if (j.Tool != null) try { j.Tool.Kill(); } catch (InvalidOperationException) { } catch (System.ComponentModel.Win32Exception) { }
            Jobs.Remove(j);
            Notify();
        }
        public void CancelAll() { foreach (var j in Jobs.Where(x => x.Active).ToList()) Remove(j); }
        public void ClearFinished() { Jobs.RemoveAll(j => !j.Active); Notify(); }
        public static void Open(Job j) { if (File.Exists(j.Result)) Process.Start(j.Result); }
        public static void Reveal(Job j) { if (File.Exists(j.Result)) Process.Start("explorer.exe", "/select,\"" + j.Result + "\""); }

        // --- Baixar ---
        void Download(Job j)
        {
            var s = j.Session;
            j.State = JobState.Downloading;
            Directory.CreateDirectory(Folder);
            var name = Clean(s.Device.Name + " - " + s.Device.ChannelName(j.Channel) + " " + j.From.ToString("yyyy-MM-dd HH-mm-ss"));
            var dav = Unique(Path.Combine(Folder, name), ".dav");
            j.Source = dav;
            long bytes = 0;
            bool finished = false;
            string error = null;
            var handle = IntPtr.Zero;
            Net.DownloadCallback pos = (h, total, got, index, file, user) =>
            {
                if (got == uint.MaxValue) finished = true;
                else if (got == uint.MaxValue - 1) { error = "Não foi possível gravar no disco"; finished = true; }
                else { Interlocked.Exchange(ref bytes, got); if (total > 0) j.Percent = (int)Math.Min(100, got * 100L / total); }
            };
#if SIMULA
            Simulator.Download(j, dav); finished = true;
#else
            using (var opened = new ManualResetEvent(false))
            {
                s.Post(() =>
                {
                    int mode = 1;
                    Net.CLIENT_SetDeviceMode(s.Login, Net.ModeRecordStream, ref mode);
                    var a = new NetTime(j.From);
                    var b = new NetTime(j.To);
                    if (s.Login != IntPtr.Zero) handle = Net.CLIENT_DownloadByTimeEx(s.Login, j.Channel, 0, ref a, ref b, dav, pos, IntPtr.Zero, null, IntPtr.Zero, IntPtr.Zero);
                    if (handle == IntPtr.Zero) { error = "O gravador não liberou o download"; finished = true; Log.Write(s.Device.Name, "download: 0x" + Net.CLIENT_GetLastError().ToString("X8")); }
                    opened.Set();
                });
                opened.WaitOne();
            }
#endif
            long last = -1;
            var quiet = Stopwatch.StartNew();
            while (!Volatile.Read(ref finished) && !j.Cancelled)
            {
                Thread.Sleep(100);
                long now = Interlocked.Read(ref bytes);
                if (now != last) { last = now; quiet.Restart(); }
                if (quiet.ElapsedMilliseconds > 60000) { error = "O gravador parou de responder"; break; }
            }
            if (handle != IntPtr.Zero)
                using (var stopped = new ManualResetEvent(false))
                {
                    s.Post(() => { try { Net.CLIENT_StopDownload(handle); } finally { stopped.Set(); } });
                    stopped.WaitOne(10000);
                }
            GC.KeepAlive(pos);
            if (j.Cancelled) { Delete(dav); return; }
            if (error == null && (!File.Exists(dav) || new FileInfo(dav).Length < 1024)) error = "O gravador não enviou vídeo neste trecho";
            if (error != null) { Delete(dav); End(j, JobState.Failed, error); return; }
            j.Percent = 0;
            j.State = JobState.WaitingConvert;
            Push(toConvert, j);
        }

        // --- Converter ---
        void Convert(Job j)
        {
            j.State = JobState.Converting;
            bool mine = j.Session != null;   // o .dav baixado é temporário; o do usuário nunca é apagado
            if (!File.Exists(Ffmpeg))
            {
                if (mine) { j.Result = j.Source; End(j, JobState.Done, "Para receber em MP4, instale o Conversor DAV para MP4"); }
                else End(j, JobState.Failed, "Instale o Conversor DAV para MP4 pelo NextApps");
                return;
            }
            var input = j.Source;
            var info = Probe(input);
            var m = Regex.Match(info, @"Duration:\s*(\d+):(\d+):(\d+(?:\.\d+)?)");
            double seconds = m.Success ? int.Parse(m.Groups[1].Value) * 3600 + int.Parse(m.Groups[2].Value) * 60 + double.Parse(m.Groups[3].Value, CultureInfo.InvariantCulture) : (j.To - j.From).TotalSeconds;
            var output = Unique(Path.Combine(Path.GetDirectoryName(input), Path.GetFileNameWithoutExtension(input)), ".mp4");
            var part = output + ".parcial";
            bool ok = Regex.IsMatch(info, @"Video:\s*h264") && Run(j, input, part, "-c:v copy", seconds);
            if (!ok && !j.Cancelled) { j.Percent = 0; ok = Run(j, input, part, "-c:v libx264 -preset veryfast -crf 23 -pix_fmt yuv420p", seconds); }
            if (ok && !j.Cancelled)
            {
                File.Move(part, output);
                if (mine) Delete(input);
                j.Result = output;
                j.Percent = 100;
                End(j, JobState.Done, null);
                return;
            }
            Delete(part);
            if (j.Cancelled) { if (mine) Delete(input); return; }
            if (mine) { j.Result = input; End(j, JobState.Done, "Não foi possível converter; ficou em .dav"); }
            else End(j, JobState.Failed, "Não foi possível converter este arquivo");
        }
        static ProcessStartInfo Tool(string args)
        {
            return new ProcessStartInfo(Ffmpeg, "-hide_banner -nostdin " + args) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardError = true, StandardErrorEncoding = Encoding.UTF8 };
        }
        static string Probe(string input) { using (var p = Process.Start(Tool("-i \"" + input + "\""))) { var s = p.StandardError.ReadToEnd(); p.WaitForExit(); return s; } }
        static bool Run(Job j, string input, string output, string video, double seconds)
        {
            var info = Tool("-loglevel error -y -fflags +genpts -i \"" + input + "\" -map 0:v:0 -map 0:a? " + video + " -c:a aac -b:a 128k -movflags +faststart -progress pipe:1 -nostats -f mp4 \"" + output + "\"");
            info.RedirectStandardOutput = true;
            using (var p = new Process { StartInfo = info })
            {
                var errors = new StringBuilder();
                p.ErrorDataReceived += (s, e) => { if (e.Data != null && errors.Length < 2000) errors.AppendLine(e.Data); };
                lock (j) { if (j.Cancelled) return false; p.Start(); j.Tool = p; }
                try
                {
                    // Prioridade baixa: as câmeras vêm primeiro.
                    try { p.PriorityClass = ProcessPriorityClass.BelowNormal; } catch (InvalidOperationException) { }
                    p.BeginErrorReadLine();
                    string line;
                    long us;
                    while ((line = p.StandardOutput.ReadLine()) != null)
                        if (seconds > 0 && line.StartsWith("out_time_us=") && long.TryParse(line.Substring(12), out us)) j.Percent = (int)Math.Max(0, Math.Min(99, us / 1e4 / seconds));
                    p.WaitForExit();
                    bool ok = p.ExitCode == 0 && File.Exists(output) && new FileInfo(output).Length > 1024;
                    if (!ok && !j.Cancelled) Log.Write("converter", errors.ToString());
                    return ok;
                }
                finally { lock (j) j.Tool = null; }
            }
        }

        static void Delete(string f)
        {
            for (int i = 0; i < 20; i++) { try { File.Delete(f); return; } catch (IOException) { Thread.Sleep(100); } catch (UnauthorizedAccessException) { return; } }
        }
        static string Unique(string stem, string ext)
        {
            var f = stem;
            for (int i = 2; File.Exists(f + ".dav") && ext == ".dav" || File.Exists(f + ".mp4"); i++) f = stem + " (" + i + ")";
            return f + ext;
        }
        static string Clean(string s) { foreach (var c in Path.GetInvalidFileNameChars()) s = s.Replace(c, '-'); return s; }
    }

    // Lista de downloads, sempre visível no pé da barra lateral.
    public class DownloadPanel : Base
    {
        static readonly int Head = Theme.S(40), RowH = Theme.S(60);
        const int Most = 3;
        readonly Downloads d;
        int scroll;
        Point mouse = new Point(-1, -1);
        public DownloadPanel(Downloads d) { this.d = d; Height = 0; Visible = false; }

        public void Fit()
        {
            int n = d.Jobs.Count;
            Height = n == 0 ? 0 : Head + Math.Min(Most, n) * RowH + Theme.S(4);
            Visible = n > 0;
            scroll = Math.Max(0, Math.Min(scroll, n - Most));
            Invalidate();
        }
        protected override void OnMouseWheel(MouseEventArgs e) { scroll = Math.Max(0, Math.Min(d.Jobs.Count - Most, scroll - Math.Sign(e.Delta))); Invalidate(); }
        protected override void OnMouseMove(MouseEventArgs e) { mouse = e.Location; Cursor = Hit(mouse) == null ? Cursors.Default : Cursors.Hand; Invalidate(); base.OnMouseMove(e); }
        protected override void OnMouseLeave(EventArgs e) { mouse = new Point(-1, -1); base.OnMouseLeave(e); }
        Rectangle RowAt(int i) { return new Rectangle(Theme.S(8), Head + (i - scroll) * RowH, Width - Theme.S(16), RowH - Theme.S(4)); }
        static Rectangle Button(Rectangle r, int k) { int s = Theme.S(28); return new Rectangle(r.Right - (s + Theme.S(2)) * (k + 1), r.Y + Theme.S(4), s, s); }
        Rectangle ClearArea { get { return new Rectangle(Width - Theme.S(76), 0, Theme.S(68), Head); } }

        Action Hit(Point p)
        {
            if (p.Y < 0) return null;
            if (ClearArea.Contains(p) && d.Jobs.Any(j => !j.Active)) return d.ClearFinished;
            for (int i = scroll; i < Math.Min(d.Jobs.Count, scroll + Most); i++)
            {
                var r = RowAt(i);
                if (!r.Contains(p)) continue;
                var j = d.Jobs[i];
                if (Button(r, 0).Contains(p)) return () => d.Remove(j);
                if (Button(r, 1).Contains(p) && j.State == JobState.Done) return () => Downloads.Reveal(j);
                if (j.State == JobState.Done) return () => Downloads.Open(j);
                if (j.State == JobState.Failed) return () => d.Retry(j);
                return null;
            }
            return null;
        }
        protected override void OnMouseUp(MouseEventArgs e) { base.OnMouseUp(e); var a = e.Button == MouseButtons.Left ? Hit(e.Location) : null; if (a != null) a(); }

        static string Status(Job j)
        {
            switch (j.State)
            {
                case JobState.Waiting: return "Na fila";
                case JobState.Downloading: return "Baixando " + j.Percent + "%";
                case JobState.WaitingConvert: return "Aguardando conversão";
                case JobState.Converting: return "Convertendo para MP4 " + j.Percent + "%";
                case JobState.Done: return j.Error ?? "Pronto. Clique para assistir";
                default: return j.Error + ". Clique para tentar de novo";
            }
        }
        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.Clear(Theme.Bg);
            using (var p = new Pen(Theme.Rule)) g.DrawLine(p, 0, 0, Width, 0);
            int active = d.Jobs.Count(j => j.Active);
            Theme.Write(g, "Downloads" + (active > 0 ? " · " + active + (active == 1 ? " ativo" : " ativos") : ""), Theme.Bold, Theme.Text, new Rectangle(Theme.S(16), 0, Width - Theme.S(92), Head), TextFormatFlags.NoPadding);
            if (active < d.Jobs.Count) Theme.Write(g, "Limpar", Theme.SmallBold, ClearArea.Contains(mouse) ? Theme.Text : Theme.Muted, ClearArea, TextFormatFlags.Right | TextFormatFlags.NoPadding);
            for (int i = scroll; i < Math.Min(d.Jobs.Count, scroll + Most); i++)
            {
                var j = d.Jobs[i];
                var r = RowAt(i);
                bool hover = r.Contains(mouse);
                Theme.FillRound(g, hover ? Theme.FillHover : Theme.Fill, r, Theme.S(8));
                int buttons = !hover ? 0 : j.State == JobState.Done ? 2 : 1, x = r.X + Theme.S(10), w = r.Width - Theme.S(20);
                Theme.Write(g, j.Title, Theme.SmallBold, Theme.Text, new Rectangle(x, r.Y + Theme.S(7), w - buttons * Theme.S(28), Theme.S(18)), TextFormatFlags.NoPadding);
                Theme.Write(g, Status(j), Theme.Small, Theme.Muted, new Rectangle(x, r.Y + Theme.S(26), w - (hover ? buttons * Theme.S(28) : 0), Theme.S(17)), TextFormatFlags.NoPadding);
                if (j.Active)
                {
                    var bar = new RectangleF(x, r.Bottom - Theme.S(9), w, Theme.S(4));
                    Theme.FillRound(g, hover ? Theme.Fill : Theme.FillHover, bar, Theme.S(2));
                    bool moving = j.State == JobState.Downloading || j.State == JobState.Converting;
                    if (moving && j.Percent > 0) Theme.FillRound(g, Theme.Ink, new RectangleF(bar.X, bar.Y, Math.Max(bar.Height, bar.Width * j.Percent / 100f), bar.Height), Theme.S(2));
                }
                if (hover) Theme.Write(g, Glyph.Close, Theme.Icons, Theme.Text, Button(r, 0), TextFormatFlags.HorizontalCenter | TextFormatFlags.NoPadding);
                if (buttons == 2) Theme.Write(g, Glyph.Folder, Theme.Icons, Theme.Text, Button(r, 1), TextFormatFlags.HorizontalCenter | TextFormatFlags.NoPadding);
            }
        }
    }
}

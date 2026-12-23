// Reprodução: um "player" por imagem, alimentado pela rede (ao vivo e gravações) ou por um arquivo .dav.
using System;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;

namespace PrimeCameras
{
    public class Player
    {
        readonly object gate = new object();
        readonly IntPtr window;
        int port = -1;
        bool file;
        public bool IsFile { get { return file; } }

        public Player(IntPtr window) { this.window = window; }

        public bool OpenStream(bool live, uint buffer)
        {
            lock (gate)
            {
                if (!Play.PLAY_GetFreePort(out port)) { port = -1; return false; }
                Play.PLAY_SetStreamOpenMode(port, live ? 0u : 1u);
                if (Play.PLAY_OpenStream(port, IntPtr.Zero, 0, buffer) && Play.PLAY_Play(port, window)) return true;
                Close();
                return false;
            }
        }
        public bool OpenFile(string path)
        {
            lock (gate)
            {
                file = true;
                if (!Play.PLAY_GetFreePort(out port)) { port = -1; return false; }
                if (Play.PLAY_OpenFile(port, path) && Play.PLAY_Play(port, window)) return true;
                Close();
                return false;
            }
        }
        public void Close()
        {
            lock (gate)
            {
                if (port < 0) return;
                int p = port;
                port = -1;
                Play.PLAY_Stop(p);
                if (file) Play.PLAY_CloseFile(p); else Play.PLAY_CloseStream(p);
                Play.PLAY_ReleasePort(p);
            }
        }
        // Sem o "lock": é chamado pela rede centenas de vezes por segundo, e a rede para antes de Close.
        public bool Input(IntPtr data, uint size) { int p = port; return p >= 0 && Play.PLAY_InputData(p, data, size); }

        public Size Picture { get { int w, h; int p = port; return p >= 0 && Play.PLAY_GetPictureSize(p, out w, out h) ? new Size(w, h) : Size.Empty; } }
        public DateTime? Clock
        {
            get { var t = new NetTime(); int n = 0; int p = port; return p >= 0 && Play.PLAY_QueryInfo(p, 1, ref t, 24, ref n) ? t.ToDate() : null; }
        }
        public double FileLength { get { return port < 0 ? 0 : Play.PLAY_GetFileTime(port); } }
        public double FilePosition
        {
            get { return port < 0 ? 0 : Play.PLAY_GetPlayedTimeEx(port) / 1000.0; }
            set { if (port >= 0) Play.PLAY_SetPlayedTimeEx(port, (uint)(Math.Max(0, value) * 1000)); }
        }
        public void Pause(bool on) { if (port >= 0) Play.PLAY_Pause(port, on ? 1u : 0u); }
        public void Step() { if (port >= 0) Play.PLAY_OneByOne(port); }
        // Sai do modo quadro a quadro e volta à velocidade pedida.
        public void Resume(float speed) { if (port >= 0) { Play.PLAY_Pause(port, 0); Play.PLAY_Play(port, window); Play.PLAY_SetPlaySpeed(port, speed); } }
        public void Speed(float s) { if (port >= 0) Play.PLAY_SetPlaySpeed(port, s); }
        public void Sound(bool on) { if (!on) Play.PLAY_StopSound(); else if (port >= 0) Play.PLAY_PlaySound(port); }
        public bool Snapshot(string path) { return port >= 0 && Play.PLAY_CatchPicEx(port, path, 1); }

        // A imagem atual, sem passar pelo disco.
        public System.Drawing.Bitmap Grab()
        {
            var s = Picture;
            if (port < 0 || s.IsEmpty) return null;
            var b = new byte[s.Width * s.Height * 4 + 4096];
            uint n = 0;
            if (!Play.PLAY_GetPicBMP(port, b, (uint)b.Length, ref n) || n < 100) return null;
            using (var m = new MemoryStream(b, 0, (int)n)) using (var i = Image.FromStream(m)) return new Bitmap(i);
        }

        // Zoom: mostra só um pedaço da imagem, em frações de 0 a 1.
        public void Region(RectangleF view)
        {
            var s = Picture;
            if (port < 0 || s.IsEmpty) return;
            var r = new NativeRect { Left = (int)(view.X * s.Width), Top = (int)(view.Y * s.Height), Right = (int)(view.Right * s.Width), Bottom = (int)(view.Bottom * s.Height) };
            Play.PLAY_SetDisplayRegion(port, 0, ref r, window, true);
            Play.PLAY_RefreshPlay(port);
        }
    }

    // Uma câmera ao vivo. Abre e fecha na fila do gravador.
    public class LiveStream
    {
        public readonly Session Session;
        public readonly int Channel;
        public readonly bool Main;
        public readonly Player Player;
        public volatile bool Failed;
        public DateTime LastData = DateTime.UtcNow;
        readonly Net.RealCallback data;
        readonly Net.RealClosedCallback ended;
        IntPtr handle;
        volatile bool closing;

        public LiveStream(Session s, int channel, bool main, IntPtr window)
        {
            Session = s; Channel = channel; Main = main;
            Player = new Player(window);
            data = (h, type, buffer, size, param, user) => { if (type == 0 && !closing) { LastData = DateTime.UtcNow; Player.Input(buffer, size); } };
            ended = (h, reason, param, user) => { };
            s.Post(Open);
        }
        void Open()
        {
            if (closing) return;
            if (Session.Login == IntPtr.Zero || !Player.OpenStream(true, Main ? 4u << 20 : 1u << 20)) { Failed = true; return; }
#if SIMULA
            Simulator.Live(this, () => closing); LastData = DateTime.UtcNow; return;
#else
            handle = Net.CLIENT_StartRealPlay(Session.Login, Channel, IntPtr.Zero, Main ? Net.StreamMain : Net.StreamSub, data, ended, IntPtr.Zero, 6000);
            LastData = DateTime.UtcNow;
            if (handle == IntPtr.Zero)
            {
                Log.Write(Session.Device.Name, "câmera " + (Channel + 1) + " não abriu: 0x" + Net.CLIENT_GetLastError().ToString("X8"));
                Player.Close();
                Failed = true;
            }
#endif
        }
        public void Close(Action done)
        {
            closing = true;
            Session.Post(() =>
            {
                if (handle != IntPtr.Zero) { Net.CLIENT_StopRealPlayEx(handle); handle = IntPtr.Zero; }
                Player.Close();
                Session.Ui.Post(_ => done(), null);
            });
        }
    }

    // Reprodução de uma gravação do gravador ou de um arquivo.
    public class Playback
    {
        public readonly Session Session;
        public readonly int Channel;
        public readonly Player Player;
        public volatile string Error;
        public volatile bool Loading;
        public bool Paused;
        public float Speed = 1;
        public bool Light;           // prefere a imagem secundária, para o gravador dar conta de várias
        public bool Held;            // esperando as outras câmeras do grupo
        public DateTime Target { get { return target; } }
        volatile bool settling;      // em pausa, mas ainda buscando o primeiro quadro para mostrar
        DateTime settleUntil;
        readonly Net.DataCallback data;
        readonly Net.PosCallback pos;
        IntPtr handle;
        int request;
        volatile bool closing;
        bool opened;
        DateTime target;
        DateTime fileStart;

        public Playback(Session s, int channel, IntPtr window)
        {
            Session = s; Channel = channel;
            Player = new Player(window);
            data = (h, type, buffer, size, user) => closing || type != 0 || Player.Input(buffer, size) ? 1 : 0;
            pos = (h, total, done, user) => { };
        }
        public Playback(string file, IntPtr window)
        {
            Player = new Player(window);
            if (!Player.OpenFile(file)) { Error = "Não foi possível abrir este arquivo."; return; }
            opened = true;
        }

        // A linha do tempo de um arquivo começa na hora gravada nele.
        public DateTime FileStart
        {
            get
            {
                if (fileStart == default(DateTime)) { var c = Player.Clock; if (c != null) fileStart = c.Value.AddSeconds(-Math.Floor(Player.FilePosition)); }
                return fileStart;
            }
        }
        public DateTime Position
        {
            get
            {
                if (Player.IsFile) return FileStart.AddSeconds(Player.FilePosition);
                if (Loading) return target;
                return Actual ?? target;
            }
        }
        // A hora da imagem que está na tela, ou nada enquanto o vídeo abre.
        public DateTime? Actual
        {
            get
            {
                if (Loading || Error != null) return null;
                var c = Player.Clock;
                if (c == null || Player.Picture.IsEmpty) return null;
#if SIMULA
                if (Session != null) c = Simulator.Clock(this, c.Value);
#endif
                // Logo depois de um salto o player ainda informa a hora antiga.
                return c.Value < target.AddSeconds(-15) ? (DateTime?)null : c;
            }
        }
#if SIMULA
        public DateTime? SimStart;
#endif

        public void Seek(DateTime t)
        {
            if (Player.IsFile) { Player.FilePosition = (t - FileStart).TotalSeconds; return; }
            target = t;
            Loading = true;
            Error = null;
            Held = false;
            settling = Paused;
            settleUntil = DateTime.UtcNow.AddSeconds(20);
            int mine = Interlocked.Increment(ref request);
            Session.Post(() =>
            {
                if (closing || mine != request) return;   // já veio um pedido mais novo
                StopNetwork();
                if (opened) Player.Close();
                if (Session.Login == IntPtr.Zero) { Error = "Sem conexão com o gravador"; Loading = false; return; }
                opened = Player.OpenStream(false, 6u << 20);
                if (!opened) { Error = "Não foi possível abrir o vídeo"; Loading = false; return; }
                Player.Speed(Speed);
#if SIMULA
                Thread.Sleep(80 + Channel % 5 * 60);   // cada câmera demora um tanto para abrir
                SimStart = null;
                Simulator.Playback(Player, () => closing || mine != request);
                Loading = false;
                return;
#else
                // 2 = imagem secundária, 1 = principal, 0 = a que houver
                foreach (int stream in Light ? new[] { 2, 1, 0 } : new[] { 1, 0 })
                {
                    int mode = stream;
                    Net.CLIENT_SetDeviceMode(Session.Login, Net.ModeRecordStream, ref mode);
                    var p = new PlaybackIn { Start = new NetTime(t), Stop = new NetTime(t.Date.AddSeconds(86399)), Pos = pos, Data = data, WaitTime = 8000 };
                    var o = new PlaybackOut();
                    handle = Net.CLIENT_PlayBackByTimeEx2(Session.Login, Channel, ref p, ref o);
                    if (handle != IntPtr.Zero) break;
                }
                if (handle == IntPtr.Zero)
                {
                    Log.Write(Session.Device.Name, "gravação não abriu: 0x" + Net.CLIENT_GetLastError().ToString("X8"));
                    Error = "O gravador não abriu esta gravação";
                }
                Loading = false;
#endif
            });
        }
        void StopNetwork() { if (handle != IntPtr.Zero) { Net.CLIENT_StopPlayBack(handle); handle = IntPtr.Zero; } }

        // Para e libera o gravador, sem fechar o quadro.
        public void Stop()
        {
            Interlocked.Increment(ref request);
            Loading = settling = Held = false;
            Session.Post(() => { StopNetwork(); if (opened) Player.Close(); opened = false; });
        }
        public void Hold(bool on) { if (on != Held && !Paused && !Loading) { Held = on; Player.Pause(on); } }
        // Em pausa, um salto toca até o primeiro quadro pedido e para nele.
        public void Settle()
        {
            if (!settling || Loading) return;
            var a = Actual;
            if (Error == null && (a == null || a.Value < target) && DateTime.UtcNow < settleUntil) return;
            settling = false;
            if (Paused) Player.Pause(true);
        }

        public void SetPaused(bool on)
        {
            Paused = on;
            settling = Held = false;
            if (on) Player.Pause(true); else Player.Resume(Speed);
        }
        public void SetSpeed(float s) { Speed = s; Player.Speed(s); }
        public void Step() { if (!Paused) SetPaused(true); Player.Step(); }

        public void Close(Action done)
        {
            closing = true;
            Interlocked.Increment(ref request);
            if (Session == null) { Player.Close(); done(); return; }
            Session.Post(() => { StopNetwork(); Player.Close(); Session.Ui.Post(_ => done(), null); });
        }
    }

#if SIMULA
    static class Simulator
    {
        static void Feed(Player player, Func<bool> stop, bool live)
        {
            new Thread(() =>
            {
                var b = new byte[8192];
                var pin = GCHandle.Alloc(b, GCHandleType.Pinned);
                using (var f = new FileStream(Session.SimFile, FileMode.Open, FileAccess.Read, FileShare.Read))
                {
                    f.Position = 1024;
                    var w = Stopwatch.StartNew();
                    long sent = 0;
                    int n;
                    while (!stop() && (n = f.Read(b, 0, b.Length)) > 0)
                    {
                        while (!stop() && !player.Input(pin.AddrOfPinnedObject(), (uint)n)) Thread.Sleep(5);
                        sent += n;
                        if (live) while (!stop() && sent > 200000 + w.ElapsedMilliseconds * 132) Thread.Sleep(10);
                    }
                }
                pin.Free();
            }) { IsBackground = true }.Start();
        }
        public static void Live(LiveStream s, Func<bool> stop) { Feed(s.Player, () => { s.LastData = DateTime.UtcNow; return stop(); }, true); }
        // "Baixa" os primeiros 6 MB do arquivo de teste em ~1,5 s.
        public static void Download(Job j, string dav)
        {
            var b = new byte[200000];
            using (var f = new FileStream(Session.SimFile, FileMode.Open, FileAccess.Read, FileShare.Read))
            using (var o = File.Create(dav))
                for (int i = 0; i < 30 && !j.Cancelled; i++) { int n = f.Read(b, 0, b.Length); o.Write(b, 0, n); j.Percent = i * 100 / 30; Thread.Sleep(50); }
        }
        public static void Playback(Player p, Func<bool> stop) { Feed(p, stop, false); }
        // O arquivo de teste é sempre o mesmo: a hora dele vira a hora pedida. A câmera 4 pula o buraco das 10:00:20.
        public static DateTime Clock(Playback p, DateTime c)
        {
            if (p.SimStart == null) p.SimStart = c;
            var t = p.Target.AddSeconds((c - p.SimStart.Value).TotalSeconds);
            var hole = t.Date.AddHours(10).AddSeconds(20);
            // As outras param no fim do trecho, como um gravador sem mais imagens.
            if (p.Channel != 3) foreach (var h in new[] { 11.8, 18 }) { var end = t.Date.AddHours(h); if (p.Target < end && t > end) return end; }
            return p.Channel == 3 && p.Target < hole && t >= hole ? t.AddSeconds(30) : t;
        }
    }
#endif
}

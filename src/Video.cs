// Áreas de vídeo. Zoom e enquadramento funcionam igual ao vivo, nas gravações e nos arquivos:
//   roda do mouse = zoom onde está o ponteiro · arrastar = marcar a área a focar (sem zoom) ou mover a imagem (com zoom)
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;

namespace PrimeCameras
{
    public class VideoBox : Base
    {
        public const float MaxZoom = 16;
        static readonly RectangleF Whole = new RectangleF(0, 0, 1, 1);
        protected Panel Surface;
        public RectangleF View = Whole;
        public bool Fill = true;
        public event Action ViewChanged;
        public event Action Picked, Expand;
        public event Action<bool> Clicked;   // clique simples, sem arrastar; verdadeiro com Shift ou Ctrl
        Point pressed;
        bool single, marked;
        public Action<RectangleF> Mark;     // marcando uma área para a busca: recebe a área da imagem, de 0 a 1
        readonly Panel[] edges = new Panel[4];
        readonly Label chip = new Label();
        Point start;
        RectangleF startView;
        int drag;   // 1 = marcar área, 2 = mover a imagem
        bool selected;
        int stale;

        public VideoBox()
        {
            BackColor = Color.Black;
            chip.AutoSize = true;
            chip.BackColor = Color.Black;
            chip.ForeColor = Color.White;
            chip.Font = Theme.SmallBold;
            chip.Padding = new Padding(Theme.S(6), Theme.S(3), Theme.S(6), Theme.S(3));
            chip.Visible = false;
            chip.UseMnemonic = false;
            Hook(chip);
            Controls.Add(chip);
            for (int i = 0; i < 4; i++) { edges[i] = new Panel { BackColor = Color.White, Visible = false, Enabled = false }; Controls.Add(edges[i]); }
            Hook(this);
        }
        public virtual Player Player { get { return null; } }
        public float Zoom { get { return 1 / View.Width; } }
        public bool Selected { get { return selected; } set { if (selected != value) { selected = value; Invalidate(); } } }
        protected string Chip { set { if (chip.Text != value) { chip.Text = value; PlaceChip(); } chip.Visible = value != "" && Surface != null; } }

        protected Panel NewSurface()
        {
            var p = new Panel { BackColor = Color.Black, Bounds = VideoArea(Size.Empty) };
            Hook(p);
            Controls.Add(p);
            p.CreateControl();
            var h = p.Handle;
            p.SendToBack();
            return p;
        }
        protected void ShowSurface(Panel p)
        {
            Surface = p;
            if (p != null) { p.BringToFront(); foreach (var e in edges) e.BringToFront(); chip.BringToFront(); Place(); }
            chip.Visible = p != null && chip.Text != "";
            Invalidate();
        }
        void Hook(Control c)
        {
            c.MouseDown += (s, e) => { pressed = Cursor.Position; single = e.Button == MouseButtons.Left && e.Clicks == 1; MouseGrab(c, e); };
            c.MouseMove += (s, e) => MouseDrag(c, e);
            c.MouseUp += (s, e) =>
            {
                marked = false;
                MouseDrop(c, e);
                var p = Cursor.Position;
                if (single && Mark == null && !marked && Clicked != null && Math.Abs(p.X - pressed.X) + Math.Abs(p.Y - pressed.Y) < Theme.S(6)) Clicked((ModifierKeys & (Keys.Shift | Keys.Control)) != 0);
                single = false;
            };
            c.MouseDoubleClick += (s, e) => { if (e.Button == MouseButtons.Left && Expand != null) Expand(); };
            c.MouseWheel += (s, e) => { if (Surface != null) ZoomAt(Surface.PointToClient(c.PointToScreen(e.Location)), e.Delta > 0 ? 1.25f : 1 / 1.25f); };
        }

        Rectangle VideoArea(Size picture)
        {
            var r = Rectangle.Inflate(ClientRectangle, -2, -2);
            if (Fill || picture.IsEmpty || r.Width < 1 || r.Height < 1) return r;
            double k = Math.Min((double)r.Width / picture.Width, (double)r.Height / picture.Height);
            int w = (int)(picture.Width * k), h = (int)(picture.Height * k);
            return new Rectangle(r.X + (r.Width - w) / 2, r.Y + (r.Height - h) / 2, w, h);
        }
        public void Place()
        {
            if (Surface != null)
            {
                var r = VideoArea(Player == null ? Size.Empty : Player.Picture);
                if (Surface.Bounds != r) { Surface.Bounds = r; stale = 2; }
            }
            PlaceChip();
        }
        void PlaceChip() { chip.Location = new Point(Theme.S(8), Math.Max(0, Height - chip.PreferredHeight - Theme.S(8))); }
        protected override void OnResize(EventArgs e) { base.OnResize(e); Place(); }

        // --- Enquadramento ---
        public void SetView(RectangleF v)
        {
            float w = Math.Max(1 / MaxZoom, Math.Min(1, v.Width));
            View = new RectangleF(Math.Max(0, Math.Min(1 - w, v.X)), Math.Max(0, Math.Min(1 - w, v.Y)), w, w);
            ApplyView();
            if (ViewChanged != null) ViewChanged();
        }
        // O componente de vídeo mostra preto depois que a área muda de tamanho, até receber a região de novo.
        protected void Settle() { if (stale > 0 && --stale == 0) ApplyView(); }
        public void ApplyView() { if (Player != null) Player.Region(View); }
        public void ResetView() { SetView(Whole); }
        public void ZoomBy(float factor) { if (Surface != null) ZoomAt(new Point(Surface.Width / 2, Surface.Height / 2), factor); }
        void ZoomAt(Point p, float factor)
        {
            float w = Math.Max(1 / MaxZoom, Math.Min(1, View.Width / factor));
            float fx = Math.Max(0, Math.Min(1, (float)p.X / Math.Max(1, Surface.Width))), fy = Math.Max(0, Math.Min(1, (float)p.Y / Math.Max(1, Surface.Height)));
            SetView(new RectangleF(View.X + fx * (View.Width - w), View.Y + fy * (View.Height - w), w, w));
        }

        void MouseGrab(Control c, MouseEventArgs e)
        {
            if (Picked != null) Picked();
            if (Surface == null || e.Clicks > 1) return;
            start = Surface.PointToClient(c.PointToScreen(e.Location));
            startView = View;
            if (Mark != null) { drag = e.Button == MouseButtons.Left ? 3 : 0; return; }
            if (e.Button == MouseButtons.Left) drag = Zoom > 1.01f && ModifierKeys != Keys.Shift ? 2 : 1;
            else if (e.Button == MouseButtons.Right) drag = 1;
        }
        Rectangle Free(Point p) { return Rectangle.Intersect(Surface.ClientRectangle, Rectangle.FromLTRB(Math.Min(p.X, start.X), Math.Min(p.Y, start.Y), Math.Max(p.X, start.X), Math.Max(p.Y, start.Y))); }
        Rectangle Marked(Point p)
        {
            // Mantém a proporção da área, para a imagem não distorcer.
            int w = Math.Abs(p.X - start.X), h = Math.Abs(p.Y - start.Y);
            double ratio = (double)Surface.Width / Math.Max(1, Surface.Height);
            if (w < h * ratio) w = (int)(h * ratio); else h = (int)(w / ratio);
            return new Rectangle(p.X < start.X ? start.X - w : start.X, p.Y < start.Y ? start.Y - h : start.Y, w, h);
        }
        void MouseDrag(Control c, MouseEventArgs e)
        {
            if (Surface == null) return;
            c.Cursor = Mark != null ? Cursors.Cross : Zoom > 1.01f ? Cursors.SizeAll : Cursors.Default;
            if (drag == 0) return;
            var p = Surface.PointToClient(c.PointToScreen(e.Location));
            if (drag == 2)
            {
                SetView(new RectangleF(startView.X - (float)(p.X - start.X) / Surface.Width * startView.Width, startView.Y - (float)(p.Y - start.Y) / Surface.Height * startView.Height, startView.Width, startView.Width));
                return;
            }
            var r = drag == 3 ? Free(p) : Marked(p);
            bool show = r.Width > Theme.S(12);
            r.Offset(Surface.Location);
            int t = Theme.S(2);
            edges[0].Bounds = new Rectangle(r.X, r.Y, r.Width, t); edges[1].Bounds = new Rectangle(r.X, r.Bottom, r.Width + t, t);
            edges[2].Bounds = new Rectangle(r.X, r.Y, t, r.Height); edges[3].Bounds = new Rectangle(r.Right, r.Y, t, r.Height);
            foreach (var x in edges) x.Visible = show;
        }
        void MouseDrop(Control c, MouseEventArgs e)
        {
            int d = drag;
            drag = 0;
            foreach (var x in edges) x.Visible = false;
            if (d == 3 && Surface != null && Mark != null)
            {
                var q = Free(Surface.PointToClient(c.PointToScreen(e.Location)));
                marked = true;
                Mark(new RectangleF(View.X + (float)q.X / Surface.Width * View.Width, View.Y + (float)q.Y / Surface.Height * View.Height, (float)q.Width / Surface.Width * View.Width, (float)q.Height / Surface.Height * View.Height));
                return;
            }
            if (d != 1 || Surface == null) return;
            var r = Marked(Surface.PointToClient(c.PointToScreen(e.Location)));
            if (r.Width <= Theme.S(12)) return;
            SetView(new RectangleF(View.X + (float)r.X / Surface.Width * View.Width, View.Y + (float)r.Y / Surface.Height * View.Height, (float)r.Width / Surface.Width * View.Width, 0));
        }

        protected void PaintMessage(Graphics g, string title, string text)
        {
            var c = ClientRectangle;
            int mid = c.Height / 2;
            Theme.Write(g, title, Theme.Bold, Color.White, new Rectangle(Theme.S(8), mid - Theme.S(24), c.Width - Theme.S(16), Theme.S(24)), TextFormatFlags.HorizontalCenter);
            Theme.Write(g, text, Theme.Small, Theme.OnBarMuted, new Rectangle(Theme.S(8), mid, c.Width - Theme.S(16), Theme.S(22)), TextFormatFlags.HorizontalCenter);
        }
        protected void PaintFrame(Graphics g)
        {
            if (Selected) using (var p = new Pen(Color.White, 2)) g.DrawRectangle(p, 1, 1, Width - 2, Height - 2);
            else using (var p = new Pen(Color.FromArgb(0x2B, 0x2B, 0x2B))) g.DrawRectangle(p, 0, 0, Width - 1, Height - 1);
        }
    }

    // Um quadro da grade ao vivo.
    public class LiveTile : VideoBox
    {
        public Session Session;
        public int Channel = -1;
        public bool Large;       // sozinho na tela: usa a imagem principal
        public bool Active;      // visível agora
        LiveStream current, pending;
        Panel pendingSurface;
        DateTime retryAt;
        int fails;

        public string Cam { get { return Session == null ? "" : Session.Device.Id + ":" + Channel; } }
        public bool Empty { get { return Session == null; } }
        public override Player Player { get { return current == null ? null : current.Player; } }
        public bool HasVideo { get { return current != null; } }

        public void Assign(Session s, int channel)
        {
            if (s == Session && channel == Channel) return;
            Release();
            Session = s;
            Channel = channel;
            View = new RectangleF(0, 0, 1, 1);
            retryAt = DateTime.MinValue;
            fails = 0;
            Chip = s == null ? "" : s.Device.ChannelName(channel);
            Invalidate();
            Tick();
        }
        void Drop(LiveStream s, Panel p) { if (s != null) s.Close(() => p.Dispose()); }
        public void Release()
        {
            Drop(pending, pendingSurface);
            pending = null; pendingSurface = null;
            Drop(current, Surface);
            current = null;
            ShowSurface(null);
        }

        // Chamado várias vezes por segundo: abre, troca de qualidade e recupera sozinho.
        public void Tick()
        {
            Settle();
            if (Session == null) return;
            if (!Active || Session.State != Link.Online)
            {
                fails = 0;
                if (current != null || pending != null) Release();
                return;
            }
            bool main = Large || Zoom > 1.5f;
            if (pending != null)
            {
                if (pending.Failed || pending.Main != main && current != null || (DateTime.UtcNow - pending.LastData).TotalSeconds > 12)
                {
                    if (pending.Failed || current == null) retryAt = DateTime.UtcNow.AddSeconds(Math.Min(300, 5 << Math.Min(6, fails++)));   // cada vez mais espaçado
                    Drop(pending, pendingSurface);
                    pending = null; pendingSurface = null;
                    Invalidate();
                }
                else if (!pending.Player.Picture.IsEmpty)
                {
                    // Só troca quando a imagem nova já está pronta: a tela nunca fica preta.
                    var old = current;
                    var oldSurface = Surface;
                    current = pending;
                    fails = 0;
                    ShowSurface(pendingSurface);
                    pending = null; pendingSurface = null;
                    ApplyView();
                    Chip = Session.Device.ChannelName(Channel);
                    Drop(old, oldSurface);
                }
                return;
            }
            if (current != null && (DateTime.UtcNow - current.LastData).TotalSeconds > 12)
            {
                Drop(current, Surface);
                current = null;
                ShowSurface(null);
            }
            if ((current == null || current.Main != main) && DateTime.UtcNow >= retryAt)
            {
                pendingSurface = NewSurface();
                pending = new LiveStream(Session, Channel, main, pendingSurface.Handle);
            }
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            e.Graphics.Clear(Color.Black);
            if (current == null)
            {
                if (Session == null) PaintMessage(e.Graphics, "", "Escolha uma câmera na lista");
                else PaintMessage(e.Graphics, Session.Device.ChannelName(Channel), Session.State == Link.Online ? (retryAt > DateTime.UtcNow ? "Sem imagem. Tentando de novo" : "Abrindo…") : Session.State == Link.Failed ? Session.Error : "Conectando…");
            }
            PaintFrame(e.Graphics);
        }
    }

    public class LiveGrid : Panel
    {
        public readonly List<LiveTile> Tiles = new List<LiveTile>();
        readonly Stack<LiveTile> spare = new Stack<LiveTile>();
        public LiveTile Selected;
        public LiveTile Big;
        public bool Live = true, Fill = true;
        public int Side = 2;
        public event Action Changed;
        public Action<LiveTile, string> Dropped;

        public LiveGrid() { BackColor = Color.Black; DoubleBuffered = true; }

        public void SetSide(int n)
        {
            Side = n;
            Big = null;
            while (Tiles.Count < n * n)
            {
                if (spare.Count > 0) { Tiles.Add(spare.Pop()); continue; }
                var t = new LiveTile { Fill = Fill, AllowDrop = true };
                t.Picked += () => Select(t);
                t.Expand += () => Toggle(t);
                t.ViewChanged += Notify;
                t.DragEnter += (s, e) => e.Effect = e.Data.GetDataPresent(DataFormats.StringFormat) ? DragDropEffects.Copy : DragDropEffects.None;
                t.DragDrop += (s, e) => Dropped(t, (string)e.Data.GetData(DataFormats.StringFormat));
                Tiles.Add(t);
                Controls.Add(t);
            }
            while (Tiles.Count > n * n)
            {
                var t = Tiles[Tiles.Count - 1];
                Tiles.RemoveAt(Tiles.Count - 1);
                if (Selected == t) Selected = null;
                t.Assign(null, -1);
                // Fica guardado: o vídeo dele ainda pode estar fechando em segundo plano.
                t.Visible = false;
                spare.Push(t);
            }
            if (Selected == null) Select(Tiles[0]);
            Arrange();
        }
        void Notify() { if (Changed != null) Changed(); }
        public void Select(LiveTile t)
        {
            Selected = t;
            foreach (var x in Tiles) x.Selected = x == t && Tiles.Count > 1;
            Notify();
        }
        public void Toggle(LiveTile t)
        {
            if (t.Empty && Big == null || Side == 1) return;
            Big = Big == null ? t : null;
            Select(t);
            Arrange();
        }
        public void Arrange()
        {
            if (Width < 10 || Height < 10) return;
            SuspendLayout();
            for (int i = 0; i < Tiles.Count; i++)
            {
                var t = Tiles[i];
                int c = i % Side, r = i / Side;
                bool shown = Big == null || Big == t;
                t.Bounds = Big == t ? ClientRectangle : Rectangle.FromLTRB(Width * c / Side, Height * r / Side, Width * (c + 1) / Side, Height * (r + 1) / Side);
                t.Large = Side == 1 || Big == t;
                t.Active = Live;   // as escondidas continuam abertas: voltar para a grade é instantâneo
                t.Visible = shown;
            }
            ResumeLayout();
            Notify();
        }
        protected override void OnResize(EventArgs e) { base.OnResize(e); Arrange(); }
        public void Tick() { foreach (var t in Tiles.ToArray()) t.Tick(); }
        public void SetFill(bool fill) { Fill = fill; foreach (var t in Tiles) { t.Fill = fill; t.Place(); } }
    }

    // Um quadro das gravações, ou de um arquivo.
    public class ReplayBox : VideoBox
    {
        public Playback Video;
        string title = "", cover = "";
        bool sized;
        public string Title { get { return title; } set { title = value; Chip = value; Invalidate(); } }
        public override Player Player { get { return Video == null ? null : Video.Player; } }

        public void Open(Func<IntPtr, Playback> create, string title)
        {
            CloseVideo();
            var p = NewSurface();
            View = new RectangleF(0, 0, 1, 1);
            Video = create(p.Handle);
            sized = false;
            ShowSurface(p);
            Title = title;
            Cover("");
            ResetView();
        }
        public void CloseVideo()
        {
            if (Video != null) { var p = Surface; Video.Close(() => p.Dispose()); }
            Video = null;
            ShowSurface(null);
        }
        // Esconde a imagem e mostra um aviso no lugar.
        public void Cover(string why)
        {
            if (cover == why) return;
            cover = why;
            if (Surface != null) { Surface.Visible = why == ""; if (why == "") ApplyView(); }
            Invalidate();
        }
        public void Tick()
        {
            if (Video == null) return;
            Video.Settle();
            bool ok = !Player.Picture.IsEmpty;
            // Cada salto reabre o vídeo, então o enquadramento é aplicado de novo.
            if (ok && !sized) { Place(); ApplyView(); }
            sized = ok;
            Settle();
        }
        protected override void OnPaint(PaintEventArgs e)
        {
            e.Graphics.Clear(Color.Black);
            if (cover != "") PaintMessage(e.Graphics, Title, cover);
            if (Selected) PaintFrame(e.Graphics);
        }
    }
}

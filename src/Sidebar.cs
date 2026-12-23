// Lista de gravadores e câmeras.
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;

namespace PrimeCameras
{
    public class CamList : Base
    {
        class Item { public Session S; public int Ch = -1; public Rectangle R; }
        public List<Session> Sessions = new List<Session>();
        public HashSet<string> OnScreen = new HashSet<string>();
        public string Current = "";
        public List<string> Closed = new List<string>();
        string filter = "";
        List<Item> items = new List<Item>();
        int scroll, height, hot = -1;
        Point down;
        Item grabbed;
        public bool Multi;              // nas gravações: Shift ou o "+" soma câmeras
        public event Action<Session, int> Cam, CamOpen, Join;
        public event Action<Session> All, Fix, Toggled;
        public event Action<Session, Point> MenuFor;

        public string Filter { set { filter = value.Trim().ToLowerInvariant(); scroll = 0; Rebuild(); } }
        public void Rebuild()
        {
            var list = new List<Item>();
            int y = 0, head = Theme.S(44), row = Theme.S(32);
            foreach (var s in Sessions)
            {
                var cams = Enumerable.Range(0, s.Device.Channels.Count).Where(i => filter == "" || (s.Device.Name + " " + s.Device.ChannelName(i)).ToLowerInvariant().Contains(filter)).ToList();
                if (filter != "" && cams.Count == 0) continue;
                list.Add(new Item { S = s, R = new Rectangle(0, y, Width, head) });
                y += head;
                if (filter == "" && Closed.Contains(s.Device.Id)) continue;
                foreach (var c in cams) { list.Add(new Item { S = s, Ch = c, R = new Rectangle(0, y, Width, row) }); y += row; }
                y += Theme.S(8);
            }
            items = list;
            height = y;
            scroll = Math.Max(0, Math.Min(scroll, height - Height));
            Invalidate();
        }
        protected override void OnResize(EventArgs e) { base.OnResize(e); Rebuild(); }
        protected override void OnMouseWheel(MouseEventArgs e) { scroll = Math.Max(0, Math.Min(Math.Max(0, height - Height), scroll - e.Delta / 120 * Theme.S(64))); Invalidate(); }
        int At(Point p) { return items.FindIndex(i => i.R.Contains(p.X, p.Y + scroll)); }
        int AllWidth { get { return Theme.S(72); } }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            int h = At(e.Location);
            if (h != hot) { hot = h; Invalidate(); }
            if (grabbed != null && grabbed.Ch >= 0 && e.Button == MouseButtons.Left && Math.Abs(e.X - down.X) + Math.Abs(e.Y - down.Y) > Theme.S(10))
            {
                var g = grabbed;
                grabbed = null;
                DoDragDrop(g.S.Device.Id + ":" + g.Ch, DragDropEffects.Copy);
            }
            base.OnMouseMove(e);
        }
        protected override void OnMouseLeave(EventArgs e) { hot = -1; base.OnMouseLeave(e); }
        protected override void OnMouseDown(MouseEventArgs e) { base.OnMouseDown(e); down = e.Location; int i = At(e.Location); grabbed = i < 0 ? null : items[i]; }
        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);
            var it = grabbed;
            grabbed = null;
            int i = At(e.Location);
            if (it == null || i < 0 || items[i] != it) return;
            if (e.Button == MouseButtons.Right) { if (MenuFor != null) MenuFor(it.S, e.Location); return; }
            if (e.Button != MouseButtons.Left) return;
            if (it.Ch >= 0)
            {
                bool join = Multi && ((ModifierKeys & (Keys.Shift | Keys.Control)) != 0 || e.X > Width - Theme.S(44));
                var act = join ? Join : Cam;
                if (act != null) act(it.S, it.Ch);
                return;
            }
            if (it.S.State == Link.Failed) { if (Fix != null) Fix(it.S); return; }
            if (e.X > Width - AllWidth && it.S.Device.Channels.Count > 0) { if (All != null) All(it.S); return; }
            if (!Closed.Remove(it.S.Device.Id)) Closed.Add(it.S.Device.Id);
            Rebuild();
            if (Toggled != null) Toggled(it.S);
        }
        protected override void OnMouseDoubleClick(MouseEventArgs e)
        {
            int i = At(e.Location);
            if (e.Button == MouseButtons.Left && i >= 0 && items[i].Ch >= 0 && CamOpen != null) CamOpen(items[i].S, items[i].Ch);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.Clear(Theme.Bg);
            for (int i = 0; i < items.Count; i++)
            {
                var it = items[i];
                var r = it.R;
                r.Y -= scroll;
                if (r.Bottom < 0 || r.Y > Height) continue;
                if (it.Ch < 0) PaintDevice(g, it, r, i == hot); else PaintCam(g, it, r, i == hot);
            }
            if (height > Height)
            {
                float h = Math.Max(Theme.S(24), (float)Height * Height / height), y = (float)scroll / (height - Height) * (Height - h);
                if (Hover) Theme.FillRound(g, Theme.FillHover, new RectangleF(Width - Theme.S(6), y, Theme.S(4), h), Theme.S(2));
            }
        }
        void PaintDevice(Graphics g, Item it, Rectangle r, bool hover)
        {
            var s = it.S;
            bool shut = filter == "" && Closed.Contains(s.Device.Id);
            using (var p = new Pen(Theme.Rule)) if (r.Y + scroll > 0) g.DrawLine(p, Theme.S(16), r.Y, r.Right - Theme.S(12), r.Y);
            Theme.Write(g, shut ? Glyph.Right : Glyph.Down, IconSmall, Theme.Muted, new Rectangle(Theme.S(14), r.Y, Theme.S(18), r.Height), TextFormatFlags.NoPadding);
            string side = s.State == Link.Online ? (hover ? "Ver todas" : s.Device.Channels.Count.ToString()) : s.State == Link.Failed ? (hover ? "Resolver" : "") : "…";
            int w = side == "" ? 0 : AllWidth;
            bool failed = s.State == Link.Failed;
            int x = Theme.S(36);
            var name = new Rectangle(x, r.Y + (failed ? Theme.S(5) : 0), r.Width - x - w - Theme.S(8), failed ? Theme.S(19) : r.Height);
            Theme.Write(g, s.Device.Name, Theme.Bold, failed ? Theme.Muted : Theme.Text, name, TextFormatFlags.NoPadding);
            if (failed) Theme.Write(g, s.Error, Theme.Small, Theme.Text, new Rectangle(x, r.Y + Theme.S(23), r.Width - x - (hover ? w : Theme.S(8)), Theme.S(17)), TextFormatFlags.NoPadding);
            Theme.Write(g, side, hover ? Theme.SmallBold : Theme.Small, hover ? Theme.Text : Theme.Muted, new Rectangle(r.Right - w - Theme.S(4), r.Y, w - Theme.S(10), r.Height), TextFormatFlags.Right | TextFormatFlags.NoPadding);
        }
        static readonly Font IconSmall = new Font("Segoe MDL2 Assets", Theme.S(10), GraphicsUnit.Pixel);
        void PaintCam(Graphics g, Item it, Rectangle r, bool hover)
        {
            var id = it.S.Device.Id + ":" + it.Ch;
            bool cur = id == Current;
            var box = new Rectangle(Theme.S(12), r.Y + 1, r.Width - Theme.S(24), r.Height - 2);
            if (cur) Theme.FillRound(g, Theme.Ink, box, Theme.S(8));
            else if (hover) Theme.FillRound(g, Theme.Fill, box, Theme.S(8));
            bool on = it.S.State == Link.Online;
            if (OnScreen.Contains(id)) { g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias; using (var b = new SolidBrush(cur ? Theme.OnInk : Theme.Ink)) g.FillEllipse(b, box.X + Theme.S(11), r.Y + r.Height / 2f - Theme.S(3), Theme.S(6), Theme.S(6)); }
            Theme.Write(g, it.S.Device.ChannelName(it.Ch), Theme.Body, cur ? Theme.OnInk : on ? Theme.Text : Theme.Muted, new Rectangle(box.X + Theme.S(24), r.Y, box.Width - Theme.S(Multi ? 54 : 30), r.Height), TextFormatFlags.NoPadding);
            if (Multi && (hover || OnScreen.Contains(id))) Theme.Write(g, OnScreen.Contains(id) ? Glyph.Check : Glyph.Add, IconSmall, cur ? Theme.OnInk : Theme.Text, new Rectangle(box.Right - Theme.S(30), r.Y, Theme.S(24), r.Height), TextFormatFlags.HorizontalCenter | TextFormatFlags.NoPadding);
        }
    }
}

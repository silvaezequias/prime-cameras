// Identidade visual do NextApps (cores do base.css) e os controles desenhados com ela.
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Linq;
using System.Windows.Forms;
using Microsoft.Win32;

namespace PrimeCameras
{
    public static class Theme
    {
        public static bool Dark;
        public static Color Bg, Panel, Fill, FillHover, Line, Rule, Text, Muted, Ink, InkHover, OnInk;
        public static readonly Color Bar = Color.Black, OnBar = Color.White, OnBarMuted = Hex(0xABABAB), BarHover = Hex(0x2B2B2B);
        public static Font Body, Bold, Small, SmallBold, H1, H2, Icons, IconsBig;
        static float scale = 1;

        public static void Load()
        {
            object light = Registry.GetValue(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize", "AppsUseLightTheme", 1);
            Dark = light is int && (int)light == 0;
            var forced = Environment.GetEnvironmentVariable("PRIMECAMERAS_TEMA");
            if (forced != null) Dark = forced == "escuro";
            Bg = Pick(0xFFFFFF, 0x000000); Panel = Pick(0xFFFFFF, 0x141414); Fill = Pick(0xF3F3F3, 0x242424); FillHover = Pick(0xE6E6E6, 0x333333);
            Line = Pick(0xE2E2E2, 0x333333); Rule = Pick(0xDCDCDC, 0x2B2B2B); Text = Pick(0x000000, 0xFFFFFF); Muted = Pick(0x5E5E5E, 0xABABAB);
            Ink = Pick(0x000000, 0xFFFFFF); InkHover = Pick(0x333333, 0xDEDEDE); OnInk = Pick(0xFFFFFF, 0x000000);
            using (var g = Graphics.FromHwnd(IntPtr.Zero)) scale = g.DpiX / 96f;
            Body = Px("Segoe UI", 14); Bold = Px("Segoe UI Semibold", 14); Small = Px("Segoe UI", 12); SmallBold = Px("Segoe UI Semibold", 12);
            H1 = Px("Segoe UI", 18, FontStyle.Bold); H2 = Px("Segoe UI", 24, FontStyle.Bold); Icons = Px("Segoe MDL2 Assets", 15); IconsBig = Px("Segoe MDL2 Assets", 19);
        }
        static Font Px(string name, int px, FontStyle style = FontStyle.Regular) { return new Font(name, px * scale, style, GraphicsUnit.Pixel); }
        static Color Pick(int light, int dark) { return Hex(Dark ? dark : light); }
        static Color Hex(int v) { return Color.FromArgb(255, (v >> 16) & 255, (v >> 8) & 255, v & 255); }
        public static int S(int px) { return (int)Math.Round(px * scale); }

        public static GraphicsPath Round(RectangleF r, float radius)
        {
            var p = new GraphicsPath();
            float d = Math.Min(radius * 2, Math.Min(r.Width, r.Height));
            p.AddArc(r.X, r.Y, d, d, 180, 90);
            p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
            p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
            p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
            p.CloseFigure();
            return p;
        }
        public static void FillRound(Graphics g, Color c, RectangleF r, float radius)
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            using (var p = Round(r, radius)) using (var b = new SolidBrush(c)) g.FillPath(b, p);
        }
        public static void Write(Graphics g, string s, Font f, Color c, Rectangle r, TextFormatFlags extra = TextFormatFlags.Default)
        {
            TextRenderer.DrawText(g, s, f, r, c, TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine | extra);
        }
        public static void DarkFrame(Form f)
        {
            int on = 1;
            if (Win.DwmSetWindowAttribute(f.Handle, 20, ref on, 4) != 0) Win.DwmSetWindowAttribute(f.Handle, 19, ref on, 4);
        }
    }

    // Ícones da fonte Segoe MDL2 Assets, que já vem no Windows 10 e 11.
    public static class Glyph
    {
        public const string Play = "\uE768", Pause = "\uE769", Volume = "\uE767", Mute = "\uE74F", Camera = "\uE722", Full = "\uE740", ExitFull = "\uE73F", Add = "\uE710",
            More = "\uE712", Close = "\uE8BB", Min = "\uE921", Max = "\uE922", Restore = "\uE923", Search = "\uE721", Open = "\uE8E5", Cut = "\uE8C6", Next = "\uE76C", Prev = "\uE76B",
            Down = "\uE70D", Right = "\uE76C", Up = "\uE70E", Left = "\uE76B", ZoomIn = "\uE8A3", ZoomOut = "\uE71F", Pin = "\uE718", Move = "\uE7AD", Step = "\uE893", Delete = "\uE74D", Fit = "\uE9A6", Refresh = "\uE72C", Folder = "\uE838", Download = "\uE896";
    }

    public class Base : Control
    {
        protected bool Hover, Down;
        public Base() { SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true); }
        protected override void OnMouseEnter(EventArgs e) { Hover = true; Invalidate(); base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { Hover = false; Invalidate(); base.OnMouseLeave(e); }
        protected override void OnMouseDown(MouseEventArgs e) { Down = true; Invalidate(); base.OnMouseDown(e); }
        protected override void OnMouseUp(MouseEventArgs e) { Down = false; Invalidate(); base.OnMouseUp(e); }
        protected override void OnEnabledChanged(EventArgs e) { Invalidate(); base.OnEnabledChanged(e); }
        protected override void OnGotFocus(EventArgs e) { Invalidate(); base.OnGotFocus(e); }
        protected override void OnLostFocus(EventArgs e) { Invalidate(); base.OnLostFocus(e); }
    }

    public class Btn : Base
    {
        static readonly ToolTip tips = new ToolTip { InitialDelay = 350, ReshowDelay = 80 };
        string icon = "";
        bool on;
        public bool Primary, OnBar;
        public Btn(string text, string icon, string tip, Action click)
        {
            Text = text; this.icon = icon ?? "";
            Height = Theme.S(36);
            if (tip != null) { tips.SetToolTip(this, tip); AccessibleName = tip; }
            if (click != null) Click += (s, e) => click();
            SetStyle(ControlStyles.Selectable, true);
            Fit();
        }
        public string Icon { get { return icon; } set { if (icon != value) { icon = value; Invalidate(); } } }
        public bool On { get { return on; } set { if (on != value) { on = value; Invalidate(); } } }
        public void Label(string s) { if (Text != s) { Text = s; Fit(); Invalidate(); if (Parent != null) Parent.PerformLayout(); } }
        void Fit()
        {
            int w = Text == "" ? 0 : TextRenderer.MeasureText(Text, Theme.Bold, Size.Empty, TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix).Width;
            Width = Text == "" ? Theme.S(38) : w + Theme.S(28) + (icon == "" ? 0 : Theme.S(23));
        }
        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            bool ink = Primary || on;
            Color back = OnBar ? (on ? Theme.OnBar : Hover && Enabled ? Theme.BarHover : Theme.Bar) : ink ? (Hover && Enabled ? Theme.InkHover : Theme.Ink) : Hover && Enabled ? Theme.FillHover : Theme.Fill;
            Color fore = OnBar ? (on ? Theme.Bar : Theme.OnBar) : ink ? Theme.OnInk : Theme.Text;
            if (!Enabled) { fore = Theme.Muted; if (!OnBar) back = Theme.Fill; }
            g.Clear(OnBar ? Theme.Bar : Parent.BackColor);
            var r = new RectangleF(0, 0, Width, Height);
            Theme.FillRound(g, back, r, Theme.S(8));
            if (Focused && ShowFocusCues) using (var p = new Pen(fore, 1)) using (var path = Theme.Round(new RectangleF(2.5f, 2.5f, Width - 5, Height - 5), Theme.S(6))) g.DrawPath(p, path);
            var area = ClientRectangle;
            if (Text == "") { Theme.Write(g, icon, Theme.Icons, fore, area, TextFormatFlags.HorizontalCenter | TextFormatFlags.NoPadding); return; }
            if (icon != "")
            {
                Theme.Write(g, icon, Theme.Icons, fore, new Rectangle(Theme.S(12), 0, Theme.S(20), Height), TextFormatFlags.NoPadding);
                area = new Rectangle(Theme.S(36), 0, Width - Theme.S(36), Height);
                Theme.Write(g, Text, Theme.Bold, fore, area, TextFormatFlags.NoPadding);
            }
            else Theme.Write(g, Text, Theme.Bold, fore, area, TextFormatFlags.HorizontalCenter | TextFormatFlags.NoPadding);
        }
        protected override void OnKeyDown(KeyEventArgs e) { if (e.KeyCode == Keys.Enter || e.KeyCode == Keys.Space) { OnClick(EventArgs.Empty); e.Handled = true; } base.OnKeyDown(e); }
    }

    // Grupo de opções, igual ao ".segment" do NextApps.
    public class Segmented : Base
    {
        readonly string[] items;
        int[] edges;
        int index, hot = -1;
        public bool OnBar;
        public event Action<int> Picked;
        public Segmented(params string[] items)
        {
            this.items = items;
            Height = Theme.S(36);
            edges = new int[items.Length + 1];
            for (int i = 0; i < items.Length; i++) edges[i + 1] = edges[i] + Math.Max(Theme.S(36), TextRenderer.MeasureText(items[i], Theme.Bold, Size.Empty, TextFormatFlags.NoPadding).Width + Theme.S(22));
            Width = edges[items.Length];
        }
        public int Index { get { return index; } set { if (index != value) { index = value; Invalidate(); } } }
        int At(int x) { for (int i = 0; i < items.Length; i++) if (x < edges[i + 1]) return i; return -1; }
        protected override void OnMouseMove(MouseEventArgs e) { int h = At(e.X); if (h != hot) { hot = h; Invalidate(); } base.OnMouseMove(e); }
        protected override void OnMouseLeave(EventArgs e) { hot = -1; base.OnMouseLeave(e); }
        protected override void OnMouseDown(MouseEventArgs e)
        {
            int i = At(e.X);
            if (e.Button == MouseButtons.Left && i >= 0) { Index = i; if (Picked != null) Picked(i); }
            base.OnMouseDown(e);
        }
        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.Clear(OnBar ? Theme.Bar : Parent.BackColor);
            Theme.FillRound(g, OnBar ? Theme.BarHover : Theme.Fill, new RectangleF(0, 0, Width, Height), Theme.S(8));
            for (int i = 0; i < items.Length; i++)
            {
                var r = new Rectangle(edges[i], 0, edges[i + 1] - edges[i], Height);
                bool sel = i == index && Enabled;
                if (sel) Theme.FillRound(g, OnBar ? Theme.OnBar : Theme.Ink, r, Theme.S(8));
                else if (i == hot && !OnBar) Theme.FillRound(g, Theme.FillHover, r, Theme.S(8));
                Color c = sel ? (OnBar ? Theme.Bar : Theme.OnInk) : i == hot ? (OnBar ? Theme.OnBar : Theme.Text) : OnBar ? Theme.OnBarMuted : Theme.Muted;
                Theme.Write(g, items[i], Theme.Bold, c, r, TextFormatFlags.HorizontalCenter | TextFormatFlags.NoPadding);
            }
        }
    }

    public class Field : Base
    {
        public readonly TextBox Box = new TextBox();
        readonly string glyph;
        public Field(string hint, bool password, string glyph = "")
        {
            this.glyph = glyph;
            Height = Theme.S(40);
            Box.BorderStyle = BorderStyle.None;
            Box.Font = Theme.Body;
            Box.BackColor = Theme.Fill;
            Box.ForeColor = Theme.Text;
            Box.UseSystemPasswordChar = password;
            Box.GotFocus += (s, e) => { Box.BackColor = BackColor = Theme.Panel; Invalidate(); };
            Box.LostFocus += (s, e) => { Box.BackColor = Theme.Fill; Invalidate(); };
            Box.HandleCreated += (s, e) => Win.SendMessage(Box.Handle, 0x1501, (IntPtr)1, hint);
            Controls.Add(Box);
        }
        public override string Text { get { return Box.Text; } set { Box.Text = value; } }
        protected override void OnLayout(LayoutEventArgs e) { int x = Theme.S(glyph == "" ? 12 : 34); Box.SetBounds(x, (Height - Box.PreferredHeight) / 2, Width - x - Theme.S(12), Box.PreferredHeight); }
        protected override void OnMouseDown(MouseEventArgs e) { Box.Focus(); }
        protected override void OnPaint(PaintEventArgs e)
        {
            e.Graphics.Clear(Parent.BackColor);
            Theme.FillRound(e.Graphics, Box.Focused ? Theme.Ink : Theme.Fill, new RectangleF(0, 0, Width, Height), Theme.S(8));
            if (Box.Focused) Theme.FillRound(e.Graphics, Theme.Panel, new RectangleF(2, 2, Width - 4, Height - 4), Theme.S(6));
            if (glyph != "") Theme.Write(e.Graphics, glyph, Theme.Icons, Theme.Muted, new Rectangle(Theme.S(11), 0, Theme.S(20), Height), TextFormatFlags.NoPadding);
        }
    }

    // Linha com itens à esquerda e à direita. O que não couber some, do último para o primeiro.
    public class Row : Panel
    {
        readonly List<Control> left = new List<Control>(), right = new List<Control>(), hidden = new List<Control>();
        public int Gap = Theme.S(8), Pad = Theme.S(16);
        public Row() { DoubleBuffered = true; BackColor = Theme.Bg; }
        public new T Left<T>(T c) where T : Control { left.Add(c); Controls.Add(c); return c; }
        public new T Right<T>(T c) where T : Control { right.Add(c); Controls.Add(c); return c; }
        public void Show(Control c, bool visible)
        {
            if (visible == !hidden.Contains(c)) return;
            if (visible) hidden.Remove(c); else hidden.Add(c);
            PerformLayout();
        }
        protected override void OnLayout(LayoutEventArgs e)
        {
            base.OnLayout(e);
            int r = Width - Pad, l = Pad;
            foreach (var c in right)
            {
                bool ok = !hidden.Contains(c) && r - c.Width >= Pad;
                c.Visible = ok;
                if (ok) { c.Location = new Point(r - c.Width, (Height - c.Height) / 2); r -= c.Width + Gap; }
            }
            foreach (var c in left)
            {
                bool ok = !hidden.Contains(c) && l + c.Width <= r;
                c.Visible = ok;
                if (ok) { c.Location = new Point(l, (Height - c.Height) / 2); l += c.Width + Gap; }
            }
        }
    }

    public class Popup : ToolStripDropDown
    {
        public Popup(Control content)
        {
            Padding = Margin = Padding.Empty;
            BackColor = Theme.Panel;
            DropShadowEnabled = true;
            Items.Add(new ToolStripControlHost(content) { Margin = Padding.Empty, Padding = Padding.Empty, AutoSize = false, Size = content.Size });
        }
        public void Above(Control c) { Show(c, new Point(0, -Items[0].Height - Theme.S(8))); }
    }

    public class MenuColors : ProfessionalColorTable
    {
        public override Color ToolStripDropDownBackground { get { return Theme.Panel; } }
        public override Color ImageMarginGradientBegin { get { return Theme.Panel; } }
        public override Color ImageMarginGradientMiddle { get { return Theme.Panel; } }
        public override Color ImageMarginGradientEnd { get { return Theme.Panel; } }
        public override Color MenuBorder { get { return Theme.Line; } }
        public override Color MenuItemBorder { get { return Theme.Fill; } }
        public override Color MenuItemSelected { get { return Theme.Fill; } }
        public override Color SeparatorDark { get { return Theme.Rule; } }
    }
    public static class Menus
    {
        public static ContextMenuStrip New(params object[] textAndAction)
        {
            var m = new ContextMenuStrip { Renderer = new ToolStripProfessionalRenderer(new MenuColors()) { RoundedEdges = false }, ShowImageMargin = false, Font = Theme.Body, ForeColor = Theme.Text, BackColor = Theme.Panel };
            for (int i = 0; i + 1 < textAndAction.Length; i += 2)
            {
                var act = (Action)textAndAction[i + 1];
                m.Items.Add(new ToolStripMenuItem((string)textAndAction[i], null, (s, e) => act()) { ForeColor = Theme.Text, Padding = new Padding(4, 5, 4, 5) });
            }
            return m;
        }
    }

    // Linha do tempo do dia: blocos gravados, posição atual e trecho marcado para recorte.
    public class Timeline : Base
    {
        public DateTime Origin = DateTime.Today;
        public double Total = 86400;
        public List<Segment> Segments = new List<Segment>();
        public DateTime Now;
        public bool Cutting;
        public DateTime CutA, CutB;
        public string Message = "";
        public event Action<DateTime> Seek;
        public event Action CutChanged;
        double from, span = 86400;
        int mouse = -1;
        int drag;   // 1 = posição, 2 e 3 = início e fim do recorte, 4 = rolar
        double grab;
        DateTime preview;

        public Timeline() { Height = Theme.S(62); Now = DateTime.Today; }
        public void Range(DateTime origin, double total) { Origin = origin; Total = Math.Max(1, total); from = 0; span = Total; Invalidate(); }
        public void Focus(DateTime t, double seconds)
        {
            span = Math.Min(Total, seconds);
            from = Clamp((t - Origin).TotalSeconds - span / 2);
            Invalidate();
        }
        double Clamp(double f) { return Math.Max(0, Math.Min(Total - span, f)); }
        float X(DateTime t) { return (float)(((t - Origin).TotalSeconds - from) / span * Width); }
        DateTime T(int x) { return Origin.AddSeconds(Math.Max(0, Math.Min(Total - 1, from + (double)x / Math.Max(1, Width) * span))); }
        public void Follow(DateTime t)
        {
            Now = t;
            double p = (t - Origin).TotalSeconds;
            if (drag == 0 && span < Total && (p > from + span * 0.95 || p < from)) from = Clamp(p - span * 0.1);
            Invalidate();
        }
        protected override void OnMouseWheel(MouseEventArgs e)
        {
            double at = from + (double)e.X / Width * span;
            span = Math.Max(Math.Min(60, Total), Math.Min(Total, span * (e.Delta > 0 ? 0.7 : 1 / 0.7)));
            from = Clamp(at - (double)e.X / Width * span);
            Invalidate();
        }
        bool Near(DateTime t, int x) { return Math.Abs(X(t) - x) < Theme.S(8); }
        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            if (e.Button != MouseButtons.Left) { drag = 4; grab = from + (double)e.X / Width * span; return; }
            drag = Cutting && Near(CutA, e.X) ? 2 : Cutting && Near(CutB, e.X) ? 3 : 1;
            preview = T(e.X);
            Invalidate();
        }
        protected override void OnMouseMove(MouseEventArgs e)
        {
            mouse = e.X;
            if (drag == 1) preview = T(e.X);
            else if (drag == 2) { CutA = T(e.X); if (CutA > CutB.AddSeconds(-1)) CutA = CutB.AddSeconds(-1); if (CutChanged != null) CutChanged(); }
            else if (drag == 3) { CutB = T(e.X); if (CutB < CutA.AddSeconds(1)) CutB = CutA.AddSeconds(1); if (CutChanged != null) CutChanged(); }
            else if (drag == 4) from = Clamp(grab - (double)e.X / Width * span);
            Pointer(Cutting && (Near(CutA, e.X) || Near(CutB, e.X)));
            Invalidate();
            base.OnMouseMove(e);
        }
        void Pointer(bool resize) { Cursor = resize ? Cursors.SizeWE : Cursors.Hand; }
        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);
            int d = drag;
            drag = 0;
            if (d == 1) { Now = preview; if (Seek != null) Seek(preview); }
            Invalidate();
        }
        protected override void OnMouseLeave(EventArgs e) { mouse = -1; base.OnMouseLeave(e); }

        static readonly int[] steps = { 1, 5, 10, 30, 60, 300, 600, 1800, 3600, 7200, 10800, 21600 };
        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.Clear(Theme.Bg);
            int top = Theme.S(24), h = Theme.S(28);
            using (var b = new SolidBrush(Theme.Fill)) g.FillRectangle(b, 0, top, Width, h);
            using (var normal = new SolidBrush(Theme.Dark ? Color.FromArgb(0x6E, 0x6E, 0x6E) : Color.FromArgb(0xA8, 0xA8, 0xA8)))
            using (var hot = new SolidBrush(Theme.Ink))
                foreach (var s in Segments)
                {
                    float a = Math.Max(0, X(s.Start)), b = Math.Min(Width, X(s.End));
                    if (b < 0 || a > Width) continue;
                    if (s.Event) g.FillRectangle(hot, a, top + h * 0.45f, Math.Max(1, b - a), h * 0.55f + 0.5f);
                    else g.FillRectangle(normal, a, top, Math.Max(1, b - a), h);
                    if (s.Event) g.FillRectangle(normal, a, top, Math.Max(1, b - a), h * 0.45f);
                }
            double min = span / Math.Max(1, Width / Theme.S(76));
            int step = steps.FirstOrDefault(x => x >= min);
            if (step == 0) step = 21600;
            double first = Math.Ceiling((from + Origin.TimeOfDay.TotalSeconds) / step) * step - Origin.TimeOfDay.TotalSeconds;
            using (var p = new Pen(Theme.Rule))
                for (double t = first; t < from + span; t += step)
                {
                    float x = X(Origin.AddSeconds(t));
                    g.DrawLine(p, x, top - Theme.S(4), x, top + h);
                    var r = new Rectangle((int)x + 3, 0, Theme.S(70), top);
                    if (r.Right < Width + Theme.S(24)) Theme.Write(g, Origin.AddSeconds(t).ToString(step < 60 ? "HH:mm:ss" : "HH:mm"), Theme.Small, Theme.Muted, r, TextFormatFlags.NoPadding);
                }
            if (Message != "") Theme.Write(g, Message, Theme.SmallBold, Theme.Text, new Rectangle(0, top, Width, h), TextFormatFlags.HorizontalCenter);
            if (Cutting)
            {
                float a = X(CutA), b = X(CutB);
                using (var br = new SolidBrush(Color.FromArgb(90, Theme.Ink))) g.FillRectangle(br, a, top, b - a, h);
                using (var p = new Pen(Theme.Ink, Theme.S(2))) g.DrawRectangle(p, a, top, b - a, h);
                foreach (var x in new[] { a, b }) Theme.FillRound(g, Theme.Ink, new RectangleF(x - Theme.S(4), top + h / 4f, Theme.S(8), h / 2f), Theme.S(4));
            }
            var now = drag == 1 ? preview : Now;
            Mark(g, X(now), now, top, h, true);
            if (mouse >= 0 && drag == 0) Mark(g, mouse, T(mouse), top, h, false);
        }
        void Mark(Graphics g, float x, DateTime t, int top, int h, bool solid)
        {
            if (x < -1 || x > Width + 1) return;
            var s = t.ToString("HH:mm:ss");
            int w = TextRenderer.MeasureText(s, Theme.SmallBold).Width + Theme.S(6);
            float bx = Math.Max(0, Math.Min(Width - w, x - w / 2f));
            using (var p = new Pen(solid ? Theme.Ink : Theme.Muted, solid ? Theme.S(2) : 1)) g.DrawLine(p, x, Theme.S(20), x, top + h + Theme.S(6));
            var r = new Rectangle((int)bx, 0, w, Theme.S(20));
            Theme.FillRound(g, solid ? Theme.Ink : Theme.FillHover, r, Theme.S(6));
            Theme.Write(g, s, Theme.SmallBold, solid ? Theme.OnInk : Theme.Text, r, TextFormatFlags.HorizontalCenter | TextFormatFlags.NoPadding);
        }
    }
}

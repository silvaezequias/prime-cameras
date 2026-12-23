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
        public const string Play = "\uE768", Pause = "\uE769", Volume = "\uE767", Mute = "\uE74F", Camera = "\uE722", Full = "\uE740", ExitFull = "\uE73F", Add = "\uE710", Check = "\uE73E", Group = "\uF0E2",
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
            for (int i = 0; i < items.Length; i++) edges[i + 1] = edges[i] + Math.Max(Theme.S(36), TextRenderer.MeasureText(items[i], Theme.Bold, Size.Empty, TextFormatFlags.NoPadding).Width + Theme.S(items.Length > 5 ? 14 : 22));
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

    // Linhas do tempo, uma por câmera, na mesma régua: blocos gravados, posição e trecho marcado para baixar.
    // Clique no nome escolhe só aquela câmera; com Shift, soma ou tira. Clique na faixa muda o horário das escolhidas.
    public class Timeline : Base
    {
        public List<Lane> Lanes = new List<Lane>();
        public Lane Main;
        public bool Together = true;
        public double Total = 86400;
        public bool Cutting;
        public double CutFrom, CutTo;      // segundos desde o começo da régua
        public event Action<double> Seek;
        public event Action<Lane, bool> Pick;
        public event Action<Lane> Remove;
        public event Action CutChanged, PickAll, Align;
        double from, span = 86400;
        Point mouse = new Point(-1, -1);
        int drag;   // 1 = posição, 2 e 3 = início e fim do recorte, 4 = rolar
        double grab, preview;
        bool labelDown;

        public Timeline() { Height = Need; }
        bool Many { get { return Lanes.Count > 1; } }
        DateTime Origin { get { return Main != null ? Main.Origin : DateTime.Today; } }
        int Left0 { get { return Many ? Theme.S(188) : 0; } }
        int Wide { get { return Math.Max(1, Width - Left0); } }
        int Top0 { get { return Theme.S(24); } }
        int Pitch { get { return Theme.S(!Many ? 28 : Lanes.Count <= 4 ? 28 : Lanes.Count <= 8 ? 22 : 16); } }
        int Bar { get { return Many ? Pitch - Theme.S(4) : Pitch; } }
        public int Need { get { return Top0 + Math.Max(1, Lanes.Count) * Pitch + Theme.S(10); } }

        public void Range(double total) { Total = Math.Max(1, total); from = 0; span = Total; Invalidate(); }
        public void Focus(double at, double seconds) { span = Math.Min(Total, seconds); from = Clamp(at - span / 2); Invalidate(); }
        double Clamp(double f) { return Math.Max(0, Math.Min(Total - span, f)); }
        float X(double p) { return Left0 + (float)((p - from) / span * Wide); }
        double P(int x) { return Math.Max(0, Math.Min(Total - 1, from + (double)(x - Left0) / Wide * span)); }
        Lane At(int y) { int i = y < Top0 ? -1 : (y - Top0) / Pitch; return i >= 0 && i < Lanes.Count ? Lanes[i] : null; }
        public void Follow()
        {
            if (Main != null && !Cutting && drag == 0 && span < Total) { double p = Main.Offset; if (p > from + span * 0.95 || p < from) from = Clamp(p - span * 0.1); }
            Invalidate();
        }
        protected override void OnMouseWheel(MouseEventArgs e)
        {
            int x = Math.Max(Left0, e.X);
            double at = from + (double)(x - Left0) / Wide * span;
            span = Math.Max(Math.Min(60, Total), Math.Min(Total, span * (e.Delta > 0 ? 0.7 : 1 / 0.7)));
            from = Clamp(at - (double)(x - Left0) / Wide * span);
            Invalidate();
        }
        bool Near(double p, int x) { return Math.Abs(X(p) - x) < Theme.S(8); }
        static bool Adding { get { return (ModifierKeys & (Keys.Shift | Keys.Control)) != 0; } }
        Rectangle Cross(int y) { return new Rectangle(Left0 - Theme.S(30), y, Theme.S(22), Bar); }
        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            if (e.Button != MouseButtons.Left) { if (e.X >= Left0) { drag = 4; grab = from + (double)(e.X - Left0) / Wide * span; } return; }
            var lane = At(e.Y);
            if (e.X < Left0)
            {
                labelDown = true;
                if (lane == null) { if (e.Y < Top0) { if (Lanes.Any(l => !l.Selected)) { if (PickAll != null) PickAll(); } else if (!Together && Align != null) Align(); } }
                else if (e.X >= Cross(0).X && e.X <= Cross(0).Right) { if (Remove != null) Remove(lane); }
                else if (Pick != null) Pick(lane, Adding);
                return;
            }
            drag = Cutting && Near(CutFrom, e.X) ? 2 : Cutting && Near(CutTo, e.X) ? 3 : 1;
            if (drag == 1 && Many && lane != null)
            {
                if (Adding) { drag = 0; if (Pick != null) Pick(lane, true); return; }
                if (!lane.Selected && Pick != null) Pick(lane, false);
            }
            preview = P(e.X);
            Invalidate();
        }
        protected override void OnMouseMove(MouseEventArgs e)
        {
            mouse = e.Location;
            if (drag == 1) preview = P(e.X);
            else if (drag == 2) { CutFrom = Math.Min(P(e.X), CutTo - 1); if (CutChanged != null) CutChanged(); }
            else if (drag == 3) { CutTo = Math.Max(P(e.X), CutFrom + 1); if (CutChanged != null) CutChanged(); }
            else if (drag == 4) from = Clamp(grab - (double)(e.X - Left0) / Wide * span);
            Cursor = Cutting && (Near(CutFrom, e.X) || Near(CutTo, e.X)) ? Cursors.SizeWE : Cursors.Hand;
            Invalidate();
            base.OnMouseMove(e);
        }
        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);
            int d = drag;
            drag = 0;
            if (d == 1 && !labelDown && Seek != null) Seek(preview);
            labelDown = false;
            Invalidate();
        }
        protected override void OnMouseLeave(EventArgs e) { mouse = new Point(-1, -1); base.OnMouseLeave(e); }

        static readonly int[] steps = { 1, 5, 10, 30, 60, 300, 600, 1800, 3600, 7200, 10800, 21600 };
        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.Clear(Theme.Bg);
            int top = Top0, h = Bar, bottom = top + Math.Max(1, Lanes.Count) * Pitch;
            var area = new Rectangle(Left0, 0, Width - Left0, Height);
            g.SetClip(area);
            Color plain = Theme.Dark ? Color.FromArgb(0x6E, 0x6E, 0x6E) : Color.FromArgb(0xA8, 0xA8, 0xA8);
            using (var back = new SolidBrush(Theme.Fill))
                for (int i = 0; i < Math.Max(1, Lanes.Count); i++)
                {
                    int y = top + i * Pitch;
                    g.FillRectangle(back, Left0, y, Wide, h);
                    if (i >= Lanes.Count) break;
                    var lane = Lanes[i];
                    int alpha = lane.Selected ? 255 : 90;
                    using (var normal = new SolidBrush(Color.FromArgb(alpha, plain)))
                    using (var hot = new SolidBrush(Color.FromArgb(alpha, Theme.Ink)))
                        foreach (var s in lane.Segments)
                        {
                            float a = Math.Max(Left0, X((s.Start - lane.Origin).TotalSeconds)), b = Math.Min(Width, X((s.End - lane.Origin).TotalSeconds));
                            if (b < Left0 || a > Width) continue;
                            if (s.Event) { g.FillRectangle(hot, a, y + h * 0.45f, Math.Max(1, b - a), h * 0.55f + 0.5f); g.FillRectangle(normal, a, y, Math.Max(1, b - a), h * 0.45f); }
                            else g.FillRectangle(normal, a, y, Math.Max(1, b - a), h);
                        }
                    if (lane.Message != "") Theme.Write(g, lane.Message, Theme.SmallBold, Theme.Text, new Rectangle(Left0, y, Wide, h), TextFormatFlags.HorizontalCenter);
                }
            Ruler(g, top, bottom);
            if (Cutting)
            {
                float a = X(CutFrom), b = X(CutTo);
                for (int i = 0; i < Lanes.Count; i++)
                    if (Lanes[i].Selected)
                    {
                        using (var br = new SolidBrush(Color.FromArgb(90, Theme.Ink))) g.FillRectangle(br, a, top + i * Pitch, b - a, h);
                        using (var p = new Pen(Theme.Ink, Theme.S(2))) g.DrawRectangle(p, a, top + i * Pitch, b - a, h);
                    }
                float mid = (top + bottom) / 2f;
                foreach (var x in new[] { a, b }) Theme.FillRound(g, Theme.Ink, new RectangleF(x - Theme.S(4), mid - Theme.S(9), Theme.S(8), Theme.S(14)), Theme.S(4));
            }
            // Cada câmera tem o seu ponteiro. Quando andam juntas, vira uma linha só.
            for (int i = 0; i < Lanes.Count; i++)
            {
                var lane = Lanes[i];
                float x = X(drag == 1 && lane.Selected ? preview : lane.Offset);
                if (x < Left0 - 1 || x > Width + 1) continue;
                using (var p = new Pen(lane.Selected ? Theme.Ink : Theme.Muted, Theme.S(2))) g.DrawLine(p, x, i == 0 || lane == Main ? Theme.S(20) : top + i * Pitch - Theme.S(4), x, top + i * Pitch + h + (i == Lanes.Count - 1 ? Theme.S(6) : 0));
            }
            if (Main != null) Mark(g, X(drag == 1 && Main.Selected ? preview : Main.Offset), drag == 1 && Main.Selected ? preview : Main.Offset, true);
            if (mouse.X >= Left0 && drag == 0) { using (var p = new Pen(Theme.Muted)) g.DrawLine(p, mouse.X, Theme.S(20), mouse.X, bottom + Theme.S(2)); Mark(g, mouse.X, P(mouse.X), false); }
            g.ResetClip();
            if (Many) Labels(g, top, h);
        }
        void Ruler(Graphics g, int top, int bottom)
        {
            double min = span / Math.Max(1, Wide / Theme.S(76));
            int step = steps.FirstOrDefault(x => x >= min);
            if (step == 0) step = 21600;
            double shift = Origin.TimeOfDay.TotalSeconds, first = Math.Ceiling((from + shift) / step) * step - shift;
            using (var p = new Pen(Theme.Rule))
                for (double t = first; t < from + span; t += step)
                {
                    float x = X(t);
                    g.DrawLine(p, x, top - Theme.S(4), x, bottom - Theme.S(Many ? 4 : 0));
                    var r = new Rectangle((int)x + 3, 0, Theme.S(70), top);
                    if (r.Right < Width + Theme.S(24)) Theme.Write(g, Origin.AddSeconds(t).ToString(step < 60 ? "HH:mm:ss" : "HH:mm"), Theme.Small, Theme.Muted, r, TextFormatFlags.NoPadding);
                }
        }
        void Labels(Graphics g, int top, int h)
        {
            bool some = Lanes.Any(l => !l.Selected), over = mouse.Y >= 0 && mouse.Y < top && mouse.X < Left0;
            string head = some ? "Selecionar todas" : !Together ? "Igualar horários" : Lanes.Count + " câmeras juntas";
            bool button = some || !Together;
            var hr = new Rectangle(0, 0, Left0 - Theme.S(8), Theme.S(20));
            if (button) Theme.FillRound(g, over ? Theme.FillHover : Theme.Fill, hr, Theme.S(6));
            Theme.Write(g, head, Theme.SmallBold, button ? Theme.Text : Theme.Muted, new Rectangle(Theme.S(8), 0, hr.Width - Theme.S(12), hr.Height), TextFormatFlags.NoPadding);
            for (int i = 0; i < Lanes.Count; i++)
            {
                var lane = Lanes[i];
                int y = top + i * Pitch;
                bool hot = mouse.X >= 0 && mouse.X < Left0 && At(mouse.Y) == lane;
                var r = new Rectangle(0, y, Left0 - Theme.S(8), h);
                if (lane.Selected) Theme.FillRound(g, Theme.Ink, r, Theme.S(6)); else if (hot) Theme.FillRound(g, Theme.Fill, r, Theme.S(6));
                Color fore = lane.Selected ? Theme.OnInk : Theme.Muted;
                // A hora aparece quando ela não acompanha a principal; o X, com o ponteiro em cima.
                string side = hot ? "" : Main == null || Math.Abs((lane.Now - Main.Now).TotalSeconds) < 2 ? "" : lane.Origin != Main.Origin ? lane.Now.ToString("dd/MM HH:mm") : lane.Now.ToString("HH:mm:ss");
                int w = hot ? Theme.S(24) : side == "" ? 0 : TextRenderer.MeasureText(side, Theme.Small, Size.Empty, TextFormatFlags.NoPadding).Width + Theme.S(8);
                Theme.Write(g, lane.Name, Theme.SmallBold, fore, new Rectangle(Theme.S(8), y, r.Width - Theme.S(12) - w, h), TextFormatFlags.NoPadding);
                if (hot) Theme.Write(g, "×", Theme.Bold, fore, Cross(y), TextFormatFlags.HorizontalCenter | TextFormatFlags.NoPadding);
                else if (side != "") Theme.Write(g, side, Theme.Small, fore, new Rectangle(r.Right - w - Theme.S(2), y, w, h), TextFormatFlags.NoPadding);
            }
        }
        void Mark(Graphics g, float x, double p, bool solid)
        {
            if (x < Left0 - 1 || x > Width + 1) return;
            var s = Origin.AddSeconds(p).ToString("HH:mm:ss");
            int w = TextRenderer.MeasureText(s, Theme.SmallBold).Width + Theme.S(6);
            float bx = Math.Max(Left0, Math.Min(Width - w, x - w / 2f));
            var r = new Rectangle((int)bx, 0, w, Theme.S(20));
            Theme.FillRound(g, solid ? Theme.Ink : Theme.FillHover, r, Theme.S(6));
            Theme.Write(g, s, Theme.SmallBold, solid ? Theme.OnInk : Theme.Text, r, TextFormatFlags.HorizontalCenter | TextFormatFlags.NoPadding);
        }
    }
}

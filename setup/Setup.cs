using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using Microsoft.Win32;

[assembly: AssemblyTitle("Instalador do Prime Câmeras")]
[assembly: AssemblyProduct("Prime Câmeras")]

namespace PrimeCameras
{
    static class Program
    {
        [DllImport("user32.dll")] static extern bool SetProcessDPIAware();

        [STAThread]
        static int Main(string[] args)
        {
            // Instalação silenciosa, usada pelo NextApps: /S
            if (args.Any(a => a.Equals("/S", StringComparison.OrdinalIgnoreCase)))
            {
                try { Installer.Install(); return 0; } catch { return 1; }
            }
            SetProcessDPIAware();
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            Application.Run(new SetupForm());
            return 0;
        }
    }

    static class Installer
    {
        public static string Exe { get { return Path.Combine(AppInfo.InstallDir, AppInfo.ExeName); } }

        public static void Install()
        {
            if (!Environment.Is64BitOperatingSystem) throw new Exception("Este programa precisa do Windows 64 bits.");
            Directory.CreateDirectory(AppInfo.InstallDir);

            string fresh = Exe + ".novo";
            using (var res = Assembly.GetExecutingAssembly().GetManifestResourceStream(AppInfo.ExeName))
            using (var file = File.Create(fresh)) res.CopyTo(file);

            // O Windows deixa renomear um programa aberto: ele segue na versão antiga até ser fechado.
            foreach (var old in Directory.GetFiles(AppInfo.InstallDir, "*.antigo")) try { File.Delete(old); } catch { }
            string aside = null;
            if (File.Exists(Exe)) { aside = Exe + "." + DateTime.Now.Ticks + ".antigo"; File.Move(Exe, aside); }
            try { File.Move(fresh, Exe); }
            catch { if (aside != null) File.Move(aside, Exe); throw; }
            if (aside != null) try { File.Delete(aside); } catch { }

            Shortcut();
            using (var k = Registry.CurrentUser.CreateSubKey(AppInfo.UninstallKey))
            {
                k.SetValue("DisplayName", AppInfo.Name);
                k.SetValue("DisplayVersion", AppInfo.Version);
                k.SetValue("Publisher", "Magistral Prime Fórmulas");
                k.SetValue("DisplayIcon", Exe + ",0");
                k.SetValue("InstallLocation", AppInfo.InstallDir);
                k.SetValue("UninstallString", "\"" + Exe + "\" --uninstall");
                k.SetValue("QuietUninstallString", "\"" + Exe + "\" --uninstall --quiet");
                k.SetValue("EstimatedSize", (int)(new FileInfo(Exe).Length / 1024), RegistryValueKind.DWord);
                k.SetValue("InstallDate", DateTime.Now.ToString("yyyyMMdd"));
                k.SetValue("NoModify", 1, RegistryValueKind.DWord);
                k.SetValue("NoRepair", 1, RegistryValueKind.DWord);
            }
        }

        static void Shortcut()
        {
            try
            {
                var type = Type.GetTypeFromProgID("WScript.Shell");
                var shell = Activator.CreateInstance(type);
                var link = type.InvokeMember("CreateShortcut", BindingFlags.InvokeMethod, null, shell, new object[] { AppInfo.Shortcut });
                Action<string, string> set = (name, value) => link.GetType().InvokeMember(name, BindingFlags.SetProperty, null, link, new object[] { value });
                set("TargetPath", Exe);
                set("WorkingDirectory", AppInfo.InstallDir);
                set("Description", "Câmeras de segurança ao vivo e gravadas");
                link.GetType().InvokeMember("Save", BindingFlags.InvokeMethod, null, link, null);
            }
            catch { } // sem atalho, o programa ainda abre pelo NextApps
        }
    }

    // Botão do padrão visual: preto (principal) ou cinza, cantos arredondados.
    class FlatButton : Button
    {
        public bool Primary;
        bool hover;
        public FlatButton() { SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer, true); }
        protected override void OnMouseEnter(EventArgs e) { hover = true; Invalidate(); base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { hover = false; Invalidate(); base.OnMouseLeave(e); }
        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.Clear(Parent.BackColor);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            float d = Height * 0.5f;
            using (var p = new GraphicsPath())
            {
                p.AddArc(0, 0, d, d, 180, 90); p.AddArc(Width - 1 - d, 0, d, d, 270, 90);
                p.AddArc(Width - 1 - d, Height - 1 - d, d, d, 0, 90); p.AddArc(0, Height - 1 - d, d, d, 90, 90);
                p.CloseFigure();
                int c = Primary ? (hover ? 51 : 0) : (hover ? 230 : 243);
                using (var b = new SolidBrush(Color.FromArgb(c, c, c))) g.FillPath(b, p);
                if (Focused && ShowFocusCues) using (var pen = new Pen(Color.FromArgb(140, 140, 140), 2f)) g.DrawPath(pen, p);
            }
            TextRenderer.DrawText(g, Text, Font, ClientRectangle, Primary ? Color.White : Color.Black, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
        }
    }

    class SetupForm : Form
    {
        readonly float scale;
        readonly Image logo;
        readonly Label body;
        readonly FlatButton install, cancel;
        bool done;

        int S(double v) { return (int)Math.Round(v * scale); }

        public SetupForm()
        {
            using (var g = Graphics.FromHwnd(IntPtr.Zero)) scale = g.DpiX / 96f;
            AutoScaleMode = AutoScaleMode.None;
            Font = new Font("Segoe UI", 9f);
            Text = "Instalar - " + AppInfo.Name;
            FormBorderStyle = FormBorderStyle.FixedSingle;
            MaximizeBox = false;
            StartPosition = FormStartPosition.CenterScreen;
            BackColor = Color.White;
            ClientSize = new Size(S(500), S(290));
            Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath);
            logo = Image.FromStream(Assembly.GetExecutingAssembly().GetManifestResourceStream("icon.png"));
            bool update = File.Exists(Installer.Exe);

            Controls.Add(new Label { Text = AppInfo.Name, Font = new Font("Segoe UI", 16f, FontStyle.Bold), Location = new Point(S(92), S(22)), Size = new Size(S(390), S(32)) });
            Controls.Add(new Label { Text = "Versão " + AppInfo.Version, ForeColor = Color.FromArgb(94, 94, 94), Location = new Point(S(94), S(54)), Size = new Size(S(380), S(20)) });
            body = new Label { Location = new Point(S(24), S(100)), Size = new Size(S(452), S(130)) };
            body.Text = "Câmeras Intelbras ao vivo e gravadas, com download em MP4.\r\n\r\n" +
                "Precisa do SIM Next instalado neste computador. Para receber os vídeos em MP4, instale também o Conversor DAV para MP4.\r\n\r\n" +
                (update ? "Já existe uma versão instalada. Ela será atualizada, e os gravadores salvos são mantidos." : "Não precisa de administrador: instala só para este usuário do Windows.");
            Controls.Add(body);

            install = Button(update ? "Atualizar" : "Instalar", 1);
            install.Primary = true;
            cancel = Button("Cancelar", 0);
            install.Click += (s, e) => Go();
            cancel.Click += (s, e) => Close();
            AcceptButton = install;
        }

        FlatButton Button(string text, int slot)
        {
            var b = new FlatButton { Text = text, Size = new Size(S(96), S(30)) };
            b.Location = new Point(ClientSize.Width - S(24) - (slot + 1) * b.Width - slot * S(8), ClientSize.Height - b.Height - S(18));
            Controls.Add(b);
            return b;
        }

        void Go()
        {
            if (done) { System.Diagnostics.Process.Start(Installer.Exe); Close(); return; }
            try { Installer.Install(); }
            catch (Exception ex) { MessageBox.Show(this, ex.Message, "Não foi possível instalar", MessageBoxButtons.OK, MessageBoxIcon.Error); return; }
            done = true;
            body.Text = "Pronto! O " + AppInfo.Name + " está no menu Iniciar.\r\n\r\nPara remover, vá em Configurações > Aplicativos > " + AppInfo.Name + ".";
            install.Text = "Abrir";
            cancel.Text = "Concluir";
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            e.Graphics.InterpolationMode = InterpolationMode.HighQualityBicubic;
            e.Graphics.DrawImage(logo, new Rectangle(S(24), S(20), S(56), S(56)));
        }
    }
}

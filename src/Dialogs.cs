// Janelas de configuração: dispositivo e importação do SIM Next.
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;

namespace PrimeCameras
{
    public class Sheet : Form
    {
        protected int Y = Theme.S(24);
        protected readonly int W;
        public Sheet(string title, string text, int width)
        {
            W = Theme.S(width);
            Text = title;
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MinimizeBox = MaximizeBox = false;
            ShowInTaskbar = false;
            ShowIcon = false;
            StartPosition = FormStartPosition.CenterParent;
            AutoScaleMode = AutoScaleMode.None;
            BackColor = Theme.Panel;
            ForeColor = Theme.Text;
            Font = Theme.Body;
            Add(new Label { Text = title, Font = Theme.H2, AutoSize = true }, 6);
            if (text != "") Add(new Label { Text = text, ForeColor = Theme.Muted, AutoSize = true, MaximumSize = new Size(W, 0) }, 18);
        }
        protected T Add<T>(T c, int after) where T : Control
        {
            c.Location = new Point(Theme.S(24) - (c is Label ? 3 : 0), Y);
            Controls.Add(c);
            Y += (c is Label ? c.PreferredSize.Height : c.Height) + Theme.S(after);
            return c;
        }
        protected Label Caption(string s) { return Add(new Label { Text = s, Font = Theme.Bold, AutoSize = true, UseMnemonic = false }, 4); }
        protected Field Input(string caption, string hint, string value, bool password = false)
        {
            Caption(caption);
            var f = Add(new Field(hint, password) { Width = W }, 12);
            f.Text = value ?? "";
            return f;
        }
        protected void Finish() { ClientSize = new Size(W + Theme.S(48), Y + Theme.S(12)); }
        protected override void OnHandleCreated(EventArgs e) { base.OnHandleCreated(e); if (Theme.Dark) Theme.DarkFrame(this); }
    }

    public class DeviceDialog : Sheet
    {
        readonly Device device;
        readonly Field name, serial, host, port, user, pass;
        readonly Segmented mode;
        readonly Label error, serialCap, hostCap, portCap;
        int split;

        public DeviceDialog(Device d, bool isNew) : base(isNew ? "Adicionar dispositivo" : "Editar dispositivo", "Os mesmos dados usados no SIM Next.", 420)
        {
            device = d;
            name = Input("Nome", "Ex.: Farmácia", d.Name);
            Caption("Conexão");
            mode = Add(new Segmented("Intelbras Cloud", "IP ou domínio"), 14);
            mode.Index = d.Cloud || isNew && d.Host == "" ? 0 : 1;
            mode.Picked += i => Mode();
            split = Y;
            serialCap = Caption("Número de série");
            serial = Add(new Field("Está na etiqueta do gravador", false) { Width = W }, 12);
            serial.Text = d.Serial;
            int after = Y;
            Y = split;
            hostCap = Caption("Endereço");
            host = Add(new Field("192.168.0.100", false) { Width = W - Theme.S(112) }, 12);
            host.Text = d.Host;
            portCap = new Label { Text = "Porta", Font = Theme.Bold, AutoSize = true, Location = new Point(host.Right + Theme.S(9), hostCap.Top) };
            port = new Field("37777", false) { Width = Theme.S(100), Location = new Point(host.Right + Theme.S(12), host.Top) };
            port.Text = d.Port.ToString();
            Controls.Add(portCap);
            Controls.Add(port);
            Y = after;
            user = Input("Usuário", "admin", d.User);
            pass = Input("Senha", isNew || d.Secret == "" ? "Senha do gravador" : "Deixe vazio para manter a atual", "", true);
            error = Add(new Label { Font = Theme.Bold, AutoSize = false, Size = new Size(W, Theme.S(22)) }, 8);
            var save = new Btn("Salvar e conectar", null, null, Save) { Primary = true, Location = new Point(Theme.S(24), Y) };
            var cancel = new Btn("Cancelar", null, null, () => DialogResult = DialogResult.Cancel) { Location = new Point(save.Right + Theme.S(8), Y) };
            Controls.Add(save);
            Controls.Add(cancel);
            Y += save.Height + Theme.S(12);
            Finish();
            Mode();
            KeyPreview = true;
            KeyDown += (s, e) => { if (e.KeyCode == Keys.Escape) DialogResult = DialogResult.Cancel; else if (e.KeyCode == Keys.Enter && !(ActiveControl is Btn)) { e.SuppressKeyPress = true; Save(); } };
            Shown += (s, e) => (isNew ? name : pass).Box.Focus();
        }
        void Mode()
        {
            bool cloud = mode.Index == 0;
            serial.Visible = serialCap.Visible = cloud;
            host.Visible = hostCap.Visible = port.Visible = portCap.Visible = !cloud;
        }
        void Save()
        {
            int p;
            bool cloud = mode.Index == 0;
            var sn = serial.Text.Trim().ToUpperInvariant();
            if (cloud && sn == "") { error.Text = "Informe o número de série."; return; }
            if (!cloud && host.Text.Trim() == "") { error.Text = "Informe o endereço."; return; }
            if (!int.TryParse(port.Text, out p) || p < 1 || p > 65535) { if (cloud) p = 37777; else { error.Text = "Porta inválida."; return; } }
            if (user.Text.Trim() == "") { error.Text = "Informe o usuário."; return; }
            if (pass.Text == "" && device.Secret == "") { error.Text = "Informe a senha."; return; }
            device.Name = name.Text.Trim() == "" ? (cloud ? sn : host.Text.Trim()) : name.Text.Trim();
            // Quem escolhe a nuvem e tem endereço salvo continua com os dois: a rede local é mais rápida quando responde.
            device.Cloud = cloud;
            device.Serial = sn;
            device.Host = host.Text.Trim();
            device.Port = p;
            device.User = user.Text.Trim();
            if (pass.Text != "") device.Password = pass.Text;
            DialogResult = DialogResult.OK;
        }
    }

    public class ImportDialog : Sheet
    {
        public readonly List<Device> Chosen = new List<Device>();
        class Line { public Device D; public CheckBox Check; public Field Pass; }
        readonly List<Line> lines = new List<Line>();

        public ImportDialog(SimNext.Import data) : base("Importar do SIM Next", "Nomes, câmeras e grade já vêm prontos. Falta só a senha de cada gravador, que o SIM Next guarda cifrada.", 640)
        {
            var same = new Btn("Usar a primeira senha em todos", null, null, () =>
            {
                var first = lines.Select(l => l.Pass.Text).FirstOrDefault(t => t != "") ?? "";
                foreach (var l in lines) if (l.Check.Checked && l.Pass.Text == "") l.Pass.Text = first;
            });
            var list = new Panel { AutoScroll = data.Devices.Count > 8, Width = W, Height = Math.Min(8, data.Devices.Count) * Theme.S(56) };
            int y = 0;
            foreach (var d in data.Devices)
            {
                var row = new Panel { Bounds = new Rectangle(0, y, W - (list.AutoScroll ? Theme.S(18) : 0), Theme.S(56)) };
                row.Paint += (s, e) => { using (var p = new Pen(Theme.Rule)) e.Graphics.DrawLine(p, 0, 0, row.Width, 0); };
                var check = new CheckBox { Checked = true, Bounds = new Rectangle(0, Theme.S(18), Theme.S(20), Theme.S(20)) };
                var title = new Label { Text = d.Name, Font = Theme.Bold, UseMnemonic = false, AutoEllipsis = true, Bounds = new Rectangle(Theme.S(26), Theme.S(8), Theme.S(330), Theme.S(21)) };
                var how = new Label { Text = (d.Cloud ? "Intelbras Cloud" : d.Host) + " · usuário " + d.User + (d.Channels.Count > 0 ? " · " + d.Channels.Count + " câmeras" : ""), Font = Theme.Small, ForeColor = Theme.Muted, UseMnemonic = false, AutoEllipsis = true, Bounds = new Rectangle(Theme.S(26), Theme.S(29), Theme.S(330), Theme.S(19)) };
                var pass = new Field("Senha", true) { Bounds = new Rectangle(row.Width - Theme.S(250), Theme.S(8), Theme.S(250), Theme.S(40)) };
                check.CheckedChanged += (s, e) => pass.Enabled = check.Checked;
                row.Controls.AddRange(new Control[] { check, title, how, pass });
                list.Controls.Add(row);
                lines.Add(new Line { D = d, Check = check, Pass = pass });
                y += Theme.S(56);
            }
            Add(list, 16);
            var ok = new Btn("Importar e conectar", null, null, () =>
            {
                foreach (var l in lines.Where(l => l.Check.Checked)) { if (l.Pass.Text != "") l.D.Password = l.Pass.Text; Chosen.Add(l.D); }
                DialogResult = DialogResult.OK;
            }) { Primary = true, Location = new Point(Theme.S(24), Y) };
            same.Location = new Point(ok.Right + Theme.S(8), Y);
            var cancel = new Btn("Cancelar", null, null, () => DialogResult = DialogResult.Cancel) { Location = new Point(same.Right + Theme.S(8), Y) };
            Controls.AddRange(new Control[] { ok, same, cancel });
            Y += ok.Height + Theme.S(12);
            Finish();
            KeyPreview = true;
            KeyDown += (s, e) => { if (e.KeyCode == Keys.Escape) DialogResult = DialogResult.Cancel; };
            Shown += (s, e) => { if (lines.Count > 0) lines[0].Pass.Box.Focus(); };
        }
    }
}

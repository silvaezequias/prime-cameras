// Prime Câmeras: ao vivo, gravações e arquivos .dav dos gravadores Intelbras.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

[assembly: AssemblyTitle("Prime Câmeras")]
[assembly: AssemblyProduct("Prime Câmeras")]
[assembly: AssemblyCompany("Magistral Prime Fórmulas")]

namespace PrimeCameras
{
    static class Program
    {
        [STAThread]
        static void Main(string[] args)
        {
            if (args.Contains("--uninstall")) { Environment.ExitCode = Uninstaller.Run(args.Contains("--quiet")); return; }
            Directory.CreateDirectory(Config.Folder);
            System.Runtime.ProfileOptimization.SetProfileRoot(Config.Folder);
            System.Runtime.ProfileOptimization.StartProfile("inicio.prof");
            Directory.SetCurrentDirectory(Config.Folder);
            var file = args.FirstOrDefault(File.Exists);
            bool first;
            using (var one = new Mutex(true, "PrimeCameras-" + Config.Folder.GetHashCode(), out first))
            {
                if (!first && file == null)
                {
                    foreach (var p in Process.GetProcessesByName(Process.GetCurrentProcess().ProcessName)) if (p.MainWindowHandle != IntPtr.Zero) Win.SetForegroundWindow(p.MainWindowHandle);
                    return;
                }
                Sdk.Prepare();
                Application.EnableVisualStyles();
                Application.SetCompatibleTextRenderingDefault(false);
                Application.ThreadException += (s, e) => Log.Write("erro", e.Exception.ToString());
                AppDomain.CurrentDomain.UnhandledException += (s, e) => Log.Write("erro", e.ExceptionObject.ToString());
                Theme.Load();
                Application.Run(new MainForm(file));
            }
        }
    }

    // Barra preta do topo: no lugar da barra de título do Windows, como no NextApps.
    class TopBar : Row
    {
        protected override void WndProc(ref Message m)
        {
            if (m.Msg == 0x84) { m.Result = (IntPtr)(-1); return; }   // deixa a janela tratar: arrastar, dois cliques, encaixar
            base.WndProc(ref m);
        }
    }

    public class MainForm : Form, IMessageFilter
    {
        static readonly float[] Speeds = { 0.25f, 0.5f, 1, 2, 4, 8, 16 };
        readonly Config config = Config.Load();
        readonly List<Session> sessions = new List<Session>();
        readonly TopBar bar = new TopBar { BackColor = Theme.Bar, Pad = 0, Gap = Theme.S(16) };
        readonly Panel side = new Panel { BackColor = Theme.Bg };
        readonly CamList cams = new CamList();
        readonly LiveGrid grid = new LiveGrid();
        readonly ReplayGrid replay = new ReplayGrid { Visible = false };
        readonly Row liveRow = new Row(), dayRow = new Row { Visible = false }, playRow = new Row { Visible = false };
        readonly Timeline line = new Timeline { Visible = false };
        readonly Label toast = new Label { AutoSize = true, Visible = false, UseMnemonic = false };
        readonly System.Windows.Forms.Timer clock = new System.Windows.Forms.Timer { Interval = 80 };
        readonly System.Windows.Forms.Timer toastClock = new System.Windows.Forms.Timer();
        Segmented modes, sizes, speeds;
        Btn play, sound, sound2, fit, maxBtn, zoomText, zoomText2, dayBtn, cutBtn, cutSave, cutCancel, saveBtn;
        Btn[] replayOnly;
        Panel empty;
        bool replaying, full, soundOn;
        Player heard;
        string fileOpen;
        readonly Downloads downloads = new Downloads();
        readonly DownloadPanel panel;
        Btn convertBtn, manyBtn, findBtn;
        readonly SearchPanel finds = new SearchPanel { Visible = false };
        bool marking;
        Rectangle normal;
        Action toastClick;
        FormWindowState before;
        readonly Stopwatch started = Stopwatch.StartNew();
        const int GridSizes = 5;

        public MainForm(string file)
        {
            Session.Ui = SynchronizationContext.Current ?? new WindowsFormsSynchronizationContext();
            Text = "Prime Câmeras";
            Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath);
            AutoScaleMode = AutoScaleMode.None;
            BackColor = Theme.Bg;
            ForeColor = Theme.Text;
            Font = Theme.Body;
            panel = new DownloadPanel(downloads);
            StartPosition = FormStartPosition.CenterScreen;
            MinimumSize = new Size(Theme.S(980), Theme.S(600));
            Size = new Size(Theme.S(1280), Theme.S(780));
            if (config.Maximized) WindowState = FormWindowState.Maximized;
            KeyPreview = true;
            BuildBar();
            BuildSide();
            BuildLive();
            BuildReplay();
            toast.Font = Theme.Bold;
            toast.BackColor = Theme.Ink;
            toast.ForeColor = Theme.OnInk;
            toast.Padding = new Padding(Theme.S(16), Theme.S(10), Theme.S(16), Theme.S(10));
            toast.Click += (s, e) => { toast.Visible = false; if (toastClick != null) toastClick(); };
            toastClock.Tick += (s, e) => { toastClock.Stop(); toast.Visible = false; };
            Controls.AddRange(new Control[] { toast, bar, side, grid, replay, finds, liveRow, dayRow, line, playRow });
            grid.Fill = replay.Fill = config.Fill;
            foreach (var d in config.Devices) AddSession(d);
            RestoreCells();
            Empty();
            grid.Changed += Refresh2;
            replay.Changed += Refresh2;
            replay.Arranged += Lanes;
            replay.FullScreen += ToggleFull;
            finds.Closed += CloseFind;
            finds.Go += s => GoSighting(s.Source, s.IsObject ? s.Best.AddSeconds(-6) : s.Best.AddSeconds(-3));
            finds.Follow += FollowPerson;
            grid.Dropped = (t, cam) => { Session s; int ch; if (Parse(cam, out s, out ch)) { Put(t, s, ch); } };
            Session.Changed += s => { cams.Rebuild(); foreach (var t in grid.Tiles) if (t.Session == s) { t.Invalidate(); } if (s.State == Link.Online || s.AuthProblem) config.Save(); if (replaying && s.State == Link.Online) replay.Recover(s); };
            Application.AddMessageFilter(this);
            clock.Tick += (s, e) => Tick();
            Refresh2();
            Shown += (s, e) =>
            {
                Log.Write("app", "janela em " + (DateTime.Now - Process.GetCurrentProcess().StartTime).TotalMilliseconds.ToString("0") + " ms");
                clock.Start();
                foreach (var x in sessions) x.Start();
                if (SimNext.Folder == "") Toast("SIM Next não encontrado. O app usa os componentes de vídeo dele: instale para ver as câmeras.", 0, null);
                if (file != null) OpenFile(file);
            };
        }

        // --- Montagem ---
        void BuildBar()
        {
            var title = new Label { Text = "Prime Câmeras", Font = Theme.H1, ForeColor = Theme.OnBar, BackColor = Theme.Bar, AutoSize = false, TextAlign = ContentAlignment.MiddleLeft, Size = new Size(Theme.S(172), Theme.S(40)), Padding = new Padding(Theme.S(16), 0, 0, 0), Enabled = true };
            title.MouseDown += (s, e) => { if (e.Button == MouseButtons.Left) { title.Capture = false; if (e.Clicks == 2) ToggleMax(); else Win.SendMessage(Handle, 0xA1, (IntPtr)2, IntPtr.Zero); } };
            bar.Left(title);
            modes = bar.Left(new Segmented("Ao vivo", "Gravações") { OnBar = true });
            modes.Picked += i => { if (i == 0) GoLive(); else GoReplay(); };
            Func<string, string, Action, Btn> win = (g, tip, a) => new Btn("", g, tip, a) { OnBar = true, Width = Theme.S(46), Height = Theme.S(48), TabStop = false };
            var box = new Row { BackColor = Theme.Bar, Gap = 0, Pad = 0, Size = new Size(Theme.S(138), Theme.S(48)) };
            box.Right(win(Glyph.Close, "Fechar", Close));
            maxBtn = box.Right(win(Glyph.Max, "Maximizar", ToggleMax));
            box.Right(win(Glyph.Min, "Minimizar", () => WindowState = FormWindowState.Minimized));
            bar.Right(box);
            bar.Right(new Btn("Abrir arquivo", Glyph.Open, "Assistir a uma gravação .dav salva no computador", PickFile) { OnBar = true });
            findBtn = bar.Right(new Btn("Buscar", Glyph.Search, "Achar uma pessoa ou um objeto nas gravações (B)", Find) { OnBar = true });
        }
        void ToggleMax() { WindowState = WindowState == FormWindowState.Maximized ? FormWindowState.Normal : FormWindowState.Maximized; }

        void BuildSide()
        {
            var search = new Field("Buscar câmera", false, Glyph.Search);
            search.Box.TextChanged += (s, e) => cams.Filter = search.Text;
            search.Box.KeyDown += (s, e) => { if (e.KeyCode == Keys.Escape) { search.Text = ""; cams.Select(); e.SuppressKeyPress = true; } };
            var add = new Btn("Adicionar", Glyph.Add, "Adicionar um gravador ou câmera", null);
            add.Click += (s, e) =>
            {
                var menu = SimNext.CanImport
                    ? Menus.New("Novo dispositivo", (Action)AddDevice, "Importar planilha", (Action)PickSheet, "Importar do SIM Next", (Action)ImportDevices)
                    : Menus.New("Novo dispositivo", (Action)AddDevice, "Importar planilha", (Action)PickSheet);
                menu.Show(add, new Point(0, -menu.GetPreferredSize(Size.Empty).Height - Theme.S(4)));
            };
            side.Controls.AddRange(new Control[] { search, cams, panel, add });
            downloads.Changed += () => { panel.Fit(); side.PerformLayout(); };
            downloads.Finished += j =>
            {
                if (j.State == JobState.Failed) Toast(j.Title + ": " + j.Error, 8, null);
                else Toast((j.Result.EndsWith(".mp4") ? "Vídeo MP4 pronto: " : "Vídeo salvo em .dav: ") + j.Title + ". Clique para assistir.", 8, () => Downloads.Open(j));
            };
            side.Layout += (s, e) =>
            {
                search.SetBounds(Theme.S(12), Theme.S(12), side.Width - Theme.S(24), Theme.S(40));
                add.SetBounds(Theme.S(12), side.Height - Theme.S(48), side.Width - Theme.S(24), Theme.S(36));
                panel.SetBounds(0, side.Height - Theme.S(60) - panel.Height, side.Width - 1, panel.Height);
                cams.SetBounds(0, Theme.S(64), side.Width - 1, side.Height - Theme.S(124) - panel.Height);
            };
            side.Paint += (s, e) => { using (var p = new Pen(Theme.Rule)) e.Graphics.DrawLine(p, side.Width - 1, 0, side.Width - 1, side.Height); };
            cams.Closed = config.Closed;
            cams.Toggled += s => config.Save();
            cams.Cam += (s, ch) => { if (replaying) PickCam(s, ch); else PutSelected(s, ch); };
            cams.Join += JoinCam;
            cams.CamOpen += (s, ch) => { if (!replaying) { var t = grid.Tiles.FirstOrDefault(x => x.Session == s && x.Channel == ch); if (t != null && grid.Big == null) grid.Toggle(t); } };
            cams.All += ShowAll;
            cams.Fix += s => { if (s.AuthProblem) EditDevice(s); else s.Connect(); };
            cams.MenuFor += (s, p) => Menus.New("Ver todas as câmeras", (Action)(() => ShowAll(s)), "Reconectar", (Action)s.Connect, "Editar", (Action)(() => EditDevice(s)), "Remover", (Action)(() => RemoveDevice(s))).Show(cams, p);
        }

        void BuildLive()
        {
            sizes = liveRow.Left(new Segmented("1", "4", "9", "16", "25"));
            sizes.Picked += i => { Resize2(i + 1); };
            sound = liveRow.Left(new Btn("", Glyph.Mute, "Som da câmera selecionada (M)", ToggleSound));
            liveRow.Left(new Btn("Foto", Glyph.Camera, "Salvar uma foto da câmera selecionada (F)", Photo));
            liveRow.Left(new Btn("Tirar da tela", null, "Tirar a câmera selecionada da grade (Delete)", ClearSelected));
            liveRow.Right(new Btn("", Glyph.Full, "Tela cheia (F11)", ToggleFull));
            fit = liveRow.Right(new Btn("Preencher", null, "Preencher o quadro ou manter a proporção original", ToggleFill));
            zoomText = ZoomButtons(liveRow);
            Btn views = null, move = null;
            views = liveRow.Right(new Btn("Posições", Glyph.Pin, "Enquadramentos salvos desta câmera (teclas 1 a 9)", () => ShowViews(views)));
            move = liveRow.Right(new Btn("Mover", Glyph.Move, "Girar a câmera, quando ela é motorizada", () => ShowPtz(move)));
        }
        Btn ZoomButtons(Row row)
        {
            row.Right(new Btn("", Glyph.ZoomIn, "Aproximar (+)", () => { if (Box != null) Box.ZoomBy(1.5f); }));
            var text = row.Right(new Btn("1,0x", null, "Voltar à imagem inteira (0)", () => { if (Box != null) Box.ResetView(); }) );
            row.Right(new Btn("", Glyph.ZoomOut, "Afastar (-)", () => { if (Box != null) Box.ZoomBy(1 / 1.5f); }));
            return text;
        }

        void BuildReplay()
        {
            var prev = dayRow.Left(new Btn("", Glyph.Prev, "Dia anterior", () => ChangeDay(-1)));
            dayBtn = dayRow.Left(new Btn("", null, "Escolher o dia e o horário", ChooseWhen));
            var next = dayRow.Left(new Btn("", Glyph.Next, "Próximo dia", () => ChangeDay(1)));
            Btn many = null;
            many = dayRow.Left(new Btn("Várias câmeras", Glyph.Add, "Ver mais de uma câmera no mesmo horário", () => ChooseMany(many)));
            var recent = dayRow.Left(new Btn("Agora", null, "Ir para os últimos 2 minutos", () => { SeekDay(DateTime.Now.AddMinutes(-2)); }));
            zoomText2 = ZoomButtons(dayRow);
            Btn views = null;
            views = dayRow.Left(new Btn("Posições", Glyph.Pin, "Enquadramentos salvos desta câmera (teclas 1 a 9)", () => ShowViews(views)));
            convertBtn = dayRow.Right(new Btn("Converter para MP4", Glyph.Download, "Criar um MP4 deste arquivo, em segundo plano", () => { downloads.Add(new Job { Source = fileOpen, Title = Path.GetFileNameWithoutExtension(fileOpen) }); }));
            cutBtn = dayRow.Right(new Btn("Baixar", Glyph.Download, "Escolher um trecho e baixar em MP4, em segundo plano", () => Cutting(true)));
            cutSave = dayRow.Right(new Btn("Baixar MP4", null, "Baixar o trecho marcado. Você pode continuar usando o app", SaveCut) { Primary = true });
            cutCancel = dayRow.Right(new Btn("Cancelar", null, null, () => Cutting(false)));
            saveBtn = cutSave;
            replayOnly = new[] { prev, dayBtn, next, recent };
            manyBtn = many;

            play = playRow.Left(new Btn("", Glyph.Pause, "Reproduzir ou pausar (Espaço)", TogglePlay) { Primary = true, Width = Theme.S(52) });
            playRow.Left(new Btn("−10 s", null, "Voltar 10 segundos (←)", () => Skip(-10)));
            playRow.Left(new Btn("+10 s", null, "Avançar 10 segundos (→)", () => Skip(10)));
            playRow.Left(new Btn("", Glyph.Step, "Avançar um quadro (.)", StepFrame));
            speeds = playRow.Left(new Segmented("¼x", "½x", "1x", "2x", "4x", "8x", "16x") { Index = 2 });
            speeds.Picked += i => SetSpeed(i);
            playRow.Left(new Btn("Foto", Glyph.Camera, "Salvar uma foto (F)", Photo));
            playRow.Right(new Btn("", Glyph.Full, "Tela cheia (F11)", ToggleFull));
            sound2 = playRow.Right(new Btn("", Glyph.Mute, "Som (M)", ToggleSound));
            line.Seek += p => replay.SeekOffset(p);
            line.Pick += (lane, add) => { var t = (Track)lane; if (add || !t.Selected || replay.Many) replay.Pick(t, add); };
            line.PickAll += replay.PickAll;
            line.Align += replay.Align;
            line.Remove += lane => replay.Leave((Track)lane);
            line.CutChanged += CutLabel;
            Cutting(false);
        }

        protected override void OnLayout(LayoutEventArgs e)
        {
            base.OnLayout(e);
            if (modes == null || WindowState == FormWindowState.Minimized) return;
            int w = ClientSize.Width, h = ClientSize.Height;
            int top = full ? 0 : Theme.S(48), left = full ? 0 : Theme.S(264);
            int foot = full && !replaying ? 0 : replaying ? Theme.S(48 + 56) + line.Need : Theme.S(56);
            bar.Visible = side.Visible = !full;
            bar.SetBounds(0, 0, w, Theme.S(48));
            side.SetBounds(0, top, left, h - top);
            var main = new Rectangle(left, top, w - left, Math.Max(10, h - top - foot));
            grid.Visible = !replaying;
            replay.Visible = replaying;
            finds.Visible = replaying && finds.Search != null && !full;
            if (finds.Visible) { int fw = Theme.S(292); finds.SetBounds(main.Right - fw, main.Y, fw, main.Height); main.Width -= fw; }
            liveRow.Visible = !replaying && !full;
            dayRow.Visible = line.Visible = playRow.Visible = replaying;
            if (replaying) replay.Bounds = main; else grid.Bounds = main;
            liveRow.SetBounds(left, h - Theme.S(56), w - left, Theme.S(56));
            dayRow.SetBounds(left, h - foot, w - left, Theme.S(48));
            line.SetBounds(left + Theme.S(16), h - foot + Theme.S(48), w - left - Theme.S(32), line.Need);
            playRow.SetBounds(left, h - Theme.S(56), w - left, Theme.S(56));
            if (empty != null) empty.Bounds = Rectangle.FromLTRB(left, top, w, h);
            PlaceToast();
            if (maxBtn != null) maxBtn.Icon = WindowState == FormWindowState.Maximized ? Glyph.Restore : Glyph.Max;
        }

        // --- Dispositivos ---
        Session AddSession(Device d) { var s = new Session(d); sessions.Add(s); cams.Sessions = sessions; cams.Rebuild(); Empty(); return s; }
        void Empty()
        {
            bool need = sessions.Count == 0 && fileOpen == null;
            if (need == (empty != null)) return;
            if (!need) { Controls.Remove(empty); empty.Dispose(); empty = null; return; }
            empty = new Panel { BackColor = Theme.Bg };
            var title = new Label { Text = "Nenhuma câmera ainda", Font = Theme.H2, AutoSize = true };
            var text = new Label { Text = SimNext.CanImport ? "Encontramos o SIM Next neste computador. Traga os gravadores, os nomes e a grade de lá." : "Adicione o gravador com os mesmos dados usados no SIM Next.", ForeColor = Theme.Muted, AutoSize = true };
            var a = new Btn("Importar do SIM Next", null, null, ImportDevices) { Primary = true };
            var b = new Btn("Adicionar manualmente", null, null, AddDevice) { Primary = !SimNext.CanImport };
            var c = new Btn("Importar planilha", null, "Planilha .xlsx com os gravadores e as senhas", PickSheet);
            empty.Controls.AddRange(new Control[] { title, text, b, c });
            if (SimNext.CanImport) empty.Controls.Add(a);
            empty.Layout += (s, e) =>
            {
                int y = empty.Height / 2 - Theme.S(80), x = Math.Max(Theme.S(24), (empty.Width - text.PreferredSize.Width) / 2);
                title.Location = new Point(x - Theme.S(3), y);
                text.Location = new Point(x, y + Theme.S(42));
                a.Location = new Point(x + Theme.S(3), y + Theme.S(84));
                b.Location = new Point(SimNext.CanImport ? a.Right + Theme.S(8) : x + Theme.S(3), y + Theme.S(84));
                c.Location = new Point(b.Right + Theme.S(8), y + Theme.S(84));
            };
            Controls.Add(empty);
            empty.BringToFront();
            PerformLayout();
        }
        void AddDevice()
        {
            var d = new Device();
            using (var f = new DeviceDialog(d, true)) if (f.ShowDialog(this) != DialogResult.OK) return;
            config.Devices.Add(d);
            config.Save();
            AddSession(d).Connect();
        }
        void EditDevice(Session s)
        {
            using (var f = new DeviceDialog(s.Device, false)) if (f.ShowDialog(this) != DialogResult.OK) return;
            config.Save();
            cams.Rebuild();
            s.Connect();
        }
        void RemoveDevice(Session s)
        {
            if (MessageBox.Show(this, "Remover \"" + s.Device.Name + "\" deste app? O gravador e o SIM Next não mudam.", "Prime Câmeras", MessageBoxButtons.OKCancel) != DialogResult.OK) return;
            foreach (var t in grid.Tiles) if (t.Session == s) t.Assign(null, -1);
            if (replaying && fileOpen == null) { replay.LeaveAll(s); if (replay.Main == null) GoLive(); }
            s.Close();
            sessions.Remove(s);
            config.Devices.Remove(s.Device);
            SaveCells();
            cams.Rebuild();
            Empty();
        }
        void ImportDevices()
        {
            SimNext.Import data;
            try { data = SimNext.Read(); }
            catch (Exception e) { Log.Write("importar", e.ToString()); Toast("Não foi possível ler os dados do SIM Next.", 6, null); return; }
            // Quem já está aqui não entra de novo.
            data.Devices.RemoveAll(d => config.Devices.Any(x => Same(x, d)));
            if (data.Devices.Count == 0) { Toast("Todos os dispositivos do SIM Next já estão aqui.", 5, null); return; }
            List<Device> chosen;
            using (var f = new ImportDialog(data)) { if (f.ShowDialog(this) != DialogResult.OK) return; chosen = f.Chosen; }
            AddDevices(chosen, data);
        }
        static bool Same(Device a, Device b) { return a.Serial != "" && b.Serial != "" ? a.Serial == b.Serial : a.Host != "" && a.Host == b.Host && a.Port == b.Port; }
        void PickSheet()
        {
            using (var d = new OpenFileDialog { Title = "Importar planilha", Filter = "Planilha do Excel (*.xlsx)|*.xlsx" }) if (d.ShowDialog(this) == DialogResult.OK) ImportSheet(d.FileName);
        }
        public void ImportSheet(string file)
        {
            List<Device> rows;
            var problems = new List<string>();
            try { rows = Spreadsheet.ReadDevices(file, problems); }
            catch (Exception e) { Log.Write("planilha", e.ToString()); Toast(e is InvalidDataException && e.TargetSite.DeclaringType.Namespace == "PrimeCameras" ? e.Message : "Não foi possível ler a planilha. Use um arquivo do Excel (.xlsx) sem senha de abertura.", 8, null); return; }

            // O SIM Next completa com os nomes das câmeras e a grade, quando está neste computador.
            SimNext.Import data = null;
            if (SimNext.CanImport) try { data = SimNext.Read(); } catch (Exception e) { Log.Write("importar", e.Message); }

            var added = new List<Device>();
            var updated = new List<Session>();
            foreach (var row in rows)
            {
                var session = sessions.FirstOrDefault(s => Same(s.Device, row));
                var target = session != null ? session.Device : data == null ? null : data.Devices.FirstOrDefault(x => Same(x, row));
                if (target == null) { if (!added.Any(x => Same(x, row))) added.Add(row); continue; }
                target.Name = row.Name; target.Host = row.Host; target.Port = row.Port; target.Serial = row.Serial;
                target.Cloud = row.Cloud; target.Compat = row.Compat; target.User = row.User; if (target.Password != row.Password) target.Secret = row.Secret;
                if (session == null) { if (!added.Contains(target)) added.Add(target); }
                else if (!updated.Contains(session)) updated.Add(session);
            }
            AddDevices(added, data);
            foreach (var s in updated) s.Start();
            int total = added.Count + updated.Count;
            Toast((total == 1 ? "1 gravador importado" : total + " gravadores importados") + " da planilha." + (problems.Count > 0 ? " Ficaram de fora: " + string.Join("; ", problems) + "." : ""), problems.Count > 0 ? 12 : 5, null);
        }
        void AddDevices(List<Device> chosen, SimNext.Import data)
        {
            bool first = config.Devices.Count == 0 && data != null;
            config.Devices.AddRange(chosen);
            var added = chosen.Select(AddSession).ToList();
            if (first)
            {
                config.Grid = data.Grid;
                config.Cells = data.Cells;
                config.Fill = data.Fill;
                grid.SetFill(config.Fill);
                replay.Fill = config.Fill;
                RestoreCells();
            }
            config.Save();
            Refresh2();
            foreach (var s in added) s.Connect();
        }

        // --- Ao vivo ---
        bool Parse(string cam, out Session s, out int ch)
        {
            var p = (cam ?? "").Split(':');
            ch = -1;
            s = p.Length == 2 && int.TryParse(p[1], out ch) ? sessions.FirstOrDefault(x => x.Device.Id == p[0]) : null;
            return s != null;
        }
        void RestoreCells()
        {
            grid.SetSide(Math.Max(1, Math.Min(GridSizes, config.Grid)));
            sizes.Index = grid.Side - 1;
            for (int i = 0; i < grid.Tiles.Count; i++)
            {
                Session s; int ch;
                if (i < config.Cells.Count && Parse(config.Cells[i], out s, out ch)) grid.Tiles[i].Assign(s, ch);
            }
        }
        void SaveCells() { config.Grid = grid.Side; config.Cells = grid.Tiles.Select(t => t.Cam).ToList(); config.Save(); }
        void Put(LiveTile t, Session s, int ch)
        {
            var old = grid.Tiles.FirstOrDefault(x => x != t && x.Session == s && x.Channel == ch);
            if (old != null) old.Assign(null, -1);
            t.Assign(s, ch);
            grid.Select(t);
            SaveCells();
        }
        void PutSelected(Session s, int ch)
        {
            var there = grid.Tiles.FirstOrDefault(x => x.Session == s && x.Channel == ch);
            if (there != null && grid.Big == null) { grid.Select(there); return; }
            // Com uma câmera ampliada, trocar na lista troca a imagem grande. Senão, usa o quadro vazio.
            if (there != null) { grid.Big = there; grid.Select(there); grid.Arrange(); return; }
            Put(grid.Big ?? (grid.Selected != null && grid.Selected.Empty ? grid.Selected : grid.Tiles.FirstOrDefault(t => t.Empty)) ?? grid.Selected, s, ch);
        }
        void ShowAll(Session s)
        {
            if (replaying) { ReplayMany(All(s), Moment); return; }
            int n = s.Device.Channels.Count, sd = 1;
            while (sd * sd < n && sd < GridSizes) sd++;
            foreach (var t in grid.Tiles) t.Assign(null, -1);
            grid.SetSide(sd);
            sizes.Index = sd - 1;
            for (int i = 0; i < grid.Tiles.Count; i++) if (i < n) grid.Tiles[i].Assign(s, i);
            grid.Select(grid.Tiles[0]);
            SaveCells();
        }
        void Resize2(int n)
        {
            // Diminuir a grade mantém a câmera selecionada na tela.
            var keep = grid.Selected == null || grid.Selected.Empty ? null : grid.Selected;
            if (keep != null && grid.Tiles.IndexOf(keep) >= n * n)
            {
                var s = keep.Session; int ch = keep.Channel;
                keep.Assign(null, -1);
                grid.Tiles[n * n - 1].Assign(s, ch);
                grid.Select(grid.Tiles[n * n - 1]);
            }
            grid.SetSide(n);
            SaveCells();
        }
        void ClearSelected() { if (!replaying && grid.Selected != null && !grid.Selected.Empty) { grid.Selected.Assign(null, -1); if (grid.Big != null) grid.Toggle(grid.Big); SaveCells(); Refresh2(); } }
        void ToggleFill() { config.Fill = !config.Fill; grid.SetFill(config.Fill); replay.Fill = config.Fill; config.Save(); Refresh2(); }

        // --- Gravações ---
        void GoLive()
        {
            if (!replaying) return;
            StopMarking();
            CloseFind();
            Cutting(false);
            replaying = false;
            fileOpen = null;
            replay.Clear();
            grid.Live = true;
            modes.Index = 0;
            PerformLayout();
            grid.Arrange();
            Empty();
            Refresh2();
        }
        void GoReplay()
        {
            if (replaying && fileOpen == null) return;
            var t = grid.Selected != null && !grid.Selected.Empty ? grid.Selected : grid.Tiles.FirstOrDefault(x => !x.Empty);
            if (t != null) { Replay(t.Session, t.Channel, DateTime.Now.AddMinutes(-2)); return; }
            fileOpen = null;
            replay.Clear();
            replay.Hint = "Escolha uma ou mais câmeras na lista";
            ShowReplay();
        }
        void ShowReplay()
        {
            replaying = true;
            modes.Index = 1;
            grid.Live = false;
            grid.Arrange();
            grid.Tick();
            PerformLayout();
            Refresh2();
        }
        static KeyValuePair<Session, int> Pair(Session s, int ch) { return new KeyValuePair<Session, int>(s, ch); }
        void Replay(Session s, int ch, DateTime t) { ReplayMany(new[] { Pair(s, ch) }, t); }
        void ReplayMany(IEnumerable<KeyValuePair<Session, int>> list, DateTime t)
        {
            var many = list.ToList();
            if (many.Count == 0) return;
            Cutting(false);
            fileOpen = null;
            ShowReplay();
            replay.Open(many, t, Speeds[speeds.Index]);
            line.Range(86400);
            if (many.Count > ReplayGrid.Limit) Toast("São mostradas até " + ReplayGrid.Limit + " câmeras de cada vez.", 5, null);
        }
        // O horário que está na tela, para abrir outras câmeras no mesmo ponto.
        DateTime Moment { get { return replaying && fileOpen == null && replay.Main != null ? replay.Main.Now : DateTime.Now.AddMinutes(-2); } }
        void PickCam(Session s, int ch)
        {
            var t = fileOpen == null ? replay.Find(s, ch) : null;
            if (t != null && replay.Many) { if (!t.Selected || replay.Selected.Count > 1) replay.Pick(t, false); }
            else if (t == null) Replay(s, ch, Moment);
        }
        void JoinCam(Session s, int ch)
        {
            if (fileOpen != null) { Replay(s, ch, DateTime.Now.AddMinutes(-2)); return; }
            var t = replay.Find(s, ch);
            if (t != null) { if (replay.Many) replay.Leave(t); }
            else if (!replay.Join(s, ch)) Toast("São mostradas até " + ReplayGrid.Limit + " câmeras de cada vez.", 5, null);
        }
        void ChooseMany(Control anchor)
        {
            var items = new List<object>();
            var live = grid.Tiles.Where(t => !t.Empty).Select(t => Pair(t.Session, t.Channel)).ToList();
            if (live.Count > 0) { items.Add("As " + live.Count + " câmeras da grade ao vivo"); items.Add((Action)(() => ReplayMany(live, Moment))); }
            foreach (var x in sessions.Where(s => s.Device.Channels.Count > 0))
            {
                var s = x;
                items.Add("Todas de " + s.Device.Name + " (" + s.Device.Channels.Count + ")");
                items.Add((Action)(() => ReplayMany(All(s), Moment)));
            }
            if (items.Count == 0) return;
            var menu = Menus.New(items.ToArray());
            menu.Items.Add(new ToolStripMenuItem("Ou clique no + ao lado de cada câmera na lista") { Enabled = false, Padding = new Padding(4, 5, 4, 5) });
            menu.Show(anchor, new Point(0, -menu.GetPreferredSize(Size.Empty).Height - Theme.S(4)));
        }
        static IEnumerable<KeyValuePair<Session, int>> All(Session s) { return Enumerable.Range(0, s.Device.Channels.Count).Select(i => Pair(s, i)).ToList(); }

        // Dia e horário na mesma janelinha.
        void ChooseWhen()
        {
            if (replay.Main == null || fileOpen != null) return;
            var now = replay.Main.Now;
            var cal = new MonthCalendar { MaxSelectionCount = 1, MaxDate = DateTime.Today.AddDays(1) };
            if (now > cal.MinDate && now <= cal.MaxDate) cal.SetDate(now.Date);
            var made = cal.Handle;   // só depois de criado ele informa o tamanho certo
            cal.Size = cal.SingleMonthSize;
            int pad = Theme.S(12);
            var p = new Panel { BackColor = Theme.Panel, Size = new Size(Math.Max(cal.Width, Theme.S(250)) + pad * 2, cal.Height + pad * 3 + Theme.S(40)) };
            cal.Location = new Point((p.Width - cal.Width) / 2, pad);
            var hour = new Field("Horário, ex.: 14:30", false) { Location = new Point(pad, cal.Bottom + pad), Width = Theme.S(110) };
            hour.Text = now.ToString("HH:mm:ss");
            Popup pop = null;
            Action go = () =>
            {
                var t = Hours(hour.Text);
                if (t == null) { hour.Box.SelectAll(); hour.Box.Focus(); Toast("Horário inválido. Use, por exemplo, 14:30.", 4, null); return; }
                pop.Close();
                SeekDay(cal.SelectionStart.Date + t.Value);
            };
            hour.Box.KeyDown += (s, e) => { if (e.KeyCode == Keys.Enter) { e.SuppressKeyPress = true; go(); } };
            var ok = new Btn("Ver gravação", null, null, go) { Primary = true };
            ok.Location = new Point(p.Width - pad - ok.Width, hour.Top + Theme.S(2));
            hour.Width = ok.Left - pad - Theme.S(8);
            p.Controls.AddRange(new Control[] { cal, hour, ok });
            pop = new Popup(p);
            pop.Above(dayBtn);
            hour.Box.SelectAll();
            hour.Box.Focus();
        }
        // Aceita 14, 14:30, 14h30, 1430 e 14:30:15.
        public static TimeSpan? Hours(string text)
        {
            var n = System.Text.RegularExpressions.Regex.Matches(text ?? "", @"\d+").Cast<System.Text.RegularExpressions.Match>().Select(x => x.Value).ToList();
            if (n.Count == 1 && n[0].Length > 2) { var d = n[0].Length % 2 == 1 ? "0" + n[0] : n[0]; n = Enumerable.Range(0, d.Length / 2).Select(i => d.Substring(i * 2, 2)).ToList(); }
            if (n.Count < 1 || n.Count > 3 || n.Any(x => x.Length > 2)) return null;
            var v = n.Select(int.Parse).Concat(new[] { 0, 0 }).ToArray();
            return v[0] < 24 && v[1] < 60 && v[2] < 60 ? new TimeSpan(v[0], v[1], v[2]) : (TimeSpan?)null;
        }
        void SeekDay(DateTime t)
        {
            if (replay.Main == null || fileOpen != null || t.Date > DateTime.Today) return;
            if (t.Date != replay.Main.Origin) Cutting(false);
            replay.Seek(replay.Selected, t);
        }
        void ChangeDay(int days) { if (replay.Main != null) SeekDay(replay.Main.Now.AddDays(days)); }
        void Skip(int seconds) { replay.Skip(seconds); }
        void TogglePlay() { if (replay.Main != null) replay.Pause(!replay.Main.Clock.Paused); }
        void StepFrame() { replay.Step(); }
        void SetSpeed(int i)
        {
            i = Math.Max(0, Math.Min(Speeds.Length - 1, i));
            speeds.Index = i;
            if (replay.Main == null) return;
            replay.Speed(Speeds[i]);
            if (replay.Main.Clock.Paused) replay.Pause(false);
        }
        void PickFile()
        {
            using (var d = new OpenFileDialog { Title = "Abrir gravação", Filter = "Gravações Intelbras (*.dav)|*.dav|Todos os arquivos|*.*" }) if (d.ShowDialog(this) == DialogResult.OK) OpenFile(d.FileName);
        }
        void OpenFile(string path)
        {
            Cutting(false);
            fileOpen = path;
            Empty();
            ShowReplay();
            var error = replay.OpenFile(path, Speeds[speeds.Index]);
            if (error != null) { GoLive(); Toast(error, 6, null); return; }
            Refresh2();
        }
        // Entrou ou saiu câmera: a área das linhas do tempo muda de altura.
        void Lanes()
        {
            line.Lanes = replay.Tracks.Cast<Lane>().ToList();
            line.Main = replay.Main;
            if (fileOpen != null && replay.Main != null && replay.Main.Segments.Count > 0) line.Range(replay.Main.Segments[0].End.Subtract(replay.Main.Origin).TotalSeconds);
            if (line.Cutting && replay.Main == null) Cutting(false);
            CutLabel();
            PerformLayout();
        }

        // --- Recorte: o mesmo trecho de todas as câmeras selecionadas ---
        void Cutting(bool on)
        {
            line.Cutting = on;
            if (on)
            {
                if (replay.Main == null || replay.Selected.All(t => t.Segments.Count == 0)) line.Cutting = on = false;
                else
                {
                    line.CutFrom = Math.Min(replay.Main.Offset, line.Total - 60);
                    line.CutTo = line.CutFrom + 60;
                    line.Focus(line.CutFrom + 30, 600);
                    CutLabel();
                }
            }
            else if (fileOpen == null) line.Range(86400);
            dayRow.Show(cutBtn, !on);
            dayRow.Show(cutSave, on);
            dayRow.Show(cutCancel, on);
            line.Invalidate();
        }
        void CutLabel()
        {
            if (saveBtn == null || !line.Cutting) return;
            var s = TimeSpan.FromSeconds(line.CutTo - line.CutFrom);
            int n = replay.Selected.Count;
            saveBtn.Label("Baixar " + (n > 1 ? n + " em " : "") + "MP4 · " + (s.TotalHours >= 1 ? s.ToString(@"h\:mm\:ss") : s.ToString(@"m\:ss")));
        }
        void SaveCut()
        {
            var ok = new List<Track>();
            var skip = new List<string>();
            foreach (var t in replay.Selected)
            {
                DateTime a = t.Origin.AddSeconds(line.CutFrom), b = t.Origin.AddSeconds(line.CutTo);
                if (t.Session == null || t.Session.State != Link.Online) skip.Add(t.Name + " (sem conexão)");
                else if (!t.Segments.Any(s => s.Start < b && s.End > a)) skip.Add(t.Name + " (sem gravação)");
                else { ok.Add(t); downloads.Add(new Job { Session = t.Session, Channel = t.Channel, From = a, To = b, Title = t.Session.Device.ChannelName(t.Channel) + " · " + a.ToString("dd/MM HH:mm:ss") }); }
            }
            if (skip.Count > 0) Toast((ok.Count == 0 ? "Nada para baixar: " : "Ficaram de fora: ") + string.Join(", ", skip) + ".", 8, null);
            if (ok.Count > 0) Cutting(false);
        }

        // --- Comum ---
        VideoBox Box { get { return replaying ? (replay.Main == null ? null : replay.Main.Box) : grid.Selected != null && grid.Selected.HasVideo ? (VideoBox)grid.Selected : null; } }
        string Cam { get { return replaying ? (replay.Main == null ? "" : replay.Main.Cam) : grid.Selected == null ? "" : grid.Selected.Cam; } }

        void Refresh2()
        {
            if (sizes == null || play == null) return;
            var b = Box;
            var z = (b == null ? 1 : b.Zoom).ToString("0.0").Replace('.', ',') + "x";
            zoomText.Label(z);
            zoomText2.Label(z);
            zoomText.On = zoomText2.On = b != null && b.Zoom > 1.01f;
            fit.Label(config.Fill ? "Preencher" : "Original");
            sound.Icon = sound2.Icon = soundOn ? Glyph.Volume : Glyph.Mute;
            sound.On = sound2.On = soundOn;
            var main = replay.Main;
            play.Icon = main != null && !main.Clock.Paused ? Glyph.Pause : Glyph.Play;
            if (main != null)
            {
                speeds.Index = Math.Max(0, Array.IndexOf(Speeds, main.Clock.Speed));
                if (fileOpen == null) dayBtn.Label(main.Origin == DateTime.Today ? "Hoje, " + main.Origin.ToString("dd/MM") : main.Origin.ToString("ddd, dd/MM/yyyy"));
            }
            line.Main = main;
            line.Together = replay.Together;
            CutLabel();
            foreach (var x in replayOnly) dayRow.Show(x, fileOpen == null && main != null);
            dayRow.Show(manyBtn, fileOpen == null);
            dayRow.Show(cutBtn, fileOpen == null && !line.Cutting);
            dayRow.Show(convertBtn, fileOpen != null && fileOpen.EndsWith(".dav", StringComparison.OrdinalIgnoreCase));
            var on = replaying ? replay.Tracks.Select(t => t.Cam) : grid.Tiles.Where(t => !t.Empty).Select(t => t.Cam);
            var cam = Cam;
            if (cams.Multi != replaying || cams.Current != cam || !cams.OnScreen.SetEquals(on)) { cams.Multi = replaying; cams.Current = cam; cams.OnScreen = new HashSet<string>(on); cams.Invalidate(); }
        }
        int ticks;
        DateTime shownDay;
        void Tick()
        {
            ticks++;
            grid.Tick();
            replay.Tick();
            var want = soundOn && Box != null ? Box.Player : null;
            if (want != heard && (want == null || !want.Picture.IsEmpty)) { if (heard != null) heard.Sound(false); if (want != null) want.Sound(true); heard = want; }
            if (replaying && ticks % 2 == 0)
            {
                if (replay.Main != null && replay.Main.Origin != shownDay) { shownDay = replay.Main.Origin; Refresh2(); }
                line.Follow();
            }
            if (ticks % 4 == 0 && finds.Search != null) finds.Tick();
            if (ticks % 4 == 0 && downloads.Busy) panel.Invalidate();
        }
        void ToggleSound() { soundOn = !soundOn; Refresh2(); }
        void Photo()
        {
            var b = Box;
            if (b == null) { Toast("Selecione uma câmera com imagem.", 4, null); return; }
            var folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyPictures), "Prime Câmeras");
            Directory.CreateDirectory(folder);
            string name;
            if (replaying) name = replay.Main.Name + " " + replay.Main.Now.ToString("yyyy-MM-dd HH-mm-ss");
            else name = grid.Selected.Session.Device.Name + " - " + grid.Selected.Session.Device.ChannelName(grid.Selected.Channel) + " " + DateTime.Now.ToString("yyyy-MM-dd HH-mm-ss");
            foreach (var c in Path.GetInvalidFileNameChars()) name = name.Replace(c, '-');
            var file = Path.Combine(folder, name.Replace('·', '-') + ".jpg");
            if (b.Player.Snapshot(file)) Toast("Foto salva em Imagens. Clique para abrir a pasta.", 6, () => Process.Start("explorer.exe", "/select,\"" + file + "\""));
            else Toast("Não foi possível salvar a foto.", 5, null);
        }
        void Toast(string text, int seconds, Action click)
        {
            toast.Text = text;
            toastClick = click;
            toast.Cursor = click == null ? Cursors.Default : Cursors.Hand;
            toast.Visible = true;
            toast.BringToFront();
            PlaceToast();
            toastClock.Stop();
            if (seconds > 0) { toastClock.Interval = seconds * 1000; toastClock.Start(); }
        }
        void PlaceToast()
        {
            int left = full ? 0 : Theme.S(264), foot = replaying ? Theme.S(104) + line.Need : full ? 0 : Theme.S(56);
            toast.Location = new Point(left + (ClientSize.Width - left - toast.PreferredSize.Width) / 2, ClientSize.Height - foot - toast.PreferredSize.Height - Theme.S(20));
        }

        void ToggleFull()
        {
            full = !full;
            SuspendLayout();
            if (full)
            {
                before = WindowState;
                normal = Bounds;
                WindowState = FormWindowState.Normal;
                FormBorderStyle = FormBorderStyle.None;
                Bounds = Screen.FromControl(this).Bounds;
            }
            else
            {
                FormBorderStyle = FormBorderStyle.Sizable;
                WindowState = before;
                if (before == FormWindowState.Normal) { Bounds = normal; normalSize = normal.Size; }
            }
            ResumeLayout();
            PerformLayout();
        }

        // --- Busca de pessoas e objetos ---
        void Find()
        {
            if (marking) { StopMarking(); return; }
            if (!replaying) GoReplay();
            if (replay.Main == null) { Toast("Escolha uma câmera nas gravações para buscar.", 5, null); return; }
            marking = findBtn.On = true;
            replay.Pause(true);
            replay.Marking(Marked);
            Toast("Clique na pessoa, ou arraste em volta do objeto. Esc cancela.", 0, null);
        }
        void StopMarking()
        {
            if (!marking) return;
            marking = findBtn.On = false;
            replay.Marking(null);
            toast.Visible = false;
        }
        void Marked(Track t, RectangleF r)
        {
            var at = t.Now;
            var picture = t.Video.Player.Grab();
            if (picture == null) { Toast("Espere a imagem aparecer e tente de novo.", 4, null); return; }
            StopMarking();
            Cursor = Cursors.WaitCursor;
            var v = Vision.Get();
            var f = Frame.From(picture, at);
            picture.Dispose();
            Cursor = Cursors.Default;
            var area = new RectangleF(r.X * f.W, r.Y * f.H, r.Width * f.W, r.Height * f.H);
            bool click = r.Width < 0.008f || r.Height < 0.008f;
            Found who = null;
            if (v != null)
            {
                var people = v.People(f, true).Where(x => x.Score > 0.35f).ToList();
                var mid = new PointF(area.X + area.Width / 2, area.Y + area.Height / 2);
                // Clique: a menor pessoa que contém o ponto. Arrasto: a que mais coincide com a área.
                who = click ? people.Where(x => x.Box.Contains(mid)).OrderBy(x => x.Box.Width * x.Box.Height).FirstOrDefault() : people.Where(x => Vision.Overlap(x.Box, area) > 0.35f).OrderByDescending(x => Vision.Overlap(x.Box, area)).FirstOrDefault();
            }
            if (click && who == null) { Toast(v == null ? Vision.Problem : "Não achei uma pessoa nesse ponto. Arraste em volta dela, ou do objeto.", 6, null); return; }
            var box = who != null ? who.Box : area;
            var source = new Source { Session = t.Session, Channel = t.Channel, File = t.File };
            // Os outros da imagem ajudam a separar pessoas com o mesmo uniforme.
            var others = who == null ? new List<float[]>() : v.People(f, true).Where(x => x.Score > 0.45f && Vision.Overlap(x.Box, box) < 0.3f).Take(8).Select(x => v.Look(f, x.Box)).ToList();
            AskSearch(source, at, f, box, others, who != null || v != null && area.Height > area.Width * 1.3f && area.Height > f.H * 0.12f ? v.Look(f, box) : null);
        }
        void AskSearch(Source source, DateTime at, Frame f, RectangleF box, List<float[]> others, float[] look)
        {
            float side = Math.Max(box.Width, box.Height) * 1.1f;
            var thumb = f.Cut(new RectangleF(box.X + box.Width / 2 - side / 2, box.Y + box.Height / 2 - side / 2, side, side), 96, 96);
            StartSearch(source, new SearchPlan { At = at, Look = look, Others = others, Area = new RectangleF(box.X / f.W, box.Y / f.H, box.Width / f.W, box.Height / f.H) }, thumb);
        }
        void StartSearch(Source source, SearchPlan plan, Bitmap thumb)
        {
            var places = new List<KeyValuePair<string, List<Source>>>();
            Action<string, List<Source>> add = (name, list) => { if (list.Count > 0 && !places.Any(p => p.Value.Count == list.Count)) places.Add(new KeyValuePair<string, List<Source>>(name + (list.Count > 1 ? " (" + list.Count + ")" : ""), list)); };
            add("Só esta", new List<Source> { source });
            if (source.File == null)
            {
                Func<Session, IEnumerable<Source>> of = s => Enumerable.Range(0, s.Device.Channels.Count).Select(i => new Source { Session = s, Channel = i });
                // A câmera de origem vai primeiro: os resultados mais prováveis aparecem logo.
                Func<IEnumerable<Source>, List<Source>> order = l => l.OrderBy(x => x.Session == source.Session && x.Channel == source.Channel ? 0 : x.Session == source.Session ? 1 : 2).ToList();
                add("Na tela", order(replay.Tracks.Where(x => x.Session != null).Select(x => new Source { Session = x.Session, Channel = x.Channel })));
                add("Este gravador", order(of(source.Session)));
                add("Todas", order(sessions.Where(s => s.State == Link.Online).SelectMany(of)));
            }
            using (var d = new SearchDialog(plan, thumb, plan.Look != null, places)) if (d.ShowDialog(this) != DialogResult.OK) return;
            plan.Title = plan.Kind == SearchKind.Person ? "Onde a pessoa andou" : plan.Kind == SearchKind.Left ? "Quem deixou o objeto" : "Quem levou o objeto";
            CloseFind();
            var search = new Search(plan, thumb);
            finds.Search = search;
            search.Start();
            PerformLayout();
        }
        void FollowPerson(Sighting s)
        {
            var look = s.Looks.FirstOrDefault();
            if (look == null) return;
            var square = new Bitmap(96, 96);
            using (var g = Graphics.FromImage(square)) g.DrawImage(s.Thumb, 20, 0, 56, 96);
            StartSearch(s.Source, new SearchPlan { At = s.Best, Look = look, Others = finds.Search.Results().Where(x => x != s).SelectMany(x => x.Looks.Take(1)).ToList(), Area = s.Box }, square);
        }
        void CloseFind()
        {
            if (finds.Search == null) return;
            finds.Search.Cancel();
            finds.Search = null;
            PerformLayout();
        }
        // Leva todas as câmeras da tela para o momento, incluindo a do resultado se ela não estiver lá.
        void GoSighting(Source s, DateTime t)
        {
            if (s.File != null) { if (fileOpen != s.File) OpenFile(s.File); replay.Pause(false); replay.Seek(replay.Tracks.ToList(), t); return; }
            if (fileOpen != null || replay.Find(s.Session, s.Channel) == null && !replay.Join(s.Session, s.Channel)) { Replay(s.Session, s.Channel, t); return; }
            replay.PickAll();
            replay.Pause(false);
            replay.Main = replay.Find(s.Session, s.Channel);
            replay.Seek(replay.Tracks.ToList(), t);
            Refresh2();
        }

        // --- Posições salvas ---
        void ShowViews(Control anchor)
        {
            var cam = Cam;
            if (Box == null || cam == "") { Toast("Selecione uma câmera com imagem.", 4, null); return; }
            var mine = config.Views.Where(v => v.Cam == cam).ToList();
            int w = Theme.S(280), y = Theme.S(12), x = Theme.S(12);
            var p = new Panel { BackColor = Theme.Panel, Width = w };
            Popup pop = null;
            foreach (var v in mine)
            {
                var view = v;
                int n = mine.IndexOf(v) + 1;
                p.Controls.Add(new Btn((n < 10 ? n + ". " : "") + v.Name, null, null, () => { pop.Close(); GoTo(view); }) { Location = new Point(x, y), Width = w - x * 2 - Theme.S(44) });
                p.Controls.Add(new Btn("", Glyph.Delete, "Apagar esta posição", () => { config.Views.Remove(view); config.Save(); pop.Close(); }) { Location = new Point(w - x - Theme.S(38), y) });
                y += Theme.S(42);
            }
            if (Box.Zoom > 1.01f)
            {
                var name = new Field("Nome da posição", false) { Location = new Point(x, y), Width = w - x * 2 };
                name.Text = "Posição " + (mine.Count + 1);
                p.Controls.Add(name);
                y += Theme.S(48);
                Action save = () => { var r = Box.View; config.Views.Add(new SavedView { Cam = cam, Name = name.Text.Trim() == "" ? "Posição" : name.Text.Trim(), X = r.X, Y = r.Y, W = r.Width }); config.Save(); pop.Close(); Toast("Posição salva. Use a tecla " + Math.Min(9, mine.Count + 1) + " para voltar a ela.", 5, null); };
                name.Box.KeyDown += (s, e) => { if (e.KeyCode == Keys.Enter) { e.SuppressKeyPress = true; save(); } };
                p.Controls.Add(new Btn("Salvar enquadramento atual", null, null, save) { Primary = true, Location = new Point(x, y), Width = w - x * 2 });
                y += Theme.S(48);
            }
            else
            {
                p.Controls.Add(new Label { Text = "Aproxime a imagem (roda do mouse ou marque uma área) e abra aqui para salvar a posição.", ForeColor = Theme.Muted, Location = new Point(x, y), Size = new Size(w - x * 2, Theme.S(62)) });
                y += Theme.S(68);
            }
            p.Height = y;
            pop = new Popup(p);
            pop.Above(anchor);
        }
        void GoTo(SavedView v) { if (Box != null) Box.SetView(new RectangleF((float)v.X, (float)v.Y, (float)v.W, (float)v.W)); }

        // --- Câmeras motorizadas ---
        void ShowPtz(Control anchor)
        {
            var t = grid.Selected;
            if (t == null || t.Empty || t.Session.State != Link.Online) { Toast("Selecione uma câmera conectada.", 4, null); return; }
            var s = t.Session;
            int ch = t.Channel, k = Theme.S(44), x = Theme.S(12);
            var p = new Panel { BackColor = Theme.Panel, Size = new Size(Theme.S(300), Theme.S(232)) };
            Action<string, string, uint, int, int> hold = (icon, tip, cmd, col, row) =>
            {
                var b = new Btn("", icon, tip, null) { Bounds = new Rectangle(x + col * k, x + row * k, k - Theme.S(4), k - Theme.S(4)) };
                b.MouseDown += (o, e) => s.Ptz(ch, cmd, 0, 5, 0, false);
                b.MouseUp += (o, e) => s.Ptz(ch, cmd, 0, 5, 0, true);
                p.Controls.Add(b);
            };
            hold(Glyph.Up, "Para cima", 0, 1, 0); hold(Glyph.Down, "Para baixo", 1, 1, 2); hold(Glyph.Left, "Esquerda", 2, 0, 1); hold(Glyph.Right, "Direita", 3, 2, 1);
            Action<string, uint, int, int> word = (text, cmd, px, row) =>
            {
                var b = new Btn(text, null, null, null) { Bounds = new Rectangle(px, x + row * k, Theme.S(66), k - Theme.S(4)) };
                b.MouseDown += (o, e) => s.Ptz(ch, cmd, 0, 5, 0, false);
                b.MouseUp += (o, e) => s.Ptz(ch, cmd, 0, 5, 0, true);
                p.Controls.Add(b);
            };
            int c2 = x + k * 3 + Theme.S(4);
            word("Zoom −", 5, c2, 0); word("Zoom +", 4, c2 + Theme.S(70), 0);
            word("Foco −", 7, c2, 1); word("Foco +", 6, c2 + Theme.S(70), 1);
            var num = new Field("Nº", false) { Location = new Point(x, x + k * 3 + Theme.S(6)), Width = Theme.S(56) };
            num.Text = "1";
            Func<int> preset = () => { int n; return int.TryParse(num.Text, out n) && n > 0 && n < 256 ? n : 0; };
            p.Controls.Add(num);
            p.Controls.Add(new Btn("Ir ao preset", null, null, () => { if (preset() > 0) s.Ptz(ch, 10, 0, preset(), 0, false); }) { Location = new Point(num.Right + Theme.S(6), num.Top + Theme.S(2)) });
            p.Controls.Add(new Btn("Gravar", null, "Guardar a posição atual da câmera neste preset do gravador", () => { if (preset() > 0) { s.Ptz(ch, 11, 0, preset(), 0, false); Toast("Preset " + preset() + " enviado para a câmera.", 4, null); } }) { Location = new Point(num.Right + Theme.S(122), num.Top + Theme.S(2)) });
            p.Controls.Add(new Label { Text = "Só câmeras motorizadas respondem.", Font = Theme.Small, ForeColor = Theme.Muted, AutoSize = true, Location = new Point(x - 2, num.Bottom + Theme.S(8)) });
            new Popup(p).Above(anchor);
        }

        // --- Teclado e roda do mouse ---
        protected override bool ProcessCmdKey(ref Message msg, Keys key)
        {
            if (key == Keys.F11) { ToggleFull(); return true; }
            var focus = FromHandle(msg.HWnd);
            if (focus is TextBox) return base.ProcessCmdKey(ref msg, key);
            if (key == Keys.Escape)
            {
                if (marking) StopMarking();
                else if (line.Cutting) Cutting(false);
                else if (full) ToggleFull();
                else if (replaying && replay.Shrink()) { }
                else if (!replaying && grid.Big != null) grid.Toggle(grid.Big);
                else if (Box != null) Box.ResetView();
                return true;
            }
            if (key >= Keys.D1 && key <= Keys.D9 || key >= Keys.NumPad1 && key <= Keys.NumPad9)
            {
                int n = key >= Keys.NumPad1 ? key - Keys.NumPad1 : key - Keys.D1;
                var v = config.Views.Where(x => x.Cam == Cam && Cam != "").Skip(n).FirstOrDefault();
                if (v != null) GoTo(v);
                return true;
            }
            switch (key)
            {
                case Keys.Oemplus: case Keys.Oemplus | Keys.Shift: case Keys.Add: if (Box != null) Box.ZoomBy(1.25f); return true;
                case Keys.OemMinus: case Keys.Subtract: if (Box != null) Box.ZoomBy(1 / 1.25f); return true;
                case Keys.D0: case Keys.NumPad0: if (Box != null) Box.ResetView(); return true;
                case Keys.M: ToggleSound(); return true;
                case Keys.F: Photo(); return true;
                case Keys.B: Find(); return true;
                case Keys.Delete: if (replaying && replay.Many) replay.Leave(replay.Main); else ClearSelected(); return true;
            }
            if (replaying)
                switch (key)
                {
                    case Keys.Space: TogglePlay(); return true;
                    case Keys.Control | Keys.A: replay.PickAll(); return true;
                    case Keys.Left: Skip(-10); return true;
                    case Keys.Right: Skip(10); return true;
                    case Keys.Up: SetSpeed(speeds.Index + 1); return true;
                    case Keys.Down: SetSpeed(speeds.Index - 1); return true;
                    case Keys.OemPeriod: StepFrame(); return true;
                }
            return base.ProcessCmdKey(ref msg, key);
        }
        // A roda vale para o que está sob o ponteiro, sem precisar clicar antes.
        public bool PreFilterMessage(ref Message m)
        {
            if (m.Msg != 0x20A) return false;
            var at = new Point((short)((long)m.LParam & 0xFFFF), (short)(((long)m.LParam >> 16) & 0xFFFF));
            var h = Win.WindowFromPoint(at);
            if (h == IntPtr.Zero || h == m.HWnd || FromHandle(h) == null) return false;
            Win.SendMessage(h, m.Msg, m.WParam, m.LParam);
            return true;
        }

        // --- Janela sem a barra de título do Windows ---
        // O Windows Forms soma a altura do título (que não existe aqui) toda vez que a janela volta ao tamanho normal.
        Size normalSize;
        FormWindowState lastState;
        protected override void OnResize(EventArgs e)
        {
            base.OnResize(e);
            if (full || !IsHandleCreated) return;
            var was = lastState;
            lastState = WindowState;
            if (lastState != FormWindowState.Normal) return;
            if (was == FormWindowState.Normal) { normalSize = Size; return; }
            var want = normalSize;
            if (!want.IsEmpty) BeginInvoke((Action)(() => { if (WindowState == FormWindowState.Normal && !full) Size = want; }));
        }
        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            Theme.DarkFrame(this);
            Win.SetWindowPos(Handle, IntPtr.Zero, 0, 0, 0, 0, 0x27);
        }
        protected override void WndProc(ref Message m)
        {
            if (!full && m.Msg == 0x83 && m.WParam != IntPtr.Zero)
            {
                var r = (NativeRect)System.Runtime.InteropServices.Marshal.PtrToStructure(m.LParam, typeof(NativeRect));
                int top = r.Top;
                base.WndProc(ref m);
                r = (NativeRect)System.Runtime.InteropServices.Marshal.PtrToStructure(m.LParam, typeof(NativeRect));
                r.Top = top + (Win.IsZoomed(Handle) ? Win.GetSystemMetrics(33) + Win.GetSystemMetrics(92) : 0);
                System.Runtime.InteropServices.Marshal.StructureToPtr(r, m.LParam, false);
                m.Result = IntPtr.Zero;
                return;
            }
            base.WndProc(ref m);
            if (!full && m.Msg == 0x84 && (int)m.Result == 1)
            {
                var p = PointToClient(new Point((short)((long)m.LParam & 0xFFFF), (short)(((long)m.LParam >> 16) & 0xFFFF)));
                if (p.Y < Theme.S(6) && WindowState != FormWindowState.Maximized) m.Result = (IntPtr)12;
                else if (p.Y < Theme.S(48)) m.Result = (IntPtr)2;
            }
        }
        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            if (downloads.Busy && e.CloseReason == CloseReason.UserClosing && MessageBox.Show(this, "Ainda há vídeos sendo baixados ou convertidos. Fechar e cancelar?", Text, MessageBoxButtons.YesNo) != DialogResult.Yes) { e.Cancel = true; return; }
            clock.Stop();
            config.Maximized = (full ? before : WindowState) == FormWindowState.Maximized;
            config.Save();
            Hide();
            downloads.CancelAll();
            if (finds.Search != null) finds.Search.Cancel();
            // Sai na hora para quem usa; dá um instante para avisar os gravadores.
            replay.Close();
            foreach (var t in grid.Tiles) t.Release();
            var done = new CountdownEvent(sessions.Count + 1);
            foreach (var s in sessions) { s.Close2(() => done.Signal()); }
            done.Signal();
            done.Wait(4000);   // a janela já sumiu; sem o aviso, o gravador segura a conexão antiga
            Environment.Exit(0);
        }
    }
}

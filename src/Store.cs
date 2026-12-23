// Configuração em %LOCALAPPDATA%\PrimeCameras e importação dos dispositivos do SIM Next.
using System;
using System.Collections.Generic;
using System.Data.Common;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Web.Script.Serialization;

namespace PrimeCameras
{
    public class Device
    {
        public string Id { get; set; }
        public string Name { get; set; }
        public string Host { get; set; }
        public int Port { get; set; }
        public string Serial { get; set; }
        public bool Cloud { get; set; }
        public bool Compat { get; set; }
        public string User { get; set; }
        public string Secret { get; set; }
        public string Refused { get; set; }   // a senha (cifrada) que o gravador já recusou: não é tentada de novo sozinha
        public List<string> Channels { get; set; }
        public Device() { Id = Guid.NewGuid().ToString("N").Substring(0, 8); Name = Host = Serial = Secret = ""; User = "admin"; Port = 37777; Channels = new List<string>(); }

        // A senha fica cifrada pelo Windows: só este usuário, neste computador, consegue ler.
        [ScriptIgnore]
        public string Password
        {
            get
            {
                if (string.IsNullOrEmpty(Secret)) return "";
                try { return Encoding.UTF8.GetString(ProtectedData.Unprotect(Convert.FromBase64String(Secret), null, DataProtectionScope.CurrentUser)); }
                catch (CryptographicException) { return ""; }
                catch (FormatException) { return ""; }
            }
            set { Secret = string.IsNullOrEmpty(value) ? "" : Convert.ToBase64String(ProtectedData.Protect(Encoding.UTF8.GetBytes(value), null, DataProtectionScope.CurrentUser)); }
        }
        public string ChannelName(int i) { return i < Channels.Count && !string.IsNullOrWhiteSpace(Channels[i]) ? Channels[i] : "Câmera " + (i + 1); }
    }

    // Um enquadramento salvo: a parte da imagem que aparece, de 0 a 1.
    public class SavedView
    {
        public string Cam { get; set; }
        public string Name { get; set; }
        public double X { get; set; }
        public double Y { get; set; }
        public double W { get; set; }
    }

    public class Config
    {
        public List<Device> Devices { get; set; }
        public List<SavedView> Views { get; set; }
        public List<string> Cells { get; set; }
        public int Grid { get; set; }
        public bool Fill { get; set; }
        public bool Maximized { get; set; }
        public List<string> Closed { get; set; }
        public Config() { Devices = new List<Device>(); Views = new List<SavedView>(); Cells = new List<string>(); Closed = new List<string>(); Grid = 2; Fill = true; Maximized = true; }

        public static readonly string Folder = Environment.GetEnvironmentVariable("PRIMECAMERAS_DADOS")
            ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "PrimeCameras");
        static string FilePath { get { return Path.Combine(Folder, "config.json"); } }

        public static Config Load()
        {
            foreach (var file in new[] { FilePath, FilePath + ".bak" })
            {
                try
                {
                    if (!File.Exists(file)) continue;
                    var c = new JavaScriptSerializer().Deserialize<Config>(File.ReadAllText(file));
                    if (c != null && c.Devices != null) return c;
                }
                catch (Exception e) { Log.Write("config", e.Message); }
            }
            return new Config();
        }
        public void Save()
        {
            try
            {
                Directory.CreateDirectory(Folder);
                var tmp = FilePath + ".tmp";
                File.WriteAllText(tmp, new JavaScriptSerializer().Serialize(this));
                if (File.Exists(FilePath)) File.Replace(tmp, FilePath, FilePath + ".bak");
                else File.Move(tmp, FilePath);
            }
            catch (Exception e) { Log.Write("config", e.Message); }
        }
    }

    public static class Log
    {
        static readonly object gate = new object();
        public static void Write(string area, string text)
        {
            lock (gate)
            {
                try
                {
                    Directory.CreateDirectory(Config.Folder);
                    var f = Path.Combine(Config.Folder, "log.txt");
                    if (File.Exists(f) && new FileInfo(f).Length > 500000) File.Delete(f);
                    File.AppendAllText(f, DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss.fff") + " [" + area + "] " + text + "\r\n");
                }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
            }
        }
    }

    public static class SimNext
    {
        static string folder;
        public static string Folder
        {
            get
            {
                if (folder != null) return folder;
                var pf = Environment.GetEnvironmentVariable("ProgramW6432") ?? Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
                var options = new List<string> { Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "sdk"), Path.Combine(pf, @"Intelbras\SIMNext\SIM Next") };
                folder = options.FirstOrDefault(p => File.Exists(Path.Combine(p, "dhnetsdk.dll"))) ?? "";
                return folder;
            }
        }
        static string Database { get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), @"Intelbras\SIMNext\DatabaseContext.sdf"); } }
        public static bool CanImport { get { return Folder != "" && File.Exists(Database); } }

        public class Import { public List<Device> Devices = new List<Device>(); public List<string> Cells = new List<string>(); public int Grid = 4; public bool Fill = true; }

        // Lê uma cópia do banco. As senhas não são lidas: o usuário informa de novo.
        public static Import Read()
        {
            var tmp = Path.Combine(Path.GetTempPath(), "primecameras-" + Guid.NewGuid().ToString("N") + ".sdf");
            try
            {
                using (var from = new FileStream(Database, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                using (var to = File.Create(tmp)) from.CopyTo(to);
                var asm = Assembly.LoadFrom(Path.Combine(Folder, "System.Data.SqlServerCe.dll"));
                using (var db = (DbConnection)Activator.CreateInstance(asm.GetType("System.Data.SqlServerCe.SqlCeConnection"), "Data Source=" + tmp + ";Max Database Size=4000"))
                {
                    db.Open();
                    var result = new Import();
                    var byId = new Dictionary<long, Device>();
                    Query(db, "select Id,Name,SerialNumber,Address,Port,UserName,CompatibilityMode,MainIPAddress,DomainAddress,IsMainIPEnabled,IsDomainEnabled,IsIntelbrasCloudEnabled from Device order by Id", r =>
                    {
                        var d = new Device { Name = Text(r, 1), Serial = Text(r, 2), Port = r.IsDBNull(4) ? 37777 : Convert.ToInt32(r.GetValue(4)), User = Text(r, 5), Compat = Flag(r, 6), Cloud = Flag(r, 11) };
                        d.Host = Flag(r, 9) ? Text(r, 7) : Flag(r, 10) ? Text(r, 8) : "";
                        if (d.Host == "" && !d.Cloud) d.Host = Text(r, 3);
                        byId[Convert.ToInt64(r.GetValue(0))] = d;
                        result.Devices.Add(d);
                    });
                    var cams = new Dictionary<long, string>();
                    Query(db, "select Id,DeviceId,Number,Name from Channel order by DeviceId,Number", r =>
                    {
                        Device d;
                        if (r.IsDBNull(1) || !byId.TryGetValue(Convert.ToInt64(r.GetValue(1)), out d)) return;
                        int n = Convert.ToInt32(r.GetValue(2));
                        if (n < 0 || n > 255) return;
                        while (d.Channels.Count <= n) d.Channels.Add("");
                        d.Channels[n] = Text(r, 3);
                        cams[Convert.ToInt64(r.GetValue(0))] = d.Id + ":" + n;
                    });
                    Query(db, "select [Index],OpenChannelStream_ChannelId from LayoutChannelIndex order by LayoutCompositionId,[Index]", r =>
                    {
                        string cam;
                        if (!r.IsDBNull(1) && cams.TryGetValue(Convert.ToInt64(r.GetValue(1)), out cam) && !result.Cells.Contains(cam)) result.Cells.Add(cam);
                    });
                    Query(db, "select ColumnSize from Layout", r => { if (!r.IsDBNull(0)) result.Grid = Math.Max(1, Math.Min(5, Convert.ToInt32(r.GetValue(0)))); });
                    Query(db, "select SelectedVisualizationAspectRatio from SystemSettings", r => { if (!r.IsDBNull(0)) result.Fill = Convert.ToInt32(r.GetValue(0)) == 1; });
                    return result;
                }
            }
            finally { try { File.Delete(tmp); } catch (IOException) { } }
        }
        static void Query(DbConnection db, string sql, Action<DbDataReader> row)
        {
            using (var c = db.CreateCommand()) { c.CommandText = sql; using (var r = c.ExecuteReader()) while (r.Read()) row(r); }
        }
        static string Text(DbDataReader r, int i) { return r.IsDBNull(i) ? "" : Convert.ToString(r.GetValue(i)).Trim(); }
        static bool Flag(DbDataReader r, int i) { return !r.IsDBNull(i) && Convert.ToBoolean(r.GetValue(i)); }
    }
}

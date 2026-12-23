using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Windows.Forms;
using Microsoft.Win32;

namespace PrimeCameras
{
    static class Uninstaller
    {
        // As configurações em %LOCALAPPDATA%\PrimeCameras ficam, para uma reinstalação não pedir as senhas de novo.
        public static int Run(bool quiet)
        {
            if (!quiet && MessageBox.Show("Remover o " + AppInfo.Name + " deste computador?\r\n\r\nOs gravadores salvos e os vídeos baixados são mantidos.",
                    AppInfo.Name, MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return 2;

            // Um download pode estar em andamento: quem fecha é a pessoa.
            int me = Process.GetCurrentProcess().Id;
            if (Process.GetProcessesByName(Path.GetFileNameWithoutExtension(AppInfo.ExeName)).Any(p => p.Id != me))
            {
                if (!quiet) MessageBox.Show("O " + AppInfo.Name + " está aberto. Feche a janela e tente de novo.", AppInfo.Name, MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return 1;
            }

            string dir = AppDomain.CurrentDomain.BaseDirectory.TrimEnd('\\');
            if (!string.Equals(dir, AppInfo.InstallDir, StringComparison.OrdinalIgnoreCase)) return 1; // cópia avulsa, fora da pasta de instalação

            try { File.Delete(AppInfo.Shortcut); } catch { }
            Registry.CurrentUser.DeleteSubKeyTree(AppInfo.UninstallKey, false);

            // A pasta só pode ser apagada depois que este processo fechar.
            Process.Start(new ProcessStartInfo("cmd.exe", "/c ping 127.0.0.1 -n 3 >nul & rmdir /s /q \"" + dir + "\"")
                { CreateNoWindow = true, UseShellExecute = false, WorkingDirectory = Path.GetTempPath() });
            if (!quiet) MessageBox.Show("O " + AppInfo.Name + " foi removido.", AppInfo.Name, MessageBoxButtons.OK, MessageBoxIcon.Information);
            return 0;
        }
    }
}

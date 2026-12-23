using System;
using System.IO;
using System.Reflection;

[assembly: AssemblyVersion(PrimeCameras.AppInfo.Version + ".0")]
[assembly: AssemblyFileVersion(PrimeCameras.AppInfo.Version + ".0")]

namespace PrimeCameras
{
    // Usado pelo app e pelo instalador. Name é o nome em Aplicativos instalados, por onde o NextApps acha o programa.
    static class AppInfo
    {
        public const string Name = "Prime Câmeras";
        public const string Version = "1.0.0";
        public const string ExeName = "PrimeCameras.exe";
        public const string UninstallKey = @"Software\Microsoft\Windows\CurrentVersion\Uninstall\PrimeCameras";

        public static string InstallDir { get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs", Name); } }
        public static string Shortcut { get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Programs), Name + ".lnk"); } }
    }
}

// Funções nativas usadas pelo app: rede dos gravadores (dhnetsdk) e reprodução de vídeo (dhplay).
// As DLLs são as do próprio SIM Next instalado; nada delas é copiado para cá.
using System;
using System.Runtime.InteropServices;
using System.Text;

namespace PrimeCameras
{
    [StructLayout(LayoutKind.Sequential)]
    public struct NetTime
    {
        public uint Year, Month, Day, Hour, Minute, Second;
        public NetTime(DateTime t) { Year = (uint)t.Year; Month = (uint)t.Month; Day = (uint)t.Day; Hour = (uint)t.Hour; Minute = (uint)t.Minute; Second = (uint)t.Second; }
        public DateTime? ToDate()
        {
            if (Year < 2000 || Year > 2100 || Month < 1 || Month > 12 || Day < 1 || Day > 31 || Hour > 24 || Minute > 59 || Second > 60) return null;
            try { return new DateTime((int)Year, (int)Month, (int)Day).AddSeconds(Hour * 3600 + Minute * 60 + Second); }
            catch (ArgumentException) { return null; }
        }
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Ansi)]
    public struct DeviceInfo
    {
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 48)] public string Serial;
        public int AlarmIn, AlarmOut, Disks, Type, Channels;
        public byte LimitLogin, LeftLogTimes;
        public short Reserved1;
        public int LockLeftTime;
        [MarshalAs(UnmanagedType.ByValArray, SizeConst = 24)] public byte[] Reserved;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Ansi)]
    public struct LoginIn
    {
        public uint Size;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 64)] public string Ip;
        public int Port;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 64)] public string User;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 64)] public string Password;
        public int SpecCap;
        public int Reserved;
        public IntPtr CapParam;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Ansi)]
    public struct LoginOut
    {
        public uint Size;
        public DeviceInfo Info;
        public int Error;
        [MarshalAs(UnmanagedType.ByValArray, SizeConst = 132)] public byte[] Reserved;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct NetParam
    {
        public int WaitTime, ConnectTime, ConnectTryNum, SubConnectSpaceTime, GetDevInfoTime, ConnectBufSize, GetConnInfoTime, SearchRecordTime, SubDisconnectTime;
        public byte NetType, PlaybackBufSize, DetectDisconnTime, KeepLifeInterval;
        public int PicBufSize, Reserved;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Ansi)]
    public struct RecordFile
    {
        public uint Channel;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 124)] public string FileName;
        public uint Frames, Size;
        public NetTime Start, End;
        public uint Drive, Cluster;
        public byte Type, Important, Hint, RecType;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct PlaybackIn
    {
        public NetTime Start, Stop;
        public IntPtr Window;
        public Net.PosCallback Pos;
        public IntPtr PosUser;
        public Net.DataCallback Data;
        public IntPtr DataUser;
        public int Direction, WaitTime;
        [MarshalAs(UnmanagedType.ByValArray, SizeConst = 1024)] public byte[] Reserved;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct PlaybackOut { [MarshalAs(UnmanagedType.ByValArray, SizeConst = 1024)] public byte[] Reserved; }

    [StructLayout(LayoutKind.Sequential)]
    public struct NativeRect { public int Left, Top, Right, Bottom; }

    public static class Net
    {
        const string D = "dhnetsdk.dll";
        public const int StreamMain = 0, StreamSub = 3;
        public const int CapTcp = 0, CapP2P = 19;
        public const int ModeRecordStream = 6;

        public delegate void LinkCallback(IntPtr login, IntPtr ip, int port, IntPtr user);
        public delegate void PosCallback(IntPtr handle, uint total, uint done, IntPtr user);
        // Devolver 0 faz o SDK repetir o mesmo bloco: é assim que o player dita o ritmo da rede.
        public delegate int DataCallback(IntPtr handle, uint type, IntPtr buffer, uint size, IntPtr user);
        public delegate void RealCallback(IntPtr handle, uint type, IntPtr buffer, uint size, int param, IntPtr user);
        public delegate void RealClosedCallback(IntPtr handle, int reason, IntPtr param, IntPtr user);
        // O 5º parâmetro é uma estrutura grande por valor, que em 64 bits chega como ponteiro.
        public delegate void DownloadCallback(IntPtr handle, uint total, uint done, int index, IntPtr file, IntPtr user);

        [DllImport(D)] public static extern bool CLIENT_InitEx(LinkCallback lost, IntPtr user, IntPtr param);
        [DllImport(D)] public static extern void CLIENT_SetAutoReconnect(LinkCallback back, IntPtr user);
        [DllImport(D)] public static extern void CLIENT_SetNetworkParam(ref NetParam p);
        [DllImport(D)] public static extern int CLIENT_GetLastError();
        [DllImport(D)] public static extern IntPtr CLIENT_LoginWithHighLevelSecurity(ref LoginIn input, ref LoginOut output);
        [DllImport(D, CharSet = CharSet.Ansi)] public static extern IntPtr CLIENT_LoginEx2(string ip, ushort port, string user, string pass, int cap, IntPtr param, ref DeviceInfo info, ref int error);
        [DllImport(D)] public static extern bool CLIENT_Logout(IntPtr login);
        [DllImport(D)] public static extern bool CLIENT_QueryChannelName(IntPtr login, IntPtr buffer, int size, ref int count, int wait);
        [DllImport(D)] public static extern IntPtr CLIENT_StartRealPlay(IntPtr login, int channel, IntPtr window, int type, RealCallback data, RealClosedCallback closed, IntPtr user, uint wait);
        [DllImport(D)] public static extern bool CLIENT_StopRealPlayEx(IntPtr handle);
        [DllImport(D)] public static extern bool CLIENT_SetDeviceMode(IntPtr login, int mode, ref int value);
        [DllImport(D)] public static extern bool CLIENT_QueryRecordFile(IntPtr login, int channel, int type, ref NetTime start, ref NetTime end, IntPtr card, IntPtr buffer, int size, ref int count, int wait, bool byTime);
        [DllImport(D)] public static extern IntPtr CLIENT_PlayBackByTimeEx2(IntPtr login, int channel, ref PlaybackIn input, ref PlaybackOut output);
        [DllImport(D)] public static extern bool CLIENT_StopPlayBack(IntPtr handle);
        [DllImport(D, CharSet = CharSet.Ansi)] public static extern IntPtr CLIENT_DownloadByTimeEx(IntPtr login, int channel, int type, ref NetTime start, ref NetTime end, string file, DownloadCallback pos, IntPtr posUser, DataCallback data, IntPtr dataUser, IntPtr reserved);
        [DllImport(D)] public static extern bool CLIENT_StopDownload(IntPtr handle);
        [DllImport(D)] public static extern bool CLIENT_DHPTZControlEx2(IntPtr login, int channel, uint command, int p1, int p2, int p3, bool stop, IntPtr p4);
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct FrameInfo { public int Width, Height, Stamp, Type, Rate; }

    public static class Play
    {
        [UnmanagedFunctionPointer(CallingConvention.StdCall)] public delegate void DecodeCallback(int port, IntPtr buffer, int size, ref FrameInfo info, IntPtr user, int reserved);
        [DllImport(D)] public static extern bool PLAY_SetDecCallBackEx(int port, DecodeCallback callback, IntPtr user);
        const string D = "dhplay.dll";
        [DllImport(D)] public static extern bool PLAY_GetPicBMP(int port, byte[] buffer, uint size, ref uint written);
        [DllImport(D)] public static extern bool PLAY_GetFreePort(out int port);
        [DllImport(D)] public static extern bool PLAY_ReleasePort(int port);
        [DllImport(D)] public static extern bool PLAY_SetStreamOpenMode(int port, uint mode);
        [DllImport(D)] public static extern bool PLAY_OpenStream(int port, IntPtr head, uint size, uint buffer);
        [DllImport(D)] public static extern bool PLAY_CloseStream(int port);
        [DllImport(D)] public static extern bool PLAY_InputData(int port, IntPtr data, uint size);
        [DllImport(D)] public static extern bool PLAY_ResetBuffer(int port, uint type);
        [DllImport(D, CharSet = CharSet.Ansi)] public static extern bool PLAY_OpenFile(int port, string file);
        [DllImport(D)] public static extern bool PLAY_CloseFile(int port);
        [DllImport(D)] public static extern bool PLAY_Play(int port, IntPtr window);
        [DllImport(D)] public static extern bool PLAY_Stop(int port);
        [DllImport(D)] public static extern bool PLAY_Pause(int port, uint pause);
        [DllImport(D)] public static extern bool PLAY_OneByOne(int port);
        [DllImport(D)] public static extern bool PLAY_SetPlaySpeed(int port, float speed);
        [DllImport(D)] public static extern uint PLAY_GetFileTime(int port);
        [DllImport(D)] public static extern uint PLAY_GetPlayedTimeEx(int port);
        [DllImport(D)] public static extern bool PLAY_SetPlayedTimeEx(int port, uint ms);
        [DllImport(D)] public static extern bool PLAY_GetPictureSize(int port, out int w, out int h);
        [DllImport(D)] public static extern bool PLAY_SetDisplayRegion(int port, uint region, ref NativeRect rect, IntPtr window, bool enable);
        [DllImport(D)] public static extern bool PLAY_RefreshPlay(int port);
        [DllImport(D)] public static extern bool PLAY_PlaySound(int port);
        [DllImport(D)] public static extern bool PLAY_StopSound();
        [DllImport(D, CharSet = CharSet.Ansi)] public static extern bool PLAY_CatchPicEx(int port, string file, int format);
        [DllImport(D)] public static extern bool PLAY_QueryInfo(int port, int command, ref NetTime time, int size, ref int written);
    }

    public static class Win
    {
        [DllImport("kernel32", CharSet = CharSet.Unicode)] public static extern bool SetDllDirectory(string path);
        [DllImport("kernel32", CharSet = CharSet.Unicode)] public static extern IntPtr LoadLibrary(string path);
        [DllImport("user32")] public static extern IntPtr SendMessage(IntPtr h, int m, IntPtr w, IntPtr l);
        [DllImport("user32", CharSet = CharSet.Unicode)] public static extern IntPtr SendMessage(IntPtr h, int m, IntPtr w, string l);
        [DllImport("user32")] public static extern IntPtr WindowFromPoint(System.Drawing.Point p);
        [DllImport("user32")] public static extern int GetSystemMetrics(int i);
        [DllImport("user32")] public static extern bool SetWindowPos(IntPtr h, IntPtr after, int x, int y, int w, int hh, uint flags);
        [DllImport("user32")] public static extern bool IsZoomed(IntPtr h);
        [DllImport("user32")] public static extern bool SetForegroundWindow(IntPtr h);
        [DllImport("dwmapi")] public static extern int DwmSetWindowAttribute(IntPtr h, int attr, ref int value, int size);
    }
}

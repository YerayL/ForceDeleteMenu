using System;
using System.IO;
using System.Text;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

internal static class Native
{
    [StructLayout(LayoutKind.Sequential)]
    internal struct FileInfo
    {
        internal uint Attributes, CreatedLow, CreatedHigh, AccessLow, AccessHigh, WrittenLow, WrittenHigh;
        internal uint Volume, SizeHigh, SizeLow, Links, IdHigh, IdLow;
        internal bool Directory { get { return (Attributes & 16) != 0; } }
        internal bool Reparse { get { return (Attributes & 1024) != 0; } }
        internal string Key { get { return String.Format("{0:X8}:{1:X8}{2:X8}:{3:X8}{4:X8}:{5}", Volume, IdHigh, IdLow, CreatedHigh, CreatedLow, Attributes & 1040); } }
    }
    [StructLayout(LayoutKind.Sequential, CharSet=CharSet.Unicode)]
    struct FindData
    {
        public uint Attributes, C1, C2, A1, A2, W1, W2, S1, S2, Tag, Reserved;
        [MarshalAs(UnmanagedType.ByValTStr,SizeConst=260)] public string Name;
        [MarshalAs(UnmanagedType.ByValTStr,SizeConst=14)] public string Alt;
    }
    [DllImport("kernel32.dll",CharSet=CharSet.Unicode,SetLastError=true)]
    static extern SafeFileHandle CreateFileW(string path,uint access,uint share,IntPtr sa,uint disposition,uint flags,IntPtr template);
    [DllImport("kernel32.dll",CharSet=CharSet.Unicode,SetLastError=true)]
    static extern uint GetFinalPathNameByHandleW(SafeFileHandle handle, StringBuilder output, uint size, uint flags);
    [DllImport("kernel32.dll",SetLastError=true)]
    internal static extern bool GetFileInformationByHandle(SafeFileHandle handle,out FileInfo data);
    [DllImport("kernel32.dll",SetLastError=true)]
    internal static extern bool SetFileInformationByHandle(SafeFileHandle handle,int kind,ref uint value,uint size);
    [DllImport("kernel32.dll", CharSet=CharSet.Unicode,SetLastError=true)]
    static extern IntPtr FindFirstFileW(string path,out FindData data);
    [DllImport("kernel32.dll", CharSet=CharSet.Unicode,SetLastError=true)]
    static extern bool FindNextFileW(IntPtr handle,out FindData data);
    [DllImport("kernel32.dll")] static extern bool FindClose(IntPtr h);
    [DllImport("kernel32.dll", CharSet=CharSet.Unicode,SetLastError=true)]
    internal static extern uint GetFileAttributesW(string path);
    [DllImport("kernel32.dll", CharSet=CharSet.Unicode)]
    internal static extern uint GetDriveTypeW(string path);

    // Open the named entry itself, including for junctions and symbolic links.
    internal static SafeFileHandle Open(string path,bool delete,bool pin)
    {
        return CreateFileW(@"\\?\"+path,delete ? 0x10080u : 0x80u,pin ? 3u : 7u,IntPtr.Zero,3,0x02200000,IntPtr.Zero);
    }
    internal static string FinalPath(SafeFileHandle h)
    {
        var b = new StringBuilder(32768);
        uint n = GetFinalPathNameByHandleW(h,b,(uint)b.Capacity,0);
        if(n==0 || n>=b.Capacity || !b.ToString().StartsWith(@"\\?\",StringComparison.Ordinal))
            throw new IOException("无法核实实际路径，已停止操作。");
        return b.ToString().Substring(4);
    }
    internal static List<string> Children(string path)
    {
        var entries = new List<string>();
        FindData data;
        IntPtr h = FindFirstFileW(@"\\?\"+path+@"\*",out data);
        if(h==new IntPtr(-1))
        {
            int err=Marshal.GetLastWin32Error();
            if(err==2) return entries;
            throw new Failure(path,err);
        }
        try
        {
            do
            {
                if(data.Name!="." && data.Name!="..") entries.Add(data.Name);
            } while(FindNextFileW(h,out data));
            int e=Marshal.GetLastWin32Error();
            if(e!=18) throw new Failure(path,e);
        }
        finally { FindClose(h); }
        return entries;
    }

    [StructLayout(LayoutKind.Sequential)] struct Status { public IntPtr Result,Information; }
    [DllImport("ntdll.dll")] static extern int NtQueryInformationFile(SafeFileHandle h,out Status status,[Out] byte[] data,uint size,int kind);
    internal static HashSet<int> Owners(SafeFileHandle h)
    {
        // FileProcessIdsUsingFileInformation is pointer-aligned, including the count's padding.
        var ids = new HashSet<int>();
        var buffer = new byte[65536];
        Status status;
        if(NtQueryInformationFile(h,out status,buffer,(uint)buffer.Length,47)==0)
        {
            int count=BitConverter.ToInt32(buffer,0);
            if(count<0 || count>=buffer.Length/IntPtr.Size) return ids;
            for(int i=1;i<=count;i++) ids.Add(BitConverter.ToInt32(buffer,i*IntPtr.Size));
        }
        return ids;
    }

    [DllImport("kernel32.dll",SetLastError=true)]
    internal static extern SafeProcessHandle OpenProcess(uint access,bool inherit,int pid);
    [DllImport("kernel32.dll",SetLastError=true)]
    internal static extern bool GetProcessTimes(SafeProcessHandle h,out long created,out long exited,out long kernel,out long user);
    [DllImport("kernel32.dll",SetLastError=true)]
    internal static extern bool IsProcessCritical(SafeProcessHandle h,out bool critical);
    [DllImport("kernel32.dll",SetLastError=true)]
    internal static extern bool ProcessIdToSessionId(int pid,out uint session);
    [DllImport("kernel32.dll",CharSet=CharSet.Unicode,SetLastError=true)]
    internal static extern bool QueryFullProcessImageNameW(SafeProcessHandle h,uint flags,StringBuilder name,ref int length);
    [DllImport("advapi32.dll",SetLastError=true)]
    internal static extern bool OpenProcessToken(SafeProcessHandle h,uint desired,out SafeAccessTokenHandle token);
    [DllImport("kernel32.dll",SetLastError=true)]
    internal static extern bool TerminateProcess(SafeProcessHandle h,uint code);
    [DllImport("kernel32.dll")]
    internal static extern uint WaitForSingleObject(SafeProcessHandle h,uint ms);
    [DllImport("shell32.dll",CharSet=CharSet.Unicode)]
    internal static extern void SHChangeNotify(uint what,uint flags,string path,IntPtr other);
}

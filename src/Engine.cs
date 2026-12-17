using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using Microsoft.Win32.SafeHandles;

internal sealed class Failure:IOException
{
    internal readonly int Code;
    internal Failure(string path,int code):base(new Win32Exception(code).Message.Trim()+"  ("+code+")\n"+path)
    { Code=code; }
}

internal sealed class Plan
{
    internal readonly Dictionary<int,Owner> Owners=new Dictionary<int,Owner>();
    internal int Count, Locked;
    internal bool Folder, Link;
    internal bool Blocked { get { return Owners.Values.Any(x=>x.Problem!=null); } }
    internal bool NeedsAdmin { get { return Owners.Values.Any(x=>x.AccessDenied); } }
}

internal sealed class Job
{
    internal readonly string Target;
    internal int Deleted;
    string key;
    readonly CancellationToken token;
    internal volatile int Visited;
    static readonly StringComparison IC=StringComparison.OrdinalIgnoreCase;
    static string Special(Environment.SpecialFolder which) { return Environment.GetFolderPath(which); }
    static readonly string[] Keep={
        Special(Environment.SpecialFolder.UserProfile),Special(Environment.SpecialFolder.DesktopDirectory),
        Special(Environment.SpecialFolder.MyDocuments),Special(Environment.SpecialFolder.MyPictures),
        Special(Environment.SpecialFolder.MyMusic),Special(Environment.SpecialFolder.MyVideos),
        Special(Environment.SpecialFolder.ProgramFiles),Special(Environment.SpecialFolder.ProgramFilesX86),
        Special(Environment.SpecialFolder.CommonApplicationData),Special(Environment.SpecialFolder.LocalApplicationData),
        Special(Environment.SpecialFolder.ApplicationData),Special(Environment.SpecialFolder.CommonDesktopDirectory),
        Environment.GetEnvironmentVariable("PUBLIC"),Environment.GetEnvironmentVariable("OneDrive"),
        Path.GetDirectoryName(typeof(Job).Assembly.Location)
    };
    static readonly string[] SystemTrees={
        Special(Environment.SpecialFolder.Windows),Path.GetDirectoryName(typeof(Job).Assembly.Location)
    };
    internal Job(string path,CancellationToken cancel)
    {
        if(String.IsNullOrEmpty(path) || path.Length<=3 || !Char.IsLetter(path[0]) ||
           path.Substring(1,2)!=@":\" || path.IndexOf(':',2)>=0 || path.IndexOfAny(new[]{'*','?','/','"','<','>','|'})>=0 ||
           path.Substring(3).Split('\\').Any(x=>x=="" || x=="." || x==".." || x.Any(c=>c<32)))
            throw new IOException("请选择本地磁盘中的单个文件或文件夹。不能删除磁盘根目录。");
        uint drive=Native.GetDriveTypeW(path.Substring(0,3));
        if(drive!=2 && drive!=3) throw new IOException("此工具仅处理本地磁盘和可移动磁盘中的项目。");
        Target=path; token=cancel;
        Protect(path);
    }
    static void Protect(string p)
    {
        if(p.Length<=3 || !p.Substring(1,2).Equals(@":\",IC))
            throw new IOException("无法安全识别磁盘路径。");
        foreach(string s in Keep)
            if(!String.IsNullOrEmpty(s) && (p.Equals(s,IC) || s.StartsWith(p+"\\",IC)))
                throw new IOException("为防止误删，不能删除这个重要目录。请选择其中的具体项目。");
        foreach(string s in SystemTrees)
            if(!String.IsNullOrEmpty(s) && (p.Equals(s,IC) || p.StartsWith(s+"\\",IC)))
                throw new IOException("不能删除 Windows 目录或本工具的安装目录中的项目。");
        string segment=p.Substring(3).Split('\\')[0];
        if(new[]{"Boot","EFI","Recovery","System Volume Information","$Recycle.Bin","bootmgr","pagefile.sys","swapfile.sys","hiberfil.sys"}
           .Any(x=>x.Equals(segment,IC)))
            throw new IOException("不能强制删除受保护的系统项目。");
    }
    // Keep every parent stable for the walk. Never descend through a reparse point.
    List<SafeFileHandle> PinParents()
    {
        var handles=new List<SafeFileHandle>();
        try
        {
            for(int i=Target.IndexOf('\\',3);i>=0;i=Target.IndexOf('\\',i+1))
            {
                string p=Target.Substring(0,i);
                var h=Native.Open(p,false,true);
                if(h.IsInvalid) throw new Failure(p,Marshal.GetLastWin32Error());
                handles.Add(h);
                Native.FileInfo f;
                if(!Native.GetFileInformationByHandle(h,out f)) throw new Failure(p,Marshal.GetLastWin32Error());
                if(f.Reparse || !f.Directory) throw new IOException("上级路径包含链接或重解析点。请从实际位置选择项目。\n"+p);
            }
            return handles;
        }
        catch { foreach(var h in handles) h.Dispose(); throw; }
    }
    internal Plan Scan() { return Walk(false); }
    Plan Walk(bool erase)
    {
        Visited=0;
        var p=new Plan();
        var parents=PinParents();
        try { Visit(Target,0,p,erase); }
        finally { foreach(var h in parents) h.Dispose(); }
        return p;
    }
    void Visit(string path,int depth,Plan plan,bool erase)
    {
        token.ThrowIfCancellationRequested();
        if(depth>512) throw new IOException("目录层级过深，已停止。");
        uint attrs=Native.GetFileAttributesW(@"\\?\"+path);
        if(attrs==UInt32.MaxValue)
        {
            int e=Marshal.GetLastWin32Error();
            if(depth>0 && (e==2 || e==3)) return;
            throw new Failure(path,e);
        }
        bool directory=(attrs&16)!=0;
        var handle=Native.Open(path,true,directory);
        bool locked=false;
        if(handle.IsInvalid)
        {
            int e=Marshal.GetLastWin32Error();
            handle.Dispose();
            if(depth>0 && (e==2 || e==3)) return;
            if(erase || e!=32) throw new Failure(path,e);
            // Metadata access works even when a regular read or DELETE open is denied by sharing.
            locked=true;
            handle=Native.Open(path,false,directory);
        }
        using(handle)
        {
            if(handle.IsInvalid) throw new Failure(path,Marshal.GetLastWin32Error());
            Native.FileInfo info;
            if(!Native.GetFileInformationByHandle(handle,out info)) throw new Failure(path,Marshal.GetLastWin32Error());
            if(info.Directory!=directory) throw new IOException("项目类型已改变，请重新选择。");
            if(depth==0)
            {
                string actual=Native.FinalPath(handle);
                Protect(actual);
                if(!actual.Equals(Target,IC)) throw new IOException("实际路径与所选路径不同，请从实际位置操作。\n"+actual);
                if(key!=null && key!=info.Key) throw new IOException("原项目已被替换。请关闭窗口后重新选择。");
                key=info.Key;
                plan.Folder=info.Directory;
                plan.Link=info.Reparse;
            }
            Visited=++plan.Count;
            if(locked)
            {
                plan.Locked++;
                var ids=Native.Owners(handle);
                ids.Remove(Owner.Self);
                if(ids.Count==0) throw new IOException("项目被占用，无法确认占用程序。请关闭相关窗口后重新检查。\n"+path);
                foreach(int pid in ids)
                    if(!plan.Owners.ContainsKey(pid)) plan.Owners.Add(pid,new Owner(pid,path));
            }
            if(info.Directory && !info.Reparse)
                foreach(string name in Native.Children(path)) Visit(path+"\\"+name,depth+1,plan,erase);
            if(erase)
            {
                token.ThrowIfCancellationRequested();
                // DELETE | POSIX_SEMANTICS | IGNORE_READONLY_ATTRIBUTE, on this exact handle.
                uint flags=0x13;
                if(!Native.SetFileInformationByHandle(handle,21,ref flags,4))
                {
                    int e=Marshal.GetLastWin32Error();
                    if(e!=1 && e!=50 && e!=87) throw new Failure(path,e);
                    flags=1;
                    if(!Native.SetFileInformationByHandle(handle,4,ref flags,4)) throw new Failure(path,Marshal.GetLastWin32Error());
                }
                Deleted++;
            }
        }
    }
    // Only end processes the user approved that still hold a blocked item.
    internal void Execute(Plan approved)
    {
        if(approved==null || approved.Blocked || key==null) throw new IOException("请先解决未解除的占用。");
        if(approved.Locked!=0)
        {
            var now=Scan();
            foreach(var owner in now.Owners.Values)
            {
                Owner known;
                if(owner.Problem!=null || !approved.Owners.TryGetValue(owner.Id,out known) || known.Started!=owner.Started)
                    throw new IOException("占用程序已改变。请重新检查后确认。");
            }
            foreach(var owner in now.Owners.Values)
            {
                token.ThrowIfCancellationRequested();
                using(var still=Native.Open(owner.File,true,false))
                {
                    if(!still.IsInvalid || Marshal.GetLastWin32Error()!=32) continue;
                }
                using(var meta=Native.Open(owner.File,false,false))
                    if(!meta.IsInvalid && Native.Owners(meta).Contains(owner.Id)) owner.Stop();
            }
            if(now.Locked>0) Thread.Sleep(120);
        }
        if(approved.Folder || approved.Locked!=0)
        {
            var check=Scan();
            if(check.Locked!=0) throw new IOException("仍有程序占用该项目，请重新检查。");
        }
        Walk(true);
        Native.SHChangeNotify(approved.Folder ? 16u : 4u,5,Target,IntPtr.Zero);
        uint attrs=Native.GetFileAttributesW(@"\\?\"+Target);
        int err=Marshal.GetLastWin32Error();
        if(attrs!=UInt32.MaxValue || (err!=2 && err!=3))
            throw new IOException("已提交删除操作，但无法确认项目已消失。请刷新文件夹并重新检查。");
    }
}

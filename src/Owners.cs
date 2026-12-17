using System;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Security.Principal;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

internal sealed class Owner
{
    static readonly HashSet<string> Protected = new HashSet<string>(
        ("explorer.exe winlogon.exe wininit.exe csrss.exe svchost.exe services.exe lsass.exe smss.exe " +
         "dwm.exe sihost.exe taskhostw.exe fontdrvhost.exe securityhealthsystray.exe msmpeng.exe " +
         "startmenuexperiencehost.exe shellexperiencehost.exe searchhost.exe ctfmon.exe " +
         "runtimebroker.exe applicationframehost.exe registry system conhost.exe forcedeletemenu.exe").Split(' '),
        StringComparer.OrdinalIgnoreCase);
    internal static readonly int Self=Process.GetCurrentProcess().Id;
    static readonly int Session=Process.GetCurrentProcess().SessionId;
    static readonly SecurityIdentifier User=WindowsIdentity.GetCurrent().User;
    internal readonly int Id;
    internal readonly long Started;
    internal readonly string Name;
    internal readonly string File;
    internal readonly string Problem;
    internal readonly bool AccessDenied;

    internal Owner(int pid,string file)
    {
        Id=pid; File=file; Name="未知进程"; Problem="无法核实身份";
        uint sid;
        if(pid<=4 || pid==Self || !Native.ProcessIdToSessionId(pid,out sid) || sid==0 || sid!=Session)
        { Problem="系统或其他会话"; return; }
        using(var h=Native.OpenProcess(0x1000,false,pid))
        {
            if(h.IsInvalid) { AccessDenied=Marshal.GetLastWin32Error()==5; return; }
            long c,e,k,u;
            if(!Native.GetProcessTimes(h,out c,out e,out k,out u)) return;
            Started=c;
            int n=32768;
            var s=new StringBuilder(n);
            if(!Native.QueryFullProcessImageNameW(h,0,s,ref n)) return;
            Name=Path.GetFileName(s.ToString());
            bool critical;
            if(Protected.Contains(Name) || !Native.IsProcessCritical(h,out critical) || critical)
            { Problem="受保护的进程"; return; }
            SafeAccessTokenHandle token;
            if(!Native.OpenProcessToken(h,8,out token)) { AccessDenied=Marshal.GetLastWin32Error()==5; return; }
            using(token)
            using(var identity=new WindowsIdentity(token.DangerousGetHandle()))
                if(!User.Equals(identity.User)) { Problem="其他用户的进程"; return; }
        }
        using(var h=Native.OpenProcess(0x101001,false,pid))
        {
            if(h.IsInvalid) { Problem="无权结束进程"; AccessDenied=Marshal.GetLastWin32Error()==5; return; }
        }
        Problem=null;
    }

    internal string Label { get { return Name+"   ·   PID "+Id+(Problem==null ? "" : "   ·   "+Problem); } }

    internal void Stop()
    {
        if(Problem!=null) throw new IOException(Label);
        using(var h=Native.OpenProcess(0x101001,false,Id))
        {
            if(h.IsInvalid)
            {
                if(Marshal.GetLastWin32Error()==87) return;
                throw new IOException("无法结束 "+Label+"，请手动退出该程序。");
            }
            long c,e,k,u;
            bool critical;
            if(!Native.GetProcessTimes(h,out c,out e,out k,out u) || c!=Started ||
                !Native.IsProcessCritical(h,out critical) || critical)
                throw new IOException("进程状态已改变，请重新检查。");
            if(Native.WaitForSingleObject(h,0)==0) return;
            if(!Native.TerminateProcess(h,1) && Native.WaitForSingleObject(h,0)!=0)
                throw new IOException("未能结束 "+Label+"，请手动退出该程序。");
            if(Native.WaitForSingleObject(h,4000)!=0)
                throw new IOException(Label+" 尚未退出，请稍后重试。");
        }
    }
}

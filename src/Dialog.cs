using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Security.Principal;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Markup;
using System.Windows.Threading;

[assembly:AssemblyTitle("强制删除")]
[assembly:AssemblyProduct("强制删除")]
[assembly:AssemblyVersion("1.0.0.0")]
[assembly:System.Runtime.Versioning.TargetFramework(".NETFramework,Version=v4.8")]
internal sealed class Dialog
{
    internal readonly Window View;
    readonly TextBlock heading,summary,details,warning;
    readonly Button accept,cancel,again,admin;
    readonly ScrollViewer panel;
    readonly ProgressBar meter;
    readonly CancellationTokenSource cancelSource=new CancellationTokenSource();
    readonly DispatcherTimer timer=new DispatcherTimer();
    readonly string target;
    bool busy,closing;
    Plan approval;
    Job job;
    readonly bool elevated=new WindowsPrincipal(WindowsIdentity.GetCurrent()).IsInRole(WindowsBuiltInRole.Administrator);

    internal Dialog(string path)
    {
        target=path;
        using(var s=Assembly.GetExecutingAssembly().GetManifestResourceStream("Dialog.xaml"))
            View=(Window)XamlReader.Load(s);
        if(elevated) View.Title+="（管理员）";
        heading=(TextBlock)View.FindName("Heading");
        summary=(TextBlock)View.FindName("Summary");
        warning=(TextBlock)View.FindName("Warning");
        details=(TextBlock)View.FindName("Details");
        meter=(ProgressBar)View.FindName("Meter");
        panel=(ScrollViewer)View.FindName("DetailPanel");
        ((TextBox)View.FindName("TargetPath")).Text=ShowName(path);
        accept=(Button)View.FindName("Confirm");
        cancel=(Button)View.FindName("Cancel");
        again=(Button)View.FindName("Rescan");
        admin=(Button)View.FindName("Admin");
        accept.Click+=(s,e)=>Run(true);
        again.Click+=(s,e)=>Run(false);
        cancel.Click+=(s,e)=>View.Close();
        admin.Click+=(s,e)=>Elevate();
        timer.Interval=TimeSpan.FromMilliseconds(220);
        timer.Tick+=(s,e)=>{ if(busy && job!=null) summary.Text="已检查 "+job.Visited.ToString("N0")+" 项"; };
        View.Closing+=(s,e)=>{ closing=true; timer.Stop(); cancelSource.Cancel(); };
        View.Loaded+=(s,e)=>{ cancel.Focus(); Run(false); };
        View.SizeChanged+=(s,e)=>{
            var a=SystemParameters.WorkArea;
            if(View.IsVisible && !View.IsMouseOver)
                View.Top=Math.Max(a.Top,a.Top+(a.Height-View.ActualHeight)/2);
        };
    }
    static string ShowName(string s)
    {
        return String.Concat(s.Select(c=>(c>='\u202a' && c<='\u202e') || (c>='\u2066' && c<='\u2069')
            ? "\\u"+((int)c).ToString("X4") : c.ToString()));
    }
    void Elevate()
    {
        if(elevated || job==null || busy) return;
        try
        {
            var psi=new ProcessStartInfo(Assembly.GetExecutingAssembly().Location,"\""+job.Target+"\"")
                { UseShellExecute=true,Verb="runas",WorkingDirectory=AppDomain.CurrentDomain.BaseDirectory };
            using(var p=Process.Start(psi)) { if(p!=null) View.Close(); }
        }
        catch(System.ComponentModel.Win32Exception e)
        {
            if(e.NativeErrorCode!=1223) MessageBox.Show(View,e.Message,"无法提升权限",MessageBoxButton.OK,MessageBoxImage.Warning);
        }
    }
    void ShowDetails(string text)
    {
        details.Text=text;
        panel.Visibility=Visibility.Visible;
        panel.ScrollToTop();
    }
    void Warn(string text)
    {
        warning.Text=text; warning.Visibility=Visibility.Visible;
    }
    async void Run(bool remove)
    {
        if(busy || (remove && approval==null)) return;
        busy=true;
        cancel.Focus();
        accept.Visibility=again.Visibility=panel.Visibility=admin.Visibility=warning.Visibility=Visibility.Collapsed;
        meter.Visibility=Visibility.Visible;
        heading.Text=remove ? "正在强制删除…" : "正在检查占用…";
        summary.Text=remove ? "正在核对所选项目和占用程序。" : "正在读取文件信息。";
        cancel.Content=remove ? "停止" : "取消";
        timer.Start();
        try
        {
            if(job==null) job=new Job(target,cancelSource.Token);
            if(remove)
            {
                await Task.Run(()=>job.Execute(approval));
                if(!closing) View.Close();
                return;
            }
            approval=await Task.Run(()=>job.Scan());
            if(closing) return;
            string kind=approval.Link ? "链接或重解析点" : approval.Folder ? "文件夹" : "文件";
            heading.Text=approval.Blocked ? "还有无法解除的占用" : "永久删除此"+kind+"？";
            string scope=approval.Link ? "只删除所选项目，不跟随链接。" : approval.Folder ?
                "将同时删除全部子项，共 "+approval.Count.ToString("N0")+" 项。" : "";
            summary.Text=scope+"删除后不会放入回收站。";
            if(approval.Locked>0)
            {
                again.Visibility=Visibility.Visible;
                ShowDetails("占用程序（"+approval.Owners.Count+"）\n"+
                    String.Join("\n",approval.Owners.Values.Select(o=>ShowName(o.Label))));
                if(approval.Blocked)
                {
                    summary.Text="以下程序正在使用所选项目。";
                    Warn("请先关闭相关程序或预览窗口，再重新检查。");
                    if(approval.NeedsAdmin && !elevated) admin.Visibility=Visibility.Visible;
                    return;
                }
                Warn("将强制结束仍在占用的上述进程。未保存的工作会丢失，请先保存。");
            }
            accept.Content=approval.Locked>0 ? "结束进程并删除" : "永久删除";
            accept.Visibility=Visibility.Visible;
        }
        catch(Exception e)
        {
            if(closing) return;
            approval=null;
            heading.Text="未能完成"+(remove ? "删除" : "检查");
            summary.Text=job!=null && job.Deleted!=0 ? "已删除 "+job.Deleted+" 项，其余项目可能仍在原处。" : "尚未删除所选项目。";
            ShowDetails(ShowName(e.Message));
            var failure=e as Failure;
            if(job!=null)
            {
                again.Visibility=Visibility.Visible;
                if(!elevated && failure!=null && failure.Code==5) admin.Visibility=Visibility.Visible;
            }
        }
        finally
        {
            busy=false; timer.Stop();
            if(!closing) { meter.Visibility=Visibility.Collapsed; cancel.Content="取消"; cancel.Focus(); }
        }
    }
    [STAThread]
    static int Main(string[] args)
    {
        if(args.Length!=1) return 2;
        Environment.CurrentDirectory=AppDomain.CurrentDomain.BaseDirectory;
        try
        {
            var app=new Application();
            return app.Run(new Dialog(args[0]).View);
        }
        catch(Exception e)
        {
            MessageBox.Show(e.Message,"强制删除",MessageBoxButton.OK,MessageBoxImage.Error);
            return 1;
        }
    }
}

using System;
using System.IO;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Markup;
using Microsoft.Win32;

[assembly: AssemblyTitle("强制删除 · 安装与卸载")]
[assembly: AssemblyProduct("ForceDeleteMenu")]
[assembly: AssemblyVersion("1.0.0.0")]
[assembly: System.Runtime.Versioning.TargetFramework(".NETFramework,Version=v4.8")]

internal sealed class Setup
{
    const string Title = "强制删除";
    readonly MenuPackage package;
    readonly Window window;
    readonly Button install, uninstall, cancel;
    readonly TextBlock heading, description, note;

    internal Setup(MenuPackage package)
    {
        this.package = package;
        using (var ui = Assembly.GetExecutingAssembly().GetManifestResourceStream("Setup.xaml"))
            window = (Window)XamlReader.Load(ui);
        heading = (TextBlock)window.FindName("Heading");
        description = (TextBlock)window.FindName("Description");
        note = (TextBlock)window.FindName("Note");
        install = (Button)window.FindName("Install");
        uninstall = (Button)window.FindName("Uninstall");
        cancel = (Button)window.FindName("Cancel");
        cancel.Click += (s, e) => window.Close();
        install.Click += (s, e) => Apply(false);
        uninstall.Click += (s, e) => Apply(true);
        ((Button)window.FindName("License")).Click += (s, e) => {
            using (var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("LICENSE"))
            using (var text = new StreamReader(stream))
                MessageBox.Show(window, text.ReadToEnd(), "MIT License", MessageBoxButton.OK);
        };
        if (package.Present())
        {
            bool complete = package.Complete();
            heading.Text = complete ? "已安装「强制删除」" : "修复「强制删除」";
            description.Text = complete ? HowToUse() : "当前账户的安装不完整。点击「修复」重新注册菜单和主程序。";
            note.Text = "卸载只会移除当前账户的菜单和主程序。";
            install.Content = "修复";
            uninstall.Visibility = Visibility.Visible;
        }
    }

    static string HowToUse()
    {
        return Environment.OSVersion.Version.Build >= 22000
            ? "右键单个文件或文件夹，选择「显示更多选项」→「强制删除」。"
            : "右键单个文件或文件夹，选择「强制删除」。";
    }

    void Apply(bool remove)
    {
        if (remove && MessageBox.Show(window, "移除当前账户的右键菜单和主程序？",
            Title, MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) != MessageBoxResult.Yes)
            return;
        try
        {
            bool repair = package.Present();
            if (remove) package.Uninstall(); else package.Install();
            heading.Text = remove ? "卸载完成" : repair ? "修复完成" : "安装完成";
            description.Text = remove ? "已移除当前账户的「强制删除」右键菜单和主程序。" : HowToUse();
            note.Text = remove ? "需要再次使用时，可重新打开安装包。" : "请保留此安装包，以便日后修复或卸载。";
            install.Visibility = uninstall.Visibility = Visibility.Collapsed;
            cancel.Content = "完成";
            cancel.Focus();
        }
        catch (Exception error)
        {
            MessageBox.Show(window, error.Message, "操作未完成", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    [STAThread]
    static int Main(string[] args)
    {
        if (args.Length != 0) return 2;
        try
        {
            if (!Environment.Is64BitProcess || Environment.OSVersion.Version.Major < 10)
                throw new PlatformNotSupportedException("需要 Windows 10 或 Windows 11 x64。");
            object version = Registry.GetValue(@"HKEY_LOCAL_MACHINE\SOFTWARE\Microsoft\NET Framework Setup\NDP\v4\Full", "Release", 0);
            if (Convert.ToInt32(version) < 528040)
                throw new PlatformNotSupportedException("请先安装 .NET Framework 4.8 或更高版本。");
            var package = new MenuPackage(Registry.CurrentUser,
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData));
            var app = new Application();
            return app.Run(new Setup(package).window);
        }
        catch (Exception error)
        {
            MessageBox.Show(error.Message, Title, MessageBoxButton.OK, MessageBoxImage.Warning);
            return 1;
        }
    }
}

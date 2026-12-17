using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using Microsoft.Win32;

// All paths are relative to the target user's profile and registry hive.
internal sealed class MenuPackage
{
    const string OwnerId = "80dc2e6f-0423-4a6f-bd11-e1cf88be9796";
    const string Menu = "强制删除";
    static readonly string[] Verbs = {
        @"Software\Classes\*\shell\Local.ForceDeleteMenu",
        @"Software\Classes\Directory\shell\Local.ForceDeleteMenu"
    };

    readonly RegistryKey hive;
    readonly string folder;
    readonly string file;
    readonly string command;
    readonly Dictionary<string, string> values;

    [DllImport("shell32.dll")]
    static extern void SHChangeNotify(int eventId, uint flags, IntPtr first, IntPtr second);

    internal MenuPackage(RegistryKey user, string localAppData)
    {
        if (String.IsNullOrWhiteSpace(localAppData) || !Path.IsPathRooted(localAppData))
            throw new IOException("无法确定当前账户的本地应用数据目录。");
        hive = user;
        folder = Path.Combine(localAppData, "ForceDeleteMenu");
        file = Path.Combine(folder, "ForceDeleteMenu.exe");
        command = "\"" + file + "\" \"%1\"";
        values = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) {
            { "OwnerId", OwnerId }, { "", Menu }, { "MUIVerb", Menu },
            { "MultiSelectModel", "Single" }, { "NeverDefault", "" },
            { "NoWorkingDirectory", "" }, { "Icon", "\"" + file + "\",0" }
        };
    }

    static string Hash(Stream input)
    {
        using (var sha = SHA256.Create())
            return BitConverter.ToString(sha.ComputeHash(input)).Replace("-", "");
    }

    // Never follow a folder link or replace an unrelated executable.
    bool HasBinary()
    {
        if (!Directory.Exists(folder)) return false;
        if ((File.GetAttributes(folder) & FileAttributes.ReparsePoint) != 0)
            throw new IOException("安装目录是链接，已停止操作。\n" + folder);
        if (!File.Exists(file)) return false;
        if ((File.GetAttributes(file) & FileAttributes.ReparsePoint) != 0)
            throw new IOException("安装位置存在文件链接，已停止操作。\n" + file);
        using (var stream = File.OpenRead(file))
            if (Hash(stream) != BuildHash.Expected)
                throw new IOException("检测到其他版本或不同的同名文件。请先使用原安装包卸载旧版本。\n" + file);
        return true;
    }

    static string Text(RegistryKey key, string name)
    {
        return key.GetValue(name, null, RegistryValueOptions.DoNotExpandEnvironmentNames) as string;
    }

    bool HasVerb(string name)
    {
        using (var key = hive.OpenSubKey(name))
        {
            if (key == null) return false;
            if (Text(key, "OwnerId") != OwnerId ||
                key.GetSubKeyNames().Any(s => !s.Equals("command", StringComparison.OrdinalIgnoreCase)) ||
                key.GetValueNames().Any(s => !values.ContainsKey(s)))
                throw new IOException("已有同名菜单，无法确认归属。未覆盖该菜单。\n" + name);
            using (var cmd = key.OpenSubKey("command"))
            {
                if (cmd != null && (cmd.SubKeyCount != 0 || cmd.GetValueNames().Any(s => s.Length != 0) ||
                    (cmd.ValueCount != 0 && !String.Equals(Text(cmd, ""), command, StringComparison.OrdinalIgnoreCase))))
                    throw new IOException("已有菜单的命令不同，已停止操作。\n" + name);
            }
            return true;
        }
    }

    internal bool Present()
    {
        bool found = HasBinary();
        foreach (string name in Verbs) found |= HasVerb(name);
        return found;
    }

    internal bool Complete()
    {
        if (!HasBinary()) return false;
        foreach (string name in Verbs)
        {
            if (!HasVerb(name)) return false;
            using (var key = hive.OpenSubKey(name))
            using (var cmd = key.OpenSubKey("command"))
                if (cmd == null || Text(cmd, "") != command || cmd.GetValueKind("") != RegistryValueKind.String ||
                    values.Any(p => Text(key, p.Key) != p.Value)) return false;
        }
        return true;
    }

    void RemoveVerb(string name)
    {
        if (!HasVerb(name)) return;
        using (var key = hive.OpenSubKey(name, true)) key.DeleteSubKey("command", false);
        hive.DeleteSubKey(name, false);
    }

    void Refresh()
    {
        SHChangeNotify(0x08000000, 0, IntPtr.Zero, IntPtr.Zero);
    }

    internal void Install()
    {
        bool existed = HasBinary();
        var missing = Verbs.Where(name => !HasVerb(name)).ToList();
        bool created = false;
        try
        {
            if (!existed)
            {
                Directory.CreateDirectory(folder);
                if (HasBinary()) throw new IOException("安装状态已改变，请重新打开安装包。");
                using (var source = Assembly.GetExecutingAssembly().GetManifestResourceStream("ForceDeleteMenu.exe"))
                {
                    if (source == null || Hash(source) != BuildHash.Expected)
                        throw new IOException("安装包校验失败，请重新下载。");
                    source.Position = 0;
                    using (var output = new FileStream(file, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                    {
                        created = true;
                        source.CopyTo(output);
                    }
                }
            }
            if (!HasBinary()) throw new IOException("无法写入应用程序。");
            foreach (string name in Verbs)
            {
                using (var key = hive.CreateSubKey(name))
                {
                    foreach (var item in values) key.SetValue(item.Key, item.Value, RegistryValueKind.String);
                    using (var cmd = key.CreateSubKey("command")) cmd.SetValue("", command, RegistryValueKind.String);
                }
            }
            if (!Complete()) throw new IOException("菜单注册未通过检查，请重新运行安装包。");
        }
        catch
        {
            foreach (string name in missing)
                try { RemoveVerb(name); } catch { /* Preserve the original error. */ }
            if (created)
                try { if (HasBinary()) File.Delete(file); } catch { }
            throw;
        }
        Refresh();
    }

    internal void Uninstall()
    {
        Present();
        if (HasBinary()) File.Delete(file);
        foreach (string name in Verbs) RemoveVerb(name);
        if (Directory.Exists(folder) && !Directory.EnumerateFileSystemEntries(folder).Any())
            Directory.Delete(folder, false);
        Refresh();
        if (Present()) throw new IOException("卸载未完成，请关闭工具窗口后重试。");
    }
}

using System;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading;
using Microsoft.Win32.SafeHandles;

internal static class Regression
{
    static string Root(Guid id)
    {
        return Path.Combine(Path.GetTempPath(), "ForceDeleteMenu-" + id.ToString("N"));
    }

    static string Target(Guid id, string kind)
    {
        return Path.Combine(Root(id), kind == "folder" ? "folder" : "测试 & [1].txt");
    }

    static void Check(bool ok, string message)
    {
        if (!ok) throw new InvalidOperationException(message);
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    static extern SafeFileHandle CreateFileW(string path, uint access, FileShare share,
        IntPtr security, uint creation, uint flags, IntPtr template);

    // The child can only open a fixed fixture name, never a caller-supplied path.
    static int Hold(Guid id, string kind)
    {
        bool dir = kind == "folder";
        using (var h = CreateFileW(Target(id, kind), dir ? 1u : 0x80000000u,
            dir ? FileShare.ReadWrite : FileShare.None, IntPtr.Zero, 3,
            dir ? 0x02200000u : 0x00200000u, IntPtr.Zero))
        {
            if (h.IsInvalid) return 2;
            Console.WriteLine("READY");
            Console.Out.Flush();
            Console.ReadLine(); // The parent closes the pipe to release the lock.
        }
        return 0;
    }

    static void WithLock(Guid id, string kind, Action<Process> test)
    {
        var info = new ProcessStartInfo(Assembly.GetExecutingAssembly().Location, id + " " + kind) {
            UseShellExecute = false, CreateNoWindow = true,
            RedirectStandardInput = true, RedirectStandardOutput = true
        };
        using (var child = Process.Start(info))
        {
            try
            {
                var signal = child.StandardOutput.ReadLineAsync();
                Check(signal.Wait(10000) && signal.Result == "READY", "Could not acquire test lock.");
                test(child);
            }
            finally
            {
                child.StandardInput.Close();
                Check(child.WaitForExit(5000), "Test helper did not exit.");
            }
        }
    }

    // Never approve a plan involving anything other than our own live child.
    static Plan Inspect(Job job, Process child)
    {
        var plan = job.Scan();
        Owner owner;
        Check(!child.HasExited && !plan.Blocked && plan.Locked == 1 &&
            plan.Owners.Count == 1 && plan.Owners.TryGetValue(child.Id, out owner) &&
            owner.Started == child.StartTime.ToFileTimeUtc(), "Unexpected lock owner.");
        return plan;
    }

    static void Run()
    {
        var id = Guid.NewGuid();
        string root = Root(id), file = Target(id, "file"), folder = Target(id, "folder");
        Check(!Directory.Exists(root), "Fixture directory already exists.");
        Directory.CreateDirectory(root);

        using (File.Open(file, FileMode.CreateNew)) { }
        File.SetAttributes(file, FileAttributes.ReadOnly);
        var readOnly = new Job(file, CancellationToken.None);
        var unlocked = readOnly.Scan();
        Check(unlocked.Locked == 0 && unlocked.Owners.Count == 0, "Unexpected owner.");
        readOnly.Execute(unlocked);
        Check(!File.Exists(file), "Read-only file survived.");
        Console.WriteLine("PASS read-only file");

        using (File.Open(file, FileMode.CreateNew)) { }
        var locked = new Job(file, CancellationToken.None);
        Plan previous = null;
        WithLock(id, "file", child => previous = Inspect(locked, child));
        WithLock(id, "file", child => {
            var current = Inspect(locked, child);
            bool rejected = false;
            try { locked.Execute(previous); }
            catch (IOException) { rejected = true; }
            Check(rejected && !child.HasExited && File.Exists(file), "Stale approval accepted.");
            Console.WriteLine("PASS changed lock owner");
            locked.Execute(current);
            Check(child.HasExited && !File.Exists(file), "Locked file survived.");
            Console.WriteLine("PASS locked file");
        });

        Directory.CreateDirectory(folder);
        using (File.Open(Path.Combine(folder, "nested.txt"), FileMode.CreateNew)) { }
        WithLock(id, "folder", child => {
            var job = new Job(folder, CancellationToken.None);
            var plan = Inspect(job, child);
            Check(plan.Count == 2 && plan.Folder && !plan.Link, "Unexpected folder contents.");
            job.Execute(plan);
            Check(child.HasExited && !Directory.Exists(folder), "Locked folder survived.");
            Console.WriteLine("PASS locked folder with child");
        });
        Directory.Delete(root, false);
    }

    static int Main(string[] args)
    {
        try
        {
            if (args.Length == 0) { Run(); return 0; }
            Guid id;
            if (args.Length == 2 && Guid.TryParse(args[0], out id) &&
                (args[1] == "file" || args[1] == "folder")) return Hold(id, args[1]);
            return 2;
        }
        catch (Exception error) { Console.Error.WriteLine(error); return 1; }
    }
}

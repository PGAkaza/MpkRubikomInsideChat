using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Windows;
using CorpChatApp.Modules.Diagnostics;

namespace CorpChatApp.Modules
{
    internal static class UpdateInstaller
    {
        private const string Exe = "CorpChatApp.exe";
        private const string Prefix = ".update-";

        public static void Launch(string stage)
        {
            Start(stage, "--apply-update " + Process.GetCurrentProcess().Id);
        }

        private static void Start(string folder, string arguments)
        {
            using (var child = Process.Start(new ProcessStartInfo(Path.Combine(folder, Exe), arguments)
            {
                WorkingDirectory = folder, UseShellExecute = false
            }))
                if (child == null) throw new IOException("Failed to start update process.");
        }

        private static bool IsStage(string name) => name.StartsWith(Prefix, StringComparison.Ordinal) &&
            Guid.TryParseExact(name.Substring(Prefix.Length), "N", out _);

        public static bool HandleStartup(string[] args)
        {
            var current = new DirectoryInfo(AppDomain.CurrentDomain.BaseDirectory);
            if (args.Length == 3 && args[0] == "--updated" && IsStage(args[2]) && int.TryParse(args[1], out int helper))
            {
                string path = Path.Combine(current.FullName, args[2]);
                System.Threading.Tasks.Task.Run(() =>
                {
                    try { WaitForExit(helper); Cleanup(path); }
                    catch (Exception error) { AppLog.Warning("Update cleanup failed.", error); }
                });
            }
            if (args.Length == 0 || args[0] != "--apply-update") return false;
            if (args.Length != 2 || !IsStage(current.Name) || !int.TryParse(args[1], out int parent)) return true;
            string root = current.Parent.FullName;
            try
            {
                WaitForExit(parent);
                var oldVersion = new Version(FileVersionInfo.GetVersionInfo(Path.Combine(root, Exe)).FileVersion);
                if (UpdateChecker.Current <= oldVersion) throw new IOException("A newer version is already installed.");
                ReplaceFiles(root, current.FullName, () =>
                    Start(root, $"--updated {Process.GetCurrentProcess().Id} {current.Name}"));
            }
            catch (Exception error)
            {
                AppLog.Error("Installation failed.", error);
                MessageBox.Show("Не удалось установить обновление. Закройте другие копии чата и проверьте права записи. " +
                    "Резервные файлы, если они остались, находятся в папке " + current.FullName,
                    "Обновления", MessageBoxButton.OK, MessageBoxImage.Error);
            }
            return true;
        }

        private static void WaitForExit(int id)
        {
            Process process;
            try { process = Process.GetProcessById(id); }
            catch (ArgumentException) { return; }
            using (process)
                if (!process.WaitForExit(30000)) throw new IOException("Application is still running.");
        }

        internal static void ReplaceFiles(string root, string stage, Action restart)
        {
            var changes = new Stack<(string Target, string Backup)>();
            try
            {
                foreach (string name in UpdatePackage.Files)
                {
                    var target = Path.Combine(root, name);
                    var source = Path.Combine(stage, name);
                    string directory = Path.GetDirectoryName(target);
                    Directory.CreateDirectory(directory);
                    if ((File.GetAttributes(directory) & FileAttributes.ReparsePoint) != 0)
                        throw new IOException("Unexpected link in installation directory.");
                    string backup = null;
                    if (File.Exists(target))
                    {
                        backup = source + ".bak";
                        File.Copy(source, source + ".new");
                        File.Replace(source + ".new", target, backup);
                    }
                    else File.Copy(source, target);
                    changes.Push((target, backup));
                }
                restart();
            }
            catch
            {
                foreach (var change in changes)
                {
                    try
                    {
                        if (change.Backup == null) File.Delete(change.Target);
                        else File.Replace(change.Backup, change.Target, null);
                    }
                    catch (Exception error) { AppLog.Error("Unable to restore an update backup.", error); }
                }
                throw;
            }
        }

        internal static void Cleanup(string stage)
        {
            try
            {
                var folder = new DirectoryInfo(stage);
                if (!IsStage(folder.Name) || !folder.Exists || (folder.Attributes & FileAttributes.ReparsePoint) != 0) return;
                var directories = new HashSet<string>();
                foreach (var name in UpdatePackage.Files)
                {
                    var file = Path.Combine(stage, name);
                    var dir = Path.GetDirectoryName(file);
                    if (!Directory.Exists(dir) || (File.GetAttributes(dir) & FileAttributes.ReparsePoint) != 0) continue;
                    File.Delete(file);
                    File.Delete(file + ".bak");
                    File.Delete(file + ".new");
                    if (dir != stage) directories.Add(dir);
                }
                foreach (string dir in directories) Directory.Delete(dir);
                Directory.Delete(stage);
            }
            catch (Exception error) when (error is IOException || error is UnauthorizedAccessException)
            {
                AppLog.Warning("Unable to remove update files.", error);
            }
        }
    }
}

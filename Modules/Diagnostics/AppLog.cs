using System;
using System.Globalization;
using System.IO;
using System.Security;
using System.Text;
using System.Threading;

namespace CorpChatApp.Modules.Diagnostics
{
    internal static class AppLog
    {
        private const long RotationSize = 1024 * 1024;
        private const int SharingViolation = 32;
        private static readonly object WriteGate = new object();

        public static void Info(string message) => Write("INFO", message, null);
        public static void Warning(string message, Exception error = null) => Write("WARN", message, error);
        public static void Error(string message, Exception error) => Write("ERROR", message, error);

        private static void Write(string level, string message, Exception error)
        {
            try
            {
                string localData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
                if (string.IsNullOrEmpty(localData)) return;

                string directory = Path.Combine(localData, "CorpChatApp");
                string path = Path.Combine(directory, "diagnostics.log");
                string timestamp = DateTimeOffset.Now.ToString("yyyy-MM-dd HH:mm:ss.fff zzz", CultureInfo.InvariantCulture);
                string entry = $"{timestamp} [{level}] {message}{Environment.NewLine}";
                if (error != null) entry += error + Environment.NewLine;

                for (int attempt = 0; ; attempt++)
                {
                    try
                    {
                        lock (WriteGate)
                        {
                            Directory.CreateDirectory(directory);
                            var current = new FileInfo(path);
                            if (current.Exists && current.Length >= RotationSize)
                            {
                                string previous = path + ".1";
                                File.Delete(previous);
                                File.Move(path, previous);
                            }

                            using (var stream = new FileStream(path, FileMode.Append, FileAccess.Write, FileShare.ReadWrite | FileShare.Delete))
                            using (var writer = new StreamWriter(stream, Encoding.UTF8))
                                writer.Write(entry);
                        }
                        return;
                    }
                    catch (IOException failure) when (attempt == 0 && (failure.HResult & 0xffff) == SharingViolation)
                    {
                        // A short-lived sharing violation can occur while another process reads the log.
                        Thread.Sleep(25);
                    }
                }
            }
            catch (Exception failure) when (failure is IOException || failure is UnauthorizedAccessException || failure is SecurityException)
            {
                // Diagnostics must remain safe while reporting a failed operation.
            }
        }
    }
}

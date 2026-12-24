using CorpChatApp.Modules.Preferences;
using CorpChatApp.Properties;
using System;
using System.ComponentModel;
using System.Configuration;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Threading;

namespace CorpChatApp.Modules
{
    internal sealed class UpdateChecker : IDisposable
    {
        private readonly DispatcherTimer _timer = new DispatcherTimer();
        private readonly Func<Task<Version>> _readLatest;
        private bool _disposed;
        public static readonly Version Current = new Version(FileVersionInfo.GetVersionInfo(typeof(UpdateChecker).Assembly.Location).FileVersion);
        public bool Enabled { get; private set; }
        public int Minutes { get; private set; } = 1440;
        public bool Busy { get; private set; }
        public string Status { get; private set; } = "Проверка ещё не выполнялась.";
        public string Notice { get; private set; }
        public event Action Changed;

        public UpdateChecker(Func<Task<Version>> readLatest = null)
        {
            _readLatest = readLatest ?? (() => Task.Run(ReadTags));
            try
            {
                Enabled = Settings.Default.CheckForUpdates;
                int minutes = Settings.Default.UpdateIntervalMinutes;
                if (minutes >= 1 && minutes <= 43200) Minutes = minutes;
            }
            catch (ConfigurationErrorsException) { Status = "Не удалось прочитать настройки обновлений."; }
            _timer.Tick += async (sender, args) => await CheckAsync();
        }

        public void Start()
        {
            _timer.Stop();
            if (!Enabled || _disposed) return;
            _timer.Interval = TimeSpan.FromMinutes(Minutes);
            _timer.Start();
            _ = CheckAsync();
        }

        public bool Save(bool enabled, int minutes)
        {
            if (minutes < 1 || minutes > 43200 || !ApplicationPreferences.TrySaveSettings(settings =>
            {
                settings.CheckForUpdates = enabled;
                settings.UpdateIntervalMinutes = minutes;
            })) return false;
            Enabled = enabled;
            Minutes = minutes;
            Start();
            return true;
        }

        public async Task CheckAsync()
        {
            if (_disposed || Busy) return;
            Busy = true;
            Changed?.Invoke();
            try
            {
                var latest = await _readLatest();
                Notice = latest != null && latest > Current ? $"Доступна версия {latest}." : null;
                Status = Notice ?? (latest == null ? "Версии в репозитории пока не опубликованы." : "Установлена актуальная версия.");
            }
            catch (Exception error) when (error is Win32Exception || error is IOException ||
                                          error is UnauthorizedAccessException || error is TimeoutException ||
                                          error is InvalidOperationException || error is ArgumentException ||
                                          error is AggregateException || error is System.Security.SecurityException)
            {
                Status = error is FileNotFoundException ? "Git не найден. Установите Git для Windows и добавьте его в PATH."
                    : "Не удалось проверить обновления. Проверьте подключение и доступ к GitHub по SSH.";
            }
            finally
            {
                Busy = false;
                Status += $"  {DateTime.Now:dd.MM.yyyy HH:mm}";
                if (!_disposed) Changed?.Invoke();
            }
        }

        internal static Version LatestTag(string output)
        {
            Version latest = null;
            const string prefix = "refs/tags/v";
            using (var lines = new StringReader(output))
            {
                string line;
                while ((line = lines.ReadLine()) != null)
                {
                    int tab = line.IndexOf('\t');
                    if (tab < 0) continue;
                    string tag = line.Substring(tab + 1);
                    if (!tag.StartsWith(prefix, StringComparison.Ordinal)) continue;
                    if (Version.TryParse(tag.Substring(prefix.Length), out var v) && v.Build >= 0 && v.Revision == -1 &&
                        (latest == null || v > latest))
                        latest = v;
                }
            }
            return latest;
        }

        private static Version ReadTags()
        {
            var git = (Environment.GetEnvironmentVariable("PATH") ?? "").Split(';')
                .Select(path => path.Trim().Trim('"')).Where(Path.IsPathRooted)
                .Select(path => Path.Combine(path, "git.exe")).FirstOrDefault(File.Exists);
            if (git == null)
            {
                var finder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86),
                    @"Microsoft Visual Studio\Installer\vswhere.exe");
                if (File.Exists(finder))
                    git = Run(new ProcessStartInfo(finder,
                        @"-products * -latest -find ""Common7\IDE\CommonExtensions\Microsoft\TeamFoundation\Team Explorer\Git\cmd\git.exe""")).Trim();
            }
            if (!File.Exists(git)) throw new FileNotFoundException();
            string ssh = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), @"System32\OpenSSH\ssh.exe").Replace('\\', '/');
            var start = new ProcessStartInfo(git, "ls-remote --tags --refs git@github.com:PGAkaza/MpkRubikomInsideChat.git");
            start.EnvironmentVariables["GIT_TERMINAL_PROMPT"] = "0";
            start.EnvironmentVariables["GIT_SSH_COMMAND"] = $"\"{ssh}\" -o BatchMode=yes -o StrictHostKeyChecking=yes -o ConnectTimeout=10";
            return LatestTag(Run(start));
        }

        private static string Run(ProcessStartInfo start)
        {
            start.WorkingDirectory = Environment.SystemDirectory;
            start.UseShellExecute = false;
            start.CreateNoWindow = true;
            start.RedirectStandardOutput = true;
            start.RedirectStandardError = true;
            using (var process = Process.Start(start))
            {
                var output = process.StandardOutput.ReadToEndAsync();
                var errors = process.StandardError.ReadToEndAsync();
                if (!process.WaitForExit(20000))
                {
                    process.Kill();
                    throw new TimeoutException();
                }
                if (process.ExitCode != 0 || !Task.WaitAll(new Task[] { output, errors }, 2000))
                    throw new IOException("Unable to read version information.");
                return output.Result;
            }
        }

        public void Dispose()
        {
            _disposed = true;
            _timer.Stop();
        }
    }
}

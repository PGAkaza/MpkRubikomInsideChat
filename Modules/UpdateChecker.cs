using CorpChatApp.Modules.Preferences;
using CorpChatApp.Properties;
using System;
using System.Configuration;
using System.Diagnostics;
using System.Threading;
using CorpChatApp.Modules.Diagnostics;
using System.Threading.Tasks;
using System.Windows.Threading;

namespace CorpChatApp.Modules
{
    internal sealed class UpdateChecker : IDisposable
    {
        private readonly DispatcherTimer _timer = new DispatcherTimer();
        private readonly Func<Task<Version>> _readLatest;
        private const string Source = "https://raw.githubusercontent.com/PGAkaza/MpkRubikomInsideChat/updates/";
        private readonly CancellationTokenSource _lifetime = new CancellationTokenSource();
        private UpdatePackage _package;
        private bool _disposed;
        public bool CanInstall => Notice != null;
        public bool Installing { get; private set; }
        public event Action RestartRequested;
        public static readonly Version Current = new Version(FileVersionInfo.GetVersionInfo(typeof(UpdateChecker).Assembly.Location).FileVersion);
        public bool Enabled { get; private set; }
        public int Minutes { get; private set; } = 1440;
        public bool Busy { get; private set; }
        public string Status { get; private set; } = "Проверка ещё не выполнялась.";
        public string Notice { get; private set; }
        public event Action Changed;

        public UpdateChecker(Func<Task<Version>> readLatest = null)
        {
            _readLatest = readLatest ?? ReadLatestAsync;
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
                Status = Notice ?? (latest == null ? "Версии пока не опубликованы." : "Установлена актуальная версия.");
            }
            catch (Exception error)
            {
                AppLog.Warning("Update check failed.", error);
                Notice = null;
                Status = "Не удалось проверить обновления. Проверьте подключение к GitHub.";
            }
            finally
            {
                Busy = false;
                Status += $"  {DateTime.Now:dd.MM.yyyy HH:mm}";
                if (!_disposed) Changed?.Invoke();
            }
        }

        private async Task<Version> ReadLatestAsync()
        {
            _package = null;
            _package = await UpdatePackage.ReadAsync(Source, _lifetime.Token);
            return _package.Version;
        }

        public async Task InstallAsync()
        {
            if (_disposed || Busy || !CanInstall || _package == null) return;
            Installing = Busy = true;
            Changed?.Invoke();
            string stage = null;
            try
            {
                var token = _lifetime.Token;
                stage = await Task.Run(() => _package.StageAsync(AppDomain.CurrentDomain.BaseDirectory, token), token);
                token.ThrowIfCancellationRequested();
                UpdateInstaller.Launch(stage);
                stage = null;
                RestartRequested?.Invoke();
            }
            catch (Exception error)
            {
                AppLog.Warning("Update preparation failed.", error);
                Status = error is UnauthorizedAccessException
                    ? "Нет прав на запись в папку приложения."
                    : "Не удалось скачать или проверить пакет. Повторите проверку обновлений.";
            }
            finally
            {
                if (stage != null) UpdateInstaller.Cleanup(stage);
                Installing = Busy = false;
                if (!_disposed) Changed?.Invoke();
            }
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            _lifetime.Cancel();
            _lifetime.Dispose();
            _timer.Stop();
        }
    }
}

using System.Windows;
using System.Threading;
using System;
using System.Threading.Tasks;
using System.Windows.Threading;
using CorpChatApp.Modules;
using CorpChatApp.Modules.Diagnostics;
using CorpChatApp.Thames;
using CorpChatApp.Windows;

namespace CorpChatApp
{
    public partial class App : Application
    {
        private Mutex _instance;
        private UiWatchdog _watchdog;

        protected override async void OnStartup(StartupEventArgs e)
        {
            if (UpdateInstaller.HandleStartup(e.Args))
            {
                Shutdown();
                return;
            }
            _instance = SingleInstance.Acquire();
            if (_instance == null)
            {
                Shutdown();
                return;
            }

            DispatcherUnhandledException += OnDispatcherUnhandledException;
            AppDomain.CurrentDomain.UnhandledException += OnDomainUnhandledException;
            TaskScheduler.UnobservedTaskException += OnUnobservedTaskException;
            AppLog.Info($"Application started ({(Environment.Is64BitProcess ? "x64" : "x86")}).");
            _watchdog = new UiWatchdog(Dispatcher);
            ThemeManager.Restore();
            base.OnStartup(e);

            var window = new MainWindow();
            MainWindow = window;
            await window.StartAsync();
        }

        protected override void OnExit(ExitEventArgs e)
        {
            try
            {
                base.OnExit(e);
            }
            finally
            {
                if (_watchdog != null)
                {
                    _watchdog.Dispose();
                    DispatcherUnhandledException -= OnDispatcherUnhandledException;
                    AppDomain.CurrentDomain.UnhandledException -= OnDomainUnhandledException;
                    TaskScheduler.UnobservedTaskException -= OnUnobservedTaskException;
                    AppLog.Info($"Application exited (code {e.ApplicationExitCode}).");
                }
                _instance?.Dispose();
            }
        }

        private static void OnDispatcherUnhandledException(object sender, DispatcherUnhandledExceptionEventArgs e) =>
            AppLog.Error("Unhandled UI exception.", e.Exception);

        private static void OnDomainUnhandledException(object sender, UnhandledExceptionEventArgs e) =>
            AppLog.Error("Unhandled process exception.", e.ExceptionObject as Exception);

        private static void OnUnobservedTaskException(object sender, UnobservedTaskExceptionEventArgs e) =>
            AppLog.Error("Unobserved background task exception.", e.Exception);
    }
}

using System;
using System.Diagnostics;
using System.Threading;
using System.Windows.Threading;

namespace CorpChatApp.Modules.Diagnostics
{
    internal sealed class UiWatchdog : IDisposable
    {
        private static readonly TimeSpan ProbeInterval = TimeSpan.FromSeconds(2);
        private static readonly TimeSpan StallThreshold = TimeSpan.FromSeconds(10);
        private readonly Dispatcher _dispatcher;
        private readonly Timer _timer;
        private long _pendingSince;
        private int _checking;
        private int _disposed;
        private bool _stallLogged;

        public UiWatchdog(Dispatcher dispatcher)
        {
            _dispatcher = dispatcher;
            _timer = new Timer(CheckUi, null, ProbeInterval, ProbeInterval);
        }

        public void Dispose()
        {
            Interlocked.Exchange(ref _disposed, 1);
            _timer.Dispose();
        }

        private void CheckUi(object state)
        {
            if (Interlocked.Exchange(ref _checking, 1) != 0) return;
            try
            {
                if (Volatile.Read(ref _disposed) != 0 || _dispatcher.HasShutdownStarted) return;

                long pendingSince = Interlocked.Read(ref _pendingSince);
                if (pendingSince == 0)
                {
                    if (_stallLogged)
                    {
                        AppLog.Info("The UI dispatcher responded again.");
                        _stallLogged = false;
                    }

                    Interlocked.Exchange(ref _pendingSince, Stopwatch.GetTimestamp());
                    _dispatcher.BeginInvoke(new Action(Reply), DispatcherPriority.Input);
                    return;
                }

                double elapsedSeconds = (Stopwatch.GetTimestamp() - pendingSince) / (double)Stopwatch.Frequency;
                if (!_stallLogged && elapsedSeconds >= StallThreshold.TotalSeconds)
                {
                    _stallLogged = true;
                    AppLog.Warning($"The UI dispatcher has not responded for {elapsedSeconds:F0} seconds.");
                }
            }
            finally
            {
                Volatile.Write(ref _checking, 0);
            }
        }

        private void Reply() => Interlocked.Exchange(ref _pendingSince, 0);
    }
}

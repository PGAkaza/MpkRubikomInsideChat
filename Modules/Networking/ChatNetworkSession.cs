using System;
using System.Net;
using System.Net.Sockets;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Threading;
using CorpChatApp.Modules.Diagnostics;
using CorpChatApp.Modules.Storage;

namespace CorpChatApp.Modules.Networking
{
    internal sealed class ChatNetworkSession : IDisposable
    {
        private readonly ClientDiscovery _discovery;
        private readonly MessageTransport _transport;
        private readonly PersonalCollection _people;
        private CancellationTokenSource _cancellation;
        private Task _currentRun = Task.CompletedTask;
        private bool _started;
        private int _port;

        public ChatNetworkSession(ChatStore store, ChatHandler chat, PersonalCollection people, Dispatcher dispatcher,
            PresenceController presence)
        {
            _people = people;
            _discovery = new ClientDiscovery(store.LocalPeerId, people, dispatcher, presence);
            _transport = new MessageTransport(store, chat, people, presence);
        }

        public event Action<int, SocketError?> StatusChanged;

        public void Start()
        {
            if (_started) return;

            _started = true;
            NetworkSettings.Saved += ChangePort;
            ChangePort(NetworkSettings.Load().ServerPort);
        }

        public void Dispose()
        {
            NetworkSettings.Saved -= ChangePort;
            _started = false;
            _cancellation?.Cancel();
        }

        private void ChangePort(int port)
        {
            if (port == _port && _cancellation != null && !_cancellation.IsCancellationRequested)
                return;

            _cancellation?.Cancel();
            _port = port;
            _cancellation = new CancellationTokenSource();
            _currentRun = RunAfterAsync(_currentRun, port, _cancellation);
        }

        private async Task RunAfterAsync(Task previousRun, int port, CancellationTokenSource cancellation)
        {
            using (cancellation)
            {
                try
                {
                    await previousRun;
                    cancellation.Token.ThrowIfCancellationRequested();
                    while (!cancellation.IsCancellationRequested)
                    {
                        _people.ClearPresence();
                        StatusChanged?.Invoke(port, null);
                        try
                        {
                            await RunServicesAsync(port, cancellation.Token);
                        }
                        catch (SocketException error) when (!cancellation.IsCancellationRequested)
                        {
                            _people.ClearPresence();
                            StatusChanged?.Invoke(port, error.SocketErrorCode);
                        }

                        if (!cancellation.IsCancellationRequested)
                            await Task.Delay(TimeSpan.FromSeconds(3), cancellation.Token);
                    }
                }
                catch (OperationCanceledException) when (cancellation.IsCancellationRequested)
                {
                }
                catch (SocketException) when (cancellation.IsCancellationRequested)
                {
                }
                catch (Exception error)
                {
                    AppLog.Error($"The network session on port {port} stopped unexpectedly.", error);
                    if (!cancellation.IsCancellationRequested)
                        StatusChanged?.Invoke(port, SocketError.SocketError);
                }
                finally
                {
                    if (ReferenceEquals(_cancellation, cancellation))
                        _cancellation = null;
                }
            }
        }

        private async Task RunServicesAsync(int port, CancellationToken cancellation)
        {
            using (var lifetime = CancellationTokenSource.CreateLinkedTokenSource(cancellation))
            {
                Task messages = _transport.RunAsync(new TcpListener(IPAddress.Any, port), lifetime.Token);
                Task discovery = _discovery.RunAsync(port, lifetime.Token);
                await Task.WhenAny(discovery, messages).ConfigureAwait(false);
                lifetime.Cancel();

                try
                {
                    await Task.WhenAll(discovery, messages).ConfigureAwait(false);
                }
                catch (OperationCanceledException) when (lifetime.IsCancellationRequested)
                {
                }
            }
        }
    }
}

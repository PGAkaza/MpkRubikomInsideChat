using System;
using CorpChatApp.Modules.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Threading;
using System.Collections.Generic;
using CorpChatApp.Modules.Models;

namespace CorpChatApp.Modules.Networking
{
    internal sealed class ClientDiscovery
    {
        private static readonly IPAddress BroadcastAddress = IPAddress.Broadcast;
        private static readonly TimeSpan AnnounceInterval = TimeSpan.FromSeconds(3);
        private static readonly TimeSpan ClientTimeout = TimeSpan.FromSeconds(12);

        private readonly Guid _localPeerId;
        private readonly PersonalCollection _people;
        private readonly Dispatcher _dispatcher;
        private readonly PresenceController _presence;

        public ClientDiscovery(Guid localPeerId, PersonalCollection people, Dispatcher dispatcher, PresenceController presence)
        {
            _localPeerId = localPeerId;
            _people = people;
            _dispatcher = dispatcher;
            _presence = presence;
        }

        public async Task RunAsync(int port, CancellationToken cancellation)
        {
            var profile = await Task.Run(WindowsUserProfile.ReadCurrent, cancellation).ConfigureAwait(false);
            cancellation.ThrowIfCancellationRequested();
            var packets = new Dictionary<PresenceStatus, byte[]>();
            foreach (PresenceStatus status in Enum.GetValues(typeof(PresenceStatus)))
                packets.Add(status, DiscoveryAnnouncement.Create(_localPeerId, profile.FullName, profile.Position, status));

            using (var socket = new UdpClient(AddressFamily.InterNetwork))
            using (var lifetime = CancellationTokenSource.CreateLinkedTokenSource(cancellation))
            {
                socket.ExclusiveAddressUse = true;
                socket.EnableBroadcast = true;
                socket.Client.Bind(new IPEndPoint(IPAddress.Any, port));

                using (lifetime.Token.Register(socket.Close))
                {
                    var broadcastEndpoint = new IPEndPoint(BroadcastAddress, port);
                    Task announcements = AnnounceAsync(socket, broadcastEndpoint, packets, lifetime.Token);

                    try
                    {
                        await ReceiveAsync(socket, lifetime.Token).ConfigureAwait(false);
                    }
                    catch (SocketException) when (cancellation.IsCancellationRequested)
                    {
                    }
                    catch (ObjectDisposedException) when (cancellation.IsCancellationRequested)
                    {
                    }
                    finally
                    {
                        lifetime.Cancel();
                        await announcements.ConfigureAwait(false);
                    }
                }
            }
        }

        internal async Task ReceiveAsync(UdpClient socket, CancellationToken cancellation)
        {
            while (!cancellation.IsCancellationRequested)
            {
                UdpReceiveResult datagram;
                try
                {
                    datagram = await socket.ReceiveAsync().ConfigureAwait(false);
                }
                catch (SocketException error) when (error.SocketErrorCode == SocketError.ConnectionReset &&
                                                   !cancellation.IsCancellationRequested)
                {
                    continue;
                }

                if (!DiscoveryAnnouncement.TryRead(datagram.Buffer, out var client) || client.PeerId == _localPeerId)
                    continue;

                await _dispatcher.InvokeAsync(
                    () => _people.Observe(client.PeerId, client.FullName, client.Position, datagram.RemoteEndPoint,
                        client.Status, client.SupportsFiles, client.SupportsBroadcastFiles),
                    DispatcherPriority.Background, cancellation).Task.ConfigureAwait(false);
            }
        }

        private async Task AnnounceAsync(UdpClient socket, IPEndPoint endpoint, Dictionary<PresenceStatus, byte[]> packets,
            CancellationToken cancellation)
        {
            try
            {
                PresenceStatus? previous = null;
                while (!cancellation.IsCancellationRequested)
                {
                    try
                    {
                        var status = _presence.Status;
                        if (status != PresenceStatus.Offline || previous != status)
                        {
                            byte[] packet = packets[status];
                            await socket.SendAsync(packet, packet.Length, endpoint).ConfigureAwait(false);
                            previous = status;
                        }
                    }
                    catch (SocketException error) when (!cancellation.IsCancellationRequested)
                    {
                        AppLog.Warning($"Client discovery broadcast failed ({error.SocketErrorCode}).");
                    }

                    await _dispatcher.InvokeAsync(() => _people.RemoveInactive(ClientTimeout),
                        DispatcherPriority.Background, cancellation).Task.ConfigureAwait(false);
                    await Task.Delay(AnnounceInterval, cancellation).ConfigureAwait(false);
                }
            }
            catch (OperationCanceledException) when (cancellation.IsCancellationRequested)
            {
            }
            catch (SocketException) when (cancellation.IsCancellationRequested)
            {
            }
            catch (ObjectDisposedException) when (cancellation.IsCancellationRequested)
            {
            }
        }
    }
}

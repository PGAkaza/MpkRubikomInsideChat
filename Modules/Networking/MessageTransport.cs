using CorpChatApp.Modules.Models;
using CorpChatApp.Modules.Storage;
using System;
using System.Collections.Generic;
using CorpChatApp.Modules.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Threading;
using System.Threading.Tasks;

namespace CorpChatApp.Modules.Networking
{
    internal sealed class MessageTransport
    {
        private static readonly TimeSpan ConnectionTimeout = TimeSpan.FromSeconds(5);
        private static readonly TimeSpan FileTransferTimeout = TimeSpan.FromSeconds(90);
        private static readonly TimeSpan RetryInterval = TimeSpan.FromSeconds(1);
        private readonly ChatStore _store;
        private readonly ChatHandler _chat;
        private readonly PersonalCollection _people;
        private readonly PresenceController _presence;

        public MessageTransport(ChatStore store, ChatHandler chat, PersonalCollection people, PresenceController presence)
        {
            _store = store;
            _chat = chat;
            _people = people;
            _presence = presence;
        }

        public async Task RunAsync(TcpListener listener, CancellationToken cancellation)
        {
            cancellation.ThrowIfCancellationRequested();
            listener.ExclusiveAddressUse = true;
            try
            {
                listener.Start(32);
                using (var lifetime = CancellationTokenSource.CreateLinkedTokenSource(cancellation))
                using (lifetime.Token.Register(listener.Stop))
                {
                    Task receiver = ListenAsync(listener, lifetime.Token);
                    Task sender = Task.Run(() => SendQueuedAsync(lifetime.Token));
                    await Task.WhenAny(receiver, sender).ConfigureAwait(false);
                    lifetime.Cancel();
                    await Task.WhenAll(receiver, sender).ConfigureAwait(false);
                }
            }
            finally
            {
                listener.Stop();
            }
        }

        private async Task ListenAsync(TcpListener listener, CancellationToken cancellation)
        {
            var connections = new List<Task>();
            try
            {
                while (!cancellation.IsCancellationRequested)
                {
                    if (connections.Count == 8)
                    {
                        Task finished = await Task.WhenAny(connections).ConfigureAwait(false);
                        connections.Remove(finished);
                        await finished.ConfigureAwait(false);
                    }

                    TcpClient client = await listener.AcceptTcpClientAsync().ConfigureAwait(false);
                    connections.Add(ReceiveAsync(client, cancellation));
                }
            }
            catch (SocketException) when (cancellation.IsCancellationRequested)
            {
            }
            catch (InvalidOperationException) when (cancellation.IsCancellationRequested)
            {
            }
            finally
            {
                await Task.WhenAll(connections).ConfigureAwait(false);
            }
        }

        private async Task ReceiveAsync(TcpClient client, CancellationToken cancellation)
        {
            using (client)
            using (var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellation))
            using (deadline.Token.Register(client.Close))
            {
                deadline.CancelAfter(ConnectionTimeout);
                try
                {
                    var stream = client.GetStream();
                    await ChatPacket.Hello(_store.LocalPeerId, _presence.Status).WriteAsync(stream, deadline.Token).ConfigureAwait(false);
                    var packet = await ChatPacket.ReadAsync(stream, deadline.Token).ConfigureAwait(false);
                    if (packet == null || !packet.IsMessageFor(_store.LocalPeerId)) return;
                    if (_presence.Status == PresenceStatus.Offline || (packet.IsBroadcast && !_presence.CanBroadcast)) return;

                    byte[] content = null;
                    if (packet.IsFile)
                    {
                        deadline.CancelAfter(FileTransferTimeout);
                        content = new byte[packet.FileSize];
                        if (!await ChatPacket.ReadExactlyAsync(stream, content, deadline.Token).ConfigureAwait(false)) return;
                    }
                    var peer = new Person(packet.SenderId, packet.FullName, packet.Position);
                    if (!_chat.Receive(peer, packet.MessageId, packet.Text, packet.CreatedAtUtc, packet.IsBroadcast, packet.FileName, content, packet.IsImage)) return;
                    await ChatPacket.Acknowledgement(_store.LocalPeerId, packet.SenderId, packet.MessageId)
                        .WriteAsync(stream, deadline.Token).ConfigureAwait(false);
                    // Wait for the sender to close so normal disconnects do not tie up the listening port.
                    await stream.ReadAsync(new byte[1], 0, 1, deadline.Token).ConfigureAwait(false);
                }
                catch (Exception error) when (IsConnectionFailure(error))
                {
                    if (!deadline.IsCancellationRequested)
                        AppLog.Info($"Incoming chat connection interrupted ({error.GetType().Name}).");
                }
            }
        }

        private async Task SendQueuedAsync(CancellationToken cancellation)
        {
            try
            {
                var profile = await Task.Run(WindowsUserProfile.ReadCurrent, cancellation).ConfigureAwait(false);
                while (!cancellation.IsCancellationRequested)
                {
                    if (_presence.Status == PresenceStatus.Offline)
                    {
                        await Task.Delay(RetryInterval, cancellation).ConfigureAwait(false);
                        continue;
                    }

                    try
                    {
                        const int parallelRecipients = 8;
                        var available = _store.ReadPendingPeers(_presence.CanBroadcast)
                            .Select(peer => (Peer: peer, Connection: _people.GetEndpoint(peer)))
                            .Where(pair => pair.Connection != null).ToArray();
                        for (int index = 0; index < available.Length && !cancellation.IsCancellationRequested;
                             index += parallelRecipients)
                        {
                            var batch = available.Skip(index).Take(parallelRecipients);
                            await Task.WhenAll(batch.Select(pair => SendToPeerAsync(pair.Peer, pair.Connection, profile, cancellation)))
                                .ConfigureAwait(false);
                        }
                    }
                    catch (IOException error)
                    {
                        AppLog.Warning("Unable to process the chat queue.", error);
                    }

                    await Task.Delay(RetryInterval, cancellation).ConfigureAwait(false);
                }
            }
            catch (OperationCanceledException) when (cancellation.IsCancellationRequested)
            {
            }
        }

        private async Task SendToPeerAsync(Guid peer, PersonalCollection.ReachablePeer connection, WindowsUserProfile profile,
            CancellationToken cancellation)
        {
            try
            {
                bool broadcasts = _presence.CanBroadcast && PresenceController.IsBroadcastAvailable(connection.Status);
                foreach (var message in _store.ReadPending(peer, 16, connection.SupportsFiles, broadcasts, connection.SupportsBroadcastFiles))
                {
                    if (cancellation.IsCancellationRequested || _presence.Status == PresenceStatus.Offline) return;
                    if (message.IsBroadcast && !_presence.CanBroadcast) continue;
                    var packet = ChatPacket.Message(_store.LocalPeerId, peer, profile, message);
                    var result = await TrySendAsync(connection.Endpoint, peer, packet, cancellation).ConfigureAwait(false);
                    if (result == SendResult.Unreachable) return;
                    if (result == SendResult.Delivered) _chat.MarkDelivered(peer, message.Id, message.IsBroadcast);
                }
            }
            catch (IOException error)
            {
                AppLog.Warning("Unable to process a recipient's queue.", error);
            }
        }

        private async Task<SendResult> TrySendAsync(IPEndPoint endpoint, Guid peerId, ChatPacket packet, CancellationToken cancellation)
        {
            using (var client = new TcpClient(AddressFamily.InterNetwork))
            using (var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellation))
            // Keep TcpClient.Client assigned until its asynchronous EndConnect has completed.
            using (deadline.Token.Register(client.Client.Close))
            {
                deadline.CancelAfter(ConnectionTimeout);
                try
                {
                    await client.ConnectAsync(endpoint.Address, endpoint.Port).ConfigureAwait(false);
                    var stream = client.GetStream();
                    var greeting = await ChatPacket.ReadAsync(stream, deadline.Token).ConfigureAwait(false);
                    if (greeting == null || !greeting.IsHelloFrom(peerId) || greeting.Status == PresenceStatus.Offline)
                        return SendResult.Unreachable;
                    if (_presence.Status == PresenceStatus.Offline || (packet.IsFile &&
                        (packet.IsBroadcast ? !greeting.SupportsBroadcastFiles : !greeting.SupportsFiles)) ||
                        (packet.IsBroadcast && (!_presence.CanBroadcast || !PresenceController.IsBroadcastAvailable(greeting.Status))))
                        return SendResult.Deferred;

                    byte[] content = null;
                    if (packet.IsFile)
                    {
                        deadline.CancelAfter(FileTransferTimeout);
                        content = _store.ReadAttachment(peerId, packet.MessageId, outgoing: true, broadcast: packet.IsBroadcast);
                        if (content.Length != packet.FileSize) throw new IOException("The stored file size does not match the queued attachment.");
                    }

                    await packet.WriteAsync(stream, deadline.Token).ConfigureAwait(false);
                    if (content != null) await stream.WriteAsync(content, 0, content.Length, deadline.Token).ConfigureAwait(false);
                    var acknowledgement = await ChatPacket.ReadAsync(stream, deadline.Token).ConfigureAwait(false);
                    return acknowledgement != null && acknowledgement.IsAcknowledgement(peerId, _store.LocalPeerId, packet.MessageId)
                        ? SendResult.Delivered : SendResult.Unreachable;
                }
                catch (Exception error) when (IsConnectionFailure(error))
                {
                    return SendResult.Unreachable;
                }
            }
        }

        private static bool IsConnectionFailure(Exception error)
        {
            return error is SocketException || error is IOException ||
                error is ObjectDisposedException || error is OperationCanceledException || error is InvalidOperationException;
        }

        private enum SendResult
        {
            Delivered,
            Deferred,
            Unreachable
        }
    }
}

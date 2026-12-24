using System;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Threading;
using CorpChatApp.Modules;
using CorpChatApp.Modules.Models;
using CorpChatApp.Modules.Networking;
using CorpChatApp.Modules.Storage;

namespace CorpChatApp.Tests
{
    internal static partial class Program
    {
        private static async Task NetworkTests()
        {
            await Test("UDP loopback discovers a colleague, ignores self and handles offline", async () =>
            {
                var people = new PersonalCollection();
                var discovery = new ClientDiscovery(Other.PeerId, people, Dispatcher.CurrentDispatcher, new PresenceController());
                using (var receiver = new UdpClient(new IPEndPoint(IPAddress.Loopback, 0)))
                using (var sender = new UdpClient(new IPEndPoint(IPAddress.Loopback, 0)))
                using (var stop = new CancellationTokenSource(TimeSpan.FromSeconds(5)))
                {
                    var endpoint = (IPEndPoint)receiver.Client.LocalEndPoint;
                    var running = discovery.ReceiveAsync(receiver, stop.Token);
                    var self = DiscoveryAnnouncement.Create(Other.PeerId, Other.FullName, "", PresenceStatus.Online);
                    await sender.SendAsync(self, self.Length, endpoint);
                    foreach (var status in new[] { PresenceStatus.Online, PresenceStatus.Offline })
                    {
                        var changed = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
                        void OnChanged() => changed.TrySetResult(true);
                        people.AvailablePeersChanged += OnChanged;
                        var data = DiscoveryAnnouncement.Create(Peer.PeerId, Peer.FullName, Peer.Position, status);
                        await sender.SendAsync(data, data.Length, endpoint);
                        await Task.WhenAny(changed.Task, running, Task.Delay(2000));
                        people.AvailablePeersChanged -= OnChanged;
                        Check(changed.Task.IsCompleted && people.VisiblePeople.Cast<Person>().Single().Status == status, "presence event");
                        Check(people.GetEndpoint(Other.PeerId) == null, "self");
                        var contact = people.GetEndpoint(Peer.PeerId);
                        Check(status == PresenceStatus.Online ? contact?.Endpoint.Equals(sender.Client.LocalEndPoint) == true : contact == null, "endpoint");
                    }
                    stop.Cancel();
                    receiver.Close();
                    try { await running; }
                    catch (ObjectDisposedException) when (stop.IsCancellationRequested) { }
                    catch (SocketException) when (stop.IsCancellationRequested) { }
                    catch (OperationCanceledException) when (stop.IsCancellationRequested) { }
                }
            });
            await Test("UDP discovery, Unicode boundary and presence states", () =>
            {
                foreach (PresenceStatus status in Enum.GetValues(typeof(PresenceStatus)))
                {
                    var data = DiscoveryAnnouncement.Create(Peer.PeerId, new string('a', 255) + "😀", "", status);
                    Check(DiscoveryAnnouncement.TryRead(data, out var client) && client.Status == status &&
                        client.FullName.Length == 255 && client.SupportsBroadcastFiles, "announcement");
                }
                Check(!DiscoveryAnnouncement.TryRead(new byte[8193], out _) &&
                    !DiscoveryAnnouncement.TryRead(new byte[] { 1 }, out _), "invalid announcement");
            });
            await Test("Packet framing, acknowledgement and truncation", async () =>
            {
                var id = Guid.NewGuid();
                var data = new MemoryStream();
                var token = CancellationToken.None;
                await ChatPacket.Acknowledgement(Peer.PeerId, Other.PeerId, id).WriteAsync(data, token);
                data.Position = 0;
                var packet = await ChatPacket.ReadAsync(data, token);
                Check(packet.IsAcknowledgement(Peer.PeerId, Other.PeerId, id) &&
                    !packet.IsAcknowledgement(Other.PeerId, Peer.PeerId, id), "ack");
                data.SetLength(data.Length - 1);
                data.Position = 0;
                Check(await ChatPacket.ReadAsync(data, token) == null, "incomplete");
            });
            await Test("Status, search and expiry", () =>
            {
                var people = new PersonalCollection();
                var endpoint = new IPEndPoint(IPAddress.Loopback, 2252);
                people.Observe(Peer.PeerId, "Анна", "Разработка", endpoint, PresenceStatus.Online, true);
                people.Observe(Other.PeerId, "Борис", "Отдел", endpoint, PresenceStatus.DoNotDisturb, true);
                people.Search("РАЗРАБ анн");
                Check(people.VisiblePeople.Cast<Person>().Single().PeerId == Peer.PeerId && people.BroadcastPeers.Count() == 1, "search");
                people.RemoveInactive(TimeSpan.Zero);
                Check(!people.BroadcastPeers.Any() && people.GetEndpoint(Peer.PeerId) == null, "expiry");
                var presence = new PresenceController();
                presence.SetInTray(true);
                Check(presence.Status == PresenceStatus.Away, "tray");
                presence.Select(PresenceStatus.DoNotDisturb);
                presence.SetInTray(false);
                Check(!presence.CanBroadcast && presence.Status == PresenceStatus.DoNotDisturb, "DND");
            });
            await Test("Invalid port does not save", () =>
            {
                foreach (var port in new[] { "0", "-1", "65536", "", "abc" })
                    Check(NetworkSettings.Save("", port) == NetworkSettingsSaveResult.InvalidPort, port);
            });
            await Test("Two clients: direct and broadcast messages, files, acknowledgements", () => Exchange(false));
            await Test("Missing attachment does not block subsequent deliveries", () => Exchange(true));
            await Test("Do not disturb and offline delivery rules", async () =>
            {
                var presence = new PresenceController();
                var store = NewStore();
                var chat = Chat(store, presence: presence);
                presence.Select(PresenceStatus.Offline);
                Check(!chat.Receive(Peer, Guid.NewGuid(), "1", DateTime.UtcNow), "offline accepted");
                presence.Select(PresenceStatus.DoNotDisturb);
                Check(!chat.Receive(Peer, Guid.NewGuid(), "2", DateTime.UtcNow, true), "DND broadcast");
                Check(chat.Receive(Peer, Guid.NewGuid(), "3", DateTime.UtcNow), "DND direct");
                var person = new Person(Peer.PeerId, Peer.FullName, Peer.Position);
                person.SetStatus(PresenceStatus.Online);
                Check(!await chat.TrySendBroadcastAsync(new[] { person }, "4", Array.Empty<string>()), "DND send");
                presence.Select(PresenceStatus.Online);
                Check(await chat.TrySendBroadcastAsync(new[] { person, person, Other }, "5", Array.Empty<string>()), "online");
                Check(store.ReadPendingPeers(true).Single() == person.PeerId, "offline recipient");
            });
        }

        private static async Task Exchange(bool missing)
        {
            var folder = Path.Combine(Root, Guid.NewGuid().ToString("N"));
            var sender = new ChatStore(folder);
            var receiver = NewStore();
            var recipient = new Person(receiver.LocalPeerId, "Получатель", "");
            var file = Path.Combine(folder, "тест.bin");
            var bytes = new byte[] { 12, 0, 34 };
            File.WriteAllBytes(file, bytes);
            var attachment = Guid.NewGuid();
            sender.RecordAttachment(recipient, attachment, "Вы", "sample.bin", bytes, DateTime.UtcNow, true);
            if (missing)
            {
                File.Move(Path.Combine(folder, "files.db"), Path.Combine(folder, "backup.db"));
                sender = new ChatStore(folder);
            }
            sender.Record(recipient, Guid.NewGuid(), "Вы", "Привет 🌍", DateTime.UtcNow, true);
            sender.RecordBroadcast(new[] { recipient }, "Объявление", new[] { file });

            var people = new PersonalCollection();
            var contacts = new PersonalCollection();
            var local = new PresenceController();
            var remote = new PresenceController();
            var from = new MessageTransport(sender, Chat(sender, people, local), people, local);
            var to = new MessageTransport(receiver, Chat(receiver, contacts, remote), contacts, remote);
            var listener = new TcpListener(IPAddress.Loopback, 0);
            using (var stop = new CancellationTokenSource(TimeSpan.FromSeconds(8)))
            {
                var receive = to.RunAsync(listener, stop.Token);
                people.Observe(recipient.PeerId, recipient.FullName, "", (IPEndPoint)listener.LocalEndpoint, PresenceStatus.Online, true, true);
                var send = from.RunAsync(new TcpListener(IPAddress.Loopback, 0), stop.Token);
                try
                {
                    while (!stop.IsCancellationRequested && sender.ReadPending(recipient.PeerId, 16, true, true, true)
                        .Any(m => !missing || m.Id != attachment))
                        await Task.Delay(100);
                }
                finally
                {
                    stop.Cancel();
                    await Task.WhenAll(send, receive);
                }
            }
            var direct = receiver.ReadHistory(sender.LocalPeerId, long.MaxValue, 100);
            Check(direct.Count == (missing ? 1 : 2) && direct.First().Text == "Привет 🌍", "direct messages: " + direct.Count);
            if (!missing)
                Check(receiver.ReadAttachment(sender.LocalPeerId, attachment, false).SequenceEqual(bytes), "received bytes");
            var history = receiver.ReadBroadcastHistory(sender.LocalPeerId);
            Check(history.Count == 2 && history[0].Text == "Объявление" &&
                receiver.ReadAttachment(sender.LocalPeerId, history[1].Id, false, true).SequenceEqual(bytes), "broadcast");
            Check(sender.ReadHistory(recipient.PeerId, long.MaxValue, 10).Single(m => m.Id == attachment).IsPending == missing,
                "incorrect acknowledgement");
            Check(!sender.ReadBroadcastHistory(sender.LocalPeerId).Any(m => m.IsPending), "broadcast ack");
        }
    }
}

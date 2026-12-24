using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using CorpChatApp.Modules;
using CorpChatApp.Modules.Files;
using CorpChatApp.Modules.Storage;

namespace CorpChatApp.Tests
{
    internal static partial class Program
    {
        private static async Task StorageTests()
        {
            await Test("Reopen, deduplicate, unread and acknowledgements", () =>
            {
                var folder = Path.Combine(Root, "История");
                var store = new ChatStore(folder);
                var id = Guid.NewGuid();
                var first = store.Record(Peer, id, Peer.FullName, "Привет 👋", DateTime.UtcNow, false);
                Check(store.Record(Peer, id, Peer.FullName, "Привет 👋", DateTime.UtcNow, false) == null, "duplicate");
                store.Record(Peer, Guid.NewGuid(), Peer.FullName, "2", DateTime.UtcNow, false);
                store.Record(Peer, id, "Вы", "3", DateTime.UtcNow, true);
                var copy = new ChatStore(folder);
                Check(copy.LocalPeerId == store.LocalPeerId && copy.LoadConversations().Single().UnreadCount == 2, "reopen");
                Check(copy.UpdateUnread(Peer.PeerId, first.Sequence) == 1, "read through");
                Check(copy.ReadHistory(Peer.PeerId, long.MaxValue, 10).Last().Text == first.Text, "text");
                Check(copy.MarkDelivered(Peer.PeerId, id, false) && !copy.MarkDelivered(Peer.PeerId, id, false), "ack");
                Check(!copy.ReadPendingPeers(true).Any(), "pending");
            });
            await Test("Paging and switching chats while history loads", async () =>
            {
                var store = NewStore();
                for (int i = 0; i < 103; i++) store.Record(Peer, Guid.NewGuid(), "Вы", i.ToString(), DateTime.UtcNow, true);
                var chat = Chat(store);
                await Task.WhenAll(chat.SelectChatAsync(Peer), chat.SelectChatAsync(Other));
                Check(chat.Messages.Count == 0, "stale selection");
                await chat.SelectChatAsync(Peer);
                Check(chat.HasOlderMessages && chat.Messages.Count == 100, "first page");
                await Task.WhenAll(chat.LoadOlderMessagesAsync(), chat.LoadOlderMessagesAsync());
                Check(!chat.HasOlderMessages && chat.Messages.Select(m => m.Text).SequenceEqual(
                    Enumerable.Range(0, 103).Select(i => i.ToString())), "page order");
            });
            await Test("Draft isolation, length and whitespace", async () =>
            {
                var chat = Chat(NewStore());
                chat.SaveDraft(Peer, "  текст  ");
                Check(chat.GetDraft(Other) == "", "cross-chat draft");
                Check(!await chat.TrySendMessageAsync(Peer, "   ") &&
                    !await chat.TrySendMessageAsync(Peer, new string('x', ChatHandler.MaxTextLength + 1)), "length");
                await chat.SelectChatAsync(Peer);
                Check(await chat.TrySendMessageAsync(Peer, chat.GetDraft(Peer)), "send");
                Check(chat.GetDraft(Peer) == "" && chat.Messages.Single().Text == "текст", "sent draft");
            });
            await Test("Attachment persistence, zero bytes and safe replacement", () =>
            {
                var folder = Path.Combine(Root, "files");
                var store = new ChatStore(folder);
                var path = Path.Combine(Root, "пример.bin");
                foreach (var bytes in new[] { new byte[] { 3, 0, 255 }, Array.Empty<byte>() })
                {
                    var id = Guid.NewGuid();
                    store.RecordAttachment(Peer, id, "Вы", "пример.bin", bytes, DateTime.UtcNow, true);
                    var copy = new ChatStore(folder);
                    copy.SaveAttachment(Peer.PeerId, id, true, path);
                    Check(File.ReadAllBytes(path).SequenceEqual(bytes), "file content");
                    foreach (var name in new[] { "storage.key", "files.db", "personal.db", "broadcast.db-wal" })
                        ExpectIO(() => copy.SaveAttachment(Peer.PeerId, id, true, Path.Combine(folder, name)));
                }
                Check(ChatAttachment.IsValid("ok", ChatAttachment.MaximumSize) &&
                    !ChatAttachment.IsValid("big", ChatAttachment.MaximumSize + 1) &&
                    !ChatAttachment.IsValid("../file", 1), "limits");
            });
            await Test("Broadcast rollback, history grouping and recipient acknowledgements", () =>
            {
                var store = NewStore();
                var file = Path.Combine(Root, "общий.txt");
                File.WriteAllText(file, "тест");
                var recipients = new[] { Peer, Other };
                ExpectIO(() => store.RecordBroadcast(recipients, "rollback", new[] { file, file + ".missing" }));
                Check(!store.ReadPendingPeers(true).Any(), "partial broadcast");
                store.RecordBroadcast(recipients, "test", new[] { file });
                var history = store.ReadBroadcastHistory(store.LocalPeerId);
                Check(history.Count == 2 && !store.ReadPendingPeers(false).Any(), "grouping");
                var id = history.Single(m => m.IsFile).Id;
                foreach (var person in recipients)
                {
                    Check(store.ReadAttachment(person.PeerId, id, true, true).SequenceEqual(File.ReadAllBytes(file)), "broadcast bytes");
                    Check(store.MarkDelivered(person.PeerId, id, true), "ack");
                    Check(store.ReadBroadcastHistory(store.LocalPeerId).Single(m => m.IsFile).IsPending == (person == Peer), "pending");
                }
            });
            await Test("Encrypted profile migration", () =>
            {
                string root = Path.Combine(Root, "flat");
                var store = new ChatStore(root);
                var id = Guid.NewGuid();
                store.RecordAttachment(Peer, id, "Вы", "test.bin", new byte[] { 12 }, DateTime.UtcNow, true);
                var migrated = new ChatStore(ProfileStorage.Prepare(root));
                Check(migrated.LocalPeerId == store.LocalPeerId && migrated.ReadAttachment(Peer.PeerId, id, true).Single() == 12, "migration");
            });
            await Test("Unavailable file store, full batch and retry after recovery", () =>
            {
                var folder = Path.Combine(Root, "retry");
                var store = new ChatStore(folder);
                var path = Path.Combine(folder, "files.db");
                var file = Path.Combine(folder, "file.txt");
                File.WriteAllText(file, "file");
                var recipients = new[] { Peer };
                for (int i = 0; i < 16; i++)
                    store.RecordAttachment(Peer, Guid.NewGuid(), "Вы", "test.bin", new byte[] { 1 }, DateTime.UtcNow, true);
                store.RecordBroadcast(recipients, "", new[] { file });
                store.Record(Peer, Guid.NewGuid(), "Вы", "direct", DateTime.UtcNow, true);
                store.RecordBroadcast(recipients, "broadcast", Array.Empty<string>());
                var expected = new[] { "direct", "broadcast" };
                Check(store.ReadPending(Peer.PeerId, 16, false, true, false).Select(m => m.Text).SequenceEqual(expected), "legacy client");
                using (File.Open(path, FileMode.Open, FileAccess.Read, FileShare.None))
                    Check(store.ReadPending(Peer.PeerId, 16, true, true, true).Select(m => m.Text).SequenceEqual(expected), "locked");
                File.Move(path, path + ".backup");
                var empty = new ChatStore(folder);
                Check(empty.ReadPending(Peer.PeerId, 16, true, true, true).Select(m => m.Text).SequenceEqual(expected), "missing");
                File.Replace(path + ".backup", path, null);
                Check(store.ReadPending(Peer.PeerId, 32, true, true, true).Count(m => m.IsFile) == 17, "restored");
            });
            await Test("Parallel duplicate receipts are idempotent", async () =>
            {
                var store = NewStore();
                var id = Guid.NewGuid();
                var results = await Task.WhenAll(Enumerable.Range(0, 12).Select(i => Task.Run(() =>
                    store.Record(Peer, id, Peer.FullName, "Повтор", DateTime.UtcNow, false))));
                Check(results.Count(m => m != null) == 1 && store.UpdateUnread(Peer.PeerId, 0) == 1, "duplicate");
            });
            await Test("Missing key leaves existing history intact", () =>
            {
                var folder = Path.Combine(Root, "key-test");
                var store = new ChatStore(folder);
                var key = Path.Combine(folder, "storage.key");
                File.Move(key, key + ".backup");
                ExpectIO(() => new ChatStore(folder));
                Check(!File.Exists(key), "key overwritten");
                File.Move(key + ".backup", key);
                Check(new ChatStore(folder).LocalPeerId == store.LocalPeerId, "identity changed");
            });
        }
    }
}

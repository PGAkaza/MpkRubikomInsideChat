using CorpChatApp.Modules.Models;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace CorpChatApp.Modules.Storage
{
    internal sealed partial class ChatStore
    {
        private const string MessageColumns = "Sequence, MessageId, Author, Body, CreatedAtUtc, Outgoing, Pending, IsBroadcast, FileName, FileSize, IsImage, PeerId";
        private readonly string _personalPath;
        private readonly string _broadcastPath;
        private readonly string _filePath;
        private readonly string _personalKey;
        private readonly string _broadcastKey;
        private readonly string _fileKey;
        private readonly object _writeGate = new object();

        public ChatStore(string directory, string legacyPath = null)
        {
            directory = Directory.CreateDirectory(directory).FullName;
            _personalPath = Path.Combine(directory, "personal.db");
            _broadcastPath = Path.Combine(directory, "broadcast.db");
            _filePath = Path.Combine(directory, "files.db");
            byte[] master = StorageKeys.Open(directory, _personalPath, _broadcastPath, _filePath);
            try
            {
                _personalKey = StorageKeys.Derive(master, "personal");
                _broadcastKey = StorageKeys.Derive(master, "broadcast");
                _fileKey = StorageKeys.Derive(master, "files");
            }
            finally { Array.Clear(master, 0, master.Length); }

            using (var database = Open()) InitializeMessages(database);
            using (var database = OpenBroadcast()) InitializeMessages(database);
            using (var database = OpenFiles())
            {
                database.Execute(@"CREATE TABLE IF NOT EXISTS Attachments (
                    PeerId TEXT NOT NULL, MessageId TEXT NOT NULL, Outgoing INTEGER NOT NULL,
                    FileName TEXT NOT NULL, Content BLOB NOT NULL, PRIMARY KEY (PeerId, MessageId, Outgoing)) WITHOUT ROWID");
                database.Execute("CREATE TABLE IF NOT EXISTS OutgoingBroadcastFiles (MessageId TEXT PRIMARY KEY, Content BLOB NOT NULL) WITHOUT ROWID");
            }

            ImportLegacy(legacyPath);
            using (var database = Open())
            {
                database.Execute("INSERT OR IGNORE INTO Metadata (Name, Value) VALUES ('peer-id', ?)", Guid.NewGuid().ToString("D"));
                using (var identity = database.Prepare("SELECT Value FROM Metadata WHERE Name = 'peer-id'"))
                {
                    if (!identity.Read() || !Guid.TryParse(identity.Text(0), out Guid peerId) || peerId == Guid.Empty)
                        throw new IOException("The local chat identity is invalid.");
                    LocalPeerId = peerId;
                }
            }
        }

        public Guid LocalPeerId { get; }

        public static ChatStore OpenDefault()
        {
            string localData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            string legacy = string.IsNullOrEmpty(localData) ? null : Path.Combine(localData, "CorpChatApp", "chat.db");
            string root = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "data");
            return new ChatStore(ProfileStorage.Prepare(root), legacy);
        }

        private static void InitializeMessages(SqliteDatabase database)
        {
            database.Execute("CREATE TABLE IF NOT EXISTS Metadata (Name TEXT PRIMARY KEY, Value TEXT NOT NULL)");
            database.Execute(@"CREATE TABLE IF NOT EXISTS Conversations (
                PeerId TEXT PRIMARY KEY, FullName TEXT NOT NULL, Position TEXT NOT NULL)");
            database.Execute(@"CREATE TABLE IF NOT EXISTS Messages (
                Sequence INTEGER PRIMARY KEY, MessageId TEXT NOT NULL,
                PeerId TEXT NOT NULL REFERENCES Conversations(PeerId),
                Author TEXT NOT NULL, Body TEXT NOT NULL, CreatedAtUtc INTEGER NOT NULL,
                Outgoing INTEGER NOT NULL, Pending INTEGER NOT NULL, IsBroadcast INTEGER NOT NULL DEFAULT 0,
                IsRead INTEGER NOT NULL DEFAULT 1, FileName TEXT NOT NULL DEFAULT '', FileSize INTEGER NOT NULL DEFAULT 0, IsImage INTEGER NOT NULL DEFAULT 0,
                UNIQUE (PeerId, MessageId, Outgoing))");
            bool hasImageColumn = false;
            using (var columns = database.Prepare("PRAGMA table_info(Messages)"))
                while (columns.Read()) hasImageColumn |= columns.Text(1) == "IsImage";
            if (!hasImageColumn) database.Execute("ALTER TABLE Messages ADD COLUMN IsImage INTEGER NOT NULL DEFAULT 0");
            database.Execute("CREATE INDEX IF NOT EXISTS IX_Messages_History ON Messages (PeerId, Sequence)");
            database.Execute("CREATE INDEX IF NOT EXISTS IX_Messages_Pending ON Messages (PeerId, Sequence) WHERE Pending = 1");
            database.Execute("CREATE INDEX IF NOT EXISTS IX_Messages_Unread ON Messages (PeerId, Sequence) WHERE IsRead = 0");
        }

        public List<Person> LoadConversations()
        {
            var people = new List<Person>();
            using (var database = Open())
            using (var rows = database.Prepare(@"SELECT c.PeerId, c.FullName, c.Position,
                (SELECT COUNT(*) FROM Messages m WHERE m.PeerId = c.PeerId AND m.IsRead = 0) FROM Conversations c"))
            {
                while (rows.Read())
                {
                    var person = new Person(Guid.Parse(rows.Text(0)), rows.Text(1), rows.Text(2));
                    person.SetUnreadCount((int)rows.Integer(3));
                    people.Add(person);
                }
            }
            var known = new HashSet<Guid>(people.Select(person => person.PeerId));
            using (var database = OpenBroadcast())
            using (var rows = database.Prepare("SELECT PeerId, FullName, Position FROM Conversations"))
            {
                while (rows.Read())
                {
                    Guid peerId = Guid.Parse(rows.Text(0));
                    if (known.Add(peerId)) people.Add(new Person(peerId, rows.Text(1), rows.Text(2)));
                }
            }
            return people;
        }

        public List<ChatMessage> ReadHistory(Guid peerId, long before, int limit)
        {
            return ReadMessages($"SELECT {MessageColumns} FROM Messages WHERE PeerId = ? AND IsBroadcast = 0 AND Sequence < ? ORDER BY Sequence DESC LIMIT ?",
                false, peerId.ToString("D"), before, (long)limit);
        }

        public List<Person> ReadBroadcastSenders()
        {
            var senders = new List<Person>();
            using (var database = OpenBroadcast())
            {
                using (var mine = database.Prepare("SELECT 1 FROM Messages WHERE IsBroadcast = 1 AND Outgoing = 1 LIMIT 1"))
                    if (mine.Read()) senders.Add(new Person(LocalPeerId, "Вы", string.Empty));

                using (var rows = database.Prepare(@"SELECT PeerId, FullName, Position FROM Conversations c
                    WHERE EXISTS (SELECT 1 FROM Messages m WHERE m.PeerId = c.PeerId AND m.IsBroadcast = 1 AND m.Outgoing = 0)
                    ORDER BY FullName"))
                {
                    while (rows.Read())
                        senders.Add(new Person(Guid.Parse(rows.Text(0)), rows.Text(1), rows.Text(2)));
                }
            }
            return senders;
        }

        public List<ChatMessage> ReadBroadcastHistory(Guid sender)
        {
            if (sender == LocalPeerId)
                return ReadMessages(@"SELECT MIN(Sequence), MessageId, Author, Body, CreatedAtUtc, 1, MAX(Pending), 1, FileName, FileSize, 0, PeerId
                    FROM Messages WHERE IsBroadcast = 1 AND Outgoing = 1 GROUP BY MessageId ORDER BY MIN(Sequence)", true);

            return ReadMessages($"SELECT {MessageColumns} FROM Messages WHERE PeerId = ? AND IsBroadcast = 1 AND Outgoing = 0 ORDER BY Sequence",
                true, sender.ToString("D"));
        }

        public void RecordBroadcast(IReadOnlyCollection<Person> recipients, string text, IReadOnlyCollection<string> paths)
        {
            Guid id = Guid.NewGuid();
            DateTime utc = DateTime.UtcNow;
            lock (_writeGate)
            {
                using (var database = OpenBroadcast())
                {
                    if (paths.Count != 0) database.Execute("ATTACH DATABASE ? AS files KEY ?", _filePath, _fileKey);
                    InTransaction(database, () =>
                    {
                        if (text.Length != 0)
                            foreach (var person in recipients)
                                InsertMessage(database, person, id, "Вы", text, utc, true, true);

                        foreach (string path in paths)
                        {
                            string name = Path.GetFileName(path);
                            byte[] bytes = CorpChatApp.Modules.Files.ChatAttachment.Read(path);
                            Guid attachment = Guid.NewGuid();
                            database.Execute("INSERT INTO files.OutgoingBroadcastFiles VALUES (?, ?)", attachment.ToString("D"), bytes);
                            foreach (var person in recipients)
                                InsertMessage(database, person, attachment, "Вы", string.Empty, utc, true, true, name, bytes.Length);
                        }
                        return true;
                    });
                }
            }
        }

        public IEnumerable<Guid> ReadPendingPeers(bool includeBroadcast)
        {
            var personal = ReadPendingPeers(Open());
            return includeBroadcast ? personal.Union(ReadPendingPeers(OpenBroadcast())) : personal;
        }

        private static List<Guid> ReadPendingPeers(SqliteDatabase database)
        {
            var peers = new List<Guid>();
            using (database)
            using (var rows = database.Prepare("SELECT DISTINCT PeerId FROM Messages WHERE Pending = 1 ORDER BY PeerId"))
            {
                while (rows.Read()) peers.Add(Guid.Parse(rows.Text(0)));
            }
            return peers;
        }

        public IEnumerable<ChatMessage> ReadPending(Guid peerId, int limit, bool includeFiles, bool includeBroadcast, bool includeBroadcastFiles)
        {
            var personal = ReadPendingBatch(peerId, limit, includeFiles, broadcast: false);
            if (!includeBroadcast) return personal;

            var broadcasts = ReadPendingBatch(peerId, limit, includeBroadcastFiles, broadcast: true);
            return MergePending(personal, broadcasts, limit);
        }

        private List<ChatMessage> ReadPendingBatch(Guid peerId, int limit, bool includeFiles, bool broadcast)
        {
            if (includeFiles && File.Exists(_filePath))
            {
                try
                {
                    using (var database = broadcast ? OpenBroadcast() : Open())
                    {
                        database.Execute("ATTACH DATABASE ? AS files KEY ?", _filePath, _fileKey);
                        // Filter before LIMIT so a whole batch of missing files cannot stall the queue.
                        string source = broadcast ? "files.OutgoingBroadcastFiles f" : "files.Attachments f";
                        string owner = broadcast ? "" : "AND f.PeerId = m.PeerId AND f.Outgoing = 1";
                        return ReadMessages(database, $@"SELECT {MessageColumns} FROM Messages m
                            WHERE PeerId = ? AND Pending = 1 AND (FileName = '' OR EXISTS (
                                SELECT 1 FROM {source} WHERE f.MessageId = m.MessageId {owner}
                                AND length(f.Content) = m.FileSize))
                            ORDER BY Sequence LIMIT ?", peerId.ToString("D"), (long)limit);
                    }
                }
                catch (IOException)
                {
                    // A locked file store must not prevent text delivery. Retry attachments next poll.
                }
            }
            return ReadMessages($@"SELECT {MessageColumns} FROM Messages
                WHERE PeerId = ? AND Pending = 1 AND FileName = '' ORDER BY Sequence LIMIT ?",
                broadcast, peerId.ToString("D"), (long)limit);
        }

        private static IEnumerable<ChatMessage> MergePending(List<ChatMessage> personal, List<ChatMessage> broadcasts, int limit)
        {
            int directIndex = 0;
            int broadcastIndex = 0;
            for (int count = 0; count < limit && (directIndex < personal.Count || broadcastIndex < broadcasts.Count); count++)
            {
                if (directIndex < personal.Count && (broadcastIndex == broadcasts.Count ||
                    personal[directIndex].CreatedAtUtc <= broadcasts[broadcastIndex].CreatedAtUtc))
                    yield return personal[directIndex++];
                else
                    yield return broadcasts[broadcastIndex++];
            }
        }

        public ChatMessage Record(Person peer, Guid messageId, string author, string text, DateTime utc, bool outgoing,
            bool isBroadcast = false)
        {
            lock (_writeGate)
            {
                using (var database = isBroadcast ? OpenBroadcast() : Open())
                {
                    return InTransaction(database, () =>
                    {
                        if (!InsertMessage(database, peer, messageId, author, text, utc, outgoing, isBroadcast)) return null;

                        return ReadSavedMessage(database, peer.PeerId, messageId, outgoing);
                    });
                }
            }
        }

        private static bool InsertMessage(SqliteDatabase database, Person peer, Guid messageId, string author,
            string text, DateTime utc, bool outgoing, bool isBroadcast, string fileName = "", int fileSize = 0, bool isImage = false)
        {
            string peerId = peer.PeerId.ToString("D");
            string id = messageId.ToString("D");
            long direction = outgoing ? 1L : 0L;
            database.Execute("INSERT OR IGNORE INTO Conversations (PeerId, FullName, Position) VALUES (?, ?, ?)",
                peerId, peer.FullName, peer.Position);
            database.Execute("UPDATE Conversations SET FullName = ?, Position = ? WHERE PeerId = ?",
                peer.FullName, peer.Position, peerId);
            return database.Execute(@"INSERT INTO Messages
                (MessageId, PeerId, Author, Body, CreatedAtUtc, Outgoing, Pending, IsBroadcast, IsRead, FileName, FileSize, IsImage)
                SELECT ?, ?, ?, ?, ?, ?, ?, ?, ?, ?, ?, ?
                WHERE NOT EXISTS (SELECT 1 FROM Messages WHERE PeerId = ? AND MessageId = ? AND Outgoing = ?)",
                id, peerId, author, text, utc.Ticks, direction, direction, isBroadcast ? 1L : 0L,
                outgoing || isBroadcast ? 1L : 0L, fileName, (long)fileSize, isImage ? 1L : 0L, peerId, id, direction) != 0;
        }

        private static T InTransaction<T>(SqliteDatabase database, Func<T> action)
        {
            database.Execute("BEGIN IMMEDIATE");
            try
            {
                T result = action();
                database.Execute("COMMIT");
                return result;
            }
            catch
            {
                try { database.Execute("ROLLBACK"); }
                catch (IOException) { }
                throw;
            }
        }

        public bool MarkDelivered(Guid peerId, Guid messageId, bool isBroadcast)
        {
            lock (_writeGate)
            {
                using (var database = isBroadcast ? OpenBroadcast() : Open())
                    return database.Execute("UPDATE Messages SET Pending = 0 WHERE PeerId = ? AND MessageId = ? AND Pending = 1",
                        peerId.ToString("D"), messageId.ToString("D")) != 0;
            }
        }

        private List<ChatMessage> ReadMessages(string sql, bool broadcast, params object[] arguments)
        {
            using (var database = broadcast ? OpenBroadcast() : Open())
                return ReadMessages(database, sql, arguments);
        }

        private static List<ChatMessage> ReadMessages(SqliteDatabase database, string sql, params object[] arguments)
        {
            var messages = new List<ChatMessage>();
            using (var rows = database.Prepare(sql, arguments))
            {
                while (rows.Read()) messages.Add(ReadMessage(rows));
            }
            return messages;
        }

        private static ChatMessage ReadMessage(SqliteDatabase.Statement row)
        {
            return new ChatMessage(row.Integer(0), Guid.Parse(row.Text(1)), row.Text(2), row.Text(3),
                new DateTime(row.Integer(4), DateTimeKind.Utc), row.Integer(5) != 0, row.Integer(6) != 0,
                row.Integer(7) != 0, row.Text(8), (int)row.Integer(9), row.Integer(10) != 0, Guid.Parse(row.Text(11)));
        }

        private SqliteDatabase Open() => new SqliteDatabase(_personalPath, _personalKey);
        private SqliteDatabase OpenBroadcast() => new SqliteDatabase(_broadcastPath, _broadcastKey);
        private SqliteDatabase OpenFiles() => new SqliteDatabase(_filePath, _fileKey);
    }
}

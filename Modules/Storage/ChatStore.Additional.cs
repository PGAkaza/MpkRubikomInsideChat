using CorpChatApp.Modules.Diagnostics;
using CorpChatApp.Modules.Files;
using CorpChatApp.Modules.Models;
using System;
using System.IO;

namespace CorpChatApp.Modules.Storage
{
    internal sealed partial class ChatStore
    {
        private const string MigrationKey = "legacy-chat-migration";

        private void ImportLegacy(string path)
        {
            string stamp = LegacyStamp(path);
            if (stamp == null) return;

            using (var target = Open())
            {
                string previous;
                using (var marker = target.Prepare("SELECT Value FROM Metadata WHERE Name = ?", MigrationKey))
                    previous = marker.Read() ? marker.Text(0) : null;
                if (previous == null)
                {
                    if (HasSavedIdentity(target))
                    {
                        AppLog.Warning("The source chat database was retained because this installation already has its own history.");
                        return;
                    }
                    target.Execute("ATTACH DATABASE ? AS broadcasts KEY ?", _broadcastPath, _broadcastKey);
                    using (var source = new SqliteDatabase(path, null, readOnly: true))
                    {
                        source.Execute("BEGIN");
                        InTransaction(target, () =>
                        {
                            CopyLegacyRows(source, target);
                            target.Execute("INSERT INTO Metadata (Name, Value) VALUES (?, ?)", MigrationKey, stamp);
                            return true;
                        });
                    }
                    previous = stamp;
                    AppLog.Info("Legacy chat database migrated and verified.");
                }

                if (previous != stamp || stamp != LegacyStamp(path) || File.Exists(path + "-wal") || File.Exists(path + "-journal"))
                {
                    AppLog.Warning("The source chat database was retained because it changed or still has an active journal.");
                    return;
                }

                try { File.Delete(path); }
                catch (Exception error) when (error is IOException || error is UnauthorizedAccessException)
                {
                    AppLog.Warning("The encrypted copy is ready, but the former chat database could not be removed.", error);
                }
            }
        }

        private static bool HasSavedIdentity(SqliteDatabase database)
        {
            using (var record = database.Prepare("SELECT 1 FROM Metadata WHERE Name = 'peer-id'"))
                return record.Read();
        }

        private static void CopyLegacyRows(SqliteDatabase source, SqliteDatabase target)
        {
            using (var identity = source.Prepare("SELECT Value FROM Metadata WHERE Name = 'peer-id'"))
            {
                if (!identity.Read() || !Guid.TryParse(identity.Text(0), out Guid peerId) || peerId == Guid.Empty)
                    throw new IOException("The old database has no valid client identity.");
                target.Execute("INSERT INTO Metadata (Name, Value) VALUES ('peer-id', ?)", peerId.ToString("D"));
            }

            bool hasBroadcast = false;
            using (var columns = source.Prepare("PRAGMA table_info(Messages)"))
                while (columns.Read()) hasBroadcast |= columns.Text(1) == "IsBroadcast";

            using (var rows = source.Prepare("SELECT PeerId, FullName, Position FROM Conversations"))
            {
                while (rows.Read())
                {
                    var profile = new object[] { rows.Text(0), rows.Text(1), rows.Text(2) };
                    target.Execute("INSERT INTO Conversations VALUES (?, ?, ?)", profile);
                    target.Execute("INSERT INTO broadcasts.Conversations VALUES (?, ?, ?)", profile);
                }
            }

            long personal = 0;
            long broadcasts = 0;
            string flag = hasBroadcast ? "IsBroadcast" : "0";
            using (var rows = source.Prepare($@"SELECT Sequence, MessageId, PeerId, Author, Body, CreatedAtUtc,
                Outgoing, Pending, {flag} FROM Messages ORDER BY Sequence"))
            {
                while (rows.Read())
                {
                    bool broadcast = rows.Integer(8) != 0;
                    string table = broadcast ? "broadcasts.Messages" : "Messages";
                    int changed = target.Execute($@"INSERT INTO {table}
                        (Sequence, MessageId, PeerId, Author, Body, CreatedAtUtc, Outgoing, Pending, IsBroadcast)
                        VALUES (?, ?, ?, ?, ?, ?, ?, ?, ?)", rows.Integer(0), rows.Text(1), rows.Text(2), rows.Text(3), rows.Text(4),
                        rows.Integer(5), rows.Integer(6), rows.Integer(7), rows.Integer(8));
                    if (broadcast) broadcasts += changed;
                    else personal += changed;
                }
            }

            using (var before = source.Prepare("SELECT COUNT(*) FROM Messages"))
                if (!before.Read() || before.Integer(0) != personal + broadcasts)
                    throw new IOException("The imported message count does not match the source database.");
            VerifyDatabase(target, "main");
            VerifyDatabase(target, "broadcasts");
        }

        private static void VerifyDatabase(SqliteDatabase database, string schema)
        {
            using (var result = database.Prepare($"PRAGMA {schema}.quick_check"))
                if (!result.Read() || result.Text(0) != "ok") throw new IOException("The imported database failed integrity verification.");
        }

        private static string LegacyStamp(string path)
        {
            if (string.IsNullOrEmpty(path) || !File.Exists(path)) return null;
            var info = new FileInfo(path);
            return $"{info.Length}:{info.LastWriteTimeUtc.Ticks}";
        }

        public int UpdateUnread(Guid peer, long readThrough)
        {
            string peerId = peer.ToString("D");
            using (var database = Open())
            {
                if (readThrough > 0)
                    lock (_writeGate)
                        database.Execute("UPDATE Messages SET IsRead = 1 WHERE PeerId = ? AND IsRead = 0 AND Sequence <= ?", peerId, readThrough);

                using (var count = database.Prepare("SELECT COUNT(*) FROM Messages WHERE PeerId = ? AND IsRead = 0", peerId))
                    return count.Read() ? (int)count.Integer(0) : 0;
            }
        }

        public ChatMessage RecordAttachment(Person peer, Guid id, string author, string fileName, byte[] content, DateTime utc,
            bool outgoing, bool isImage = false, bool broadcast = false)
        {
            lock (_writeGate)
            {
                using (var database = broadcast ? OpenBroadcast() : Open())
                {
                    database.Execute("ATTACH DATABASE ? AS files KEY ?", _filePath, _fileKey);
                    return InTransaction(database, () =>
                    {
                        if (!InsertMessage(database, peer, id, author, string.Empty, utc, outgoing, broadcast, fileName, content.Length, isImage))
                            return null;

                        database.Execute("INSERT INTO files.Attachments VALUES (?, ?, ?, ?, ?)",
                            peer.PeerId.ToString("D"), id.ToString("D"), outgoing ? 1L : 0L, fileName, content);
                        return ReadSavedMessage(database, peer.PeerId, id, outgoing);
                    });
                }
            }
        }

        public byte[] ReadAttachment(Guid peer, Guid id, bool outgoing, bool broadcast = false)
        {
            bool shared = outgoing && broadcast;
            using (var database = OpenFiles())
            using (var rows = shared ? database.Prepare("SELECT Content FROM OutgoingBroadcastFiles WHERE MessageId = ?", id.ToString("D"))
                : database.Prepare("SELECT Content FROM Attachments WHERE PeerId = ? AND MessageId = ? AND Outgoing = ?",
                    peer.ToString("D"), id.ToString("D"), outgoing ? 1L : 0L))
            {
                if (!rows.Read()) throw new IOException("The message has no stored attachment.");
                return rows.Blob(0);
            }
        }

        public void SaveAttachment(Guid peer, Guid id, bool outgoing, string destination, bool broadcast = false)
        {
            string path = Path.GetFullPath(destination);
            string directory = Path.GetDirectoryName(_personalPath);
            if (string.Equals(path, Path.Combine(directory, "storage.key"), StringComparison.OrdinalIgnoreCase) ||
                IsDatabasePath(path, _personalPath) || IsDatabasePath(path, _broadcastPath) || IsDatabasePath(path, _filePath))
                throw new IOException("An attachment cannot overwrite a database or the storage key.");

            byte[] content = ReadAttachment(peer, id, outgoing, broadcast);
            FileUpdate.Write(path, temporary => File.WriteAllBytes(temporary, content));
        }

        private static bool IsDatabasePath(string path, string database) =>
            string.Equals(path, database, StringComparison.OrdinalIgnoreCase) ||
            string.Equals(path, database + "-journal", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(path, database + "-wal", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(path, database + "-shm", StringComparison.OrdinalIgnoreCase);

        private static ChatMessage ReadSavedMessage(SqliteDatabase database, Guid peer, Guid message, bool outgoing)
        {
            using (var row = database.Prepare($"SELECT {MessageColumns} FROM Messages WHERE PeerId = ? AND MessageId = ? AND Outgoing = ?",
                peer.ToString("D"), message.ToString("D"), outgoing ? 1L : 0L))
            {
                if (!row.Read()) throw new IOException("The saved message could not be read.");
                return ReadMessage(row);
            }
        }
    }
}

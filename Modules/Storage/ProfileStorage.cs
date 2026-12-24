using CorpChatApp.Modules.Diagnostics;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Security.Principal;
using System.Text;

namespace CorpChatApp.Modules.Storage
{
    internal static class ProfileStorage
    {
        private const string KeyFile = "storage.key";
        private static readonly string[] Databases = { "personal.db", "broadcast.db", "files.db" };

        public static string Prepare(string root)
        {
            using (var identity = WindowsIdentity.GetCurrent())
            {
                if (identity.User == null) throw new IOException("The Windows account SID is unavailable.");
                return PrepareForSid(root, identity.User.Value);
            }
        }

        private static string PrepareForSid(string root, string sid)
        {
            string profile;
            using (var sha = SHA256.Create())
            {
                byte[] hash = sha.ComputeHash(Encoding.UTF8.GetBytes("CorpChatApp/profile/" + sid));
                profile = Path.Combine(Directory.CreateDirectory(root).FullName, BitConverter.ToString(hash).Replace("-", string.Empty).ToLowerInvariant());
            }

            if (!Directory.Exists(profile)) MigrateFlatStorage(root, profile);
            return profile;
        }

        private static void MigrateFlatStorage(string root, string profile)
        {
            string keyPath = Path.Combine(root, KeyFile);
            if (!File.Exists(keyPath)) return;

            using (var keyStream = OpenFlatKey(keyPath))
            {
                if (keyStream == null) return;

                byte[] master;
                try
                {
                    using (var bytes = new MemoryStream())
                    {
                        keyStream.CopyTo(bytes);
                        master = ProtectedData.Unprotect(bytes.ToArray(), null, DataProtectionScope.CurrentUser);
                    }
                }
                catch (CryptographicException) { return; }

                try
                {
                    if (master.Length != 32) throw new IOException("The former database key is invalid.");
                    PublishProfile(root, profile, keyStream, master);
                }
                finally { Array.Clear(master, 0, master.Length); }
            }
        }

        private static FileStream OpenFlatKey(string path)
        {
            try { return File.Open(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete); }
            catch (UnauthorizedAccessException) { return null; }
            catch (FileNotFoundException) { return null; }
        }

        private static void PublishProfile(string root, string profile, FileStream key, byte[] master)
        {
            string staging = profile + ".migration-" + Guid.NewGuid().ToString("N");
            var sources = new Dictionary<string, FileStream>();
            try
            {
                foreach (string name in Databases)
                {
                    string source = Path.Combine(root, name);
                    try { sources.Add(name, File.Open(source, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete)); }
                    catch (FileNotFoundException) { continue; }
                    if (File.Exists(source + "-journal") || File.Exists(source + "-wal") || File.Exists(source + "-shm"))
                        throw new IOException("Close the previous version of CorpChatApp before moving its databases.");
                }

                Directory.CreateDirectory(staging);
                key.Position = 0;
                CopyTo(key, Path.Combine(staging, KeyFile));
                foreach (var source in sources)
                {
                    string copy = Path.Combine(staging, source.Key);
                    CopyTo(source.Value, copy);
                    using (var database = new SqliteDatabase(copy, StorageKeys.Derive(master, Path.GetFileNameWithoutExtension(source.Key)), readOnly: true))
                    using (var check = database.Prepare("PRAGMA quick_check"))
                        if (!check.Read() || check.Text(0) != "ok") throw new IOException("An encrypted database failed migration verification.");
                }

                try { Directory.Move(staging, profile); }
                catch (IOException) when (Directory.Exists(profile)) { return; }

                bool removed = true;
                foreach (string name in sources.Keys) removed &= Retire(Path.Combine(root, name));
                foreach (var source in sources.Values) source.Dispose();
                sources.Clear();
                if (removed && !Databases.Any(name => File.Exists(Path.Combine(root, name)))) Retire(Path.Combine(root, KeyFile));
                AppLog.Info("Encrypted chat databases migrated to the Windows account directory.");
            }
            finally
            {
                foreach (var source in sources.Values) source.Dispose();
                if (Directory.Exists(staging))
                {
                    foreach (string name in Databases.Concat(new[] { KeyFile })) Retire(Path.Combine(staging, name));
                    try { Directory.Delete(staging); }
                    catch (Exception error) when (error is IOException || error is UnauthorizedAccessException)
                    {
                        AppLog.Warning("Unable to remove the migration staging directory.", error);
                    }
                }
            }
        }

        private static void CopyTo(Stream source, string path)
        {
            using (var destination = File.Open(path, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                source.CopyTo(destination);
                destination.Flush(flushToDisk: true);
            }
        }

        private static bool Retire(string path)
        {
            try
            {
                File.Delete(path);
                return true;
            }
            catch (Exception error) when (error is IOException || error is UnauthorizedAccessException)
            {
                AppLog.Warning("Unable to remove a redundant encrypted storage file.", error);
                return false;
            }
        }
    }
}

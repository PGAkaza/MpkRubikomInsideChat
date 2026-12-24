using System;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;

namespace CorpChatApp.Modules.Storage
{
    internal static class StorageKeys
    {
        public static byte[] Open(string directory, params string[] databases)
        {
            string path = Path.Combine(directory, "storage.key");
            try
            {
                if (File.Exists(path))
                {
                    byte[] master = ProtectedData.Unprotect(File.ReadAllBytes(path), null, DataProtectionScope.CurrentUser);
                    if (master.Length != 32) throw new IOException("The database key is invalid.");
                    return master;
                }

                if (databases.Any(File.Exists)) throw new IOException("The encrypted databases exist but storage.key is missing.");
                byte[] created = new byte[32];
                using (var generator = RandomNumberGenerator.Create()) generator.GetBytes(created);
                byte[] protectedKey = ProtectedData.Protect(created, null, DataProtectionScope.CurrentUser);
                string temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
                try
                {
                    File.WriteAllBytes(temporary, protectedKey);
                    File.Move(temporary, path);
                }
                finally { File.Delete(temporary); }
                return created;
            }
            catch (CryptographicException error)
            {
                throw new IOException("The database key cannot be opened by this Windows user.", error);
            }
        }

        public static string Derive(byte[] master, string database)
        {
            using (var hmac = new HMACSHA256(master))
            {
                byte[] key = hmac.ComputeHash(Encoding.ASCII.GetBytes("CorpChatApp/storage/" + database));
                try { return "raw:" + BitConverter.ToString(key).Replace("-", string.Empty); }
                finally { Array.Clear(key, 0, key.Length); }
            }
        }
    }
}

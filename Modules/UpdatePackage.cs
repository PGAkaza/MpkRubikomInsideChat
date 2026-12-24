using CorpChatApp.Modules.Files;
using System;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net.Http;
using System.Runtime.Serialization;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace CorpChatApp.Modules
{
    [DataContract]
    internal sealed class UpdatePackage
    {
        private static readonly HttpClient Client = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false });
        [DataMember(Name = "version", IsRequired = true)] private string VersionText { get; set; }
        [DataMember(Name = "sha256", IsRequired = true)] private string Hash { get; set; }
        [DataMember(Name = "signature", IsRequired = true)] private string Signature { get; set; }
        private Uri _source;
        public Version Version { get; private set; }

        internal static string Resource(string name)
        {
            using (var reader = new StreamReader(typeof(UpdatePackage).Assembly.GetManifestResourceStream(name)))
                return reader.ReadToEnd().Trim();
        }

        internal static readonly string[] Files = Resource("UpdateFiles.txt").Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);

        public static async Task<UpdatePackage> ReadAsync(string location, CancellationToken token)
        {
            if (!Uri.TryCreate(location.TrimEnd('/', '\\') + "/", UriKind.Absolute, out var source) ||
                (!source.IsFile && source.Scheme != Uri.UriSchemeHttps) || source.UserInfo.Length != 0 ||
                source.Query.Length != 0 || source.Fragment.Length != 0)
                throw new InvalidDataException("Invalid update location.");
            var bytes = await FetchAsync(new Uri(source, "latest.json"), 16384, token).ConfigureAwait(false);
            var package = JsonFile.Deserialize<UpdatePackage>(Encoding.UTF8.GetString(bytes));
            if (package == null || !Version.TryParse(package.VersionText, out var version) ||
                version.Build < 0 || version.Revision != -1 || version.ToString() != package.VersionText ||
                string.IsNullOrEmpty(package.Signature) || string.IsNullOrEmpty(package.Hash))
                throw new InvalidDataException("Invalid release manifest.");

            using (var rsa = new RSACryptoServiceProvider())
            {
                rsa.FromXmlString(Resource("UpdatePublicKey.xml"));
                var payload = Encoding.UTF8.GetBytes($"CorpChatApp|{version}|{package.Hash}");
                if (!rsa.VerifyData(payload, "SHA256", Convert.FromBase64String(package.Signature)))
                    throw new CryptographicException("Invalid release signature.");
            }
            package._source = source;
            package.Version = version;
            return package;
        }

        private static async Task<byte[]> FetchAsync(Uri uri, int limit, CancellationToken token)
        {
            using (var timeout = CancellationTokenSource.CreateLinkedTokenSource(token))
            {
                timeout.CancelAfter(TimeSpan.FromSeconds(limit <= 16384 ? 20 : 180));
                if (uri.IsFile)
                {
                    using (var file = File.OpenRead(uri.LocalPath))
                        return await ReadLimitedAsync(file, limit, timeout.Token).ConfigureAwait(false);
                }
                using (var response = await Client.GetAsync(uri, HttpCompletionOption.ResponseHeadersRead, timeout.Token).ConfigureAwait(false))
                {
                    response.EnsureSuccessStatusCode();
                    using (var stream = await response.Content.ReadAsStreamAsync().ConfigureAwait(false))
                    using (timeout.Token.Register(stream.Dispose))
                        return await ReadLimitedAsync(stream, limit, timeout.Token).ConfigureAwait(false);
                }
            }
        }

        private static async Task<byte[]> ReadLimitedAsync(Stream stream, int limit, CancellationToken token)
        {
            var buffer = new byte[81920];
            using (var result = new MemoryStream())
            {
                int count;
                while ((count = await stream.ReadAsync(buffer, 0, buffer.Length, token).ConfigureAwait(false)) != 0)
                {
                    if (result.Length + count > limit) throw new InvalidDataException("Update exceeds size limit.");
                    result.Write(buffer, 0, count);
                }
                return result.ToArray();
            }
        }

        public async Task<string> StageAsync(string root, CancellationToken token)
        {
            var archive = await FetchAsync(new Uri(_source, $"CorpChatApp-{Version}.zip"), 64 * 1024 * 1024, token).ConfigureAwait(false);
            using (var sha = SHA256.Create())
                if (Convert.ToBase64String(sha.ComputeHash(archive)) != Hash)
                    throw new CryptographicException("Archive checksum mismatch.");

            string stage = Path.Combine(root, ".update-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(stage);
            try
            {
                using (var zip = new ZipArchive(new MemoryStream(archive, false), ZipArchiveMode.Read))
                {
                    if (zip.Entries.Count != Files.Length || zip.Entries.Sum(e => e.Length) > 128 * 1024 * 1024)
                        throw new InvalidDataException("Unexpected archive contents.");
                    foreach (var name in Files)
                    {
                        token.ThrowIfCancellationRequested();
                        var entry = zip.GetEntry(name) ?? throw new InvalidDataException("Incomplete release.");
                        string path = Path.Combine(stage, name);
                        Directory.CreateDirectory(Path.GetDirectoryName(path));
                        using (var input = entry.Open())
                        using (var output = File.Open(path, FileMode.CreateNew, FileAccess.Write))
                            input.CopyTo(output);
                    }
                }
                var info = FileVersionInfo.GetVersionInfo(Path.Combine(stage, "CorpChatApp.exe"));
                if (info.FileVersion != Version + ".0") throw new InvalidDataException("Wrong executable version.");
                return stage;
            }
            catch
            {
                UpdateInstaller.Cleanup(stage);
                throw;
            }
        }
    }
}

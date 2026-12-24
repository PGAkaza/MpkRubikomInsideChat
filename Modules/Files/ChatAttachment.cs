using System;
using System.IO;

namespace CorpChatApp.Modules.Files
{
    internal static class ChatAttachment
    {
        public const int MaximumSize = 16 * 1024 * 1024;

        public static bool IsValid(string name, int size) => size >= 0 && size <= MaximumSize &&
            !string.IsNullOrWhiteSpace(name) && name.Length <= 255 && name.IndexOfAny(Path.GetInvalidFileNameChars()) < 0 &&
            name != "." && name != ".." && !name.EndsWith(".", StringComparison.Ordinal) && !name.EndsWith(" ", StringComparison.Ordinal);

        public static byte[] Read(string path)
        {
            using (var stream = File.Open(path, FileMode.Open, FileAccess.Read, FileShare.Read))
            {
                if (stream.Length > MaximumSize || !IsValid(Path.GetFileName(path), (int)stream.Length))
                    throw new IOException("The attachment name or size is invalid.");

                var content = new byte[(int)stream.Length];
                int offset = 0;
                while (offset < content.Length)
                {
                    int count = stream.Read(content, offset, content.Length - offset);
                    if (count == 0) throw new IOException("The attachment changed while it was being read.");
                    offset += count;
                }
                return content;
            }
        }
    }
}

using System;
using CorpChatApp.Modules.Diagnostics;
using System.IO;

namespace CorpChatApp.Modules.Files
{
    internal static class FileUpdate
    {
        public static void Write(string path, Action<string> writeTemporaryFile)
        {
            string destination = Path.GetFullPath(path);
            string temporaryPath = Path.Combine(Path.GetDirectoryName(destination),
                "." + Guid.NewGuid().ToString("N") + Path.GetExtension(destination));

            try
            {
                writeTemporaryFile(temporaryPath);

                if (File.Exists(destination))
                    File.Replace(temporaryPath, destination, null);
                else
                    File.Move(temporaryPath, destination);
            }
            finally
            {
                try
                {
                    File.Delete(temporaryPath);
                }
                catch (Exception error) when (error is IOException || error is UnauthorizedAccessException)
                {
                    AppLog.Warning("Unable to remove a temporary document file.", error);
                }
            }
        }
    }
}

using System;
using System.IO;
using System.Runtime.InteropServices;

namespace CorpChatApp.Modules.Files
{
    internal static class MxlFile
    {
        // connection is an open 1C:Enterprise COM connection. The caller owns the returned document.
        public static dynamic Read(string path, object connection)
        {
            if (connection == null) throw new ArgumentNullException(nameof(connection));

            string source = Path.GetFullPath(path);
            dynamic context = connection;
            dynamic document = context.NewObject("SpreadsheetDocument");

            try
            {
                document.Read(source);
                return document;
            }
            catch
            {
                if (Marshal.IsComObject((object)document))
                    Marshal.ReleaseComObject((object)document);
                throw;
            }
        }

        public static void Write(string path, object document, object connection)
        {
            if (document == null) throw new ArgumentNullException(nameof(document));
            if (connection == null) throw new ArgumentNullException(nameof(connection));

            dynamic context = connection;
            dynamic spreadsheet = document;
            object format = context.SpreadsheetDocumentFileType.MXL;

            FileUpdate.Write(path, temporaryPath => spreadsheet.Write(temporaryPath, format));
        }
    }
}

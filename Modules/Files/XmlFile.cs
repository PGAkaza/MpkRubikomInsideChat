using System;
using System.IO;
using System.Text;
using System.Xml;
using System.Xml.Linq;

namespace CorpChatApp.Modules.Files
{
    internal static class XmlFile
    {
        public static XDocument Read(string path)
        {
            var settings = new XmlReaderSettings
            {
                DtdProcessing = DtdProcessing.Prohibit,
                XmlResolver = null
            };

            using (var stream = File.OpenRead(path))
            using (var reader = XmlReader.Create(stream, settings))
                return XDocument.Load(reader, LoadOptions.PreserveWhitespace | LoadOptions.SetLineInfo);
        }

        public static void Write(string path, XDocument document)
        {
            if (document == null) throw new ArgumentNullException(nameof(document));

            var settings = new XmlWriterSettings
            {
                Encoding = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false),
                NewLineHandling = NewLineHandling.Entitize
            };

            FileUpdate.Write(path, temporaryPath =>
            {
                using (var stream = new FileStream(temporaryPath, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                using (var writer = XmlWriter.Create(stream, settings))
                    document.Save(writer);
            });
        }
    }
}

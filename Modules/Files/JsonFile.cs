using System.IO;
using System.Runtime.Serialization.Json;
using System.Text;

namespace CorpChatApp.Modules.Files
{
    internal static class JsonFile
    {
        public static T Deserialize<T>(string value)
        {
            using (var stream = new MemoryStream(Encoding.UTF8.GetBytes(value), writable: false))
                return (T)CreateSerializer<T>().ReadObject(stream);
        }

        public static string Serialize<T>(T value)
        {
            using (var stream = new MemoryStream())
            {
                CreateSerializer<T>().WriteObject(stream, value);
                return Encoding.UTF8.GetString(stream.ToArray());
            }
        }

        public static T Read<T>(string path)
        {
            using (var stream = File.OpenRead(path))
                return (T)CreateSerializer<T>().ReadObject(stream);
        }

        public static void Write<T>(string path, T value, bool indent = false)
        {
            FileUpdate.Write(path, temporaryPath =>
            {
                using (var stream = new FileStream(temporaryPath, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                using (var writer = JsonReaderWriterFactory.CreateJsonWriter(
                    stream, new UTF8Encoding(false), ownsStream: false, indent: indent, indentChars: "  "))
                    CreateSerializer<T>().WriteObject(writer, value);
            });
        }

        private static DataContractJsonSerializer CreateSerializer<T>()
        {
            var settings = new DataContractJsonSerializerSettings { UseSimpleDictionaryFormat = true };
            return new DataContractJsonSerializer(typeof(T), settings);
        }
    }
}

using System;
using System.IO;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Threading;
using System.Xml;
using CorpChatApp.Modules;
using CorpChatApp.Modules.Models;
using CorpChatApp.Modules.Storage;

namespace CorpChatApp.Tests
{
    internal static partial class Program
    {
        private static readonly string Root = Path.Combine(Path.GetTempPath(), "CorpChatTests-" + Guid.NewGuid().ToString("N"));
        private static readonly Person Peer = new Person(Guid.NewGuid(), "Анна", "Тест");
        private static readonly Person Other = new Person(Guid.NewGuid(), "Борис", "Отдел");
        private static int failed, total;

        // Load the real XAML resources without starting discovery, opening the default
        // profile, registering a tray icon or taking the desktop client's mutex.
        private static void LoadResources()
        {
            var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
            using (var stream = typeof(Program).Assembly.GetManifestResourceStream("ApplicationResources.xaml"))
            using (var reader = XmlReader.Create(stream))
                while (reader.Read())
                    if (reader.NodeType == XmlNodeType.Element && reader.LocalName == "ResourceDictionary" &&
                        reader.GetAttribute("Source") is string source)
                        app.Resources.MergedDictionaries.Add(new ResourceDictionary { Source = new Uri(source, UriKind.Relative) });
        }

        [STAThread]
        private static int Main()
        {
            Directory.CreateDirectory(Root);
            try
            {
                LoadResources();
                var dispatcher = Dispatcher.CurrentDispatcher;
                dispatcher.BeginInvoke(new Action(async () =>
                {
                    try
                    {
                        await StorageTests();
                        await NetworkTests();
                        await InterfaceTests();
                    }
                    catch (Exception error) { failed++; Console.WriteLine(error); }
                    finally { dispatcher.InvokeShutdown(); }
                }));
                Dispatcher.Run();
                Console.WriteLine($"{total} scenarios, {failed} failed ({IntPtr.Size * 8}-bit)");
                return failed == 0 ? 0 : 1;
            }
            finally { Directory.Delete(Root, true); }
        }

        private static async Task Test(string name, Func<Task> run)
        {
            total++;
            try { await run(); Console.WriteLine("PASS " + name); }
            catch (Exception error) { failed++; Console.WriteLine("FAIL " + name + Environment.NewLine + error); }
        }

        private static Task Test(string name, Action run) => Test(name, () => { run(); return Task.CompletedTask; });
        private static void Check(bool ok, string detail)
        {
            if (!ok) throw new InvalidOperationException(detail);
        }

        private static void ExpectIO(Action run)
        {
            try { run(); }
            catch (IOException) { return; }
            throw new InvalidOperationException("Expected IOException");
        }

        private static ChatStore NewStore() => new ChatStore(Path.Combine(Root, Guid.NewGuid().ToString("N")));
        private static ChatHandler Chat(ChatStore store, PersonalCollection people = null, PresenceController presence = null) =>
            new ChatHandler(store, people ?? new PersonalCollection(), Dispatcher.CurrentDispatcher,
                store.LoadConversations(), presence ?? new PresenceController());
    }
}

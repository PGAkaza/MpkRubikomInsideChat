using System;
using System.IO;
using System.Linq;
using System.Net;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using CorpChatApp.Modules;
using CorpChatApp.Modules.Files;
using CorpChatApp.Modules.Models;
using CorpChatApp.Modules.Networking;
using CorpChatApp.Modules.Preferences;
using CorpChatApp.Pages;
using CorpChatApp.Thames;
using CorpChatApp.Windows;

namespace CorpChatApp.Tests
{
    internal static partial class Program
    {
        private static async Task InterfaceTests()
        {
            string feed = Environment.GetEnvironmentVariable("CORPCHAT_TEST_FEED");
            if (!string.IsNullOrWhiteSpace(feed))
                await Test("Signed release download, staging and installation", async () =>
                {
                    var token = System.Threading.CancellationToken.None;
                    var package = await UpdatePackage.ReadAsync(feed, token);
                    string root = Directory.CreateDirectory(Path.Combine(Root, "signed")).FullName;
                    string stage = await package.StageAsync(root, token);
                    string exe = Path.Combine(root, "CorpChatApp.exe");
                    File.WriteAllText(exe, "old");
                    UpdateInstaller.ReplaceFiles(root, stage, () =>
                        Check(System.Diagnostics.FileVersionInfo.GetVersionInfo(exe).FileVersion == package.Version + ".0", "version"));
                    UpdateInstaller.Cleanup(stage);
                    Check(UpdatePackage.Files.All(name => File.Exists(Path.Combine(root, name))), "complete installation");
                    if (Directory.Exists(feed))
                    {
                        string bad = Directory.CreateDirectory(Path.Combine(Root, "invalid")).FullName;
                        var json = File.ReadAllText(Path.Combine(feed, "latest.json"));
                        File.WriteAllText(Path.Combine(bad, "latest.json"), json.Replace(package.Version.ToString(), "55.0.0"));
                        try { await UpdatePackage.ReadAsync(bad, token); Check(false, "modified version accepted"); }
                        catch (System.Security.Cryptography.CryptographicException) { }
                        File.WriteAllText(Path.Combine(bad, "latest.json"), json);
                        File.WriteAllText(Path.Combine(bad, $"CorpChatApp-{package.Version}.zip"), "invalid");
                        var corrupt = await UpdatePackage.ReadAsync(bad, token);
                        try { await corrupt.StageAsync(root, token); Check(false, "corrupt archive accepted"); }
                        catch (System.Security.Cryptography.CryptographicException) { }
                    }
                });
            await Test("Failed restart restores files and preserves chat data", () =>
            {
                var root = Directory.CreateDirectory(Path.Combine(Root, "install")).FullName;
                var stage = Directory.CreateDirectory(Path.Combine(root, ".update-" + Guid.NewGuid().ToString("N"))).FullName;
                var history = Path.Combine(Directory.CreateDirectory(Path.Combine(root, "data")).FullName, "personal.db");
                File.WriteAllText(history, "untouched");
                foreach (var name in UpdatePackage.Files)
                {
                    Directory.CreateDirectory(Path.GetDirectoryName(Path.Combine(stage, name)));
                    File.WriteAllText(Path.Combine(stage, name), "new");
                }
                var exe = Path.Combine(root, "CorpChatApp.exe");
                File.WriteAllText(exe, "old");
                ExpectIO(() => UpdateInstaller.ReplaceFiles(root, stage, () => { throw new IOException(); }));
                Check(File.ReadAllText(exe) == "old" && !File.Exists(exe + ".config"), "rollback");
                UpdateInstaller.ReplaceFiles(root, stage, () => Check(File.ReadAllText(exe) == "new", "restart"));
                UpdateInstaller.Cleanup(stage);
                Check(!Directory.Exists(stage) && File.ReadAllText(history) == "untouched", "cleanup");
            });
            await Test("Update interval, persistence and manual checks", async () =>
            {
                int calls = 0;
                var pending = new TaskCompletionSource<Version>();
                using (var checker = new UpdateChecker(() => { calls++; return pending.Task; }))
                try
                {
                    Check(!checker.Save(true, 0) && !checker.Save(true, 43201), "interval bounds");
                    Check(checker.Save(true, 75) && checker.Busy, "automatic check");
                    await checker.CheckAsync();
                    Check(calls == 1, "concurrent requests");
                    pending.SetResult(new Version(99, 0, 0));
                    await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
                    Check(checker.Notice != null && !checker.Busy, "new version");
                    Properties.Settings.Default.Reload();
                    using (var restored = new UpdateChecker())
                        Check(restored.Enabled && restored.Minutes == 75, "reload interval");
                    Check(checker.Save(false, 75) && calls == 1, "stop timer");
                    await checker.CheckAsync();
                    Check(calls == 2, "manual check");
                }
                finally { Properties.Settings.Default.Reset(); }
            });
            await Test("Empty repository and update failures", async () =>
            {
                using (var checker = new UpdateChecker(() => Task.FromResult<Version>(null)))
                {
                    await checker.CheckAsync();
                    Check(checker.Notice == null && checker.Status.Contains("не опубликованы"), "no versions");
                }
                using (var checker = new UpdateChecker(() => Task.FromException<Version>(new IOException())))
                {
                    await checker.CheckAsync();
                    Check(!checker.Busy && checker.Status.Contains("Не удалось"), "failure status");
                }
            });
            await Test("Tray icon resource and disposal", () =>
            {
                using (var tray = new TrayIcon()) Check(!tray.Visible, "unexpected tray state");
            });
            await Test("Theme, palette, network settings and JSON export", () =>
            {
                // Settings are scoped to the test executable, not CorpChatApp.exe.
                var settings = Properties.Settings.Default;
                try
                {
                    Check(NetworkSettings.Save(" localhost ", "65535") == NetworkSettingsSaveResult.Saved, "save network");
                    Check(ThemeManager.Apply(ThemeManager.Dark) && ThemeManager.IsDark, "dark theme");
                    var palette = ThemeManager.GetColors().ToDictionary(c => c.Key, c => c.Hex);
                    palette["AccentBrush"] = "#123456";
                    Check(ThemeManager.ApplyCustom(palette) && ThemeManager.IsDark, "custom theme");
                    settings.Reload();
                    Check(NetworkSettings.Load().ServerPort == 65535 && NetworkSettings.Load().ServerAddress == "localhost", "network reload");
                    Check(ApplicationPreferences.LoadCustomThemeColors()["AccentBrush"] == "#123456", "palette reload");
                    var export = Path.Combine(Root, "settings.json");
                    Check(ApplicationPreferences.TryExport(export, ThemeManager.Current, false, null), "export");
                    var json = File.ReadAllText(export);
                    Check(json.Contains("#123456") && json.Contains("65535") && json.Contains("localhost"), "export fields");
                    Check(ThemeManager.Toggle() && ThemeManager.Current == ThemeManager.Light, "switch from custom");
                }
                finally
                {
                    settings.Reset();
                    ThemeManager.Restore();
                }
            });
            await Test("Image compression, thumbnail and original", () =>
            {
                var bitmap = BitmapSource.Create(2400, 1200, 96, 96, PixelFormats.Bgr24, null, new byte[2400 * 1200 * 3], 7200);
                var image = AttachmentImage.Prepare(null, bitmap, true);
                var thumb = AttachmentImage.LoadPreview(image.Bytes, 420);
                Check(thumb.IsFrozen && thumb.PixelWidth == 420 && thumb.PixelHeight == 210, "thumbnail");
                Check(AttachmentImage.LoadPreview(image.Bytes).PixelWidth == 1920, "resize");
            });
            await Test("Image attachment preview, thumbnail and save after restart", async () =>
            {
                string folder = Path.Combine(Root, "images");
                var store = new Modules.Storage.ChatStore(folder);
                var bitmap = BitmapSource.Create(640, 480, 96, 96, PixelFormats.Bgra32, null, new byte[640 * 480 * 4], 2560);
                bitmap.Freeze();
                var chat = Chat(store);
                var result = await chat.SendAttachmentsAsync(Peer, new[] { (Path: (string)null, Bitmap: bitmap, Preview: true) });
                Check(result.Queued == 1 && result.Failed == 0, "image queue");
                var reopened = Chat(new Modules.Storage.ChatStore(folder));
                await reopened.SelectChatAsync(Peer);
                var message = reopened.Messages.Single();
                var preview = await reopened.LoadAttachmentPreviewAsync(message);
                var thumbnail = await reopened.LoadAttachmentThumbnailAsync(message, System.Threading.CancellationToken.None);
                Check(message.IsImage && preview.PixelWidth == 640 && thumbnail.PixelWidth == 420, "preview");
                var path = Path.Combine(folder, "saved.png");
                await reopened.SaveAttachmentAsync(message.PeerId, message, path);
                Check(AttachmentImage.LoadPreview(File.ReadAllBytes(path)).PixelHeight == 480, "saved image");
            });
            await Test("Emoji draft and line breaks", () =>
            {
                var editor = new EmojiMessageInput { Draft = "Тест 😀" };
                editor.InsertLineBreak();
                editor.InsertText("ещё 👍");
                Check(editor.Draft == "Тест 😀\r\nещё 👍", "draft: " + editor.Draft);
                Check(EmojiPickerCatalog.Search("улыбка").Any(), "search");
            });
            await Test("Undo cannot restore text from another chat", () =>
            {
                var editor = new EmojiMessageInput();
                editor.InsertText("Анна");
                editor.Draft = "Борис";
                editor.Undo();
                Check(editor.Draft == "Борис", "restored: " + editor.Draft);
            });
            await Test("Selected chat reflects profile changes", async () =>
            {
                var window = new MainWindow();
                try
                {
                    var people = (PersonalCollection)window.DataContext;
                    var endpoint = new IPEndPoint(IPAddress.Loopback, 2252);
                    people.Observe(Peer.PeerId, "Анна", "A", endpoint, PresenceStatus.Online, true);
                    await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
                    window.PeopleList.SelectedIndex = 0;
                    Check(window.ChatTitle.Text == "Анна", "initial selection, count: " + window.PeopleList.Items.Count);
                    people.Observe(Peer.PeerId, "Анна Тест", "B", endpoint, PresenceStatus.Online, true);
                    await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
                    Check(window.ChatTitle.Text == "Анна Тест" && window.ChatSubtitle.Text == "B", "header: " + window.ChatTitle.Text);
                }
                finally { window.Close(); }
            });
            await Test("Light and dark resources, window and settings pages", async () =>
            {
                var dictionaries = Application.Current.Resources.MergedDictionaries;
                var light = dictionaries[0];
                try
                {
                    foreach (string theme in new[] { "Light", "Dark" })
                    {
                        Check(ThemeManager.Apply(theme), "apply theme");
                        var palette = dictionaries[0];
                        Check(light.Keys.Cast<object>().All(palette.Contains) && light.Count == palette.Count, "theme key mismatch");
                        var window = new MainWindow();
                        var people = (PersonalCollection)window.DataContext;
                        people.Observe(Peer.PeerId, Peer.FullName, Peer.Position, new IPEndPoint(IPAddress.Loopback, 2252), PresenceStatus.Online, true);
                        people.Remember(Other);
                        await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
                        Check(window.ChatTitle.Text == "Выберите сотрудника", "empty selection");
                        window.PeopleList.SelectedIndex = 0;
                        window.MessagesList.ItemsSource = new[] {
                            new ChatMessage(1, Guid.NewGuid(), Peer.FullName, "Проверка связи 👋", DateTime.UtcNow, false, false),
                            new ChatMessage(2, Guid.NewGuid(), "Вы", "Сообщение получено", DateTime.UtcNow, true, false)
                        };
                        await Render(window, theme + "-chat");
                        var hint = (TextBlock)window.PeopleSearch.Template.FindName("Placeholder", window.PeopleSearch);
                        Check(hint.Visibility == Visibility.Visible && hint.Text == "Поиск сотрудника", "empty search hint");
                        window.PeopleSearch.Text = "Анна";
                        Check(hint.Visibility == Visibility.Collapsed, "hint overlaps query");
                        var prompt = (TextBlock)window.MessageInput.Template.FindName("Placeholder", window.MessageInput);
                        Check(prompt.Visibility == Visibility.Visible, "empty message hint");
                        window.MessageInput.Draft = "Текст";
                        await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
                        Check(prompt.Visibility == Visibility.Collapsed, "hint overlaps draft");
                        Check(window.Template != null && window.PeopleList.ActualWidth > 0 &&
                              window.MessagesList.ItemContainerGenerator.ContainerFromIndex(0) != null, "chat layout");
                        var presence = new PresenceController();
                        var chat = Chat(NewStore(), people, presence);
                        using (var checker = new UpdateChecker(() => Task.FromResult(new Version(99, 0, 0))))
                        foreach (var page in new Page[] { new AppearancePage(), new GeneralPage(), new NetworkPage(), new UpdatesPage(checker), new BroadcastHistoryPage(chat) })
                        {
                            Check(page.Style != null, "page style");
                            page.Background = (Brush)palette["ContentBackgroundBrush"];
                            page.RaiseEvent(new RoutedEventArgs(FrameworkElement.LoadedEvent));
                            await Render(page, theme + "-" + page.GetType().Name);
                            if (page is UpdatesPage updates)
                            {
                                Check(!updates.Hours.IsEnabled && updates.CheckNow.IsEnabled, "manual only");
                                Check(updates.Install.Visibility == Visibility.Collapsed, "install before check");
                                await checker.CheckAsync();
                                Check(updates.Install.Visibility == Visibility.Visible && updates.Install.IsEnabled, "available update");
                                await Render(page, theme + "-Available");
                                updates.AutoCheck.IsChecked = true;
                                Check(updates.Hours.IsEnabled && updates.Minutes.IsEnabled, "period controls");
                            }
                            page.RaiseEvent(new RoutedEventArgs(FrameworkElement.UnloadedEvent));
                        }
                        var broadcast = new BroadcastWindow(chat, people, presence);
                        await Render(broadcast, theme + "-broadcast");
                        Check(broadcast.RecipientsList.Items.Count == 1, "recipient availability");
                        broadcast.Close();
                        var notice = new BroadcastNoticeWindow(new ChatMessage(3, Guid.NewGuid(), "Анна", "Объявление", DateTime.UtcNow, false, false, true));
                        await Render(notice, theme + "-notice");
                        Check(notice.IsLocked && !notice.DismissButton.IsEnabled, "notice lock");
                        notice.CloseForExit();
                        window.Close();
                    }
                }
                finally { ThemeManager.Apply(ThemeManager.Light); }
            });
        }

        private static async Task Render(FrameworkElement element, string name)
        {
            var size = new Size(800, 450);
            if (element is Window window)
            {
                size = new Size(window.Width, window.Height);
                window.ApplyTemplate();
                element = (FrameworkElement)VisualTreeHelper.GetChild(window, 0);
            }
            element.Measure(size);
            element.Arrange(new Rect(size));
            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            element.UpdateLayout();
            var target = new RenderTargetBitmap((int)size.Width, (int)size.Height, 96, 96, PixelFormats.Pbgra32);
            target.Render(element);
            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(target));
            using (var stream = File.Create(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, name + ".png")))
                encoder.Save(stream);
        }
    }
}

using CorpChatApp.Modules;
using CorpChatApp.Modules.Diagnostics;
using CorpChatApp.Modules.Files;
using CorpChatApp.Modules.Models;
using CorpChatApp.Modules.Networking;
using CorpChatApp.Modules.Preferences;
using CorpChatApp.Modules.Storage;
using CorpChatApp.Pages;
using CorpChatApp.Thames;
using Microsoft.Win32;
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace CorpChatApp.Windows
{
    public partial class MainWindow : AppWindow
    {
        public static readonly RoutedUICommand SaveAttachmentCommand = new RoutedUICommand("Сохранить файл", nameof(SaveAttachmentCommand), typeof(MainWindow));
        public static readonly RoutedUICommand ViewAttachmentCommand = new RoutedUICommand("Открыть в полный размер", nameof(ViewAttachmentCommand), typeof(MainWindow));
        public static readonly RoutedCommand LoadThumbnailCommand = new RoutedCommand(nameof(LoadThumbnailCommand), typeof(MainWindow));

        private readonly PersonalCollection _people = new PersonalCollection();
        private readonly PresenceController _presence = new PresenceController();
        private readonly BroadcastNotices _notices = new BroadcastNotices();
        private readonly UpdateChecker _updates = new UpdateChecker();
        private ChatHandler _chat;
        private ChatNetworkSession _network;
        private TrayIcon _tray;
        private BroadcastWindow _broadcastWindow;
        private (double Width, double MinWidth) _expandedPeopleColumn;
        private bool _exitRequested;
        private bool _restoreBroadcastWindow;
        private bool _wasMaximized;
        private bool _closed;
        private int _chatSelection;

        public MainWindow()
        {
            InitializeComponent();
            DataContext = _people;
            StateChanged += OnStateChanged;
            _presence.Changed += UpdatePresenceControls;
            CommandBindings.Add(new CommandBinding(SaveAttachmentCommand, SaveAttachment_Executed,
                (sender, args) => args.CanExecute = _chat != null && args.Parameter is ChatMessage message && message.IsFile));
            CommandBindings.Add(new CommandBinding(ViewAttachmentCommand, ViewAttachment_Executed,
                (sender, args) => args.CanExecute = _chat != null && args.Parameter is ChatMessage message && message.IsImage));
            CommandBindings.Add(new CommandBinding(LoadThumbnailCommand, LoadThumbnail_Executed,
                (sender, args) => args.CanExecute = _chat != null && args.Parameter is ChatMessage message && message.IsImage));
            ThemeManager.ThemeChanged += UpdateThemeIcon;
            UpdateThemeIcon(this, EventArgs.Empty);
            _notices.ReplyRequested += ReplyPersonally;
            _notices.SaveRequested += SaveNoticeAttachment;
            UpdatePresenceControls();
        }

        protected override void OnSourceInitialized(EventArgs e)
        {
            base.OnSourceInitialized(e);
            var preferences = ApplicationPreferences.Load();
            Topmost = preferences.AlwaysOnTop;
            WindowPlacement.Restore(this, preferences.WindowBounds, preferences.WindowMaximized);
        }

        protected override void OnClosing(CancelEventArgs e)
        {
            base.OnClosing(e);
            if (e.Cancel) return;
            if (!_exitRequested && _tray?.Visible == true)
            {
                e.Cancel = true;
                MoveToTray();
                return;
            }

            ApplicationPreferences.SaveWindowPlacement(WindowPlacement.Capture(this, _wasMaximized));
        }

        protected override void OnClosed(EventArgs e)
        {
            _closed = true;
            _updates.Dispose();
            _presence.Changed -= UpdatePresenceControls;
            ApplicationPreferences.TrayModeChanged -= UpdateTrayVisibility;
            if (_network != null)
            {
                _network.StatusChanged -= UpdateDiscoveryStatus;
                _network.Dispose();
                _chat.MessageAdded -= OnMessageAdded;
                _chat.BroadcastReceived -= _notices.Show;
            }
            _notices.Dispose();
            _tray?.Dispose();
            ThemeManager.ThemeChanged -= UpdateThemeIcon;
            base.OnClosed(e);
        }

        internal async Task StartAsync()
        {
            InitializeTray();
            ApplicationPreferences.TrayModeChanged += UpdateTrayVisibility;
            UpdateTrayVisibility(ApplicationPreferences.Load().MinimizeToTray);
            Show();
            _updates.Changed += () =>
            {
                UpdateNotice.Text = _updates.Notice;
                UpdateNotice.Visibility = _updates.Notice == null ? Visibility.Collapsed : Visibility.Visible;
            };
            _updates.RestartRequested += ExitApplication;
            _updates.Start();

            try
            {
                var storage = await Task.Run(() =>
                {
                    var store = ChatStore.OpenDefault();
                    return (Store: store, Conversations: store.LoadConversations());
                });
                if (!_closed) OpenChat(storage.Store, storage.Conversations);
            }
            catch (Exception error) when (error is IOException || error is UnauthorizedAccessException ||
                                          error is DllNotFoundException || error is EntryPointNotFoundException)
            {
                AppLog.Error("Unable to open the local chat database.", error);
                if (!_closed) ShowNetworkStatus("Не удалось открыть локальную историю чатов.");
            }
        }

        private void OpenChat(ChatStore store, IEnumerable<Person> conversations)
        {
            _chat = new ChatHandler(store, _people, Dispatcher, conversations, _presence);
            _chat.MessageAdded += OnMessageAdded;
            _chat.BroadcastReceived += _notices.Show;
            MessagesList.ItemsSource = _chat.Messages;
            _network = new ChatNetworkSession(store, _chat, _people, Dispatcher, _presence);
            _network.StatusChanged += UpdateDiscoveryStatus;
            _network.Start();
            UpdatePresenceControls();
            UpdateConversationVisibility();
        }

        private void InitializeTray()
        {
            try
            {
                _tray = new TrayIcon();
                _tray.OpenRequested += OpenFromTray;
                _tray.ExitRequested += ExitApplication;
            }
            catch (Exception error) when (error is IOException || error is ArgumentException || error is Win32Exception)
            {
                AppLog.Warning("The tray icon is unavailable.", error);
            }
        }

        private void UpdateTrayVisibility(bool enabled)
        {
            if (_tray == null) return;

            if (!enabled && _presence.IsInTray) OpenFromTray();
            _tray.Visible = enabled;
        }

        private void MoveToTray()
        {
            if (_presence.IsInTray || _tray?.Visible != true || !IsVisible) return;

            _presence.SetInTray(true);
            ApplicationPreferences.SaveWindowPlacement(WindowPlacement.Capture(this, _wasMaximized));
            _restoreBroadcastWindow = _broadcastWindow?.IsVisible == true;
            if (_restoreBroadcastWindow) _broadcastWindow.Hide();
            Hide();
        }

        private void OpenFromTray()
        {
            if (_presence.IsInTray || WindowState == WindowState.Minimized)
            {
                _presence.SetInTray(false);
                WindowState = _wasMaximized ? WindowState.Maximized : WindowState.Normal;
                Show();
            }

            Activate();
            if (_restoreBroadcastWindow) _broadcastWindow?.Show();
            _restoreBroadcastWindow = false;
        }

        private void ExitApplication()
        {
            _exitRequested = true;
            Close();
        }

        private void UpdateDiscoveryStatus(int port, SocketError? error)
        {
            if (error == null)
                ShowNetworkStatus(string.Empty);
            else if (error == SocketError.AddressAlreadyInUse)
                ShowNetworkStatus($"Порт {port} занят. Отправка возобновится, когда он освободится.");
            else
                ShowNetworkStatus($"Связь через порт {port} временно недоступна.");
        }

        private void ShowNetworkStatus(string text)
        {
            NetworkStatus.Text = text;
            NetworkStatus.Visibility = string.IsNullOrEmpty(text) ? Visibility.Collapsed : Visibility.Visible;
        }

        private void OnStateChanged(object sender, System.EventArgs e)
        {
            UpdateConversationVisibility();
            if (WindowState == WindowState.Minimized && _tray?.Visible == true)
            {
                Dispatcher.BeginInvoke(new Action(() =>
                {
                    if (WindowState == WindowState.Minimized && IsVisible) MoveToTray();
                }));
            }
            if (WindowState != WindowState.Minimized)
                _wasMaximized = WindowState == WindowState.Maximized;
        }

        protected override void OnActivated(EventArgs e)
        {
            base.OnActivated(e);
            UpdateConversationVisibility();
        }

        protected override void OnDeactivated(EventArgs e)
        {
            base.OnDeactivated(e);
            UpdateConversationVisibility();
        }

        private void ConversationVisibility_Changed(object sender, DependencyPropertyChangedEventArgs e) => UpdateConversationVisibility();

        private void UpdateConversationVisibility() =>
            _chat?.SetConversationVisible(!_closed && IsActive && WindowState != WindowState.Minimized && ChatView.IsVisible);

        private void UpdatePresenceControls()
        {
            var status = _presence.Status;
            PresenceIndicator.Tag = status;
            PresenceButton.ToolTip = $"{Person.GetPresenceLabel(status)} · изменить статус";
            foreach (MenuItem item in PresenceButton.ContextMenu.Items) item.IsChecked = (PresenceStatus)item.Tag == status;
            BroadcastButton.IsEnabled = _chat != null && _presence.CanBroadcast;
            BroadcastButton.ToolTip = _presence.CanBroadcast ? "Многоадресное сообщение" : "Рассылка недоступна при текущем статусе";
            if (!_presence.CanBroadcast) _notices.ClearPending();
        }

        private void Presence_Click(object sender, RoutedEventArgs e)
        {
            _presence.Select((PresenceStatus)((MenuItem)sender).Tag);
            UpdatePresenceControls();
        }

        #region TitleBar

        private void OpenButtonMenu_Click(object sender, RoutedEventArgs e)
        {
            var btn = (Button)sender;
            btn.ContextMenu.PlacementTarget = btn;
            btn.ContextMenu.Placement = PlacementMode.Bottom;
            btn.ContextMenu.IsOpen = true;
        }

        private void TogglePeople_Click(object sender, RoutedEventArgs e)
        {
            bool showPeople = PeoplePanel.Visibility == Visibility.Collapsed;
            if (showPeople)
            {
                double availableWidth = ChatLayout.ActualWidth - ConversationColumn.MinWidth - PeopleSplitter.Width;
                PeopleColumn.MinWidth = _expandedPeopleColumn.MinWidth;
                PeopleColumn.Width = new GridLength(Math.Max(PeopleColumn.MinWidth,
                    Math.Min(_expandedPeopleColumn.Width, availableWidth)));
            }
            else
            {
                _expandedPeopleColumn = (PeopleColumn.Width.Value, PeopleColumn.MinWidth);
                PeopleColumn.MinWidth = 0;
                PeopleColumn.Width = new GridLength(0);
            }

            PeoplePanel.Visibility = PeopleSplitter.Visibility = showPeople ? Visibility.Visible : Visibility.Collapsed;
            ConversationPanel.Margin = new Thickness(5, 5, showPeople ? 0 : 5, 5);
            PeopleToggleButton.ToolTip = showPeople ? "Свернуть список сотрудников" : "Показать список сотрудников";
        }

        private void Exit_Click(object sender, RoutedEventArgs e) => ExitApplication();

        private void ToggleTheme_Click(object sender, RoutedEventArgs e)
        {
            if (!ThemeManager.Toggle())
            {
                MessageBox.Show(this, "Не удалось сохранить тему.", "Настройки",
                    MessageBoxButton.OK, MessageBoxImage.Warning);
            }
        }

        private void About_Click(object sender, RoutedEventArgs e)
        {
            MessageBox.Show(this, "CorpChatApp — корпоративный чат для локальной сети. История сохраняется на этом компьютере.",
                Title, MessageBoxButton.OK, MessageBoxImage.Information);
        }

        #endregion

        #region KeyBoardControl

        private void Window_PreviewKeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key != Key.Escape) return;

            if (EmojiPicker.Dismiss())
            {
                e.Handled = true;
                return;
            }

            if (SettingsView.Visibility == Visibility.Visible || HistoryView.Visibility == Visibility.Visible)
            {
                ShowSettings(false);
                e.Handled = true;
            }
            else if (PeopleList.SelectedItem != null)
            {
                PeopleList.SelectedItem = null;
                e.Handled = true;
            }
        }

        private async void MessageInput_PreviewKeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.V && Keyboard.Modifiers == ModifierKeys.Control && AttachmentButton.IsEnabled &&
                TryReadClipboardAttachment(out string[] files, out BitmapSource picture))
            {
                e.Handled = true;
                await QueueAttachmentsAsync(files, picture);
                return;
            }
            if (e.Key != Key.Enter) return;

            bool newLine = (Keyboard.Modifiers & (ModifierKeys.Shift | ModifierKeys.Control)) != 0;

            if (newLine)
            {
                MessageInput.InsertLineBreak();
                e.Handled = true;
                return;
            }

            e.Handled = true;
            await SendMessageAsync();
        }

        #endregion

        private void PeopleSearch_TextChanged(object sender, TextChangedEventArgs e)
        {
            _people.Search(((TextBox)sender).Text);
        }

        private void OpenEmojiPicker_Click(object sender, RoutedEventArgs e) => EmojiPicker.Toggle((Button)sender, MessageInput);

        private async void AttachFiles_Click(object sender, RoutedEventArgs e)
        {
            if (_chat == null || !(PeopleList.SelectedItem is Person) || !AttachmentButton.IsEnabled) return;

            var dialog = new OpenFileDialog
            {
                Title = "Выберите файлы для отправки",
                Filter = "Все файлы (*.*)|*.*",
                CheckFileExists = true,
                Multiselect = true
            };
            if (dialog.ShowDialog(this) != true) return;
            await QueueAttachmentsAsync(dialog.FileNames);
        }

        private void Attachment_DragOver(object sender, DragEventArgs e)
        {
            if (!e.Data.GetDataPresent(DataFormats.FileDrop, false)) return;
            e.Effects = AttachmentButton.IsEnabled && (e.AllowedEffects & DragDropEffects.Copy) != 0
                ? DragDropEffects.Copy : DragDropEffects.None;
            e.Handled = true;
        }

        private async void Attachment_Drop(object sender, DragEventArgs e)
        {
            if (!e.Data.GetDataPresent(DataFormats.FileDrop, false)) return;
            e.Handled = true;
            if ((e.AllowedEffects & DragDropEffects.Copy) != 0 && e.Data.GetData(DataFormats.FileDrop, false) is string[] files)
                await QueueAttachmentsAsync(files);
        }

        private static bool TryReadClipboardAttachment(out string[] files, out BitmapSource picture)
        {
            try
            {
                return TryGetClipboardAttachment(Clipboard.GetDataObject(), out files, out picture);
            }
            catch (ExternalException error)
            {
                AppLog.Warning("Unable to read a clipboard attachment.", error);
                files = Array.Empty<string>();
                picture = null;
                return false;
            }
        }

        private static bool TryGetClipboardAttachment(IDataObject data, out string[] files, out BitmapSource picture)
        {
            files = data?.GetData(DataFormats.FileDrop, false) as string[] ?? Array.Empty<string>();
            picture = files.Length == 0 ? data?.GetData(DataFormats.Bitmap, true) as BitmapSource : null;
            if (picture != null && !picture.IsFrozen) picture = (BitmapSource)picture.GetAsFrozen();
            return files.Length != 0 || picture != null;
        }

        private async Task QueueAttachmentsAsync(string[] files, BitmapSource picture = null)
        {
            if (_chat == null || !(PeopleList.SelectedItem is Person person) || !AttachmentButton.IsEnabled) return;

            AttachmentButton.IsEnabled = false;
            try
            {
                var attachments = new List<(string Path, BitmapSource Bitmap, bool Preview)>();
                foreach (string file in files)
                {
                    if (Directory.Exists(file)) continue;
                    if (!AttachmentImage.IsImagePath(file)) attachments.Add((file, null, false));
                    else if (ChooseImageMode(Path.GetFileName(file)) is bool preview) attachments.Add((file, null, preview));
                }
                if (picture != null && ChooseImageMode("Изображение из буфера обмена") is bool clipboardPreview)
                    attachments.Add((null, picture, clipboardPreview));
                if (attachments.Count == 0) return;

                var result = await _chat.SendAttachmentsAsync(person, attachments);
                if (_closed || PeopleList.SelectedItem != person) return;

                string status = result.Queued > 0 ? $"Файлов в очереди — {result.Queued}." : string.Empty;
                if (result.Failed > 0)
                    status = $"{status} Не удалось добавить файлов — {result.Failed}. Проверьте формат, доступ и размер. До {ChatAttachment.MaximumSize / (1024 * 1024)} МБ на вложение.".TrimStart();
                ShowChatStatus(status);
            }
            finally { AttachmentButton.IsEnabled = true; }
        }

        private bool? ChooseImageMode(string fileName)
        {
            var dialog = new ImageAttachmentWindow(fileName) { Owner = this };
            return dialog.ShowDialog() == true ? (bool?)dialog.WithPreview : null;
        }

        private async void LoadThumbnail_Executed(object sender, ExecutedRoutedEventArgs e)
        {
            var chat = _chat;
            if (chat != null && e.OriginalSource is AttachmentThumbnail thumbnail && e.Parameter is ChatMessage message)
                await thumbnail.LoadAsync(cancellation => chat.LoadAttachmentThumbnailAsync(message, cancellation));
        }

        private async void ViewAttachment_Executed(object sender, ExecutedRoutedEventArgs e)
        {
            if (_chat == null || !(e.Parameter is ChatMessage message) || !message.IsImage) return;
            int selection = _chatSelection;

            try
            {
                var image = await _chat.LoadAttachmentPreviewAsync(message);
                if (!_closed && selection == _chatSelection && IsVisible)
                    new ImageViewerWindow(message.FileName, image) { Owner = this }.Show();
            }
            catch (Exception error) when (error is IOException || error is FormatException ||
                error is NotSupportedException || error is COMException || error is ArgumentException)
            {
                AppLog.Warning("Unable to preview an image attachment.", error);
                if (!_closed && selection == _chatSelection) ShowChatStatus("Не удалось открыть изображение.");
            }
        }

        private async void SaveAttachment_Executed(object sender, ExecutedRoutedEventArgs e)
        {
            if (e.Parameter is ChatMessage message && message.IsFile) await SaveAttachmentAsync(this, message);
        }

        private async void SaveNoticeAttachment(Window owner, ChatMessage message) => await SaveAttachmentAsync(owner, message);

        private async Task SaveAttachmentAsync(Window owner, ChatMessage message)
        {
            if (_chat == null) return;

            var dialog = new SaveFileDialog
            {
                Title = "Сохранить вложение",
                FileName = message.FileName,
                Filter = "Все файлы (*.*)|*.*",
                AddExtension = false,
                OverwritePrompt = true
            };
            if (dialog.ShowDialog(owner) != true) return;

            try
            {
                await _chat.SaveAttachmentAsync(message.PeerId, message, dialog.FileName);
                if (!_closed && owner == this && ChatView.IsVisible) ShowChatStatus("Файл сохранён.");
            }
            catch (Exception error) when (error is IOException || error is UnauthorizedAccessException)
            {
                AppLog.Warning("Unable to save an attachment.", error);
                if (!_closed && owner.IsVisible)
                    System.Windows.MessageBox.Show(owner, "Не удалось сохранить файл.", Title, MessageBoxButton.OK, MessageBoxImage.Warning);
            }
        }

        private void ReplyPersonally(ChatMessage message)
        {
            if (_closed || message.PeerId == Guid.Empty) return;
            OpenFromTray();
            ShowSettings(false);
            var person = PeopleList.Items.OfType<Person>().FirstOrDefault(item => item.PeerId == message.PeerId);
            if (person == null)
            {
                PeopleSearch.Clear();
                person = PeopleList.Items.OfType<Person>().FirstOrDefault(item => item.PeerId == message.PeerId);
            }
            if (person == null) return;
            PeopleList.SelectedItem = person;
            MessageInput.Focus();
        }

        private void Settings_Click(object sender, RoutedEventArgs e)
        {
            ShowSettings(true);
        }

        private void UpdateThemeIcon(object sender, EventArgs e)
        {
            ThemeButton.Content = ThemeManager.IsDark ? "\uE706" : "\uE708";
        }

        private void Back_Click(object sender, RoutedEventArgs e)
        {
            ShowSettings(false);
        }

        private void ShowSettings(bool show)
        {
            HistoryView.Visibility = Visibility.Collapsed;
            if (HistoryFrame.Content != null) HistoryFrame.Content = null;
            SettingsView.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
            ChatView.Visibility = show ? Visibility.Collapsed : Visibility.Visible;
            BackButton.Visibility = show ? Visibility.Visible : Visibility.Collapsed;

            if (show && PageFrame.Content == null)
                PageFrame.Navigate(new AppearancePage());
        }

        private void Broadcast_Click(object sender, RoutedEventArgs e)
        {
            if (_chat == null || !_presence.CanBroadcast) return;
            if (_broadcastWindow == null)
            {
                _broadcastWindow = new BroadcastWindow(_chat, _people, _presence) { Owner = this };
                _broadcastWindow.Closed += (source, args) => _broadcastWindow = null;
                _broadcastWindow.Show();
            }
            else
            {
                if (_broadcastWindow.WindowState == WindowState.Minimized)
                    _broadcastWindow.WindowState = WindowState.Normal;
                _broadcastWindow.Activate();
            }
        }

        private void BroadcastHistory_Click(object sender, RoutedEventArgs e)
        {
            if (_chat == null) return;

            ShowSettings(false);
            ChatView.Visibility = Visibility.Collapsed;
            BackButton.Visibility = Visibility.Visible;
            HistoryView.Visibility = Visibility.Visible;
            HistoryFrame.Content = new BroadcastHistoryPage(_chat);
        }

        private void SectionsList_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            var item = SectionsList.SelectedItem as ListViewItem;
            if (item == null || PageFrame == null) return;

            switch (item.Tag as string)
            {
                case "Appearance":
                    PageFrame.Navigate(new AppearancePage());
                    break;
                case "General":
                    PageFrame.Navigate(new GeneralPage());
                    break;
                case "Network":
                    PageFrame.Navigate(new NetworkPage());
                    break;
                case "Updates":
                    PageFrame.Navigate(new UpdatesPage(_updates));
                    break;
            }
        }

        private async void Send_Click(object sender, RoutedEventArgs e)
        {
            await SendMessageAsync();
        }

        private async Task SendMessageAsync()
        {
            if (_chat == null || !SendMessageButton.IsEnabled) return;

            var person = PeopleList.SelectedItem as Person;
            string draft = MessageInput.Draft;
            SendMessageButton.IsEnabled = false;
            try
            {
                bool saved = await _chat.TrySendMessageAsync(person, draft);
                if (_closed || PeopleList.SelectedItem != person) return;

                if (saved)
                {
                    ShowChatStatus(string.Empty);
                    if (MessageInput.Draft == draft) MessageInput.Draft = string.Empty;
                }
                else if (draft.Trim().Length > ChatHandler.MaxTextLength)
                    ShowChatStatus("Сообщение слишком длинное.");
            }
            catch (IOException error)
            {
                AppLog.Warning("Unable to enqueue a direct message.", error);
                if (!_closed && PeopleList.SelectedItem == person)
                    ShowChatStatus("Не удалось записать сообщение в очередь.");
            }
            finally { SendMessageButton.IsEnabled = true; }
        }

        private async void PeopleList_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (e.OriginalSource != PeopleList) return;
            int selection = ++_chatSelection;

            if (e.RemovedItems.Count > 0 && e.RemovedItems[0] is Person previous)
                _chat?.SaveDraft(previous, MessageInput.Draft);

            var person = PeopleList.SelectedItem as Person;
            bool hasPerson = person != null;

            ChatSubtitle.Visibility = hasPerson ? Visibility.Visible : Visibility.Collapsed;
            EmptyHint.Visibility = hasPerson ? Visibility.Collapsed : Visibility.Visible;
            InputPanel.IsEnabled = hasPerson && _chat != null;
            MessageInput.Draft = _chat?.GetDraft(person) ?? string.Empty;

            ShowChatStatus(string.Empty);
            OlderMessagesButton.Visibility = Visibility.Collapsed;
            if (hasPerson) MessageInput.Focus();

            try
            {
                if (_chat != null) await _chat.SelectChatAsync(person);
            }
            catch (IOException error)
            {
                AppLog.Warning("Unable to load direct chat history.", error);
                if (_closed || selection != _chatSelection) return;
                InputPanel.IsEnabled = false;
                ShowChatStatus("Не удалось загрузить историю диалога.");
            }

            if (_closed || selection != _chatSelection) return;
            UpdateHistoryButton();
            if (hasPerson)
                _ = Dispatcher.BeginInvoke(new Action(() =>
                {
                    if (!_closed && selection == _chatSelection) ScrollToEnd();
                }), DispatcherPriority.Background);
        }

        private async void LoadOlderMessages_Click(object sender, RoutedEventArgs e)
        {
            if (MessagesList.Items.Count == 0) return;

            object anchor = MessagesList.Items[0];
            int selection = _chatSelection;
            OlderMessagesButton.IsEnabled = false;
            try
            {
                await _chat.LoadOlderMessagesAsync();
                if (_closed || selection != _chatSelection) return;
                ShowChatStatus(string.Empty);
                UpdateHistoryButton();
                MessagesList.ScrollIntoView(anchor);
            }
            catch (IOException error)
            {
                AppLog.Warning("Unable to load older direct chat messages.", error);
                if (!_closed && selection == _chatSelection)
                    ShowChatStatus("Не удалось загрузить предыдущие сообщения.");
            }
            finally { OlderMessagesButton.IsEnabled = true; }
        }

        private void UpdateHistoryButton()
        {
            OlderMessagesButton.Visibility = _chat?.HasOlderMessages == true ? Visibility.Visible : Visibility.Collapsed;
        }

        private void ShowChatStatus(string text)
        {
            ChatStatus.Text = text;
            ChatStatus.Visibility = string.IsNullOrEmpty(text) ? Visibility.Collapsed : Visibility.Visible;
        }

        private void OnMessageAdded()
        {
            Dispatcher.BeginInvoke(new Action(ScrollToEnd), DispatcherPriority.Background);
        }

        private void ScrollToEnd()
        {
            if (MessagesList.Items.Count > 0)
                MessagesList.ScrollIntoView(MessagesList.Items[MessagesList.Items.Count - 1]);
        }
    }
}

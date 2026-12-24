using CorpChatApp.Modules;
using CorpChatApp.Modules.Diagnostics;
using CorpChatApp.Modules.Models;
using System;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Microsoft.Win32;

namespace CorpChatApp.Windows
{
    public partial class BroadcastWindow : AppWindow
    {
        private readonly ChatHandler _chat;
        private readonly PersonalCollection _people;
        private readonly PresenceController _presence;
        private Recipient[] _recipients = new Recipient[0];
        private bool _sending;
        private readonly ObservableCollection<FileInfo> _files = new ObservableCollection<FileInfo>();

        internal BroadcastWindow(ChatHandler chat, PersonalCollection people, PresenceController presence)
        {
            _chat = chat;
            _people = people;
            _presence = presence;
            InitializeComponent();
            FileList.ItemsSource = _files;
            _people.AvailablePeersChanged += RefreshRecipients;
            _presence.Changed += UpdateSendAvailability;
            RefreshRecipients();
            UpdateSendAvailability();
        }

        protected override void OnClosed(EventArgs e)
        {
            _people.AvailablePeersChanged -= RefreshRecipients;
            _presence.Changed -= UpdateSendAvailability;
            base.OnClosed(e);
        }

        private void RefreshRecipients()
        {
            var current = _recipients.ToDictionary(item => item.Person.PeerId);
            var next = _people.BroadcastPeers.OrderBy(person => person.FullName)
                .Select(person => current.TryGetValue(person.PeerId, out Recipient item) ? item : new Recipient(person))
                .ToArray();
            if (_recipients.SequenceEqual(next)) return;

            _recipients = next;
            RecipientsList.ItemsSource = _recipients;
        }

        private void UpdateSendAvailability()
        {
            SendButton.IsEnabled = !_sending && _presence.CanBroadcast;
            AttachButton.IsEnabled = SendButton.IsEnabled;
            SendButton.ToolTip = _presence.CanBroadcast ? "Отправить (Ctrl+Enter)" : "Рассылка недоступна при текущем статусе";
        }

        private void SelectAll_Click(object sender, RoutedEventArgs e)
        {
            foreach (var item in _recipients) item.IsSelected = true;
        }

        private void UnselectAll_Click(object sender, RoutedEventArgs e)
        {
            foreach (var item in _recipients) item.IsSelected = false;
        }

        private void AttachFiles_Click(object sender, RoutedEventArgs e)
        {
            var dialog = new OpenFileDialog { Title = "Выберите файлы для рассылки", Multiselect = true, CheckFileExists = true };
            if (dialog.ShowDialog(this) == true) AddFiles(dialog.FileNames);
        }

        private void Files_DragOver(object sender, DragEventArgs e)
        {
            if (!e.Data.GetDataPresent(DataFormats.FileDrop, false)) return;
            e.Effects = AttachButton.IsEnabled && (e.AllowedEffects & DragDropEffects.Copy) != 0 ? DragDropEffects.Copy : DragDropEffects.None;
            e.Handled = true;
        }

        private void Files_Drop(object sender, DragEventArgs e)
        {
            if (!e.Data.GetDataPresent(DataFormats.FileDrop, false)) return;
            e.Handled = true;
            if ((e.AllowedEffects & DragDropEffects.Copy) != 0 && e.Data.GetData(DataFormats.FileDrop, false) is string[] files) AddFiles(files);
        }

        private void AddFiles(string[] paths)
        {
            if (!AttachButton.IsEnabled) return;
            foreach (string path in paths)
            {
                if (Directory.Exists(path)) continue;
                var file = new FileInfo(path);
                if (!_files.Any(item => string.Equals(item.FullName, file.FullName, StringComparison.OrdinalIgnoreCase))) _files.Add(file);
            }
        }

        private void RemoveFile_Click(object sender, RoutedEventArgs e)
        {
            if (!_sending && ((Button)sender).DataContext is FileInfo file) _files.Remove(file);
        }

        private void OpenEmojiPicker_Click(object sender, RoutedEventArgs e) => EmojiPicker.Toggle((Button)sender, MessageBox);

        private async void Broadcast_PreviewKeyDown(object sender, KeyEventArgs e)
        {
            if (EmojiPicker.IsOpen) return;
            if (e.Key != Key.Enter || Keyboard.Modifiers != ModifierKeys.Control) return;
            e.Handled = true;
            if (!e.IsRepeat) await SendAsync();
        }

        private async void Send_Click(object sender, RoutedEventArgs e) => await SendAsync();

        private async Task SendAsync()
        {
            if (!SendButton.IsEnabled) return;

            var selected = _recipients.Where(item => item.IsSelected).Select(item => item.Person).ToArray();
            if (selected.Length == 0)
            {
                SendStatus.Text = "Выберите получателей.";
                return;
            }

            string draft = MessageBox.Draft;
            string[] files = _files.Select(file => file.FullName).ToArray();
            _sending = true;
            UpdateSendAvailability();
            try
            {
                if (!await _chat.TrySendBroadcastAsync(selected, draft, files))
                {
                    if (!_presence.CanBroadcast) SendStatus.Text = "Рассылка недоступна при текущем статусе.";
                    else if (string.IsNullOrWhiteSpace(draft) && files.Length == 0) SendStatus.Text = "Введите сообщение или прикрепите файл.";
                    else if (draft.Trim().Length > ChatHandler.MaxTextLength) SendStatus.Text = "Сообщение слишком длинное.";
                    else SendStatus.Text = "Нет доступных получателей.";
                    MessageBox.Focus();
                    return;
                }
                if (MessageBox.Draft == draft) MessageBox.Draft = string.Empty;
                _files.Clear();
                SendStatus.Text = "Рассылка добавлена в очередь.";
            }
            catch (Exception error) when (error is IOException || error is UnauthorizedAccessException)
            {
                AppLog.Warning("Unable to enqueue a broadcast.", error);
                SendStatus.Text = files.Length == 0 ? "Не удалось добавить рассылку в очередь."
                    : "Не удалось добавить рассылку. Проверьте доступ к файлам и размер каждого вложения (до 16 МБ).";
            }
            finally
            {
                _sending = false;
                UpdateSendAvailability();
            }
        }

        internal sealed class Recipient : INotifyPropertyChanged
        {
            private bool _isSelected;

            public Recipient(Person person) => Person = person;

            public Person Person { get; }
            public bool IsSelected
            {
                get => _isSelected;
                set
                {
                    if (_isSelected == value) return;

                    _isSelected = value;
                    PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(IsSelected)));
                }
            }

            public event PropertyChangedEventHandler PropertyChanged;
        }
    }
}

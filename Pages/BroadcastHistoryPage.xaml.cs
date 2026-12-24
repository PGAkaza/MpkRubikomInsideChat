using CorpChatApp.Modules;
using CorpChatApp.Modules.Diagnostics;
using CorpChatApp.Modules.Models;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;

namespace CorpChatApp.Pages
{
    public partial class BroadcastHistoryPage : Page
    {
        private readonly ChatHandler _chat;
        private bool _refreshRequested;
        private bool _refreshRunning;
        private bool _updatingSenders;
        private int _messageRequest;

        internal BroadcastHistoryPage(ChatHandler chat)
        {
            _chat = chat;
            InitializeComponent();
            Loaded += OnLoaded;
            Unloaded += OnUnloaded;
        }

        private void OnLoaded(object sender, RoutedEventArgs e)
        {
            _chat.BroadcastHistoryChanged += Refresh;
            Refresh();
        }

        private void OnUnloaded(object sender, RoutedEventArgs e)
        {
            _chat.BroadcastHistoryChanged -= Refresh;
            _refreshRequested = false;
            _messageRequest++;
        }

        private async void Refresh()
        {
            _refreshRequested = true;
            if (_refreshRunning) return;

            _refreshRunning = true;
            try
            {
                while (IsLoaded && _refreshRequested)
                {
                    _refreshRequested = false;
                    await RefreshSendersAsync();
                }
            }
            finally { _refreshRunning = false; }
        }

        private async Task RefreshSendersAsync()
        {
            try
            {
                var senders = await _chat.ReadBroadcastSendersAsync();
                if (!IsLoaded) return;

                var selected = SendersList.SelectedItem as Person;
                _updatingSenders = true;
                try
                {
                    SendersList.ItemsSource = senders;
                    SendersList.SelectedItem = senders.FirstOrDefault(person => person.PeerId == selected?.PeerId)
                        ?? senders.FirstOrDefault();
                }
                finally { _updatingSenders = false; }

                await RefreshMessagesAsync();
            }
            catch (IOException error)
            {
                AppLog.Warning("Unable to load broadcast senders.", error);
                if (IsLoaded) HistoryStatus.Text = "Не удалось открыть историю рассылок.";
            }
        }

        private async void Sender_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (_updatingSenders || !IsLoaded) return;

            HistoryMessages.ItemsSource = null;
            await RefreshMessagesAsync();
        }

        private async Task RefreshMessagesAsync()
        {
            int request = ++_messageRequest;
            try
            {
                var messages = SendersList.SelectedItem is Person person
                    ? await _chat.ReadBroadcastHistoryAsync(person.PeerId)
                    : null;
                if (!IsLoaded || request != _messageRequest) return;

                HistoryMessages.ItemsSource = messages;
                HistoryStatus.Text = string.Empty;
            }
            catch (IOException error)
            {
                AppLog.Warning("Unable to load broadcast history.", error);
                if (!IsLoaded || request != _messageRequest) return;
                HistoryMessages.ItemsSource = null;
                HistoryStatus.Text = "Не удалось загрузить сообщения.";
            }
        }
    }
}

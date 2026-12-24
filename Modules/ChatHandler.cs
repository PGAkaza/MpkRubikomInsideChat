using CorpChatApp.Modules.Models;
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Threading;
using CorpChatApp.Modules.Storage;
using CorpChatApp.Modules.Diagnostics;

namespace CorpChatApp.Modules
{
    internal sealed partial class ChatHandler
    {
        private const int PageSize = 100;
        internal const int MaxTextLength = 1024 * 1024;
        private readonly ChatStore _store;
        private readonly PersonalCollection _people;
        private readonly Dispatcher _dispatcher;
        private readonly PresenceController _presence;
        private readonly ObservableCollection<ChatMessage> _messages = new ObservableCollection<ChatMessage>();
        private readonly Dictionary<Guid, string> _drafts = new Dictionary<Guid, string>();
        private Guid _selectedPeer;
        private HashSet<Guid> _historyAcknowledgements;
        private readonly Dictionary<Guid, bool> _outgoingWrites = new Dictionary<Guid, bool>();
        private readonly Dictionary<Guid, long> _unreadWork = new Dictionary<Guid, long>();
        private bool _checkingUnread;
        private bool _conversationVisible;

        public ChatHandler(ChatStore store, PersonalCollection people, Dispatcher dispatcher, IEnumerable<Person> conversations,
            PresenceController presence)
        {
            _store = store;
            _people = people;
            _dispatcher = dispatcher;
            _presence = presence;
            Messages = new ReadOnlyObservableCollection<ChatMessage>(_messages);
            foreach (var peer in conversations)
                _people.Remember(peer);
        }

        public ReadOnlyObservableCollection<ChatMessage> Messages { get; }
        public bool HasOlderMessages { get; private set; }
        public event Action MessageAdded;
        public event Action<ChatMessage> BroadcastReceived;
        public event Action BroadcastHistoryChanged;

        public void SetConversationVisible(bool visible)
        {
            _conversationVisible = visible;
            MarkDisplayedRead();
        }

        private void MarkDisplayedRead()
        {
            if (_conversationVisible && _selectedPeer != Guid.Empty && _messages.Count > 0)
                QueueUnreadUpdate(_selectedPeer, _messages[_messages.Count - 1].Sequence);
        }

        private async void QueueUnreadUpdate(Guid peer, long readThrough)
        {
            _unreadWork.TryGetValue(peer, out long pending);
            _unreadWork[peer] = Math.Max(pending, readThrough);
            if (_checkingUnread) return;

            _checkingUnread = true;
            try
            {
                while (_unreadWork.Count != 0)
                {
                    var requests = _unreadWork.ToArray();
                    _unreadWork.Clear();
                    foreach (var request in requests)
                    {
                        try
                        {
                            int unread = await Task.Run(() => _store.UpdateUnread(request.Key, request.Value));
                            _people.SetUnread(request.Key, unread);
                        }
                        catch (IOException error)
                        {
                            AppLog.Warning("Unable to update unread messages.", error);
                        }
                    }
                }
            }
            finally { _checkingUnread = false; }
        }

        public Task SelectChatAsync(Person person)
        {
            _selectedPeer = person?.PeerId ?? Guid.Empty;
            _historyAcknowledgements = null;
            HasOlderMessages = false;
            _messages.Clear();

            return person == null ? Task.CompletedTask : LoadHistoryPageAsync(person.PeerId, long.MaxValue);
        }

        public Task LoadOlderMessagesAsync()
        {
            return _historyAcknowledgements != null || !HasOlderMessages || _messages.Count == 0
                ? Task.CompletedTask
                : LoadHistoryPageAsync(_selectedPeer, _messages[0].Sequence);
        }

        private async Task LoadHistoryPageAsync(Guid peerId, long before)
        {
            var acknowledgements = new HashSet<Guid>();
            _historyAcknowledgements = acknowledgements;
            try
            {
                var page = await Task.Run(() => _store.ReadHistory(peerId, before, PageSize + 1));
                if (_historyAcknowledgements != acknowledgements) return;

                HasOlderMessages = page.Count > PageSize;
                foreach (var message in page.Take(PageSize).Reverse())
                {
                    if (message.IsOutgoing && acknowledgements.Contains(message.Id)) message.MarkDelivered();
                    AddVisible(peerId, message, notify: false);
                }
                MarkDisplayedRead();
            }
            catch (IOException error) when (_historyAcknowledgements != acknowledgements)
            {
                AppLog.Warning("Unable to load a previous chat selection.", error);
            }
            finally
            {
                if (_historyAcknowledgements == acknowledgements) _historyAcknowledgements = null;
            }
        }

        public string GetDraft(Person person)
        {
            return person != null && _drafts.TryGetValue(person.PeerId, out string draft) ? draft : string.Empty;
        }

        public void SaveDraft(Person person, string text)
        {
            if (string.IsNullOrEmpty(text))
                _drafts.Remove(person.PeerId);
            else
                _drafts[person.PeerId] = text;
        }

        public async Task<bool> TrySendMessageAsync(Person person, string draft)
        {
            string text = draft?.Trim();
            if (person == null || string.IsNullOrEmpty(text) || text.Length > MaxTextLength)
                return false;

            var recipient = new Person(person.PeerId, person.FullName, person.Position);
            Guid id = Guid.NewGuid();
            DateTime utc = DateTime.UtcNow;
            bool savedMessage = await SaveOutgoingAsync(person, id, () => _store.Record(recipient, id, "Вы", text, utc, outgoing: true));
            if (savedMessage && _drafts.TryGetValue(person.PeerId, out string saved) && saved == draft)
                _drafts.Remove(person.PeerId);
            return savedMessage;
        }

        private async Task<bool> SaveOutgoingAsync(Person person, Guid id, Func<ChatMessage> write)
        {
            _outgoingWrites.Add(id, false);
            try
            {
                var message = await Task.Run(write);
                if (message == null) return false;

                if (_outgoingWrites[id]) message.MarkDelivered();
                _people.Remember(person);
                AddVisible(person.PeerId, message);
                return true;
            }
            finally { _outgoingWrites.Remove(id); }
        }

        public Task<List<Person>> ReadBroadcastSendersAsync() => Task.Run(_store.ReadBroadcastSenders);
        public Task<List<ChatMessage>> ReadBroadcastHistoryAsync(Guid sender) => Task.Run(() => _store.ReadBroadcastHistory(sender));

        public async Task<bool> TrySendBroadcastAsync(IEnumerable<Person> recipients, string text, IReadOnlyCollection<string> paths)
        {
            text = text?.Trim() ?? string.Empty;
            if (!_presence.CanBroadcast || (text.Length == 0 && paths.Count == 0) || text.Length > MaxTextLength) return false;

            var selected = recipients.Where(person => PresenceController.IsBroadcastAvailable(person.Status))
                .GroupBy(person => person.PeerId).Select(group => group.First())
                .Select(person => new Person(person.PeerId, person.FullName, person.Position)).ToArray();
            if (selected.Length == 0) return false;

            await Task.Run(() => _store.RecordBroadcast(selected, text, paths));
            BroadcastHistoryChanged?.Invoke();
            return true;
        }

        public bool Receive(Person sender, Guid messageId, string text, DateTime utc, bool isBroadcast = false,
            string fileName = null, byte[] content = null, bool isImage = false)
        {
            if (_presence.Status == PresenceStatus.Offline || (isBroadcast && !_presence.CanBroadcast)) return false;

            var message = content == null
                ? _store.Record(sender, messageId, sender.FullName, text, utc, outgoing: false, isBroadcast: isBroadcast)
                : _store.RecordAttachment(sender, messageId, sender.FullName, fileName, content, utc, outgoing: false, isImage: isImage, broadcast: isBroadcast);
            if (message == null) return true;

            _dispatcher.BeginInvoke(new Action(() =>
            {
                _people.Remember(sender);
                if (message.IsBroadcast)
                {
                    if (_presence.CanBroadcast) BroadcastReceived?.Invoke(message);
                    BroadcastHistoryChanged?.Invoke();
                }
                else
                {
                    AddVisible(sender.PeerId, message);
                    long readThrough = _conversationVisible && _selectedPeer == sender.PeerId ? message.Sequence : 0;
                    QueueUnreadUpdate(sender.PeerId, readThrough);
                }
            }), DispatcherPriority.Background);
            return true;
        }

        public void MarkDelivered(Guid peerId, Guid messageId, bool isBroadcast = false)
        {
            if (!_store.MarkDelivered(peerId, messageId, isBroadcast)) return;

            _dispatcher.BeginInvoke(new Action(() =>
            {
                if (isBroadcast)
                    BroadcastHistoryChanged?.Invoke();
                else
                {
                    if (_outgoingWrites.ContainsKey(messageId)) _outgoingWrites[messageId] = true;
                    if (_selectedPeer != peerId) return;

                    _historyAcknowledgements?.Add(messageId);
                    _messages.FirstOrDefault(message => message.IsOutgoing && message.Id == messageId)?.MarkDelivered();
                }
            }), DispatcherPriority.Background);
        }

        private void AddVisible(Guid peerId, ChatMessage message, bool notify = true)
        {
            if (_selectedPeer != peerId || message == null) return;

            int index = _messages.Count;
            while (index > 0 && _messages[index - 1].Sequence > message.Sequence)
                index--;
            if (index > 0 && _messages[index - 1].Sequence == message.Sequence)
            {
                if (message.IsOutgoing && !message.IsPending) _messages[index - 1].MarkDelivered();
                return;
            }
            _messages.Insert(index, message);
            if (notify) MessageAdded?.Invoke();
        }
    }
}

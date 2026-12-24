using CorpChatApp.Modules.Models;
using CorpChatApp.Windows;
using System;
using System.Collections.Generic;
using System.Windows;

namespace CorpChatApp.Modules
{
    internal sealed class BroadcastNotices : IDisposable
    {
        private readonly Queue<ChatMessage> _waiting = new Queue<ChatMessage>();
        private BroadcastNoticeWindow _active;
        public event Action<ChatMessage> ReplyRequested;
        public event Action<Window, ChatMessage> SaveRequested;

        public void Show(ChatMessage message)
        {
            _waiting.Enqueue(message);
            if (_active == null)
                ShowNext();
            else if (!_active.IsLocked)
                _active.Close();
        }

        private void ShowNext()
        {
            if (_waiting.Count == 0) return;

            _active = new BroadcastNoticeWindow(_waiting.Dequeue());
            _active.Unlocked += OnUnlocked;
            _active.Closed += OnClosed;
            _active.ReplyRequested += message => ReplyRequested?.Invoke(message);
            _active.SaveRequested += (window, message) => SaveRequested?.Invoke(window, message);
            _active.Show();
        }

        private void OnUnlocked(object sender, EventArgs e)
        {
            if (_waiting.Count > 0)
                _active.Close();
        }

        private void OnClosed(object sender, EventArgs e)
        {
            _active = null;
            ShowNext();
        }

        public void ClearPending() => _waiting.Clear();

        public void Dispose()
        {
            _waiting.Clear();
            _active?.CloseForExit();
        }
    }
}

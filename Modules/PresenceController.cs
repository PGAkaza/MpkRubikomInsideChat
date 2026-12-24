using System;
using CorpChatApp.Modules.Models;

namespace CorpChatApp.Modules
{
    internal sealed class PresenceController
    {
        private volatile PresenceStatus _selected = PresenceStatus.Online;
        private volatile bool _inTray;

        public event Action Changed;
        public bool IsInTray => _inTray;
        public PresenceStatus Status
        {
            get
            {
                PresenceStatus selected = _selected;
                return selected == PresenceStatus.Online && _inTray ? PresenceStatus.Away : selected;
            }
        }
        public bool CanBroadcast => IsBroadcastAvailable(Status);

        public void Select(PresenceStatus status)
        {
            if (_selected == status) return;
            _selected = status;
            Changed?.Invoke();
        }

        public void SetInTray(bool inTray)
        {
            if (_inTray == inTray) return;
            _inTray = inTray;
            Changed?.Invoke();
        }

        public static bool IsBroadcastAvailable(PresenceStatus status) => status == PresenceStatus.Online || status == PresenceStatus.Away;
    }
}

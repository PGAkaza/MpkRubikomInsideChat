using System;

using System.ComponentModel;

namespace CorpChatApp.Modules.Models
{
    public enum PresenceStatus
    {
        Offline,
        Online,
        Away,
        DoNotDisturb
    }

    public class Person : INotifyPropertyChanged
    {
        public Person(Guid peerId, string fullName, string position)
        {
            PeerId = peerId;
            FullName = fullName ?? string.Empty;
            Position = position ?? string.Empty;
        }

        public Guid PeerId { get; }
        public string FullName { get; private set; }
        public string Position { get; private set; }
        public PresenceStatus Status { get; private set; }
        public bool IsOnline => Status != PresenceStatus.Offline;
        public int UnreadCount { get; private set; }
        public string Presence => GetPresenceLabel(Status);
        public event PropertyChangedEventHandler PropertyChanged;

        internal static string GetPresenceLabel(PresenceStatus status)
        {
            switch (status)
            {
                case PresenceStatus.Online: return "В сети";
                case PresenceStatus.Away: return "Отошёл";
                case PresenceStatus.DoNotDisturb: return "Не беспокоить";
                default: return "Не в сети";
            }
        }

        internal void SetUnreadCount(int count)
        {
            if (UnreadCount == count) return;
            UnreadCount = count;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(UnreadCount)));
        }

        internal bool UpdateProfile(string fullName, string position)
        {
            if (FullName == fullName && Position == position) return false;

            FullName = fullName;
            Position = position;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(FullName)));
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Position)));
            return true;
        }

        internal bool SetStatus(PresenceStatus status)
        {
            if (Status == status) return false;
            Status = status;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Status)));
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(IsOnline)));
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Presence)));
            return true;
        }
    }
}

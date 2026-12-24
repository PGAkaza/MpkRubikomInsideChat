using System;

using System.ComponentModel;

namespace CorpChatApp.Modules.Models
{
    public class ChatMessage : INotifyPropertyChanged
    {
        internal ChatMessage(long sequence, Guid id, string author, string text, DateTime utc, bool outgoing, bool pending,
            bool isBroadcast = false, string fileName = "", int fileSize = 0, bool isImage = false, Guid peerId = default)
        {
            Sequence = sequence;
            Id = id;
            Author = author;
            Text = text;
            CreatedAtUtc = utc;
            IsOutgoing = outgoing;
            IsPending = pending;
            IsBroadcast = isBroadcast;
            FileName = fileName;
            FileSize = fileSize;
            IsImage = isImage;
            PeerId = peerId;
        }

        internal long Sequence { get; }
        public Guid Id { get; }
        public string Author { get; }
        public string Text { get; }
        public DateTime CreatedAtUtc { get; }
        public DateTime Time => CreatedAtUtc.ToLocalTime();
        public bool IsOutgoing { get; }
        public bool IsPending { get; private set; }
        public bool IsBroadcast { get; }
        public string FileName { get; }
        public int FileSize { get; }
        public bool IsFile => FileName.Length != 0;
        public bool IsImage { get; }
        internal Guid PeerId { get; }
        public string FileSizeLabel => FileSize < 1024 ? $"{FileSize} Б"
            : FileSize < 1024 * 1024 ? $"{FileSize / 1024.0:F1} КБ" : $"{FileSize / (1024.0 * 1024):F1} МБ";
        public string DeliveryStatus => IsPending ? "В очереди" : "Доставлено";
        public event PropertyChangedEventHandler PropertyChanged;

        internal void MarkDelivered()
        {
            if (!IsPending) return;

            IsPending = false;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(IsPending)));
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(DeliveryStatus)));
        }
    }
}

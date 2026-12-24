using CorpChatApp.Modules.Models;
using CorpChatApp.Modules.Files;
using System;
using System.IO;
using System.Net;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using System.Threading;
using System.Threading.Tasks;
using System.Xml;

namespace CorpChatApp.Modules.Networking
{
    [DataContract]
    internal sealed class ChatPacket
    {
        private const string Protocol = "CorpChatApp.Chat/1";
        private const int MaxFrameSize = 8 * 1024 * 1024;

        [DataMember(IsRequired = true)]
        private string Version { get; set; } = Protocol;

        [DataMember(IsRequired = true)]
        private string Kind { get; set; }

        [DataMember(IsRequired = true)]
        public Guid SenderId { get; private set; }

        [DataMember(EmitDefaultValue = false)]
        private Guid RecipientId { get; set; }

        [DataMember(EmitDefaultValue = false)]
        public Guid MessageId { get; private set; }

        [DataMember(EmitDefaultValue = false)]
        public string FullName { get; private set; }

        [DataMember(EmitDefaultValue = false)]
        public string Position { get; private set; }

        [DataMember(EmitDefaultValue = false)]
        public string Text { get; private set; }

        [DataMember(EmitDefaultValue = false)]
        private long UtcTicks { get; set; }

        [DataMember(EmitDefaultValue = false)]
        private PresenceStatus? AdvertisedStatus { get; set; }

        [DataMember(EmitDefaultValue = false)]
        public bool SupportsFiles { get; private set; }

        [DataMember(EmitDefaultValue = false)]
        public bool SupportsBroadcastFiles { get; private set; }

        [DataMember(EmitDefaultValue = false)]
        public string FileName { get; private set; }

        [DataMember(EmitDefaultValue = false)]
        public int FileSize { get; private set; }

        [DataMember(EmitDefaultValue = false)]
        public bool IsImage { get; private set; }

        public DateTime CreatedAtUtc => new DateTime(UtcTicks, DateTimeKind.Utc);
        public bool IsBroadcast => Kind == "broadcast" || Kind == "broadcast-file";
        public bool IsFile => Kind == "file" || Kind == "broadcast-file";
        public PresenceStatus Status => AdvertisedStatus ?? PresenceStatus.Online;

        public static ChatPacket Hello(Guid sender, PresenceStatus status)
        {
            return new ChatPacket { Kind = "hello", SenderId = sender, AdvertisedStatus = status,
                SupportsFiles = true, SupportsBroadcastFiles = true };
        }

        public static ChatPacket Message(Guid sender, Guid recipient, WindowsUserProfile profile, ChatMessage message)
        {
            return new ChatPacket
            {
                Kind = message.IsBroadcast ? (message.IsFile ? "broadcast-file" : "broadcast") : message.IsFile ? "file" : "message",
                SenderId = sender, RecipientId = recipient, MessageId = message.Id,
                FullName = DiscoveryAnnouncement.LimitName(profile.FullName),
                Position = DiscoveryAnnouncement.LimitPosition(profile.Position),
                Text = message.IsFile ? null : message.Text, UtcTicks = message.CreatedAtUtc.Ticks,
                FileName = message.IsFile ? message.FileName : null, FileSize = message.FileSize, IsImage = message.IsImage
            };
        }

        public static ChatPacket Acknowledgement(Guid sender, Guid recipient, Guid messageId)
        {
            return new ChatPacket { Kind = "ack", SenderId = sender, RecipientId = recipient, MessageId = messageId };
        }

        public bool IsHelloFrom(Guid peerId) => Kind == "hello" && SenderId == peerId && Enum.IsDefined(typeof(PresenceStatus), Status);

        public bool IsAcknowledgement(Guid sender, Guid recipient, Guid messageId)
        {
            return Kind == "ack" && SenderId == sender && RecipientId == recipient && MessageId == messageId;
        }

        public bool IsMessageFor(Guid localPeerId)
        {
            return (Kind == "message" || IsBroadcast || IsFile) && RecipientId == localPeerId &&
                SenderId != Guid.Empty && SenderId != localPeerId &&
                MessageId != Guid.Empty && UtcTicks > 0 && UtcTicks <= DateTime.MaxValue.Ticks &&
                (IsFile ? ChatAttachment.IsValid(FileName, FileSize) && (!IsImage || (!IsBroadcast && AttachmentImage.CanPreview(FileName)))
                    : !string.IsNullOrWhiteSpace(Text) && Text.Length <= ChatHandler.MaxTextLength) &&
                DiscoveryAnnouncement.IsValidProfile(FullName, Position);
        }

        public async Task WriteAsync(Stream stream, CancellationToken cancellation)
        {
            byte[] payload;
            using (var buffer = new MemoryStream())
            {
                new DataContractJsonSerializer(typeof(ChatPacket)).WriteObject(buffer, this);
                payload = buffer.ToArray();
            }

            if (payload.Length > MaxFrameSize)
                throw new IOException("The chat packet is too large.");

            byte[] size = BitConverter.GetBytes(IPAddress.HostToNetworkOrder(payload.Length));
            await stream.WriteAsync(size, 0, size.Length, cancellation).ConfigureAwait(false);
            await stream.WriteAsync(payload, 0, payload.Length, cancellation).ConfigureAwait(false);
        }

        public static async Task<ChatPacket> ReadAsync(Stream stream, CancellationToken cancellation)
        {
            byte[] prefix = new byte[4];
            if (!await ReadExactlyAsync(stream, prefix, cancellation).ConfigureAwait(false)) return null;

            int size = IPAddress.NetworkToHostOrder(BitConverter.ToInt32(prefix, 0));
            if (size <= 0 || size > MaxFrameSize) return null;

            byte[] payload = new byte[size];
            if (!await ReadExactlyAsync(stream, payload, cancellation).ConfigureAwait(false)) return null;

            try
            {
                using (var buffer = new MemoryStream(payload, writable: false))
                {
                    var packet = (ChatPacket)new DataContractJsonSerializer(typeof(ChatPacket)).ReadObject(buffer);
                    return packet?.Version == Protocol ? packet : null;
                }
            }
            catch (SerializationException)
            {
                return null;
            }
            catch (XmlException)
            {
                return null;
            }
        }

        public static async Task<bool> ReadExactlyAsync(Stream stream, byte[] buffer, CancellationToken cancellation)
        {
            int offset = 0;
            while (offset < buffer.Length)
            {
                int count = await stream.ReadAsync(buffer, offset, buffer.Length - offset, cancellation).ConfigureAwait(false);
                if (count == 0) return false;
                offset += count;
            }
            return true;
        }
    }
}

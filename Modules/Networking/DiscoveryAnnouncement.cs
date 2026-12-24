using System;
using System.IO;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using System.Xml;
using CorpChatApp.Modules.Models;

namespace CorpChatApp.Modules.Networking
{
    [DataContract]
    internal sealed class DiscoveryAnnouncement
    {
        private const string Protocol = "CorpChatApp/2";
        private const int MaxDatagramSize = 8192;
        private const int MaxNameLength = 256;
        private const int MaxPositionLength = 1024;

        [DataMember(Name = "protocol", IsRequired = true)]
        private string ProtocolName { get; set; }

        [DataMember(Name = "peerId", IsRequired = true)]
        public Guid PeerId { get; private set; }

        [DataMember(Name = "fullName", IsRequired = true)]
        public string FullName { get; private set; }

        [DataMember(Name = "position", IsRequired = true)]
        public string Position { get; private set; }

        [DataMember(Name = "away", EmitDefaultValue = false)]
        private bool IsAway { get; set; }

        [DataMember(Name = "status", EmitDefaultValue = false)]
        private PresenceStatus? AdvertisedStatus { get; set; }

        [DataMember(Name = "files", EmitDefaultValue = false)]
        public bool SupportsFiles { get; private set; }

        [DataMember(Name = "broadcastFiles", EmitDefaultValue = false)]
        public bool SupportsBroadcastFiles { get; private set; }

        public PresenceStatus Status => AdvertisedStatus ?? (IsAway ? PresenceStatus.Away : PresenceStatus.Online);

        public static byte[] Create(Guid peerId, string fullName, string position, PresenceStatus status)
        {
            var announcement = new DiscoveryAnnouncement
            {
                ProtocolName = Protocol,
                PeerId = peerId,
                FullName = LimitLength(fullName, MaxNameLength),
                Position = LimitLength(position, MaxPositionLength),
                IsAway = status == PresenceStatus.Away,
                AdvertisedStatus = status,
                SupportsFiles = true,
                SupportsBroadcastFiles = true
            };

            using (var stream = new MemoryStream())
            {
                new DataContractJsonSerializer(typeof(DiscoveryAnnouncement)).WriteObject(stream, announcement);
                return stream.ToArray();
            }
        }

        public static bool TryRead(byte[] datagram, out DiscoveryAnnouncement announcement)
        {
            announcement = null;
            if (datagram.Length == 0 || datagram.Length > MaxDatagramSize)
                return false;

            try
            {
                using (var stream = new MemoryStream(datagram, writable: false))
                {
                    var packet = (DiscoveryAnnouncement)new DataContractJsonSerializer(typeof(DiscoveryAnnouncement)).ReadObject(stream);
                    if (packet == null || packet.ProtocolName != Protocol || packet.PeerId == Guid.Empty ||
                        !IsValidProfile(packet.FullName, packet.Position) || !Enum.IsDefined(typeof(PresenceStatus), packet.Status))
                    {
                        return false;
                    }

                    announcement = packet;
                    return true;
                }
            }
            catch (SerializationException)
            {
                return false;
            }
            catch (XmlException)
            {
                return false;
            }
        }

        internal static bool IsValidProfile(string fullName, string position)
        {
            return !string.IsNullOrWhiteSpace(fullName) && fullName.Length <= MaxNameLength &&
                position != null && position.Length <= MaxPositionLength;
        }

        internal static string LimitName(string fullName) => LimitLength(fullName, MaxNameLength);
        internal static string LimitPosition(string position) => LimitLength(position, MaxPositionLength);

        private static string LimitLength(string value, int limit)
        {
            if (value.Length <= limit)
                return value;

            int length = char.IsHighSurrogate(value[limit - 1]) ? limit - 1 : limit;
            return value.Substring(0, length);
        }
    }
}

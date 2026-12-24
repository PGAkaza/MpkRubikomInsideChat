using CorpChatApp.Modules.Diagnostics;
using CorpChatApp.Modules.Files;
using CorpChatApp.Modules.Models;
using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Media.Imaging;
using System.Runtime.InteropServices;

namespace CorpChatApp.Modules
{
    internal sealed partial class ChatHandler
    {
        private readonly SemaphoreSlim _thumbnailReaders = new SemaphoreSlim(3);

        public async Task<(int Queued, int Failed)> SendAttachmentsAsync(Person person, IEnumerable<(string Path, BitmapSource Bitmap, bool Preview)> attachments)
        {
            int queued = 0;
            int failed = 0;
            var peer = new Person(person.PeerId, person.FullName, person.Position);
            foreach (var attachment in attachments)
            {
                Guid id = Guid.NewGuid();
                try
                {
                    bool stored = await SaveOutgoingAsync(person, id, () =>
                    {
                        var prepared = AttachmentImage.Prepare(attachment.Path, attachment.Bitmap, attachment.Preview);
                        return _store.RecordAttachment(peer, id, "Вы", prepared.Name, prepared.Bytes, DateTime.UtcNow,
                            outgoing: true, isImage: attachment.Preview);
                    });
                    if (stored) queued++;
                    else failed++;
                }
                catch (Exception error) when (error is IOException || error is UnauthorizedAccessException ||
                    error is NotSupportedException || error is FormatException || error is COMException || error is ArgumentException)
                {
                    failed++;
                    AppLog.Warning("Unable to enqueue an attachment.", error);
                }
            }
            return (queued, failed);
        }

        public Task SaveAttachmentAsync(Guid peer, ChatMessage attachment, string destination)
        {
            return Task.Run(() => _store.SaveAttachment(peer, attachment.Id, attachment.IsOutgoing, destination, attachment.IsBroadcast));
        }

        public Task<BitmapSource> LoadAttachmentPreviewAsync(ChatMessage attachment)
        {
            return Task.Run(() => ReadAttachmentImage(attachment));
        }

        public async Task<BitmapSource> LoadAttachmentThumbnailAsync(ChatMessage attachment, CancellationToken cancellation)
        {
            const int thumbnailEdge = 420;
            await _thumbnailReaders.WaitAsync(cancellation).ConfigureAwait(false);
            try
            {
                return await Task.Run(() => ReadAttachmentImage(attachment, thumbnailEdge), cancellation).ConfigureAwait(false);
            }
            finally
            {
                _thumbnailReaders.Release();
            }
        }

        private BitmapSource ReadAttachmentImage(ChatMessage attachment, int decodeEdge = 0)
        {
            return AttachmentImage.LoadPreview(
                _store.ReadAttachment(attachment.PeerId, attachment.Id, attachment.IsOutgoing, attachment.IsBroadcast), decodeEdge);
        }
    }
}

using CorpChatApp.Modules.Diagnostics;
using CorpChatApp.Modules.Models;
using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media.Imaging;

namespace CorpChatApp.Modules.Files
{
    public sealed class AttachmentThumbnail : Image
    {
        public static readonly DependencyProperty MessageProperty = DependencyProperty.Register(
            nameof(Message), typeof(ChatMessage), typeof(AttachmentThumbnail),
            new PropertyMetadata(null, (element, args) => ((AttachmentThumbnail)element).OnMessageChanged()));

        public static readonly DependencyProperty LoadCommandProperty = DependencyProperty.Register(
            nameof(LoadCommand), typeof(RoutedCommand), typeof(AttachmentThumbnail));

        private static readonly DependencyPropertyKey StatusPropertyKey = DependencyProperty.RegisterReadOnly(
            nameof(Status), typeof(string), typeof(AttachmentThumbnail), new PropertyMetadata("Загрузка изображения…"));
        public static readonly DependencyProperty StatusProperty = StatusPropertyKey.DependencyProperty;

        private CancellationTokenSource _pending;

        public AttachmentThumbnail()
        {
            Loaded += (sender, args) => TryLoad();
            Unloaded += (sender, args) => CancelLoad();
        }

        public ChatMessage Message
        {
            get => (ChatMessage)GetValue(MessageProperty);
            set => SetValue(MessageProperty, value);
        }

        public RoutedCommand LoadCommand
        {
            get => (RoutedCommand)GetValue(LoadCommandProperty);
            set => SetValue(LoadCommandProperty, value);
        }

        public string Status => (string)GetValue(StatusProperty);

        private void OnMessageChanged()
        {
            CancelLoad();
            Source = null;
            SetValue(StatusPropertyKey, "Загрузка изображения…");
            TryLoad();
        }

        private void TryLoad()
        {
            if (!IsLoaded || _pending != null || Source != null || Message?.IsImage != true) return;
            if (LoadCommand?.CanExecute(Message, this) == true) LoadCommand.Execute(Message, this);
        }

        private void CancelLoad()
        {
            var pending = _pending;
            _pending = null;
            pending?.Cancel();
        }

        internal async Task LoadAsync(Func<CancellationToken, Task<BitmapSource>> load)
        {
            using (var pending = new CancellationTokenSource())
            {
                _pending = pending;
                try
                {
                    var image = await load(pending.Token);
                    if (!pending.IsCancellationRequested)
                    {
                        Source = image;
                        SetValue(StatusPropertyKey, string.Empty);
                    }
                }
                catch (OperationCanceledException) when (pending.IsCancellationRequested) { }
                catch (Exception error) when (error is IOException || error is FormatException ||
                    error is NotSupportedException || error is COMException || error is ArgumentException)
                {
                    if (!pending.IsCancellationRequested)
                    {
                        SetValue(StatusPropertyKey, "Предпросмотр недоступен");
                        AppLog.Warning("Unable to load an attachment thumbnail.", error);
                    }
                }
                finally
                {
                    if (_pending == pending) _pending = null;
                }
            }
        }
    }
}

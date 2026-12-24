using System;
using System.Drawing;
using System.IO;
using System.Windows;
using Forms = System.Windows.Forms;

namespace CorpChatApp.Modules
{
    internal sealed class TrayIcon : IDisposable
    {
        private readonly Forms.NotifyIcon _icon;
        private readonly Forms.ContextMenuStrip _menu;
        private readonly Icon _image;

        public TrayIcon()
        {
            var resource = Application.GetResourceStream(new Uri("/CorpChatApp;component/Assets/Rubikom.ico", UriKind.Relative));
            if (resource == null) throw new IOException("The tray icon resource was not found.");
            using (var stream = resource.Stream)
            using (var image = new Icon(stream))
                _image = (Icon)image.Clone();

            _menu = new Forms.ContextMenuStrip();
            _menu.Items.Add("Открыть CorpChatApp", null, (sender, args) => OpenRequested?.Invoke());
            _menu.Items.Add("Выход", null, (sender, args) => ExitRequested?.Invoke());
            _icon = new Forms.NotifyIcon { Icon = _image, Text = "CorpChatApp", ContextMenuStrip = _menu };
            _icon.MouseClick += (sender, args) =>
            {
                if (args.Button == Forms.MouseButtons.Left)
                    OpenRequested?.Invoke();
            };
        }

        public event Action OpenRequested;
        public event Action ExitRequested;

        public bool Visible
        {
            get => _icon.Visible;
            set => _icon.Visible = value;
        }

        public void Dispose()
        {
            _icon.Visible = false;
            _icon.Dispose();
            _menu.Dispose();
            _image.Dispose();
        }
    }
}

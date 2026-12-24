using System.Windows.Input;
using System.Windows.Media.Imaging;

namespace CorpChatApp.Windows
{
    public partial class ImageViewerWindow : AppWindow
    {
        internal ImageViewerWindow(string fileName, BitmapSource picture)
        {
            InitializeComponent();
            Title = fileName;
            PreviewImage.Source = picture;
        }

        protected override void OnPreviewKeyDown(KeyEventArgs e)
        {
            base.OnPreviewKeyDown(e);
            if (e.Key != Key.Escape) return;
            e.Handled = true;
            Close();
        }

        private void Backdrop_MouseLeftButtonUp(object sender, MouseButtonEventArgs e)
        {
            if (e.OriginalSource != Backdrop) return;
            e.Handled = true;
            Close();
        }
    }
}

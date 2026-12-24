using System.Windows;

namespace CorpChatApp.Windows
{
    public partial class ImageAttachmentWindow : AppWindow
    {
        internal ImageAttachmentWindow(string fileName)
        {
            InitializeComponent();
            FileLabel.Text = fileName;
        }

        internal bool WithPreview { get; private set; }

        private void Preview_Click(object sender, RoutedEventArgs e)
        {
            WithPreview = true;
            DialogResult = true;
        }

        private void Original_Click(object sender, RoutedEventArgs e) => DialogResult = true;
    }
}

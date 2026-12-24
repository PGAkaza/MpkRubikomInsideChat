using CorpChatApp.Modules.Networking;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;

namespace CorpChatApp.Pages
{
    public partial class NetworkPage : Page
    {
        public NetworkPage()
        {
            InitializeComponent();

            var settings = NetworkSettings.Load();
            ServerBox.Text = settings.ServerAddress;
            PortBox.Text = settings.ServerPort.ToString(CultureInfo.CurrentCulture);
        }

        private void Save_Click(object sender, RoutedEventArgs e)
        {
            var result = NetworkSettings.Save(ServerBox.Text, PortBox.Text);

            switch (result)
            {
                case NetworkSettingsSaveResult.Saved:
                    SaveStatus.Text = "Настройки сохранены.";
                    break;
                case NetworkSettingsSaveResult.InvalidPort:
                    SaveStatus.Text = "Введите порт от 1 до 65535.";
                    PortBox.Focus();
                    break;
                case NetworkSettingsSaveResult.SaveFailed:
                    SaveStatus.Text = "Не удалось сохранить настройки.";
                    break;
            }
        }

        private void ClearSaveStatus(object sender, RoutedEventArgs e)
        {
            if (SaveStatus != null)
                SaveStatus.Text = string.Empty;
        }
    }
}

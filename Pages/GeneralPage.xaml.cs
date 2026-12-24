using System.Windows.Controls;
using System.Windows;
using CorpChatApp.Modules.Preferences;
using CorpChatApp.Thames;
using Microsoft.Win32;

namespace CorpChatApp.Pages
{
    public partial class GeneralPage : Page
    {
        public GeneralPage()
        {
            InitializeComponent();
            Loaded += OnLoaded;
        }

        private void OnLoaded(object sender, RoutedEventArgs e)
        {
            var preferences = ApplicationPreferences.Load();
            TrayCheckBox.IsChecked = preferences.MinimizeToTray;
            TopmostSwitch.IsChecked = Window.GetWindow(this)?.Topmost ?? preferences.AlwaysOnTop;

            bool? startup = WindowsStartup.ReadEnabled();
            StartupCheckBox.IsChecked = startup;
            StartupCheckBox.IsEnabled = startup.HasValue;
            if (!startup.HasValue)
                SettingsStatus.Text = "Не удалось прочитать настройку автозапуска.";
        }

        private void TrayCheckBox_Click(object sender, RoutedEventArgs e)
        {
            if (!ApplicationPreferences.TrySaveMinimizeToTray(TrayCheckBox.IsChecked == true))
            {
                TrayCheckBox.IsChecked = ApplicationPreferences.Load().MinimizeToTray;
                SettingsStatus.Text = "Не удалось сохранить настройку трея.";
                return;
            }

            SettingsStatus.Text = string.Empty;
        }

        private void StartupCheckBox_Click(object sender, RoutedEventArgs e)
        {
            bool enabled = StartupCheckBox.IsChecked == true;
            if (WindowsStartup.TrySetEnabled(enabled))
            {
                SettingsStatus.Text = string.Empty;
                return;
            }

            StartupCheckBox.IsChecked = WindowsStartup.ReadEnabled() ?? !enabled;
            SettingsStatus.Text = "Не удалось изменить автозапуск.";
        }

        private void TopmostSwitch_Click(object sender, RoutedEventArgs e)
        {
            var window = Window.GetWindow(this);
            if (window == null) return;

            bool topmost = TopmostSwitch.IsChecked == true;
            if (!ApplicationPreferences.TrySaveAlwaysOnTop(topmost))
            {
                TopmostSwitch.IsChecked = window.Topmost;
                SettingsStatus.Text = "Не удалось сохранить режим окна.";
                return;
            }

            window.Topmost = topmost;
            SettingsStatus.Text = string.Empty;
        }

        private void ExportSettings_Click(object sender, RoutedEventArgs e)
        {
            var window = Window.GetWindow(this);
            if (window == null) return;

            var dialog = new SaveFileDialog
            {
                Title = "Экспорт настроек",
                FileName = "CorpChatApp.settings.json",
                DefaultExt = ".json",
                Filter = "Файлы JSON (*.json)|*.json",
                OverwritePrompt = true
            };

            if (dialog.ShowDialog(window) != true) return;

            bool exported = ApplicationPreferences.TryExport(
                dialog.FileName, ThemeManager.Current, window.Topmost, WindowPlacement.Capture(window));
            SettingsStatus.Text = exported ? "Настройки экспортированы." : "Не удалось экспортировать настройки.";
        }
    }
}

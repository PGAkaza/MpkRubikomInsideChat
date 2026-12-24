using CorpChatApp.Modules;
using System.Windows;
using System.Windows.Controls;

namespace CorpChatApp.Pages
{
    public partial class UpdatesPage : Page
    {
        private readonly UpdateChecker _checker;

        internal UpdatesPage(UpdateChecker checker)
        {
            _checker = checker;
            InitializeComponent();
            VersionLabel.Text = $"Текущая версия {UpdateChecker.Current.ToString(3)}";
            AutoCheck.IsChecked = checker.Enabled;
            RestorePeriod();
            Loaded += (s, e) => { _checker.Changed += Refresh; Refresh(); };
            Unloaded += (s, e) => _checker.Changed -= Refresh;
        }

        private void RestorePeriod()
        {
            Hours.Text = (_checker.Minutes / 60).ToString();
            Minutes.Text = (_checker.Minutes % 60).ToString();
        }

        private void Refresh()
        {
            CheckNow.IsEnabled = !_checker.Busy;
            Install.Visibility = _checker.CanInstall ? Visibility.Visible : Visibility.Collapsed;
            Install.IsEnabled = !_checker.Busy;
            Result.Text = _checker.Installing ? "Скачиваем и проверяем обновление…"
                : _checker.Busy ? "Проверяем обновления…" : _checker.Status;
        }

        private void AutoCheck_Click(object sender, RoutedEventArgs e)
        {
            if (!_checker.Save(AutoCheck.IsChecked == true, _checker.Minutes))
            {
                AutoCheck.IsChecked = _checker.Enabled;
                SaveStatus.Text = "Не удалось сохранить настройку.";
                return;
            }
            RestorePeriod();
            SaveStatus.Text = "";
        }

        private void IntervalChanged(object sender, TextChangedEventArgs e)
        {
            if (SaveStatus != null) SaveStatus.Text = "";
        }

        private void Save_Click(object sender, RoutedEventArgs e)
        {
            if (!int.TryParse(Hours.Text, out int h) || !int.TryParse(Minutes.Text, out int m) ||
                h < 0 || h > 720 || m < 0 || m > 59 || h * 60 + m < 1 || h * 60 + m > 43200)
            {
                SaveStatus.Text = "Укажите от 1 минуты до 720 часов. Минуты — от 0 до 59.";
                return;
            }
            SaveStatus.Text = _checker.Save(true, h * 60 + m) ? "Период сохранён." : "Не удалось сохранить период.";
        }

        private async void CheckNow_Click(object sender, RoutedEventArgs e) => await _checker.CheckAsync();

        private async void Install_Click(object sender, RoutedEventArgs e)
        {
            if (MessageBox.Show(Window.GetWindow(this),
                "Чат перезапустится, несохранённые черновики будут потеряны. Установить обновление?",
                "Обновления", MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) == MessageBoxResult.Yes)
                await _checker.InstallAsync();
        }
    }
}

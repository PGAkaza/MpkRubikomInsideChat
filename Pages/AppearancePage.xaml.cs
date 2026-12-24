using CorpChatApp.Thames;
using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;

namespace CorpChatApp.Pages
{
    public partial class AppearancePage : Page
    {
        public AppearancePage()
        {
            InitializeComponent();
            Loaded += OnLoaded;
            Unloaded += OnUnloaded;
        }

        private void OnLoaded(object sender, RoutedEventArgs e)
        {
            ThemeManager.ThemeChanged += UpdateThemeSelection;
            UpdateThemeSelection(this, EventArgs.Empty);
        }

        private void OnUnloaded(object sender, RoutedEventArgs e)
        {
            ThemeManager.ThemeChanged -= UpdateThemeSelection;
        }

        private void UpdateThemeSelection(object sender, EventArgs e)
        {
            LightRadio.IsChecked = ThemeManager.Current == ThemeManager.Light;
            DarkRadio.IsChecked = ThemeManager.Current == ThemeManager.Dark;
            CustomRadio.IsChecked = ThemeManager.Current == ThemeManager.Custom;
            PaletteActions.Visibility = CustomRadio.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
            PaletteList.ItemsSource = ThemeManager.GetColors();
            ShowStatus(string.Empty);
        }

        private void Theme_Click(object sender, RoutedEventArgs e)
        {
            if (!ThemeManager.Apply((string)((RadioButton)sender).Tag))
            {
                UpdateThemeSelection(this, EventArgs.Empty);
                ShowStatus("Не удалось сохранить тему.");
            }
        }

        private void ApplyColors_Click(object sender, RoutedEventArgs e)
        {
            if (ThemeManager.Current != ThemeManager.Custom) return;

            var colors = new Dictionary<string, string>();
            foreach (ThemeColor entry in PaletteList.Items)
            {
                if (!ThemeColor.TryParse(entry.Hex, out var color))
                {
                    ShowStatus($"Проверьте HEX-код для поля «{entry.Label}».");
                    return;
                }
                colors.Add(entry.Key, ThemeColor.Format(color));
            }

            ShowStatus(ThemeManager.ApplyCustom(colors) ? "Цвета сохранены." : "Не удалось сохранить цвета.");
        }

        private void ShowStatus(string text)
        {
            PaletteStatus.Text = text;
            PaletteStatus.Visibility = text.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
        }
    }
}

using CorpChatApp.Modules;
using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Threading;
using EmojiData = Emoji.Wpf.EmojiData;

namespace CorpChatApp.Windows
{
    public partial class EmojiPickerPopup : Popup
    {
        private EmojiMessageInput _editor;
        private TextPointer _selectionStart;
        private TextPointer _selectionEnd;
        private Window _owner;
        private Button _variantAnchor;
        private EmojiPickerCatalog.Entry _variantEntry;

        public EmojiPickerPopup() => InitializeComponent();

        internal void Toggle(Button anchor, EmojiMessageInput editor)
        {
            if (Dismiss()) return;

            _editor = editor;
            var selection = ((RichTextBox)editor).Selection;
            _selectionStart = selection.Start;
            _selectionEnd = selection.End;
            PlacementTarget = anchor;
            _owner = Window.GetWindow(anchor);
            if (_owner != null) _owner.Deactivated += Owner_Deactivated;
            if (Categories.ItemsSource == null)
                Categories.ItemsSource = new[] { new EmojiPickerCatalog.Category() }
                    .Concat(EmojiPickerCatalog.Categories).ToArray();
            SearchBox.Clear();
            Categories.SelectedIndex = 0;
            RefreshEntries();
            IsOpen = true;
        }

        internal bool Dismiss()
        {
            if (!IsOpen) return false;
            if (HideVariants(true)) return true;
            var editor = _editor;
            IsOpen = false;
            editor?.Focus();
            return true;
        }

        private void Popup_Opened(object sender, EventArgs e)
        {
            Dispatcher.BeginInvoke(DispatcherPriority.Input, new Action(() =>
            {
                if (IsOpen) SearchBox.Focus();
            }));
        }

        private void Popup_Closed(object sender, EventArgs e)
        {
            HideVariants(false);
            if (_owner != null) _owner.Deactivated -= Owner_Deactivated;
            _owner = null;
            _editor = null;
            _selectionStart = null;
            _selectionEnd = null;
        }

        private void Owner_Deactivated(object sender, EventArgs e) => IsOpen = false;

        private void Panel_PreviewKeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.Escape) e.Handled = Dismiss();
        }

        private void Panel_PreviewMouseDown(object sender, MouseButtonEventArgs e)
        {
            if (_variantAnchor != null && !_variantAnchor.IsMouseOver && !VariantCard.IsMouseOver)
                HideVariants(false);
        }

        private void EmojiRows_ScrollChanged(object sender, ScrollChangedEventArgs e)
        {
            if (e.VerticalChange != 0) HideVariants(false);
        }

        private void Search_Changed(object sender, TextChangedEventArgs e)
        {
            if (IsOpen) RefreshEntries();
        }

        private void Category_Changed(object sender, SelectionChangedEventArgs e)
        {
            if (!IsOpen) return;
            if (SearchBox.Text.Length == 0) RefreshEntries();
            else SearchBox.Clear();
        }

        private void RefreshEntries()
        {
            HideVariants(false);
            string query = SearchBox.Text.Trim();
            bool searching = query.Length != 0;
            bool showRecent = !searching && Categories.SelectedIndex == 0;
            var category = showRecent ? EmojiPickerCatalog.Categories[0] : Categories.SelectedItem as EmojiPickerCatalog.Category;
            var recent = showRecent ? EmojiPickerCatalog.GetRecent() : Array.Empty<EmojiPickerCatalog.Entry>();
            RecentItems.ItemsSource = recent;
            RecentSection.Visibility = recent.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
            var entries = searching ? EmojiPickerCatalog.Search(query) : category?.Entries ?? Array.Empty<EmojiPickerCatalog.Entry>();
            var rows = entries.Select((emoji, index) => new { Emoji = emoji, Row = index / EmojiPickerCatalog.Columns })
                .GroupBy(cell => cell.Row, cell => cell.Emoji)
                .Select(row => row.ToArray())
                .ToArray();
            SectionName.Text = searching ? (rows.Length == 0 ? "Смайлики не найдены" : "Результаты поиска") : category?.Name;
            EmojiRows.ItemsSource = rows;
            if (rows.Length > 0) EmojiRows.ScrollIntoView(rows[0]);
        }

        private void Pick_Click(object sender, RoutedEventArgs e)
        {
            if (((Button)sender).DataContext is EmojiPickerCatalog.Entry entry) Insert(entry, entry.Display);
        }

        private void ShowVariants_Click(object sender, RoutedEventArgs e)
        {
            var anchor = (Button)sender;
            if (anchor == _variantAnchor)
            {
                HideVariants(true);
                return;
            }
            if (!(anchor.DataContext is EmojiPickerCatalog.Entry entry) || !entry.HasVariants) return;

            _variantAnchor = anchor;
            _variantEntry = entry;
            VariantItems.ItemsSource = entry.Options;
            VariantCard.Width = Math.Min(6, entry.Options.Length) * 34 + 20;
            VariantCard.Visibility = Visibility.Visible;
            VariantCard.Measure(new Size(VariantCard.Width, double.PositiveInfinity));
            var point = anchor.TranslatePoint(new Point(0, 0), VariantLayer);
            double height = VariantCard.DesiredSize.Height;
            Canvas.SetLeft(VariantCard, Math.Max(0, Math.Min(point.X - 12, VariantLayer.ActualWidth - VariantCard.Width)));
            double y = point.Y - height - 28;
            if (y < 0) y = point.Y + anchor.ActualHeight + 4;
            Canvas.SetTop(VariantCard, Math.Max(0, Math.Min(y, VariantLayer.ActualHeight - height)));
            VariantCard.UpdateLayout();
            if (VariantItems.ItemContainerGenerator.ContainerFromIndex(0) is ContentPresenter container)
                (VariantItems.ItemTemplate.FindName("VariantChoice", container) as Button)?.Focus();
        }

        private bool HideVariants(bool restoreFocus)
        {
            if (_variantAnchor == null) return false;
            var anchor = _variantAnchor;
            _variantAnchor = null;
            _variantEntry = null;
            VariantCard.Visibility = Visibility.Collapsed;
            VariantItems.ItemsSource = null;
            if (restoreFocus) anchor.Focus();
            return true;
        }

        private void PickVariant_Click(object sender, RoutedEventArgs e)
        {
            if (_variantEntry != null && ((Button)sender).DataContext is EmojiData.Emoji emoji)
                Insert(_variantEntry, emoji);
        }

        private void Insert(EmojiPickerCatalog.Entry entry, EmojiData.Emoji emoji)
        {
            if (_editor == null) return;
            HideVariants(false);
            ((RichTextBox)_editor).Selection.Select(_selectionStart, _selectionEnd);
            _editor.InsertText(emoji.Text);
            EmojiPickerCatalog.Remember(entry, emoji);
            Dismiss();
        }
    }
}

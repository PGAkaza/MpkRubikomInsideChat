using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Globalization;
using System.Windows.Media;

namespace CorpChatApp.Thames
{
    internal sealed class ThemeColor : INotifyPropertyChanged
    {
        private static readonly Dictionary<string, string> Labels = new Dictionary<string, string>
        {
            ["WindowBackgroundBrush"] = "Фон окна",
            ["TextBrush"] = "Основной текст",
            ["SplitterGripBrush"] = "Разделитель панелей",
            ["SplitterGripHoverBrush"] = "Разделитель при наведении",
            ["ScrollBarThumbBrush"] = "Бегунок прокрутки",
            ["ScrollBarThumbHoverBrush"] = "Бегунок при наведении",
            ["ScrollBarThumbDragBrush"] = "Бегунок при перетаскивании",
            ["ItemHoverBrush"] = "Элемент при наведении",
            ["ItemSelectedBrush"] = "Выделенный элемент",
            ["ControlBackgroundBrush"] = "Фон элементов управления",
            ["RadioBorderBrush"] = "Контур переключателей",
            ["CloseHoverBrush"] = "Кнопка закрытия при наведении",
            ["ClosePressedBrush"] = "Кнопка закрытия при нажатии",
            ["CloseTextBrush"] = "Значок закрытия",
            ["AccentBrush"] = "Акцентный цвет",
            ["BorderBrush"] = "Границы панелей и полей",
            ["ContentBackgroundBrush"] = "Фон содержимого",
            ["IncomingBubbleBrush"] = "Фон входящего сообщения",
            ["OutgoingBubbleBrush"] = "Фон исходящего сообщения",
            ["OutgoingTextBrush"] = "Текст исходящего сообщения",
            ["PresenceOnlineBrush"] = "Статус «В сети»",
            ["PresenceAwayBrush"] = "Статус «Отошёл»",
            ["PresenceOfflineBrush"] = "Статус «Не в сети»",
            ["PresenceDoNotDisturbBrush"] = "Статус «Не беспокоить»",
            ["UnreadBadgeTextBrush"] = "Текст счётчика непрочитанных"
        };

        private string _hex;

        public ThemeColor(string key, Color color, bool isReadOnly)
        {
            Key = key;
            Label = Labels.TryGetValue(key, out string label) ? label : key;
            IsReadOnly = isReadOnly;
            _hex = Format(color);
            Swatch = new SolidColorBrush(color);
        }

        public string Key { get; }
        public string Label { get; }
        public bool IsReadOnly { get; }
        public Brush Swatch { get; private set; }
        public string Hex
        {
            get => _hex;
            set
            {
                if (_hex == value) return;

                _hex = value;
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Hex)));
                if (!TryParse(value, out Color color)) return;

                Swatch = new SolidColorBrush(color);
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Swatch)));
            }
        }

        public event PropertyChangedEventHandler PropertyChanged;

        public static string Format(Color color) => color.A == byte.MaxValue
            ? $"#{color.R:X2}{color.G:X2}{color.B:X2}"
            : $"#{color.A:X2}{color.R:X2}{color.G:X2}{color.B:X2}";

        public static bool TryParse(string value, out Color color)
        {
            color = default;
            string hex = value?.Trim() ?? string.Empty;
            if (hex.StartsWith("#", StringComparison.Ordinal)) hex = hex.Substring(1);
            if ((hex.Length != 6 && hex.Length != 8) ||
                !uint.TryParse(hex, NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out uint rgba)) return false;

            color = Color.FromArgb(hex.Length == 8 ? (byte)(rgba >> 24) : byte.MaxValue,
                (byte)(rgba >> 16), (byte)(rgba >> 8), (byte)rgba);
            return true;
        }
    }
}

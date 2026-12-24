using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Media;
using CorpChatApp.Modules.Preferences;

namespace CorpChatApp.Thames
{
    public class ThemeManager
    {
        private const string ThemeResourcePath = "/CorpChatApp;component/Thames/";
        private const string BackgroundKey = "WindowBackgroundBrush";
        internal const string Light = "Light";
        internal const string Dark = "Dark";
        internal const string Custom = "Custom";

        public static string Current { get; private set; } = Light;
        public static bool IsDark => Current == Dark || (Current == Custom &&
            FindPalette()?[BackgroundKey] is SolidColorBrush brush && IsDarkColor(brush.Color));
        public static event EventHandler ThemeChanged;

        internal static void Restore()
        {
            string theme = ApplicationPreferences.Load().Theme;
            if (theme == Custom)
                ReplacePalette(Custom, CreateCustomPalette(ApplicationPreferences.LoadCustomThemeColors()));
            else
            {
                string builtIn = theme == Dark ? Dark : Light;
                if (builtIn != Current) ReplacePalette(builtIn, LoadPalette(builtIn));
            }
        }

        public static bool Toggle() => Apply(IsDark ? Light : Dark);

        public static bool Apply(string theme)
        {
            if (theme == Current) return true;
            if (theme == Custom)
            {
                var colors = ApplicationPreferences.LoadCustomThemeColors();
                return ApplyCustom(colors.Count == 0 ? ReadColors(FindPalette() ?? LoadPalette(Light)) : colors);
            }

            if (theme != Light && theme != Dark) return false;
            var palette = LoadPalette(theme);
            if (!ApplicationPreferences.TrySaveTheme(theme)) return false;

            ReplacePalette(theme, palette);
            return true;
        }

        internal static bool ApplyCustom(Dictionary<string, string> colors)
        {
            var palette = CreateCustomPalette(colors);
            if (!ApplicationPreferences.TrySaveTheme(Custom, ReadColors(palette))) return false;

            ReplacePalette(Custom, palette);
            return true;
        }

        internal static IReadOnlyList<ThemeColor> GetColors()
        {
            var palette = FindPalette() ?? LoadPalette(Light);
            return palette.Keys.OfType<string>().Where(key => palette[key] is SolidColorBrush)
                .Select(key => new ThemeColor(key, ((SolidColorBrush)palette[key]).Color, Current != Custom))
                .OrderBy(color => color.Label, StringComparer.CurrentCultureIgnoreCase).ToArray();
        }

        private static Dictionary<string, string> ReadColors(ResourceDictionary palette) => palette.Keys.OfType<string>()
            .Where(key => palette[key] is SolidColorBrush)
            .ToDictionary(key => key, key => ThemeColor.Format(((SolidColorBrush)palette[key]).Color));

        private static ResourceDictionary CreateCustomPalette(Dictionary<string, string> colors)
        {
            bool dark = colors.TryGetValue(BackgroundKey, out string background) &&
                ThemeColor.TryParse(background, out Color baseColor) && IsDarkColor(baseColor);
            var palette = LoadPalette(dark ? Dark : Light);
            foreach (var entry in colors)
                if (palette.Contains(entry.Key) && palette[entry.Key] is SolidColorBrush && ThemeColor.TryParse(entry.Value, out Color color))
                    palette[entry.Key] = new SolidColorBrush(color);
            return palette;
        }

        private static bool IsDarkColor(Color color) => color.R * 0.2126 + color.G * 0.7152 + color.B * 0.0722 < 128;

        private static ResourceDictionary LoadPalette(string theme) => new ResourceDictionary
        {
            Source = new Uri(ThemeResourcePath + theme + ".xaml", UriKind.Relative)
        };

        private static ResourceDictionary FindPalette() => Application.Current.Resources.MergedDictionaries
            .FirstOrDefault(dictionary => dictionary.Source != null &&
                dictionary.Source.OriginalString.StartsWith(ThemeResourcePath, StringComparison.OrdinalIgnoreCase));

        private static void ReplacePalette(string theme, ResourceDictionary palette)
        {
            var dictionaries = Application.Current.Resources.MergedDictionaries;
            var active = FindPalette();
            if (active != null) dictionaries[dictionaries.IndexOf(active)] = palette;
            else dictionaries.Insert(0, palette);

            Current = theme;
            ThemeChanged?.Invoke(null, EventArgs.Empty);
        }
    }
}

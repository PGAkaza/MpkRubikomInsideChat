using CorpChatApp.Modules.Files;
using CorpChatApp.Modules.Diagnostics;
using CorpChatApp.Modules.Networking;
using CorpChatApp.Properties;
using System;
using System.Collections.Generic;
using System.Configuration;
using System.IO;
using System.Runtime.Serialization;
using System.Windows;
using System.Xml;

namespace CorpChatApp.Modules.Preferences
{
    internal sealed class ApplicationPreferences
    {
        private ApplicationPreferences(string theme, bool alwaysOnTop, Rect windowBounds, bool windowMaximized, bool minimizeToTray)
        {
            Theme = theme;
            AlwaysOnTop = alwaysOnTop;
            WindowBounds = windowBounds;
            WindowMaximized = windowMaximized;
            MinimizeToTray = minimizeToTray;
        }

        public string Theme { get; }
        public bool AlwaysOnTop { get; }
        public Rect WindowBounds { get; }
        public bool WindowMaximized { get; }
        public bool MinimizeToTray { get; }

        public static event Action<bool> TrayModeChanged;

        public static ApplicationPreferences Load()
        {
            try
            {
                var settings = Settings.Default;
                return new ApplicationPreferences(
                    settings.Theme, settings.AlwaysOnTop, settings.WindowBounds, settings.WindowMaximized, settings.MinimizeToTray);
            }
            catch (ConfigurationErrorsException error)
            {
                AppLog.Warning("Unable to read application preferences. Defaults will be used.", error);
                return new ApplicationPreferences("Light", false, Rect.Empty, false, true);
            }
        }

        public static Dictionary<string, string> LoadCustomThemeColors()
        {
            try
            {
                string colors = Settings.Default.CustomThemeColors;
                if (!string.IsNullOrWhiteSpace(colors))
                    return JsonFile.Deserialize<Dictionary<string, string>>(colors) ?? new Dictionary<string, string>();
            }
            catch (Exception error) when (error is ConfigurationErrorsException || error is SerializationException || error is XmlException)
            {
                AppLog.Warning("Unable to read the custom theme palette.", error);
            }

            return new Dictionary<string, string>();
        }

        public static bool TrySaveTheme(string theme, Dictionary<string, string> colors = null)
        {
            return TrySaveSettings(settings =>
            {
                settings.Theme = theme;
                if (colors != null) settings.CustomThemeColors = JsonFile.Serialize(colors);
            });
        }

        public static bool TrySaveAlwaysOnTop(bool alwaysOnTop)
        {
            return TrySaveSettings(settings => settings.AlwaysOnTop = alwaysOnTop);
        }

        public static bool TrySaveMinimizeToTray(bool enabled)
        {
            if (!TrySaveSettings(settings => settings.MinimizeToTray = enabled)) return false;

            TrayModeChanged?.Invoke(enabled);
            return true;
        }

        public static void SaveWindowPlacement(WindowPlacement placement)
        {
            if (placement == null) return;

            TrySaveSettings(settings =>
            {
                settings.WindowBounds = placement.Bounds;
                settings.WindowMaximized = placement.Maximized;
            });
        }

        public static bool TryExport(string path, string theme, bool alwaysOnTop, WindowPlacement placement)
        {
            var network = NetworkSettings.Load();
            var colors = LoadCustomThemeColors();
            var document = new ExportDocument
            {
                Theme = theme,
                AlwaysOnTop = alwaysOnTop,
                Window = placement,
                ServerAddress = network.ServerAddress,
                DiscoveryPort = network.ServerPort,
                CheckForUpdates = Settings.Default.CheckForUpdates,
                UpdateIntervalMinutes = Settings.Default.UpdateIntervalMinutes,
                MinimizeToTray = Load().MinimizeToTray,
                LaunchAtStartup = WindowsStartup.ReadEnabled(),
                CustomThemeColors = colors.Count == 0 ? null : colors
            };

            try
            {
                JsonFile.Write(path, document, indent: true);
                return true;
            }
            catch (Exception error) when (error is IOException || error is UnauthorizedAccessException ||
                                          error is SerializationException)
            {
                AppLog.Warning("Unable to export application preferences.", error);
                return false;
            }
        }

        internal static bool TrySaveSettings(Action<Settings> update)
        {
            var settings = Settings.Default;
            try
            {
                update(settings);
                settings.Save();
                return true;
            }
            catch (ConfigurationErrorsException error)
            {
                AppLog.Warning("Unable to save application preferences.", error);
                try { settings.Reload(); }
                catch (ConfigurationErrorsException reloadError)
                {
                    AppLog.Warning("Unable to reload application preferences.", reloadError);
                }
                return false;
            }
        }

        [DataContract]
        private sealed class ExportDocument
        {
            [DataMember(Name = "schemaVersion", Order = 0)]
            public int SchemaVersion { get; private set; } = 1;

            [DataMember(Name = "theme", Order = 1)]
            public string Theme { get; set; }

            [DataMember(Name = "alwaysOnTop", Order = 2)]
            public bool AlwaysOnTop { get; set; }

            [DataMember(Name = "window", Order = 3)]
            public WindowPlacement Window { get; set; }

            [DataMember(Name = "serverAddress", Order = 4)]
            public string ServerAddress { get; set; }

            [DataMember(Name = "discoveryPort", Order = 5)]
            public int DiscoveryPort { get; set; }

            [DataMember(Name = "minimizeToTray", Order = 6)]
            public bool MinimizeToTray { get; set; }

            [DataMember(Name = "launchAtStartup", Order = 7, EmitDefaultValue = false)]
            public bool? LaunchAtStartup { get; set; }

            [DataMember(Name = "customThemeColors", Order = 8, EmitDefaultValue = false)]
            public Dictionary<string, string> CustomThemeColors { get; set; }

            [DataMember(Name = "checkForUpdates", Order = 9)]
            public bool CheckForUpdates { get; set; }

            [DataMember(Name = "updateIntervalMinutes", Order = 10)]
            public int UpdateIntervalMinutes { get; set; }
        }
    }
}

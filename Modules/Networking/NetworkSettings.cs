using CorpChatApp.Properties;
using CorpChatApp.Modules.Diagnostics;
using CorpChatApp.Modules.Preferences;
using System;
using System.Configuration;

namespace CorpChatApp.Modules.Networking
{
    internal enum NetworkSettingsSaveResult
    {
        Saved,
        InvalidPort,
        SaveFailed
    }

    internal sealed class NetworkSettings
    {
        public const int DefaultPort = 2252;
        public static event Action<int> Saved;

        private NetworkSettings(string serverAddress, int port)
        {
            ServerAddress = serverAddress;
            ServerPort = IsValidPort(port) ? port : DefaultPort;
        }

        public string ServerAddress { get; }
        public int ServerPort { get; }

        public static NetworkSettings Load()
        {
            try
            {
                var settings = Settings.Default;
                return new NetworkSettings(settings.ServerAddress, settings.ServerPort);
            }
            catch (ConfigurationErrorsException error)
            {
                AppLog.Warning("Unable to read network settings. Defaults will be used.", error);
                return new NetworkSettings(string.Empty, DefaultPort);
            }
        }

        public static NetworkSettingsSaveResult Save(string serverAddress, string portText)
        {
            if (!int.TryParse(portText, out int port) || !IsValidPort(port))
                return NetworkSettingsSaveResult.InvalidPort;

            if (!ApplicationPreferences.TrySaveSettings(settings =>
            {
                settings.ServerAddress = serverAddress?.Trim() ?? string.Empty;
                settings.ServerPort = port;
            }))
                return NetworkSettingsSaveResult.SaveFailed;

            Saved?.Invoke(port);
            return NetworkSettingsSaveResult.Saved;
        }

        private static bool IsValidPort(int port)
        {
            return port >= 1 && port <= 65535;
        }
    }
}

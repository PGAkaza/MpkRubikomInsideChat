using Microsoft.Win32;
using System;
using CorpChatApp.Modules.Diagnostics;
using System.IO;
using System.Security;

namespace CorpChatApp.Modules.Preferences
{
    internal static class WindowsStartup
    {
        private const string RunKeyPath = @"Software\Microsoft\Windows\CurrentVersion\Run";
        private const string ValueName = "CorpChatApp";

        public static bool? ReadEnabled()
        {
            try
            {
                using (var key = Registry.CurrentUser.OpenSubKey(RunKeyPath))
                    return !string.IsNullOrWhiteSpace(key?.GetValue(ValueName) as string);
            }
            catch (Exception error) when (error is IOException || error is UnauthorizedAccessException || error is SecurityException)
            {
                AppLog.Warning("Unable to read Windows startup registration.", error);
                return null;
            }
        }

        public static bool TrySetEnabled(bool enabled)
        {
            try
            {
                if (enabled)
                {
                    string command = $"\"{System.Windows.Forms.Application.ExecutablePath}\"";
                    if (command.Length > 260) return false;

                    using (var key = Registry.CurrentUser.CreateSubKey(RunKeyPath))
                        key.SetValue(ValueName, command, RegistryValueKind.String);
                }
                else
                {
                    using (var key = Registry.CurrentUser.OpenSubKey(RunKeyPath, writable: true))
                        key?.DeleteValue(ValueName, throwOnMissingValue: false);
                }

                return true;
            }
            catch (Exception error) when (error is IOException || error is UnauthorizedAccessException || error is SecurityException)
            {
                AppLog.Warning("Unable to change Windows startup registration.", error);
                return false;
            }
        }
    }
}

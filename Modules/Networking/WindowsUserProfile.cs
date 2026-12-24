using System;
using CorpChatApp.Modules.Diagnostics;
using System.DirectoryServices.AccountManagement;
using System.Runtime.InteropServices;
using System.Security;

namespace CorpChatApp.Modules.Networking
{
    internal sealed class WindowsUserProfile
    {
        private WindowsUserProfile(string accountName, string fullName, string description)
        {
            FullName = string.IsNullOrWhiteSpace(fullName) ? accountName : fullName.Trim();
            Position = description?.Trim() ?? string.Empty;
        }

        public string FullName { get; }
        public string Position { get; }

        public static WindowsUserProfile ReadCurrent()
        {
            string accountName = Environment.UserName;
            if (string.Equals(Environment.UserDomainName, Environment.MachineName, StringComparison.OrdinalIgnoreCase) &&
                TryReadLocal(accountName, out WindowsUserProfile localProfile))
            {
                return localProfile;
            }

            try
            {
                using (var principal = UserPrincipal.Current)
                {
                    if (principal != null)
                        return new WindowsUserProfile(accountName, principal.DisplayName, principal.Description);
                }
            }
            catch (Exception error) when (error is PrincipalException || error is COMException ||
                                          error is UnauthorizedAccessException || error is SecurityException)
            {
                AppLog.Warning("Unable to read the Windows user profile.", error);
            }

            return new WindowsUserProfile(accountName, null, null);
        }

        private static bool TryReadLocal(string accountName, out WindowsUserProfile profile)
        {
            profile = null;
            int status = NetUserGetInfo(null, accountName, 10, out IntPtr buffer);

            try
            {
                if (status != 0 || buffer == IntPtr.Zero)
                    return false;

                var user = Marshal.PtrToStructure<UserInfo10>(buffer);
                profile = new WindowsUserProfile(accountName, user.FullName, user.Comment);
                return true;
            }
            finally
            {
                if (buffer != IntPtr.Zero)
                    NetApiBufferFree(buffer);
            }
        }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct UserInfo10
        {
            public string Name;
            public string Comment;
            public string UserComment;
            public string FullName;
        }

        [DllImport("Netapi32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
        private static extern int NetUserGetInfo(string serverName, string userName, int level, out IntPtr buffer);

        [DllImport("Netapi32.dll", ExactSpelling = true)]
        private static extern int NetApiBufferFree(IntPtr buffer);
    }
}

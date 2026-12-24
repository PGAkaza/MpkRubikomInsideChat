using System;
using System.Threading;

namespace CorpChatApp.Modules
{
    internal static class SingleInstance
    {
        private const string MutexName = @"Local\CorpChatApp.0513FF66-6969-46C9-9F1C-B484B48E8BE1";

        public static Mutex Acquire()
        {
            try
            {
                var handle = new Mutex(false, MutexName, out bool created);
                if (created) return handle;

                handle.Dispose();
                return null;
            }
            catch (UnauthorizedAccessException)
            {
                return null;
            }
        }
    }
}

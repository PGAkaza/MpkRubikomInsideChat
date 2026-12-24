using System;
using System.ComponentModel;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;

namespace CorpChatApp.Modules.Storage
{
    internal sealed class SqliteDatabase : IDisposable
    {
        private const string Library = "sqlite3mc.dll";
        private const CallingConvention NativeConvention = CallingConvention.Cdecl;
        private static readonly Lazy<IntPtr> NativeLibrary = new Lazy<IntPtr>(LoadNativeLibrary);
        private IntPtr _handle;

        public SqliteDatabase(string path, string key, bool readOnly = false)
        {
            _ = NativeLibrary.Value;
            const int readOnlyFlag = 1;
            const int readWriteCreate = 2 | 4;
            int result = sqlite3_open_v2(Utf8(path), out _handle, readOnly ? readOnlyFlag : readWriteCreate, IntPtr.Zero);
            try
            {
                Check(result);
                if (key != null)
                {
                    Execute("PRAGMA cipher = chacha20");
                    byte[] bytes = Encoding.ASCII.GetBytes(key);
                    try { Check(sqlite3_key(_handle, bytes, bytes.Length)); }
                    finally { Array.Clear(bytes, 0, bytes.Length); }
                }
                Check(sqlite3_busy_timeout(_handle, 2000));
                Execute("PRAGMA temp_store = MEMORY");
                Execute("PRAGMA foreign_keys = ON");
            }
            catch
            {
                Dispose();
                throw;
            }
        }

        private static IntPtr LoadNativeLibrary()
        {
            string directory = Path.GetDirectoryName(typeof(SqliteDatabase).Assembly.Location);
            string path = Path.Combine(directory, Environment.Is64BitProcess ? "x64" : "x86", Library);
            const uint loadLibrarySearchDllLoadDir = 0x100;
            const uint loadLibrarySearchSystem32 = 0x800;
            IntPtr module = LoadLibraryEx(path, IntPtr.Zero, loadLibrarySearchDllLoadDir | loadLibrarySearchSystem32);
            if (module == IntPtr.Zero)
                throw new DllNotFoundException($"Unable to load SQLite3 Multiple Ciphers: {path}", new Win32Exception());
            return module;
        }

        public Statement Prepare(string sql, params object[] parameters)
        {
            Check(sqlite3_prepare_v2(_handle, Utf8(sql), -1, out IntPtr handle, IntPtr.Zero));
            var statement = new Statement(this, handle);
            try
            {
                for (int index = 0; index < parameters.Length; index++)
                    statement.Bind(index + 1, parameters[index]);
                return statement;
            }
            catch
            {
                statement.Dispose();
                throw;
            }
        }

        public int Execute(string sql, params object[] parameters)
        {
            using (var statement = Prepare(sql, parameters))
                while (statement.Read()) { }
            return sqlite3_changes(_handle);
        }

        public void Dispose()
        {
            if (_handle == IntPtr.Zero) return;
            sqlite3_close(_handle);
            _handle = IntPtr.Zero;
        }

        private void Check(int result)
        {
            if (result == 0) return;
            string detail = _handle == IntPtr.Zero ? string.Empty : ReadUtf8(sqlite3_errmsg(_handle));
            throw new IOException($"SQLite error {result}: {detail}");
        }

        private static byte[] Utf8(string value) => Encoding.UTF8.GetBytes(value + "\0");

        private static string ReadUtf8(IntPtr pointer)
        {
            if (pointer == IntPtr.Zero) return string.Empty;
            int length = 0;
            while (Marshal.ReadByte(pointer, length) != 0) length++;
            return ReadUtf8(pointer, length);
        }

        private static string ReadUtf8(IntPtr pointer, int length)
        {
            if (length == 0) return string.Empty;
            var bytes = new byte[length];
            Marshal.Copy(pointer, bytes, 0, length);
            return Encoding.UTF8.GetString(bytes);
        }

        internal sealed class Statement : IDisposable
        {
            private readonly SqliteDatabase _database;
            private readonly IntPtr _handle;

            public Statement(SqliteDatabase database, IntPtr handle)
            {
                _database = database;
                _handle = handle;
            }

            public void Bind(int index, object value)
            {
                if (value is string text)
                {
                    byte[] bytes = Utf8(text);
                    _database.Check(sqlite3_bind_text(_handle, index, bytes, bytes.Length - 1, new IntPtr(-1)));
                }
                else if (value is long number)
                    _database.Check(sqlite3_bind_int64(_handle, index, number));
                else if (value is byte[] blob)
                    _database.Check(blob.Length == 0 ? sqlite3_bind_zeroblob(_handle, index, 0)
                        : sqlite3_bind_blob(_handle, index, blob, blob.Length, new IntPtr(-1)));
                else
                    throw new ArgumentException("SQLite parameter must be text, a BLOB, or Int64.", nameof(value));
            }

            public bool Read()
            {
                int result = sqlite3_step(_handle);
                if (result == 100) return true;
                if (result == 101) return false;
                _database.Check(result);
                return false;
            }

            public string Text(int column)
            {
                IntPtr text = sqlite3_column_text(_handle, column);
                return ReadUtf8(text, sqlite3_column_bytes(_handle, column));
            }

            public long Integer(int column) => sqlite3_column_int64(_handle, column);

            public byte[] Blob(int column)
            {
                IntPtr data = sqlite3_column_blob(_handle, column);
                int length = sqlite3_column_bytes(_handle, column);
                if (length == 0) return Array.Empty<byte>();
                var bytes = new byte[length];
                Marshal.Copy(data, bytes, 0, length);
                return bytes;
            }

            public void Dispose() => sqlite3_finalize(_handle);
        }

        [DllImport(Library, CallingConvention = NativeConvention, ExactSpelling = true)]
        private static extern int sqlite3_open_v2(byte[] name, out IntPtr database, int flags, IntPtr vfs);
        [DllImport(Library, CallingConvention = NativeConvention, ExactSpelling = true)]
        private static extern int sqlite3_close(IntPtr database);
        [DllImport(Library, CallingConvention = NativeConvention, ExactSpelling = true)]
        private static extern IntPtr sqlite3_errmsg(IntPtr database);
        [DllImport(Library, CallingConvention = NativeConvention, ExactSpelling = true)]
        private static extern int sqlite3_busy_timeout(IntPtr database, int milliseconds);
        [DllImport(Library, CallingConvention = NativeConvention, ExactSpelling = true)]
        private static extern int sqlite3_prepare_v2(IntPtr database, byte[] sql, int length, out IntPtr statement, IntPtr tail);
        [DllImport(Library, CallingConvention = NativeConvention, ExactSpelling = true)]
        private static extern int sqlite3_bind_text(IntPtr statement, int index, byte[] value, int length, IntPtr destructor);
        [DllImport(Library, CallingConvention = NativeConvention, ExactSpelling = true)]
        private static extern int sqlite3_bind_int64(IntPtr statement, int index, long value);
        [DllImport(Library, CallingConvention = NativeConvention, ExactSpelling = true)]
        private static extern int sqlite3_step(IntPtr statement);
        [DllImport(Library, CallingConvention = NativeConvention, ExactSpelling = true)]
        private static extern int sqlite3_finalize(IntPtr statement);
        [DllImport(Library, CallingConvention = NativeConvention, ExactSpelling = true)]
        private static extern int sqlite3_changes(IntPtr database);
        [DllImport(Library, CallingConvention = NativeConvention, ExactSpelling = true)]
        private static extern IntPtr sqlite3_column_text(IntPtr statement, int index);
        [DllImport(Library, CallingConvention = NativeConvention, ExactSpelling = true)]
        private static extern int sqlite3_column_bytes(IntPtr statement, int index);
        [DllImport(Library, CallingConvention = NativeConvention, ExactSpelling = true)]
        private static extern long sqlite3_column_int64(IntPtr statement, int index);

        [DllImport(Library, CallingConvention = NativeConvention, ExactSpelling = true)]
        private static extern int sqlite3_key(IntPtr database, byte[] key, int length);
        [DllImport(Library, CallingConvention = NativeConvention, ExactSpelling = true)]
        private static extern int sqlite3_bind_blob(IntPtr statement, int index, byte[] value, int length, IntPtr destructor);
        [DllImport(Library, CallingConvention = NativeConvention, ExactSpelling = true)]
        private static extern int sqlite3_bind_zeroblob(IntPtr statement, int index, int length);
        [DllImport(Library, CallingConvention = NativeConvention, ExactSpelling = true)]
        private static extern IntPtr sqlite3_column_blob(IntPtr statement, int index);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, EntryPoint = "LoadLibraryExW", ExactSpelling = true, SetLastError = true)]
        private static extern IntPtr LoadLibraryEx(string path, IntPtr file, uint flags);
    }
}

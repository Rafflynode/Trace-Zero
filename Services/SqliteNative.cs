using System.Runtime.InteropServices;
using System.Text;

namespace LNX.Services;

internal static class SqliteNative
{
    private const int SQLITE_OK = 0;
    private const int SQLITE_OPEN_READWRITE = 0x00000002;

    [DllImport("winsqlite3.dll", CallingConvention = CallingConvention.Cdecl)]
    private static extern int sqlite3_open_v2(byte[] filename, out IntPtr ppDb, int flags, IntPtr zVfs);

    [DllImport("winsqlite3.dll", CallingConvention = CallingConvention.Cdecl)]
    private static extern int sqlite3_exec(IntPtr db, byte[] sql, IntPtr callback, IntPtr arg, out IntPtr errMsg);

    [DllImport("winsqlite3.dll", CallingConvention = CallingConvention.Cdecl)]
    private static extern int sqlite3_busy_timeout(IntPtr db, int ms);

    [DllImport("winsqlite3.dll", CallingConvention = CallingConvention.Cdecl)]
    private static extern int sqlite3_close_v2(IntPtr db);

    [DllImport("winsqlite3.dll", CallingConvention = CallingConvention.Cdecl)]
    private static extern void sqlite3_free(IntPtr ptr);

    public static (bool Ok, string Error) ExecuteStatements(string dbPath, IEnumerable<string> sqlStatements)
    {
        IntPtr db = IntPtr.Zero;
        try
        {
            byte[] pathBytes = Encoding.UTF8.GetBytes(dbPath + "\0");
            int rc = sqlite3_open_v2(pathBytes, out db, SQLITE_OPEN_READWRITE, IntPtr.Zero);
            if (rc != SQLITE_OK || db == IntPtr.Zero)
                return (false, $"sqlite3_open_v2 failed (code {rc})");

            sqlite3_busy_timeout(db, 1500);

            foreach (string sql in sqlStatements)
            {
                byte[] sqlBytes = Encoding.UTF8.GetBytes(sql + "\0");
                int execRc = sqlite3_exec(db, sqlBytes, IntPtr.Zero, IntPtr.Zero, out IntPtr errPtr);
                string? errText = null;
                if (errPtr != IntPtr.Zero)
                {
                    errText = Marshal.PtrToStringUTF8(errPtr);
                    sqlite3_free(errPtr);
                }

                if (execRc != SQLITE_OK)
                    return (false, errText ?? $"sqlite3_exec failed (code {execRc})");
            }

            return (true, string.Empty);
        }
        catch (Exception ex)
        {
            return (false, ex.Message);
        }
        finally
        {
            if (db != IntPtr.Zero)
                sqlite3_close_v2(db);
        }
    }
}

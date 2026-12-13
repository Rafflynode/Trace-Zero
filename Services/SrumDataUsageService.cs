using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using LNX.Models;

namespace LNX.Services;

public static class SrumDataUsageService
{
    private const string NetworkUsageTableName = "{973F5D5C-1D90-4944-BE8E-24B94231D593}";
    private const string IdMapTableName = "SruDbIdMapTable";

    private const int JET_errSuccess = 0;
    private const int JET_errNoCurrentRecord = -1603;
    private const uint JET_paramRecovery = 34;
    private const uint JET_paramCircularLog = 17;
    private const uint JET_bitDbReadOnly = 0x00000001;
    private const uint JET_bitTableReadOnly = 0x00000004;
    private const uint JET_bitTableUpdatable = 0x00000002;
    private const int JET_MoveFirst = -2147483648;
    private const int JET_MoveNext = 1;

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct JET_COLUMNDEF
    {
        public uint cbStruct;
        public uint columnid;
        public uint coltyp;
        public ushort wCountry;
        public ushort langid;
        public ushort cp;
        public ushort wCollate;
        public uint cbMax;
        public uint grbit;
    }

    [DllImport("esent.dll", CharSet = CharSet.Unicode)]
    private static extern int JetCreateInstanceW(out IntPtr instance, string szInstanceName);

    [DllImport("esent.dll", CharSet = CharSet.Unicode)]
    private static extern int JetSetSystemParameterW(
        ref IntPtr instance, IntPtr sesid, uint paramid, IntPtr lParam, string? szParam);

    [DllImport("esent.dll")]
    private static extern int JetInit(ref IntPtr instance);

    [DllImport("esent.dll")]
    private static extern int JetTerm(IntPtr instance);

    [DllImport("esent.dll", CharSet = CharSet.Unicode)]
    private static extern int JetBeginSessionW(
        IntPtr instance, out IntPtr sesid, string? szUserName, string? szPassword);

    [DllImport("esent.dll")]
    private static extern int JetEndSession(IntPtr sesid, uint grbit);

    [DllImport("esent.dll", CharSet = CharSet.Unicode)]
    private static extern int JetAttachDatabaseW(IntPtr sesid, string szFilename, uint grbit);

    [DllImport("esent.dll", CharSet = CharSet.Unicode)]
    private static extern int JetDetachDatabaseW(IntPtr sesid, string? szFilename);

    [DllImport("esent.dll", CharSet = CharSet.Unicode)]
    private static extern int JetOpenDatabaseW(
        IntPtr sesid, string szFilename, string? szConnect, out uint dbid, uint grbit);

    [DllImport("esent.dll")]
    private static extern int JetCloseDatabase(IntPtr sesid, uint dbid, uint grbit);

    [DllImport("esent.dll", CharSet = CharSet.Unicode)]
    private static extern int JetOpenTableW(
        IntPtr sesid, uint dbid, string szTableName, byte[]? pvParameters, uint cbParameters, uint grbit, out IntPtr tableid);

    [DllImport("esent.dll")]
    private static extern int JetCloseTable(IntPtr sesid, IntPtr tableid);

    [DllImport("esent.dll", CharSet = CharSet.Unicode)]
    private static extern int JetGetTableColumnInfoW(
        IntPtr sesid, IntPtr tableid, string szColumnName, ref JET_COLUMNDEF pcolumndef, uint cbMax, uint InfoLevel);

    [DllImport("esent.dll")]
    private static extern int JetMove(IntPtr sesid, IntPtr tableid, int cRow, uint grbit);

    [DllImport("esent.dll")]
    private static extern int JetRetrieveColumn(
        IntPtr sesid, IntPtr tableid, uint columnid, byte[]? pvData, uint cbData,
        out uint pcbActual, uint grbit, IntPtr pretinfo);

    [DllImport("esent.dll")]
    private static extern int JetDelete(IntPtr sesid, IntPtr tableid);

    public static (List<DataUsageAppItem> Items, string StatusMessage) LoadApps()
    {
        if (!CleanerService.IsAdministrator())
        {
            return ([], Loc.T(
                "Для чтения Data Usage (SRUDB.dat) нужны права администратора.",
                "Administrator privileges required to read Data Usage (SRUDB.dat)."));
        }

        string sruDbPath = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.Windows),
            "System32", "sru", "SRUDB.dat");

        if (!File.Exists(sruDbPath))
            return ([], Loc.T("Файл SRUDB.dat не найден.", "SRUDB.dat not found."));

        // Делаем временную копию для безопасного чтения (останавливаем dps на ~1 сек)
        string tempDir = Path.Combine(Path.GetTempPath(), "TraceZero_SRUM");
        string tempDb = Path.Combine(tempDir, "SRUDB.dat");

        try
        {
            Directory.CreateDirectory(tempDir);
            StopDpsAndWait();

            Exception? lastCopyEx = null;
            for (int attempt = 0; attempt < 5; attempt++)
            {
                try
                {
                    File.Copy(sruDbPath, tempDb, overwrite: true);
                    lastCopyEx = null;
                    break;
                }
                catch (IOException ex)
                {
                    lastCopyEx = ex;
                    Thread.Sleep(500);
                }
            }

            if (lastCopyEx != null)
            {
                // Fallback: копирование через встроенный в Windows esentutl /vss
                RunHidden("esentutl.exe", $"/y \"{sruDbPath}\" /vss /d \"{tempDb}\"", 15000);
                if (!File.Exists(tempDb))
                    return ([], lastCopyEx.Message);
            }
        }
        catch (Exception ex)
        {
            return ([], ex.Message);
        }
        finally
        {
            RunHidden("sc.exe", "start dps", 5000);
        }

        try
        {
            var (items, diag) = ReadFromEseDatabase(tempDb);
            string msg = items.Count > 0
                ? Loc.T($"Найдено приложений: {items.Count}", $"Apps found: {items.Count}")
                : Loc.T($"Найдено приложений: 0 ({diag})", $"Apps found: 0 ({diag})");
            return (items, msg);
        }
        catch (Exception ex)
        {
            return ([], ex.Message);
        }
        finally
        {
            try { Directory.Delete(tempDir, recursive: true); } catch { }
        }
    }

    public static (int DeletedRows, string Message) DeleteApps(IReadOnlyCollection<int> appIds)
    {
        if (!CleanerService.IsAdministrator())
            return (0, Loc.T("Нужны права администратора.", "Administrator privileges required."));

        if (appIds.Count == 0)
            return (0, Loc.T("Ничего не выбрано.", "Nothing selected."));

        string sruDbPath = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.Windows),
            "System32", "sru", "SRUDB.dat");

        if (!File.Exists(sruDbPath))
            return (0, Loc.T("Файл SRUDB.dat не найден.", "SRUDB.dat not found."));

        var idSet = new HashSet<int>(appIds);
        int deleted = 0;

        StopDpsAndWait();

        IntPtr instance = IntPtr.Zero;
        IntPtr sesid = IntPtr.Zero;
        uint dbid = 0;
        bool attached = false;

        try
        {
            CheckJet(JetCreateInstanceW(out instance, $"TZ_Del_{Guid.NewGuid():N}"));
            JetSetSystemParameterW(ref instance, IntPtr.Zero, JET_paramRecovery, IntPtr.Zero, "off");
            JetSetSystemParameterW(ref instance, IntPtr.Zero, JET_paramCircularLog, new IntPtr(1), null);
            CheckJet(JetInit(ref instance));
            CheckJet(JetBeginSessionW(instance, out sesid, null, null));
            CheckJet(JetAttachDatabaseW(sesid, sruDbPath, 0));
            attached = true;
            CheckJet(JetOpenDatabaseW(sesid, sruDbPath, null, out dbid, 0));

            var candidateTables = GetCandidateTables(sesid, dbid);
            foreach (string tableName in candidateTables)
            {
                if (JetOpenTableW(sesid, dbid, tableName, null, 0, JET_bitTableUpdatable, out IntPtr tableid) != JET_errSuccess)
                    continue;

                try
                {
                    if (TryGetColumnId(sesid, tableid, "AppId", out uint colAppId) &&
                        TryGetColumnId(sesid, tableid, "BytesSent", out _) &&
                        TryGetColumnId(sesid, tableid, "BytesRecvd", out _))
                    {
                        byte[] buf = new byte[4];
                        int rc = JetMove(sesid, tableid, JET_MoveFirst, 0);
                        while (rc == JET_errSuccess)
                        {
                            if (JetRetrieveColumn(sesid, tableid, colAppId, buf, 4, out uint actual, 0, IntPtr.Zero) == JET_errSuccess && actual == 4)
                            {
                                int appId = BitConverter.ToInt32(buf, 0);
                                if (idSet.Contains(appId) && JetDelete(sesid, tableid) == JET_errSuccess)
                                    deleted++;
                            }
                            rc = JetMove(sesid, tableid, JET_MoveNext, 0);
                        }
                    }
                }
                finally
                {
                    JetCloseTable(sesid, tableid);
                }
            }

            return (deleted, Loc.T($"Удалено записей трафика: {deleted}", $"Deleted usage records: {deleted}"));
        }
        catch (Exception ex)
        {
            return (deleted, ex.Message);
        }
        finally
        {
            if (dbid != 0 && sesid != IntPtr.Zero) JetCloseDatabase(sesid, dbid, 0);
            if (attached && sesid != IntPtr.Zero) JetDetachDatabaseW(sesid, sruDbPath);
            if (sesid != IntPtr.Zero) JetEndSession(sesid, 0);
            if (instance != IntPtr.Zero) JetTerm(instance);

            RunHidden("sc.exe", "start dps", 5000);
        }
    }

    private static (List<DataUsageAppItem> Items, string Diag) ReadFromEseDatabase(string dbPath)
    {
        var appNames = new Dictionary<int, string>();
        var usageByApp = new Dictionary<int, (long Sent, long Recv)>();
        int mapRows = 0;
        int netRows = 0;
        int netOpenRc = -1;
        bool colsOk = false;

        IntPtr instance = IntPtr.Zero;
        IntPtr sesid = IntPtr.Zero;
        uint dbid = 0;
        bool attached = false;

        try
        {
            CheckJet(JetCreateInstanceW(out instance, $"TZ_Read_{Guid.NewGuid():N}"));
            JetSetSystemParameterW(ref instance, IntPtr.Zero, JET_paramRecovery, IntPtr.Zero, "off");
            CheckJet(JetInit(ref instance));
            CheckJet(JetBeginSessionW(instance, out sesid, null, null));
            CheckJet(JetAttachDatabaseW(sesid, dbPath, JET_bitDbReadOnly));
            attached = true;
            CheckJet(JetOpenDatabaseW(sesid, dbPath, null, out dbid, JET_bitDbReadOnly));

            // 1. Читаем SruDbIdMapTable
            if (JetOpenTableW(sesid, dbid, IdMapTableName, null, 0, JET_bitTableReadOnly, out IntPtr mapTable) == JET_errSuccess)
            {
                try
                {
                    if (TryGetColumnId(sesid, mapTable, "IdIndex", out uint colIdx) &&
                        TryGetColumnId(sesid, mapTable, "IdType", out uint colType) &&
                        TryGetColumnId(sesid, mapTable, "IdBlob", out uint colBlob))
                    {
                        byte[] intBuf = new byte[4];
                        byte[] typeBuf = new byte[1];
                        byte[] blobBuf = new byte[4096];

                        int rc = JetMove(sesid, mapTable, JET_MoveFirst, 0);
                        while (rc == JET_errSuccess)
                        {
                            mapRows++;
                            if (JetRetrieveColumn(sesid, mapTable, colIdx, intBuf, 4, out uint a1, 0, IntPtr.Zero) == JET_errSuccess && a1 == 4 &&
                                JetRetrieveColumn(sesid, mapTable, colType, typeBuf, 1, out uint a2, 0, IntPtr.Zero) == JET_errSuccess && a2 == 1 &&
                                (typeBuf[0] == 0 || typeBuf[0] == 1 || typeBuf[0] == 2))
                            {
                                int id = BitConverter.ToInt32(intBuf, 0);
                                int blobRc = JetRetrieveColumn(sesid, mapTable, colBlob, blobBuf, (uint)blobBuf.Length, out uint blobLen, 0, IntPtr.Zero);
                                if ((blobRc == JET_errSuccess || blobRc == 1006) && blobLen >= 2)
                                {
                                    int bytesToDecode = (int)Math.Min(blobLen, (uint)blobBuf.Length);
                                    string raw = Encoding.Unicode.GetString(blobBuf, 0, bytesToDecode).TrimEnd('\0').Trim();
                                    if (!string.IsNullOrWhiteSpace(raw))
                                        appNames[id] = raw;
                                }
                            }

                            rc = JetMove(sesid, mapTable, JET_MoveNext, 0);
                        }
                    }
                }
                finally
                {
                    JetCloseTable(sesid, mapTable);
                }
            }

            var candidateTables = GetCandidateTables(sesid, dbid);
            int matchedTables = 0;

            // 2. Читаем все таблицы с колонками AppId, BytesSent, BytesRecvd
            foreach (string tableName in candidateTables)
            {
                int rcOpen = JetOpenTableW(sesid, dbid, tableName, null, 0, JET_bitTableReadOnly, out IntPtr netTable);
                if (rcOpen != JET_errSuccess)
                {
                    if (netOpenRc == -1) netOpenRc = rcOpen;
                    continue;
                }

                try
                {
                    uint colAppId = 0, colSent = 0, colRecv = 0;
                    bool hasCols = TryGetColumnId(sesid, netTable, "AppId", out colAppId) &&
                                   TryGetColumnId(sesid, netTable, "BytesSent", out colSent) &&
                                   TryGetColumnId(sesid, netTable, "BytesRecvd", out colRecv);

                    if (!hasCols)
                        continue;

                    netOpenRc = JET_errSuccess;
                    colsOk = true;
                    matchedTables++;

                    byte[] intBuf = new byte[4];
                    byte[] longBuf = new byte[8];

                    int rc = JetMove(sesid, netTable, JET_MoveFirst, 0);
                    while (rc == JET_errSuccess)
                    {
                        netRows++;
                        if (JetRetrieveColumn(sesid, netTable, colAppId, intBuf, 4, out uint a1, 0, IntPtr.Zero) == JET_errSuccess && a1 == 4)
                        {
                            int appId = BitConverter.ToInt32(intBuf, 0);
                            long sent = 0;
                            long recv = 0;

                            if (JetRetrieveColumn(sesid, netTable, colSent, longBuf, 8, out uint a2, 0, IntPtr.Zero) == JET_errSuccess)
                                sent = a2 == 8 ? BitConverter.ToInt64(longBuf, 0) : (a2 == 4 ? BitConverter.ToUInt32(longBuf, 0) : 0);
                            if (JetRetrieveColumn(sesid, netTable, colRecv, longBuf, 8, out uint a3, 0, IntPtr.Zero) == JET_errSuccess)
                                recv = a3 == 8 ? BitConverter.ToInt64(longBuf, 0) : (a3 == 4 ? BitConverter.ToUInt32(longBuf, 0) : 0);

                            if (usageByApp.TryGetValue(appId, out var cur))
                                usageByApp[appId] = (cur.Sent + sent, cur.Recv + recv);
                            else
                                usageByApp[appId] = (sent, recv);
                        }

                        rc = JetMove(sesid, netTable, JET_MoveNext, 0);
                    }
                }
                finally
                {
                    JetCloseTable(sesid, netTable);
                }
            }
        }
        finally
        {
            if (dbid != 0 && sesid != IntPtr.Zero) JetCloseDatabase(sesid, dbid, 0);
            if (attached && sesid != IntPtr.Zero) JetDetachDatabaseW(sesid, dbPath);
            if (sesid != IntPtr.Zero) JetEndSession(sesid, 0);
            if (instance != IntPtr.Zero) JetTerm(instance);
        }

        var result = new List<DataUsageAppItem>();
        foreach (var (appId, (sent, recv)) in usageByApp)
        {
            if (sent + recv <= 0) continue;
            string fullPath = appNames.TryGetValue(appId, out var raw) ? raw : $"AppId #{appId}";
            string shortName = Path.GetFileName(fullPath);
            if (string.IsNullOrWhiteSpace(shortName))
                shortName = fullPath;

            result.Add(new DataUsageAppItem
            {
                AppId = appId,
                AppName = shortName,
                FullPath = fullPath,
                BytesSent = sent,
                BytesReceived = recv
            });
        }

        string diag = $"MapRows={mapRows}, NetOpen={netOpenRc}, Cols={colsOk}, NetRows={netRows}, Apps={usageByApp.Count}";
        return (result.OrderByDescending(x => x.BytesSent + x.BytesReceived).ToList(), diag);
    }

    private static List<string> GetCandidateTables(IntPtr sesid, uint dbid)
    {
        var tables = new List<string>();

        if (JetOpenTableW(sesid, dbid, "MSysObjects", null, 0, JET_bitTableReadOnly, out IntPtr sysTable) == JET_errSuccess)
        {
            try
            {
                if (TryGetColumnId(sesid, sysTable, "Name", out uint colName) &&
                    TryGetColumnId(sesid, sysTable, "Type", out uint colType))
                {
                    byte[] nameBuf = new byte[512];
                    byte[] typeBuf = new byte[2];

                    int rc = JetMove(sesid, sysTable, JET_MoveFirst, 0);
                    while (rc == JET_errSuccess)
                    {
                        if (JetRetrieveColumn(sesid, sysTable, colType, typeBuf, 2, out uint tLen, 0, IntPtr.Zero) == JET_errSuccess && tLen == 2)
                        {
                            short objType = BitConverter.ToInt16(typeBuf, 0);
                            if (objType == 1) // JET_objtypTable
                            {
                                int nRc = JetRetrieveColumn(sesid, sysTable, colName, nameBuf, (uint)nameBuf.Length, out uint nLen, 0, IntPtr.Zero);
                                if ((nRc == JET_errSuccess || nRc == 1006) && nLen > 0)
                                {
                                    int bytes = (int)Math.Min(nLen, (uint)nameBuf.Length);
                                    string name = Encoding.ASCII.GetString(nameBuf, 0, bytes).TrimEnd('\0').Trim();
                                    if (!string.IsNullOrWhiteSpace(name) &&
                                        !name.StartsWith("MSys", StringComparison.OrdinalIgnoreCase) &&
                                        !name.Equals(IdMapTableName, StringComparison.OrdinalIgnoreCase))
                                    {
                                        tables.Add(name);
                                    }
                                }
                            }
                        }
                        rc = JetMove(sesid, sysTable, JET_MoveNext, 0);
                    }
                }
            }
            finally
            {
                JetCloseTable(sesid, sysTable);
            }
        }

        if (tables.Count == 0)
        {
            tables.Add(NetworkUsageTableName);
            tables.Add("{DD6636C4-8929-4683-974E-22C046A43763}");
        }

        return tables;
    }

    private static bool TryGetColumnId(IntPtr sesid, IntPtr tableid, string columnName, out uint columnId)
    {
        var def = new JET_COLUMNDEF { cbStruct = (uint)Marshal.SizeOf<JET_COLUMNDEF>() };
        int rc = JetGetTableColumnInfoW(sesid, tableid, columnName, ref def, def.cbStruct, 0);
        columnId = def.columnid;
        return rc == JET_errSuccess;
    }

    private static void CheckJet(int err)
    {
        if (err < JET_errSuccess && err != JET_errNoCurrentRecord)
            throw new InvalidOperationException($"ESE Jet error: {err}");
    }

    private static void StopDpsAndWait()
    {
        RunHidden("net.exe", "stop dps /y", 10000);
        RunHidden("sc.exe", "stop dps", 5000);

        for (int i = 0; i < 20; i++)
        {
            string status = RunHiddenOutput("sc.exe", "query dps", 3000);
            if (status.Contains("STOPPED", StringComparison.OrdinalIgnoreCase))
            {
                Thread.Sleep(300);
                return;
            }
            Thread.Sleep(350);
        }
    }

    private static string RunHiddenOutput(string fileName, string arguments, int timeoutMs)
    {
        try
        {
            using var proc = Process.Start(new ProcessStartInfo
            {
                FileName = fileName,
                Arguments = arguments,
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true
            });
            if (proc == null) return string.Empty;
            string output = proc.StandardOutput.ReadToEnd();
            proc.WaitForExit(timeoutMs);
            return output;
        }
        catch
        {
            return string.Empty;
        }
    }

    private static void RunHidden(string fileName, string arguments, int timeoutMs)
    {
        try
        {
            using var proc = Process.Start(new ProcessStartInfo
            {
                FileName = fileName,
                Arguments = arguments,
                UseShellExecute = false,
                CreateNoWindow = true
            });
            proc?.WaitForExit(timeoutMs);
        }
        catch
        {
        }
    }
}

using System.Runtime.InteropServices;

namespace SoundPrison.Pipeline;

public sealed class LibraryIndex : IDisposable
{
    private const int Done = 101;
    private IntPtr db;

    public LibraryIndex(string path)
    {
        int result = Open(path, out db);
        if (result != 0)
        {
            Dispose();
            throw new IOException($"Could not open the Windows SQLite job library ({result}).");
        }
        Execute("PRAGMA journal_mode=WAL");
        Execute("PRAGMA busy_timeout=3500");
        Execute("CREATE TABLE IF NOT EXISTS jobs (id TEXT PRIMARY KEY, status TEXT NOT NULL, video TEXT, details TEXT, updated TEXT NOT NULL)");
    }

    public void Set(string id, string status, string? video, string details)
    {
        const string statement = """
            INSERT INTO jobs(id, status, video, details, updated) VALUES (?1, ?2, ?3, ?4, ?5)
            ON CONFLICT(id) DO UPDATE SET status=excluded.status, video=excluded.video, details=excluded.details, updated=excluded.updated
            """;
        int code = Prepare(db, statement, -1, out var query, IntPtr.Zero);
        if (code != 0)
            throw Error(code);
        try
        {
            string?[] values = [id, status, video, details, DateTimeOffset.UtcNow.ToString("O")];
            for (int i = 0; i < values.Length; i++)
            {
                int bound = values[i] is { } value ? BindText(query, i + 1, value, -1, new IntPtr(-1)) : BindNull(query, i + 1);
                if (bound != 0)
                    throw Error(bound);
            }
            code = Step(query);
            if (code != Done)
                throw Error(code);
        }
        finally { Finalize(query); }
    }

    private void Execute(string statement)
    {
        int code = Exec(db, statement, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero);
        if (code != 0)
            throw Error(code);
    }

    private IOException Error(int code) => new($"SQLite error {code}: {Marshal.PtrToStringUTF8(ErrorMessage(db))}");

    public void Dispose()
    {
        if (db != IntPtr.Zero)
        {
            Close(db);
            db = IntPtr.Zero;
        }
    }

    [DllImport("winsqlite3", EntryPoint = "sqlite3_open")] private static extern int Open([MarshalAs(UnmanagedType.LPUTF8Str)] string path, out IntPtr database);
    [DllImport("winsqlite3", EntryPoint = "sqlite3_close")] private static extern int Close(IntPtr database);
    [DllImport("winsqlite3", EntryPoint = "sqlite3_exec")] private static extern int Exec(IntPtr database, [MarshalAs(UnmanagedType.LPUTF8Str)] string statement, IntPtr callback, IntPtr data, IntPtr error);
    [DllImport("winsqlite3", EntryPoint = "sqlite3_prepare_v2")] private static extern int Prepare(IntPtr database, [MarshalAs(UnmanagedType.LPUTF8Str)] string sql, int length, out IntPtr statement, IntPtr tail);
    [DllImport("winsqlite3", EntryPoint = "sqlite3_bind_text")] private static extern int BindText(IntPtr statement, int index, [MarshalAs(UnmanagedType.LPUTF8Str)] string value, int length, IntPtr destroy);
    [DllImport("winsqlite3", EntryPoint = "sqlite3_bind_null")] private static extern int BindNull(IntPtr statement, int index);
    [DllImport("winsqlite3", EntryPoint = "sqlite3_step")] private static extern int Step(IntPtr statement);
    [DllImport("winsqlite3", EntryPoint = "sqlite3_finalize")] private static extern int Finalize(IntPtr statement);
    [DllImport("winsqlite3", EntryPoint = "sqlite3_errmsg")] private static extern IntPtr ErrorMessage(IntPtr database);
}

using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;

namespace RepoStats.Tracer;

// Windows supplies this SQLite library. The tracer needs no additional plugin DLLs.
internal sealed class SqliteDatabase : IDisposable
{
    private const string Library = "winsqlite3.dll";
    private IntPtr handle;

    internal SqliteDatabase(string path)
    {
        int result = sqlite3_open(Utf8(path), out handle);
        try
        {
            Check(result);
            Check(sqlite3_busy_timeout(handle, 1000));
        }
        catch
        {
            Dispose();
            throw;
        }
    }

    internal void Execute(string sql)
    {
        Check(sqlite3_exec(handle, Utf8(sql), IntPtr.Zero, IntPtr.Zero, IntPtr.Zero));
    }

    internal void ExecuteResource(string filename)
    {
        using Stream stream = typeof(SqliteDatabase).Assembly.GetManifestResourceStream(filename)
            ?? throw new InvalidOperationException($"Missing SQLite resource: {filename}");
        using var reader = new StreamReader(stream);
        Execute(reader.ReadToEnd());
    }

    internal int SchemaVersion()
        => int.Parse(Scalar("PRAGMA user_version")!, System.Globalization.CultureInfo.InvariantCulture);

    internal string? Scalar(string sql)
    {
        string? value = null;
        RowCallback read = (context, count, values, columns) =>
        {
            value = Marshal.PtrToStringUTF8(Marshal.ReadIntPtr(values));
            return 0;
        };
        Check(sqlite3_exec(handle, Utf8(sql), Marshal.GetFunctionPointerForDelegate(read),
            IntPtr.Zero, IntPtr.Zero));
        GC.KeepAlive(read);
        return value;
    }

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate int RowCallback(IntPtr context, int count, IntPtr values, IntPtr columns);

    internal static string Literal(string? value)
    {
        // Hex literals preserve arbitrary UTF-8 without interpolating SQL syntax.
        return value == null
            ? "NULL"
            : $"CAST(X'{BitConverter.ToString(Encoding.UTF8.GetBytes(value)).Replace("-", "")}' AS TEXT)";
    }

    private void Check(int result)
    {
        if (result != 0)
        {
            string? message = handle == IntPtr.Zero ? null : Marshal.PtrToStringUTF8(sqlite3_errmsg(handle));
            throw new InvalidOperationException($"SQLite error {result}: {message}");
        }
    }

    private static byte[] Utf8(string value) => Encoding.UTF8.GetBytes(value + "\0");

    public void Dispose()
    {
        if (handle == IntPtr.Zero)
            return;

        sqlite3_close(handle);
        handle = IntPtr.Zero;
    }

    [DllImport(Library, CallingConvention = CallingConvention.Cdecl)]
    private static extern int sqlite3_open(byte[] filename, out IntPtr database);

    [DllImport(Library, CallingConvention = CallingConvention.Cdecl)]
    private static extern int sqlite3_busy_timeout(IntPtr database, int milliseconds);

    [DllImport(Library, CallingConvention = CallingConvention.Cdecl)]
    private static extern int sqlite3_exec(IntPtr database, byte[] sql, IntPtr callback, IntPtr context, IntPtr error);

    [DllImport(Library, CallingConvention = CallingConvention.Cdecl)]
    private static extern IntPtr sqlite3_errmsg(IntPtr database);

    [DllImport(Library, CallingConvention = CallingConvention.Cdecl)]
    private static extern int sqlite3_close(IntPtr database);
}

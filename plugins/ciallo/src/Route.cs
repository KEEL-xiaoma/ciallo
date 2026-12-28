using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Web.Script.Serialization;

namespace Ciallo
{
    // UI schedules at most one probe at a time. Check stamps cheaply between
    // confirmations; a foreground change always forces a fresh database read.
    internal sealed class RouteProbe
    {
        private readonly string file;
        private DateTime dbTime, walTime, next;
        private int hostVersion = -1;
        private string last;

        internal RouteProbe(string home) { file = Path.Combine(home, ".codex-global-state.sqlite"); }
        internal string Check(int version)
        {
            DateTime now = DateTime.UtcNow;
            var db = File.GetLastWriteTimeUtc(file);
            var wal = File.GetLastWriteTimeUtc(file + "-wal");
            if (version != hostVersion || db != dbTime || wal != walTime || now >= next)
            {
                last = DesktopRoute.Read(file);
                hostVersion = version;
                dbTime = db;
                walTime = wal;
                next = now.AddMilliseconds(last == null ? 240 : 800);
            }
            return last;
        }
    }

    // Read only the desktop's saved navigation target. Never infer selection
    // from activity, the list of open tabs, a window title or a submitted prompt.
    internal static class DesktopRoute
    {
        private const int ReadOnly = 1, Row = 100, Done = 101;
        private const string Sql = "SELECT value FROM settings WHERE key='desktop-last-route-v1' " +
            "AND scope GLOB 'electron-owner-atoms:*' LIMIT 2";
        private const string Library = "winsqlite3.dll";
        [DllImport(Library, ExactSpelling=true)]
        private static extern int sqlite3_open_v2(byte[] file, out IntPtr db, int flags, IntPtr vfs);
        [DllImport(Library, ExactSpelling=true, CharSet=CharSet.Unicode)]
        private static extern int sqlite3_prepare16_v2(IntPtr db, string sql, int length, out IntPtr stmt, IntPtr tail);
        [DllImport(Library, ExactSpelling=true)]
        private static extern int sqlite3_step(IntPtr stmt);
        [DllImport(Library, ExactSpelling=true)]
        private static extern int sqlite3_column_bytes16(IntPtr stmt, int column);
        [DllImport(Library, ExactSpelling=true)]
        private static extern IntPtr sqlite3_column_text16(IntPtr stmt, int column);
        [DllImport(Library, ExactSpelling=true)]
        private static extern int sqlite3_finalize(IntPtr stmt);
        [DllImport(Library, ExactSpelling=true)]
        private static extern int sqlite3_close(IntPtr db);

        internal static string Parse(string json)
        {
            if (String.IsNullOrEmpty(json) || json.Length > 8192) return null;
            try
            {
                var parser = new JavaScriptSerializer { MaxJsonLength = 8192, RecursionLimit = 8 };
                // The desktop has used both "/local/<uuid>" and
                // {"route":"/local/<uuid>"}. Accept only a top-level value.
                object target = parser.DeserializeObject(json);
                var properties = target as IDictionary<string,object>;
                object route;
                string path = properties != null && properties.TryGetValue("route", out route)
                    ? route as string : target as string;
                const string prefix = "/local/";
                Guid id;
                if (path != null && path.Length == prefix.Length + 36 &&
                    path.StartsWith(prefix, StringComparison.Ordinal) &&
                    Guid.TryParseExact(path.Substring(prefix.Length), "D", out id) && id != Guid.Empty)
                    return id.ToString();
            }
            catch (ArgumentException) { }
            catch (InvalidOperationException) { }
            return null;
        }

        internal static string Read(string file)
        {
            if (!File.Exists(file)) return null;
            IntPtr db = IntPtr.Zero, stmt = IntPtr.Zero;
            string json;
            try
            {
                if (sqlite3_open_v2(Encoding.UTF8.GetBytes(file + "\0"), out db, ReadOnly, IntPtr.Zero) != 0 ||
                    sqlite3_prepare16_v2(db, Sql, -1, out stmt, IntPtr.Zero) != 0 ||
                    sqlite3_step(stmt) != Row) return null;
                int bytes = sqlite3_column_bytes16(stmt, 0);
                if (bytes <= 0 || bytes > 16384) return null;
                json = Marshal.PtrToStringUni(sqlite3_column_text16(stmt, 0), bytes / 2);
                // Multiple profiles are ambiguous. Don't pick a row arbitrarily.
                if (sqlite3_step(stmt) != Done) return null;
            }
            catch (DllNotFoundException) { return null; }
            catch (EntryPointNotFoundException) { return null; }
            finally
            {
                if (stmt != IntPtr.Zero) sqlite3_finalize(stmt);
                if (db != IntPtr.Zero) sqlite3_close(db);
            }
            return Parse(json);
        }
    }
}

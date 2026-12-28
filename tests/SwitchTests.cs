using System;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using Ciallo;
using Reader = Ciallo.Monitor;

internal static class SwitchTests
{
    private static int checks;
    private static readonly Encoding Utf8 = new UTF8Encoding(false);
    private static void Check(bool ok, string name)
    {
        if (!ok) throw new Exception("Failed: " + name);
        checks++;
    }
    private static void Await(Func<bool> ok, string name)
    {
        var timer = Stopwatch.StartNew();
        while (!ok() && timer.ElapsedMilliseconds < 4500) Thread.Sleep(10);
        Check(ok(), name);
    }

    [DllImport("winsqlite3.dll", ExactSpelling=true, CharSet=CharSet.Unicode)]
    private static extern int sqlite3_open16(string path, out IntPtr db);
    [DllImport("winsqlite3.dll", ExactSpelling=true)]
    private static extern int sqlite3_exec(IntPtr db, byte[] sql, IntPtr callback, IntPtr data, IntPtr error);
    [DllImport("winsqlite3.dll", ExactSpelling=true)]
    private static extern int sqlite3_close(IntPtr db);
    private static void Fixture(string path, string sql)
    {
        IntPtr db;
        if (sqlite3_open16(path, out db) != 0) throw new Exception("Test database");
        try
        {
            if (sqlite3_exec(db, Utf8.GetBytes("PRAGMA journal_mode=MEMORY;"+sql+"\0"), IntPtr.Zero, IntPtr.Zero, IntPtr.Zero) != 0)
                throw new Exception("Test SQL");
        }
        finally { sqlite3_close(db); }
    }

    private static string Header(string id)
    {
        return "{\"type\":\"session_meta\",\"payload\":{\"id\":\"" + id +
            "\",\"originator\":\"codex_work_desktop\",\"source\":\"vscode\"}}\n";
    }
    private static string Start(string id)
    {
        return "{\"timestamp\":\"2026-12-12T12:00:00Z\",\"type\":\"event_msg\",\"payload\":{\"type\":\"task_started\",\"turn_id\":\"" + id + "\"}}\n";
    }
    private static string Usage(int n)
    {
        return "{\"timestamp\":\"2026-12-12T12:00:02Z\",\"type\":\"event_msg\",\"payload\":{\"type\":\"token_count\"," +
            "\"info\":{\"last_token_usage\":{\"input_tokens\":" + n + ",\"output_tokens\":1}}}}\n";
    }
    private static bool Shows(Snapshot s, string id, long n)
    {
        return s.Ready && s.Session.Id == id && s.Data.Turn.input_tokens == n;
    }
    private static string Json(string id) { return "{\"route\":\"/local/" + id + "\"}"; }
    private static string RouteString(string id) { return "\"/local/" + id + "\""; }

    public static void Main()
    {
        string home = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "切换-" + Guid.NewGuid().ToString("N"));
        string dir = Directory.CreateDirectory(Path.Combine(home,"sessions","2026","12","12")).FullName;
        string db = Path.Combine(home, ".codex-global-state.sqlite");
        string a = Guid.NewGuid().ToString(), b = Guid.NewGuid().ToString(), c = Guid.NewGuid().ToString();
        string first = Path.Combine(dir,"rollout-"+a+".jsonl");
        string second = Path.Combine(dir,"rollout-"+b+".jsonl");
        string third = Path.Combine(dir,"rollout-"+c+".jsonl");
        {
            Check(DesktopRoute.Parse(Json(a.ToUpperInvariant())) == a, "canonical route");
            Check(DesktopRoute.Parse(RouteString(a.ToUpperInvariant())) == a, "desktop top-level JSON string");
            Check(DesktopRoute.Parse("  " + RouteString(b) + "\r\n") == b, "whitespace around saved string");
            foreach (string bad in new[] { RouteString(a+"/other"), RouteString(Guid.Empty.ToString()),
                "/local/"+a, RouteString(a).Replace("/local/","/cloud/"), "["+RouteString(a)+"]",
                "{\"route\":["+RouteString(a)+"]}", "{\"route\":false}", RouteString("../"+b) })
                Check(DesktopRoute.Parse(bad) == null, "invalid route string or type");
            foreach (string bad in new[] { null, "{", "{}", "null", "[]", Json(a+"/other"), Json("../"+b),
                Json(Guid.Empty.ToString()), Json(""), Json(a).Replace("/local/","/cloud/"),
                "{\"row\":"+Json(c)+"}", new string('x',8193) })
                Check(DesktopRoute.Parse(bad) == null, "untrusted or unsupported route");
            var probe = new RouteProbe(home);
            Check(probe.Check(0) == null && !File.Exists(db), "missing database never created");
            Fixture(db,"CREATE TABLE settings(scope TEXT, key TEXT, value TEXT, PRIMARY KEY(scope,key));"+
                "INSERT INTO settings VALUES('electron-owner-atoms:test','desktop-last-route-v1','"+Json(a)+"');"+
                "INSERT INTO settings VALUES('unrelated','desktop-last-route-v1','"+Json(b)+"');");
            var stamp = File.GetLastWriteTimeUtc(db);
            Check(probe.Check(1) == a && File.GetLastWriteTimeUtc(db)==stamp, "read-only Unicode route lookup");
            Fixture(db,"UPDATE settings SET value='"+RouteString(b)+"' WHERE scope='electron-owner-atoms:test';");
            Await(() => probe.Check(1) == b, "route changes from object to string without a prompt");
            Fixture(db,"UPDATE settings SET value='"+Json(c)+"' WHERE scope='electron-owner-atoms:test';");
            Await(() => probe.Check(1) == c, "route changed without a prompt");
            Fixture(db,"INSERT INTO settings VALUES('electron-owner-atoms:other','desktop-last-route-v1','"+Json(b)+"');");
            Check(probe.Check(2) == null, "multiple profiles must not guess");
            File.WriteAllText(first,Header(a)+Start("a")+Usage(111),Utf8);
            File.WriteAllText(third,Header(c)+Start("c")+Usage(333),Utf8);
            var stop = new Tail(first);
            Check(!stop.Poll(() => true) && stop.Data.Turn == null, "cancelled tail");
            using (var reader = new Reader(home))
            {
                Await(() => reader.Sessions.Count == 2, "new desktop origin supported");
                Check(!reader.Current.Ready && reader.Current.Selecting, "no recent-session fallback");
                reader.Follow(a);
                Await(() => Shows(reader.Current,a,111), "follow older selected dialogue");
                reader.Follow(b);
                Check(!reader.Current.Ready && reader.Current.Session == null && !reader.Current.Selecting, "synchronous clear");
                File.AppendAllText(third,Usage(10),Utf8);
                Thread.Sleep(750);
                Check(!reader.Current.Ready && reader.Current.Session == null, "background write cannot fill missing target");
                File.WriteAllText(second,Header(b)+Start("b"),Utf8);
                Await(() => reader.Current.Session != null && reader.Current.Session.Id == b, "late target");
                Check(!reader.Current.Ready && reader.Current.Data.Turn == null,"no invented counters");
                File.AppendAllText(second,Usage(222),Utf8);
                Await(() => Shows(reader.Current,b,222),"new target reports");
                File.AppendAllText(second,Start("next"),Utf8);
                Await(() => !reader.Current.Ready && reader.Current.Data.Running, "clear on new turn");
                Check(reader.Current.Data.Last == null && reader.Current.Data.Updated == null,"clear last request");
                File.AppendAllText(second,Usage(444),Utf8);
                Await(() => Shows(reader.Current,b,444),"first report of new turn");
                reader.Pin = a;
                Await(() => Shows(reader.Current,a,111), "manual pin");
                reader.Follow(c);
                File.AppendAllText(third,Usage(1),Utf8);
                Thread.Sleep(150);
                Check(Shows(reader.Current,a,111),"pin survives navigation");
                reader.Pin = null;
                Await(() => Shows(reader.Current,c,344),"unpin follows visible target");
                for (int i=0; i<60; i++) { reader.Follow(a); reader.Follow(b); reader.Follow(c); }
                Await(() => Shows(reader.Current,c,344), "rapid A/B/C switching");
                reader.Follow(null);
                Check(reader.Current.Selecting && !reader.Current.Ready && reader.Current.Session == null, "unknown clears immediately");
                reader.Follow(a);
                Await(() => Shows(reader.Current,a,111),"return after no selection");
                File.Move(first,first+".saved");
                Await(() => !reader.Current.Ready && reader.Current.Session == null,"unavailable target hidden");
                File.WriteAllText(first,Header(a)+Start("new")+Usage(555),Utf8);
                Await(() => Shows(reader.Current,a,555),"replaced target reloaded");
            }
        }
        Console.WriteLine("{0} route and switching checks passed.", checks);
    }
}

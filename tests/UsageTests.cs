using System;
using System.IO;
using System.Linq;
using System.Text;
using Ciallo;

internal static class UsageTests
{
    private static int checks;
    static void Assert(bool ok, string name)
    {
        if (!ok) throw new Exception("Failed: " + name);
        checks++;
    }
    static string Event(int s, string contents, string envelope = "event_msg")
    {
        return "{\"timestamp\":\"2026-06-18T13:00:" + s.ToString("00") + ".000Z\",\"type\":\"" + envelope +
            "\",\"payload\":{" + contents + "}}";
    }
    static string Counts(int input, int cached, int output)
    {
        return "{\"input_tokens\":" + input + (cached < 0 ? "" : ",\"cached_input_tokens\":" + cached) +
            ",\"output_tokens\":" + output + ",\"reasoning_output_tokens\":3,\"total_tokens\":" + (input + output) + "}";
    }
    static string Report(int time, string last, string all)
    {
        return Event(time, "\"type\":\"token_count\",\"info\":{\"last_token_usage\":" + last +
                     ",\"total_token_usage\":" + all + ",\"model_context_window\":2000}");
    }
    public static int Main(string[] args)
    {
        string small = Counts(100, 80, 30), big = Counts(900, 90, 20), total = Counts(1000, 170, 50);
        string start = Event(0, "\"type\":\"task_started\",\"turn_id\":\"1\"");
        var m = new Meter();
        m.Feed(start);
        m.Feed(Event(2, "\"type\":\"function_call\"", "response_item"));
        m.Feed(Event(15, "\"type\":\"function_call_output\"", "response_item"));
        m.Feed(Report(15, small, small));
        Assert(m.Steps == 1 && m.Speed == 15 && m.Last.Hit == 80, "exclude tool duration");
        Assert(m.Context == 6.5 && m.Last.Miss == 20, "last usage only for context");
        m.Feed(Report(16, small, small));
        Assert(m.Steps == 1, "duplicate totals");
        m.Feed(Event(17, "\"type\":\"message\",\"role\":\"assistant\"", "response_item"));
        m.Feed(Report(17, big, total));
        Assert(m.Last.Hit == 10 && m.Turn.Hit == 17 && m.Total.Hit == 17, "weighted turn ratio");
        Assert(m.Turn.output_tokens == 50 && m.Turn.reasoning_output_tokens == 6 && m.TurnSpeed == 12.5,
            "reasoning not double-counted and time-weighted speed");
        m.Feed(Event(18, "\"type\":\"task_complete\",\"duration_ms\":18000,\"time_to_first_token_ms\":612"));
        Assert(!m.Running && m.FirstMs == 612 && m.ElapsedMs == 18000, "turn timing");
        m.Feed(Event(19, "\"type\":\"task_started\",\"turn_id\":\"2\""));
        Assert(m.Turn == null && m.Total.Hit == 17 && !m.FirstMs.HasValue && m.Steps == 0, "separate turns");
        m.Feed(Report(20, big, total).Replace("\"type\":\"token_count\"", "\"type\":\"token_count\",\"turn_id\":\"1\""));
        Assert(m.Turn == null && m.Last == null && m.Updated == null, "ignore a late previous turn report");
        m.Feed(Report(20, big, total));
        Assert(m.Turn == null, "stale counters on turn boundary");
        m.Feed(Report(21, Counts(0, 0, 0), "null"));
        Assert(m.Turn.Hit == null && m.Speed == null, "no fake zero rate");
        m.Feed(Report(22, Counts(20, -1, 2), "null"));
        Assert(m.Last.Hit == null && m.Turn.Hit == null, "missing reported cache");
        m.Feed(Report(23, Counts(10, 12, 1), "null"));
        Assert(m.Last.Hit == null && m.Last.Miss == null, "invalid counters");
        m.Feed(Event(24, "\"type\":\"turn_aborted\""));
        Assert(m.Aborted && !m.Running, "abort");
        m.Feed(Event(25, "\"type\":\"token_count\",\"info\":null,\"rate_limits\":{\"primary\":{\"used_percent\":40}}"));
        Assert(m.Quota.primary.used_percent == 40 && m.Steps == 3, "quota-only event");
        m.Feed(Report(26, Counts(999, 99, 99), total).Replace("\"event_msg\"", "\"response_item\""));
        m.Feed("{\"type\":\"event_msg\",\"payload\":{\"type\":\"token_count\"");
        Assert(m.Steps == 3, "ignore non-events and incomplete lines");
        Assert(Fmt.Percent(null) == "—" && Fmt.Percent(0) == "0%" && Fmt.Percent(99.999) == ">99.9%", "format cache");
        Assert(Fmt.Short(999999) == "1M" && Fmt.Count(1024) == "1,024", "format counts");
        var testRoot = Path.Combine(Path.GetTempPath(), "ciallo-tests-" + Guid.NewGuid().ToString("N"));
        var day = Directory.CreateDirectory(Path.Combine(testRoot,"sessions","2026","06","18"));
        var id = Guid.NewGuid().ToString();
        string path = Path.Combine(day.FullName,"rollout-2026-06-18T13-00-00-" + id + ".jsonl");
        string child = Path.Combine(day.FullName,"rollout-" + Guid.NewGuid() + ".jsonl");
        var utf8 = new UTF8Encoding(false);
        try
        {
            string header = "{\"type\":\"session_meta\",\"payload\":{\"originator\":\"Codex Desktop\",\"source\":\"vscode\"}}\n";
            File.WriteAllText(path, header + start + "\n" + Event(2,"\"type\":\"custom_tool_call\",\"input\":\"" +
                new string('x', 1200000) + "\"","response_item") + "\r\n" + Report(3, small, small), utf8);
            File.WriteAllText(child, header.Replace("\"vscode\"", "{\"subagent\":{}}"), utf8);
            var recent = new Library(testRoot).Recent(null);
            Assert(recent.Count == 1 && recent[0].Id == id, "skip subagents");
            var tail = new Tail(path);
            Assert(tail.Poll() && tail.Data.Last == null && !tail.Poll(), "partial line and no-op");
            File.AppendAllText(path, "\n", utf8);
            Assert(tail.Poll() && tail.Data.Steps == 1 && tail.Data.Speed == 15, "giant tool call and split end");
            File.AppendAllText(path, "{bad}\n" + Report(9, big, total) + "\n", utf8);
            Assert(tail.Poll() && tail.Data.Steps == 2 && tail.Data.Turn.Hit == 17, "incremental append");
            File.WriteAllText(path, start + "\n" + Report(1, small, small) + "\n", utf8);
            Assert(tail.Poll() && tail.Data.Steps == 1, "truncation");
            File.WriteAllText(path, "", utf8);
            Assert(tail.Poll() && tail.Data.Turn == null && !tail.Poll(), "truncate to empty invalidates usage");
        }
        finally { File.Delete(path); File.Delete(child); Directory.Delete(testRoot, true); }
        Console.WriteLine("{0} checks passed.", checks);
        if (args.Length > 0)
        {
            var recent = new Library(args[0]).Recent(Environment.GetEnvironmentVariable("CODEX_THREAD_ID"));
            Console.WriteLine("Desktop conversations found: {0}", recent.Count);
            var target = recent.FirstOrDefault(x => x.Id == Environment.GetEnvironmentVariable("CODEX_THREAD_ID"));
            if (target == null) throw new Exception("Current desktop session not recognized.");
            var t = new Tail(target.File);
            t.Poll();
            var d = t.Data;
            Assert(d.Last != null && d.Turn != null && d.Total != null, "live event decoding");
            Console.WriteLine("Active thread: {0} steps, last {1}, turn {2}, cumulative {3}, ctx {4}, speed {5}",
                d.Steps, Fmt.Percent(d.Last.Hit), Fmt.Percent(d.Turn.Hit), Fmt.Percent(d.Total.Hit),
                Fmt.Percent(d.Context), Fmt.Rate(d.TurnSpeed));
        }
        return 0;
    }
}

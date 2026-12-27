using System;
using System.Collections.Generic;
using System.Globalization;
using System.Web.Script.Serialization;

namespace Ciallo
{
    // Only fields needed by the meter are mapped. Never persist a transcript.
    public sealed class Tokens
    {
        public long? input_tokens, cached_input_tokens, cache_write_input_tokens;
        public long? output_tokens, reasoning_output_tokens, total_tokens;

        public double? Hit
        {
            get
            {
                if (!(input_tokens > 0 && cached_input_tokens >= 0 && cached_input_tokens <= input_tokens))
                    return null;
                return 100.0 * cached_input_tokens.Value / input_tokens.Value;
            }
        }

        public long? Miss
        {
            get { return cached_input_tokens <= input_tokens ? input_tokens - cached_input_tokens : null; }
        }

        public bool Valid
        {
            get
            {
                return (input_tokens.HasValue || output_tokens.HasValue) &&
                    !(input_tokens < 0 || cached_input_tokens < 0 || cache_write_input_tokens < 0 ||
                      output_tokens < 0 || reasoning_output_tokens < 0 || total_tokens < 0);
            }
        }

        public bool Same(Tokens b)
        {
            return b != null && input_tokens == b.input_tokens && output_tokens == b.output_tokens &&
                   total_tokens == b.total_tokens && cached_input_tokens == b.cached_input_tokens &&
                   cache_write_input_tokens == b.cache_write_input_tokens &&
                   reasoning_output_tokens == b.reasoning_output_tokens;
        }

        public static Tokens Add(Tokens a, Tokens b)
        {
            if (a == null) return b;
            // No guessing: a missing cache field in any step makes the aggregate unknown.
            return new Tokens {
                input_tokens = a.input_tokens + b.input_tokens,
                cached_input_tokens = a.cached_input_tokens + b.cached_input_tokens,
                cache_write_input_tokens = a.cache_write_input_tokens + b.cache_write_input_tokens,
                output_tokens = a.output_tokens + b.output_tokens,
                reasoning_output_tokens = a.reasoning_output_tokens + b.reasoning_output_tokens,
                total_tokens = a.total_tokens + b.total_tokens
            };
        }
    }

    public sealed class UsageInfo
    {
        public Tokens last_token_usage, total_token_usage;
        public long? model_context_window;
    }

    public sealed class Limit
    {
        public double? used_percent;
        public long? window_minutes;
    }

    public sealed class Limits { public Limit primary, secondary; }

    public sealed class Payload
    {
        public string type, role, turn_id;
        public long? duration_ms, time_to_first_token_ms, model_context_window;
        public UsageInfo info;
        public Limits rate_limits;
    }

    public sealed class Entry
    {
        public string timestamp, type;
        public Payload payload;
    }

    public sealed class Meter
    {
        public Meter Copy() { return (Meter)MemberwiseClone(); }
        public Tokens Last, Turn, Total;
        public long? Window, FirstMs, ElapsedMs;
        public int Steps;
        public DateTimeOffset? Started, Updated;
        public bool Running, Aborted;
        public Limits Quota;
        public double? Speed;
        private DateTimeOffset? stepStart, modelEnd;
        private double measuredSeconds;
        private long measuredTokens;
        private string turnId;
        private Tokens reported;
        private readonly JavaScriptSerializer parser = new JavaScriptSerializer { MaxJsonLength = 1048576, RecursionLimit = 32 };

        public double? TurnSpeed
        {
            get { return measuredSeconds > 0 ? (double?)(measuredTokens / measuredSeconds) : null; }
        }

        public double? Context
        {
            get
            {
                if (Last == null || !(Window > 0)) return null;
                var used = Last.total_tokens ?? (Last.input_tokens + Last.output_tokens);
                return used.HasValue ? (double?)(100.0 * used.Value / Window.Value) : null;
            }
        }

        public long? Duration(DateTimeOffset now)
        {
            if (Running && Started.HasValue) return Math.Max(0, (long)(now - Started.Value).TotalMilliseconds);
            return ElapsedMs;
        }

        public void Feed(string line)
        {
            if (String.IsNullOrEmpty(line) || line[0] != '{') return;
            // Skip tool results and message bodies before JSON decoding whenever possible.
            var prefix = line.Length > 512 ? line.Substring(0, 512) : line;
            if (prefix.IndexOf("\"event_msg\"", StringComparison.Ordinal) < 0 &&
                prefix.IndexOf("\"response_item\"", StringComparison.Ordinal) < 0) return;
            if (prefix.IndexOf("\"response_item\"", StringComparison.Ordinal) >= 0 &&
                !prefix.Contains("\"event_msg\"")) {
                // The writer puts type, id and role before the content. Keep only
                // the envelope for timing, including for multi-MB tool results.
                Timing(prefix);
                return;
            }
            if (!prefix.Contains("\"token_count\"") && !prefix.Contains("\"task_started\"") &&
                !prefix.Contains("\"task_complete\"") && !prefix.Contains("\"turn_aborted\"")) return;
            Entry e;
            try { e = parser.Deserialize<Entry>(line); }
            catch (ArgumentException) { return; }
            catch (InvalidOperationException) { return; }
            catch (FormatException) { return; }
            catch (OverflowException) { return; }
            if (e == null || e.type != "event_msg" || e.payload == null) return;
            var p = e.payload;
            DateTimeOffset time;
            if (!ParseTime(e.timestamp, out time)) return;
            switch (p.type)
            {
                case "task_started":
                    if (Running && turnId != null && turnId == p.turn_id) return;
                    Running = true;
                    Aborted = false;
                    turnId = p.turn_id;
                    Started = stepStart = time;
                    modelEnd = null;
                    FirstMs = ElapsedMs = null;
                    Last = Turn = null;
                    Updated = null;
                    Quota = null;
                    Speed = null;
                    measuredSeconds = 0;
                    measuredTokens = 0;
                    Steps = 0;
                    if (p.model_context_window > 0) Window = p.model_context_window;
                    break;
                case "task_complete":
                case "turn_aborted":
                    if (turnId != null && p.turn_id != null && turnId != p.turn_id) return;
                    Aborted = p.type == "turn_aborted";
                    FirstMs = p.time_to_first_token_ms;
                    ElapsedMs = p.duration_ms ?? Duration(time);
                    Running = false;
                    stepStart = modelEnd = null;
                    break;
                case "token_count":
                    if (turnId != null && p.turn_id != null && turnId != p.turn_id) return;
                    Update(p, time);
                    break;
            }
        }

        private static bool ParseTime(string s, out DateTimeOffset time)
        {
            return DateTimeOffset.TryParse(s, CultureInfo.InvariantCulture,
                DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out time);
        }

        private void Timing(string head)
        {
            if (!Running) return;
            string stamp = Field(head, "timestamp"), type = Field(head, "type");
            int i = head.IndexOf("\"payload\"", StringComparison.Ordinal);
            DateTimeOffset at;
            if (type != "response_item" || i < 0 || !ParseTime(stamp, out at)) return;
            string body = head.Substring(i + 9);
            string kind = Field(body, "type");
            if (kind == "function_call" || kind == "custom_tool_call" ||
                (kind == "message" && Field(body, "role") == "assistant"))
                modelEnd = at;
            else if ((kind == "function_call_output" || kind == "custom_tool_call_output") && modelEnd == null)
                stepStart = at;
        }

        internal static string Field(string head, string name)
        {
            int i = head.IndexOf("\"" + name + "\"", StringComparison.Ordinal);
            if (i < 0) return null;
            i = head.IndexOf(':', i + name.Length + 2);
            if (i < 0) return null;
            do { i++; } while (i < head.Length && Char.IsWhiteSpace(head[i]));
            if (i >= head.Length || head[i] != '"') return null;
            int end = head.IndexOf('"', i + 1);
            return end <= i + 1 ? null : head.Substring(i + 1, end - i - 1);
        }

        private void Update(Payload p, DateTimeOffset time)
        {
            if (p.rate_limits != null && (p.rate_limits.primary != null || p.rate_limits.secondary != null))
                Quota = p.rate_limits;
            var info = p.info;
            if (info == null) return;
            if (info.model_context_window > 0) Window = info.model_context_window;
            var last = info.last_token_usage;
            var all = info.total_token_usage;
            if (all != null && all.Valid) {
                if (all.Same(reported)) return; // rate-limit refresh, not a second model call
                Total = reported = all;
            } else {
                all = null;
            }
            if (last == null || !last.Valid) return;
            Last = last;
            Updated = time;
            if (all == null) Total = Tokens.Add(Total, last);
            Turn = Tokens.Add(Turn, last);
            Steps++;
            Speed = null;
            // A model interval ends at the submitted tool call / assistant message,
            // before waiting for a tool result. Prefill and transport are included.
            if (stepStart.HasValue && modelEnd.HasValue && modelEnd <= time && last.output_tokens > 0)
            {
                double seconds = (modelEnd.Value - stepStart.Value).TotalSeconds;
                if (seconds >= 0.1 && seconds <= 3600) {
                    Speed = last.output_tokens.Value / seconds;
                    measuredSeconds += seconds;
                    measuredTokens += last.output_tokens.Value;
                }
            }
            stepStart = time;
            modelEnd = null;
        }
    }

    public static class Fmt
    {
        private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
        public const string Empty = "—";
        public static string Count(long? value) { return value.HasValue ? value.Value.ToString("N0", Inv) : Empty; }
        public static string Short(long? value)
        {
            if (!value.HasValue) return Empty;
            long n = value.Value;
            if (n < 1000) return n.ToString(Inv);
            if (n < 999950) return (n / 1000d).ToString("0.#", Inv) + "k";
            return (n / 1000000d).ToString("0.##", Inv) + "M";
        }
        public static string Percent(double? value)
        {
            if (!value.HasValue) return Empty;
            if (value > 99.95 && value < 100) return ">99.9%";
            if (value > 0 && value < 0.05) return "<0.1%";
            return value.Value.ToString("0.#", Inv) + "%";
        }
        public static string Rate(double? value)
        {
            if (!value.HasValue) return Empty;
            return "≈" + value.Value.ToString("0.#", Inv) + " tok/s";
        }
        public static string Time(long? ms)
        {
            if (!ms.HasValue || ms < 0) return Empty;
            if (ms < 1000) return ms.Value.ToString(Inv) + " ms";
            if (ms < 60000) return (ms.Value / 1000d).ToString("0.#", Inv) + " s";
            var d = TimeSpan.FromMilliseconds(Math.Min(ms.Value, 3153600000000L));
            if (d.TotalHours >= 1) return (int)d.TotalHours + "h " + d.Minutes + "m";
            return d.Minutes + "m " + d.Seconds + "s";
        }
    }
}

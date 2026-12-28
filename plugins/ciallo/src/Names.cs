using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using System.Web.Script.Serialization;

namespace Ciallo
{
    // Only used by the decoder thread. Never treat an index record as proof
    // that a session exists, that it is selected, or that its usage is current.
    internal sealed class NameIndex
    {
        private const int MaxBytes = 8 * 1024 * 1024, MaxLine = 32 * 1024;
        private static readonly Encoding Utf8 = new UTF8Encoding(false, true);
        private readonly string file;
        private long length = -1;
        private DateTime stamp, nextProbe, nextRead;
        private List<Session> last;
        private Dictionary<string,string> names = new Dictionary<string,string>();

        internal NameIndex(string home) { file = Path.Combine(home, "session_index.jsonl"); }

        // A changed title must not mutate an already published frame. Retain
        // only names of the handful of sessions the picker actually contains.
        internal List<Session> Attach(List<Session> sessions)
        {
            DateTime now = DateTime.UtcNow;
            if (sessions == last && now < nextProbe) return sessions;
            nextProbe = now.AddMilliseconds(450);
            try
            {
                var info = new FileInfo(file);
                long size = !info.Exists || (info.Attributes & FileAttributes.ReparsePoint) != 0 ? 0 : info.Length;
                bool different = last == null || sessions.Count != last.Count;
                for (int i=0; !different && i<sessions.Count; i++)
                    different = sessions[i].Id != last[i].Id;
                if (different || size != length || info.LastWriteTimeUtc != stamp || now >= nextRead)
                {
                    names = size == 0 || sessions.Count == 0
                        ? new Dictionary<string,string>() : Read(sessions);
                    length = size;
                    stamp = info.LastWriteTimeUtc;
                    nextRead = now.AddSeconds(30);
                }
            }
            catch (Exception e)
            {
                if (e is OutOfMemoryException) throw;
                // Missing permissions or a writer's exclusive lock must never
                // turn a working usage display into a reader error.
                length = -1;
                names.Clear();
            }
            var result = sessions;
            for (int i=0; i<sessions.Count; i++)
            {
                var s = sessions[i];
                string name;
                names.TryGetValue(s.Id, out name);
                if (s.Name == name) continue;
                if (result == sessions) result = new List<Session>(sessions);
                result[i] = new Session { Id=s.Id, File=s.File, Modified=s.Modified, Name=name };
            }
            last = result;
            return result;
        }

        private Dictionary<string,string> Read(List<Session> sessions)
        {
            var wanted = new HashSet<string>();
            foreach (Session s in sessions) wanted.Add(s.Id);
            var result = new Dictionary<string,string>();
            var parser = new JavaScriptSerializer { MaxJsonLength=MaxLine, RecursionLimit=8 };
            byte[] bytes;
            long start;
            using (var f = Tail.Open(file))
            {
                long end = f.Length;
                start = Math.Max(0, end-MaxBytes);
                f.Position = start;
                bytes = new byte[(int)(end-start)];
                for (int pos=0; pos<bytes.Length;)
                {
                    int read = f.Read(bytes, pos, bytes.Length-pos);
                    if (read == 0) throw new EndOfStreamException();
                    pos += read;
                }
            }
            // Last valid record wins, including an explicit empty name. A
            // partial write at EOF cannot mask the previous complete record.
            for (int end=bytes.Length; end>0 && wanted.Count>0;)
            {
                int lf = Array.LastIndexOf<byte>(bytes, 10, end-1);
                int count = end-lf-1;
                end = lf;
                if (lf < 0 && start != 0) break;
                if (count <= 0 || count > MaxLine) continue;
                try
                {
                    string line = Utf8.GetString(bytes, lf+1, count).TrimStart('\ufeff').Trim();
                    if (line.Length < 2 || line[0]!='{' || line[line.Length-1]!='}') continue;
                    var row = parser.DeserializeObject(line) as IDictionary<string,object>;
                    object id, title;
                    Guid guid;
                    if (row == null || !row.TryGetValue("id",out id) ||
                        !Guid.TryParseExact(id as string,"D",out guid) || guid == Guid.Empty ||
                        !row.TryGetValue("thread_name",out title) || !(title is string)) continue;
                    string key = guid.ToString();
                    if (!wanted.Contains(key)) continue;
                    result[key] = SessionLabels.Clean((string)title);
                    wanted.Remove(key);
                }
                catch (Exception e)
                {
                    if (e is OutOfMemoryException) throw;
                    // One corrupt row must not invalidate the rest of the index.
                }
            }
            return result;
        }
    }

    internal static class SessionLabels
    {
        // Keep emoji joiners and combining marks. Collapse line breaks and
        // drop directional overrides that could disguise the time or ID.
        internal static string Clean(string raw)
        {
            if (String.IsNullOrWhiteSpace(raw)) return null;
            var b = new StringBuilder();
            bool space = false;
            for (int i=0; i<raw.Length; i++)
            {
                char c = raw[i];
                if (Char.IsWhiteSpace(c) || Char.IsControl(c)) { space = b.Length>0; continue; }
                if (c == '\u061c' || c == '\u200e' || c == '\u200f' || c == '\ufeff' ||
                    c == '\u200b' || (c >= '\u202a' && c <= '\u202e') || (c >= '\u2066' && c <= '\u2069'))
                    continue;
                if (Char.IsSurrogate(c) && !Char.IsSurrogatePair(raw,i)) continue;
                if (space) { b.Append(' '); space = false; }
                b.Append(c);
                if (Char.IsHighSurrogate(c)) b.Append(raw[++i]);
            }
            // Bound code units as well as graphemes. A single malicious text
            // element could contain thousands of combining code points.
            return b.Length == 0 ? null : Fit(b.ToString(), 100, text => text.Length <= 384);
        }

        // Start at text-element boundaries, then keep ZWJ and skin-tone
        // sequences together on older .NET Framework versions.
        internal static string Fit(string text, int limit, Func<string,bool> fits)
        {
            if (String.IsNullOrEmpty(text)) return "";
            int[] offsets = StringInfo.ParseCombiningCharacters(text);
            if (offsets.Length <= limit && (fits == null || fits(text))) return text;
            for (int i=Math.Min(limit,offsets.Length-1); i>0; --i)
            {
                int end = offsets[i];
                int cp = Char.ConvertToUtf32(text,end);
                if (text[end-1] == '\u200d' || cp == 0x200d || cp == 0xfe0f ||
                    (cp >= 0x1f3fb && cp <= 0x1f3ff)) continue;
                string candidate = text.Substring(0,end).TrimEnd() + "…";
                if (fits == null || fits(candidate)) return candidate;
            }
            return fits == null || fits("…") ? "…" : "";
        }

        internal static string Name(Session session, bool hidden)
        {
            return hidden || session == null ? null : session.Name;
        }

        // A display label must never participate in session selection. Keep
        // the short ID available on demand in the tooltip and pin menu only.
        internal static string Panel(Session session, bool hidden)
        {
            if (session == null) return "Ciallo";
            if (hidden) return "名称已隐藏";
            return String.IsNullOrWhiteSpace(session.Name) ? "暂无名称" : session.Name;
        }

        internal static string Menu(Session session, bool hidden, Func<string,bool> fits)
        {
            string suffix = session.Modified.ToLocalTime().ToString("MM/dd HH:mm",
                CultureInfo.InvariantCulture) + "  ·  " + session.ShortId;
            string name = Fit(Name(session,hidden),24,fits);
            return "固定  " + (name == "" ? "" : name.Replace("&","&&")+"  ·  ") + suffix;
        }

        internal static string Tip(Session session, bool hidden)
        {
            if (session == null) return "";
            string name = Fit(Name(session,hidden),64,null);
            return (name == "" ? "" : name + "  ·  ") + session.ShortId;
        }
    }

    internal static class TitlePreference
    {
        internal static bool Read(string file)
        {
            try { return File.ReadAllText(file).Trim() != "visible"; }
            catch (FileNotFoundException) { return false; }
            catch (DirectoryNotFoundException) { return false; }
            catch (IOException) { return true; }
            catch (UnauthorizedAccessException) { return true; }
        }
        internal static bool Save(string file, bool hidden)
        {
            try { File.WriteAllText(file, hidden ? "hidden" : "visible"); return true; }
            catch (IOException) { return false; }
            catch (UnauthorizedAccessException) { return false; }
        }
    }
}

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;

namespace Ciallo
{
    // Each pass uses a fresh, shared, read-only handle. The Codex writer can
    // append, replace or rotate the file without waiting for this reader.
    public sealed class Tail
    {
        public readonly string Path;
        public Meter Data = new Meter();
        private long offset;
        private readonly byte[] block = new byte[65536];
        private readonly MemoryStream pending = new MemoryStream(2048);
        private bool clipping;
        private DateTime created;
        public Tail(string file) { Path = file; }
        public static FileStream Open(string file)
        {
            return new FileStream(file, FileMode.Open, FileAccess.Read,
                FileShare.ReadWrite | FileShare.Delete, 4096, FileOptions.SequentialScan);
        }

        public bool Poll()
        {
            using (var f = Open(Path))
            {
                var birth = File.GetCreationTimeUtc(Path);
                if (f.Length < offset || birth != created)
                {
                    created = birth;
                    offset = 0;
                    Data = new Meter();
                    pending.SetLength(0);
                    clipping = false;
                }
                if (f.Length == offset) return false;
                f.Position = offset;
                // Keep a pass finite even with a continuously writing client.
                long end = f.Length;
                while (f.Position < end)
                {
                    int count = f.Read(block, 0, (int)Math.Min(block.Length, end - f.Position));
                    if (count == 0) break;
                    int start = 0;
                    while (start < count)
                    {
                        int lf = Array.IndexOf<byte>(block, 10, start, count - start);
                        int stop = lf < 0 ? count : lf;
                        int take = (int)Math.Min(stop - start, 1048576 - pending.Length);
                        if (!clipping && take > 0)
                        {
                            // Only metadata is useful for response items. A long prompt,
                            // attachment or tool result should not be turned into a string.
                            int head = (int)Math.Min(take, Math.Max(0, 512 - pending.Length));
                            if (head > 0) pending.Write(block, start, head);
                            if (pending.Length == 512 && take > head)
                            {
                                string prefix = Encoding.UTF8.GetString(pending.GetBuffer(), 0, 512);
                                clipping = Meter.Field(prefix, "type") != "event_msg" ||
                                    !(prefix.Contains("\"token_count\"") || prefix.Contains("\"task_started\"") ||
                                      prefix.Contains("\"task_complete\"") || prefix.Contains("\"turn_aborted\""));
                            }
                            if (!clipping && take > head) pending.Write(block, start + head, take - head);
                        }
                        if (lf < 0) break;
                        if (pending.Length > 0)
                        {
                            var line = Encoding.UTF8.GetString(pending.GetBuffer(), 0, (int)pending.Length);
                            Data.Feed(line.TrimStart('\ufeff'));
                        }
                        pending.SetLength(0);
                        clipping = false;
                        start = lf + 1;
                    }
                    offset += count;
                }
                return true;
            }
        }
    }

    public sealed class Session
    {
        public string Id, File;
        public DateTime Modified;
        public string ShortId { get { return Id.Substring(Id.Length - 6); } }

        public static Session Inspect(string file)
        {
            try
            {
                string name = Path.GetFileNameWithoutExtension(file);
                Guid id;
                if (name.Length < 36 || !name.StartsWith("rollout-", StringComparison.Ordinal) ||
                    !Guid.TryParseExact(name.Substring(name.Length - 36), "D", out id)) return null;
                byte[] buf = new byte[4096];
                string header;
                using (var f = Tail.Open(file))
                {
                    int n = f.Read(buf, 0, buf.Length);
                    int end = Array.IndexOf<byte>(buf, 10, 0, n);
                    header = Encoding.UTF8.GetString(buf, 0, end < 0 ? n : end);
                }
                if (Meter.Field(header, "type") != "session_meta") return null;
                string from = Meter.Field(header, "originator") ?? "";
                string src = Meter.Field(header, "source") ?? "";
                if (header.Contains("\"subagent\"") || header.Contains("\"parent_thread_id\"") ||
                    !(from.Equals("Codex Desktop", StringComparison.OrdinalIgnoreCase) ||
                      from.Equals("ChatGPT Desktop", StringComparison.OrdinalIgnoreCase) ||
                      from.Equals("codex_desktop", StringComparison.OrdinalIgnoreCase) ||
                      (from == "" && src == "vscode"))) return null;
                return new Session { Id = id.ToString(), File = file, Modified = System.IO.File.GetLastWriteTimeUtc(file) };
            }
            catch (IOException) { return null; }
            catch (UnauthorizedAccessException) { return null; }
        }
    }

    public sealed class Library
    {
        public readonly string Root;
        public Library(string home) { Root = Path.Combine(home, "sessions"); }

        private IEnumerable<FileInfo> Files(DirectoryInfo dir, int depth)
        {
            if (!dir.Exists || (dir.Attributes & FileAttributes.ReparsePoint) != 0) yield break;
            if (depth == 3)
            {
                foreach (var f in dir.EnumerateFiles("rollout-*.jsonl", SearchOption.TopDirectoryOnly))
                    if ((f.Attributes & FileAttributes.ReparsePoint) == 0) yield return f;
                yield break;
            }
            foreach (var child in dir.EnumerateDirectories())
            {
                int num;
                if (child.Name.Length != (depth == 0 ? 4 : 2) || !Int32.TryParse(child.Name, out num)) continue;
                foreach (var f in Files(child, depth + 1)) yield return f;
            }
        }

        public List<Session> Recent(string preferred)
        {
            var result = new List<Session>();
            bool found = String.IsNullOrEmpty(preferred);
            foreach (var f in Files(new DirectoryInfo(Root), 0).OrderByDescending(f => f.LastWriteTimeUtc))
            {
                bool wanted = !found && f.Name.EndsWith(preferred + ".jsonl", StringComparison.OrdinalIgnoreCase);
                if (result.Count >= 7 && !wanted) continue;
                var session = Session.Inspect(f.FullName);
                if (session == null) continue;
                if (wanted) found = true;
                result.Add(session);
                if (result.Count >= 7 && found) break;
            }
            return result;
        }
    }

    // Single worker owns the mutable decoder. The UI sees immutable snapshots.
    public sealed class Monitor : IDisposable
    {
        private readonly Library library;
        private readonly string hintPath;
        private readonly AutoResetEvent wake = new AutoResetEvent(false);
        private readonly Thread thread;
        private FileSystemWatcher watcher;
        private volatile bool stopping, rescan = true;
        private volatile string pinned;
        public volatile List<Session> Sessions = new List<Session>();
        public volatile Snapshot Current = new Snapshot();
        public string Pin { get { return pinned; } set { pinned = value; rescan = true; wake.Set(); } }

        public Monitor(string home, string hint)
        {
            library = new Library(home);
            hintPath = hint;
            thread = new Thread(Run) { IsBackground = true, Name = "Ciallo.Reader" };
            thread.Start();
        }

        private void Watch()
        {
            if (watcher != null || !Directory.Exists(library.Root)) return;
            watcher = new FileSystemWatcher(library.Root, "rollout-*.jsonl");
            watcher.IncludeSubdirectories = true;
            watcher.NotifyFilter = NotifyFilters.LastWrite | NotifyFilters.FileName;
            FileSystemEventHandler changed = delegate(object sender, FileSystemEventArgs a) {
                var s = Current.Session;
                if (s == null || (pinned == null && s.File != a.FullPath)) rescan = true;
            };
            watcher.Changed += changed;
            watcher.Created += changed;
            watcher.Error += delegate { rescan = true; };
            watcher.EnableRaisingEvents = true;
        }

        private void Run()
        {
            Tail tail = null;
            DateTime nextScan = DateTime.MinValue, lastHint = DateTime.MinValue;
            string selected = null;
            while (!stopping)
            {
                try
                {
                    try { Watch(); } catch (IOException) { } catch (UnauthorizedAccessException) { }
                    var now = DateTime.UtcNow;
                    var hintTime = File.GetLastWriteTimeUtc(hintPath);
                    if (hintTime > lastHint)
                    {
                        lastHint = hintTime;
                        if (now - hintTime < TimeSpan.FromMinutes(10) && File.Exists(hintPath))
                        {
                            Guid g;
                            if (Guid.TryParseExact(File.ReadAllText(hintPath).Trim(), "D", out g))
                            {
                                selected = g.ToString();
                                rescan = true;
                            }
                        }
                    }
                    if (rescan || now >= nextScan)
                    {
                        rescan = false;
                        var fixedId = pinned;
                        var list = library.Recent(fixedId ?? selected);
                        Sessions = list;
                        Session active = list.FirstOrDefault(x => x.Id == (fixedId ?? selected));
                        if (active == null && fixedId == null) active = list.FirstOrDefault();
                        if (active != null && (tail == null || active.File != tail.Path))
                        {
                            tail = new Tail(active.File);
                            tail.Poll();
                            Current = new Snapshot(active, tail.Data);
                        }
                        if (active == null) { tail = null; Current = new Snapshot(); }
                        // Without a fresh prompt signal, follow the last active desktop conversation.
                        if (now - hintTime > TimeSpan.FromSeconds(15)) selected = null;
                        nextScan = now.AddSeconds(watcher == null ? 4 : 30);
                    }
                    if (tail != null && tail.Poll()) Current = new Snapshot(Current.Session, tail.Data);
                }
                catch (Exception ex)
                {
                    if (ex is OutOfMemoryException) throw;
                    Current = new Snapshot { Error = "暂时读不到用量" };
                    tail = null;
                    rescan = true;
                }
                wake.WaitOne(Current.Error == null ? 650 : 2500);
            }
            if (watcher != null) watcher.Dispose();
        }

        public void Dispose()
        {
            stopping = true;
            wake.Set();
            if (thread.Join(400)) wake.Dispose();
        }
    }

    public sealed class Snapshot
    {
        public Session Session;
        public Meter Data;
        public string Error;
        public Snapshot() { Data = new Meter(); }
        public Snapshot(Session s, Meter m) { Session = s; Data = m.Copy(); }
    }
}

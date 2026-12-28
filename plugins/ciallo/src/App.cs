using System;
using System.Diagnostics;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Threading;
using System.Windows.Forms;
using System.Web.Script.Serialization;
using Timer = System.Windows.Forms.Timer;

[assembly: System.Reflection.AssemblyTitle("Ciallo")]
[assembly: System.Reflection.AssemblyVersion("1.1.1.0")]
[assembly: System.Reflection.AssemblyFileVersion("1.1.1.0")]

namespace Ciallo
{
    internal static class App
    {
        internal static readonly string Folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Ciallo");
        internal static readonly string Pause = Path.Combine(Folder, "paused");
        internal static readonly string Home = Environment.GetEnvironmentVariable("CODEX_HOME") ??
            Path.Combine(Environment.GetEnvironmentVariable("USERPROFILE") ??
                Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".codex");
        private const string Key = @"Local\Ciallo.Codex.Meter.v1";
        public sealed class HookInput { public string session_id { get; set; } }
        internal static EventWaitHandle Reveal, Stop, Painted;

        internal static bool Paused(string file)
        {
            try { return File.Exists(file) && File.ReadAllText(file).Trim() == "paused"; }
            catch (IOException) { return true; }
            catch (UnauthorizedAccessException) { return true; }
        }

        private static bool Signal(string name)
        {
            EventWaitHandle h;
            if (!EventWaitHandle.TryOpenExisting(Key + name, out h)) return false;
            using (h) h.Set();
            return true;
        }
        // Respect a running v1 instance. Only an explicit upgrade asks it to
        // exit, and waits for its mutex instead of sleeping for a fixed time.
        private static void StopForUpgrade()
        {
            Mutex active;
            if (!Mutex.TryOpenExisting(Key, out active)) return;
            using (active)
            {
                if (!Signal(".stop")) throw new InvalidOperationException("Ciallo is starting");
                try {
                    if (!active.WaitOne(5000)) throw new TimeoutException();
                }
                catch (AbandonedMutexException) { } // Previous instance exited.
                active.ReleaseMutex();
            }
        }
        private static void Hook()
        {
            if (Paused(Pause)) return;
            // Only a valid desktop hook can start the strip. A submission from
            // another window or a background task must never select the target.
            var input = new JavaScriptSerializer { MaxJsonLength = 4194304 }.Deserialize<HookInput>(Console.In.ReadToEnd());
            Guid id;
            if (input == null || !Guid.TryParseExact(input.session_id,"D",out id)) return;
            EventWaitHandle handle;
            if (EventWaitHandle.TryOpenExisting(Key + ".reveal", out handle)) { handle.Dispose(); return; }
            Process.Start(new ProcessStartInfo(Application.ExecutablePath, "--resident") {
                UseShellExecute = true, WindowStyle = ProcessWindowStyle.Hidden, WorkingDirectory = Folder
            });
        }

        [STAThread]
        public static int Main(string[] args)
        {
            string command = args.Length == 0 ? "--show" : args[0];
            try
            {
                Directory.CreateDirectory(Folder);
                if (command == "--hook") { Hook(); return 0; }
                if (command == "--quit") { Signal(".stop"); return 0; }
                if (command == "--upgrade") { StopForUpgrade(); command = "--show"; }
                if (command == "--resident" && Paused(Pause)) return 0;
                if (command == "--show" && Paused(Pause)) File.WriteAllText(Pause, "resumed");
                bool owner;
                using (var singleton = new Mutex(true, Key, out owner))
                {
                    if (!owner) { if (command == "--show") Signal(".reveal"); return 0; }
                    using (Reveal = new EventWaitHandle(false, EventResetMode.AutoReset, Key+".reveal"))
                    using (Stop = new EventWaitHandle(false, EventResetMode.AutoReset, Key+".stop"))
                    using (Painted = new EventWaitHandle(false, EventResetMode.ManualReset, Key+".painted"))
                    {
                        Placement.DpiAware();
                        Application.EnableVisualStyles();
                        Application.SetCompatibleTextRenderingDefault(false);
                        using (var meter = new Monitor(Home))
                        using (var strip = new Strip(meter))
                        using (var context = new ApplicationContext(strip))
                        {
                            strip.Begin();
                            Application.Run(context);
                        }
                    }
                }
                return 0;
            }
            catch (Exception e)
            {
                if (command == "--hook") return 0; // a display failure must never block a prompt
                if (command == "--show" || command == "--upgrade")
                    MessageBox.Show("Ciallo 无法启动 (" + e.GetType().Name + ")。请重新运行安装程序。", "Ciallo");
                return 1;
            }
        }
    }

    internal sealed class Strip : Form
    {
        private readonly Monitor meter;
        private readonly Placement place = new Placement();
        private readonly Timer tick = new Timer { Interval = 120 };
        private readonly Timer motion = new Timer { Interval = 40 };
        private readonly Stopwatch phase = Stopwatch.StartNew();
        private readonly RouteProbe route = new RouteProbe(App.Home);
        private IntPtr host;
        private int hostVersion;
        private bool probing;
        private readonly bool animate = Placement.MotionAllowed();
        private readonly ContextMenuStrip menu = new ContextMenuStrip { ShowItemToolTips = true };
        private readonly NotifyIcon tray = new NotifyIcon();
        private readonly ToolTip tips = new ToolTip { InitialDelay = 650, AutoPopDelay = 7000, ShowAlways = true };
        private readonly string settings = Path.Combine(App.Folder, "layout.txt");
        private readonly string titleSetting = Path.Combine(App.Folder, "hide-titles.txt");
        private bool open, mini, hidden, hover, moving, dark, hideTitles, headerHover;
        private int dx, dy, theme;
        private Point origin, old;
        private Snapshot frame;
        private View view;
        private float scale;
        private int logicalWidth;
        private DateTime lastPaint, nextTheme;
        private string lastTip;
        private bool ready;

        public Strip(Monitor source)
        {
            meter = source;
            Text = "Ciallo";
            FormBorderStyle = FormBorderStyle.None;
            ShowInTaskbar = false;
            StartPosition = FormStartPosition.Manual;
            AutoScaleMode = AutoScaleMode.None;
            TopMost = true;
            DoubleBuffered = true;
            Cursor = Cursors.Hand;
            ReadSettings();
            hideTitles = TitlePreference.Read(titleSetting);
            tray.Icon = Badge();
            tray.Text = "Ciallo · Codex 用量";
            tray.ContextMenuStrip = menu;
            tray.MouseClick += delegate(object o, MouseEventArgs e) {
                if (e.Button == MouseButtons.Left) { hidden = !hidden; open = false; RefreshStrip(); }
            };
            menu.Opening += delegate { tips.Hide(this); BuildMenu(); };
            menu.Closed += delegate { RefreshStrip(); };
            motion.Tick += delegate {
                if (!Visible || frame == null || !animate) { motion.Stop(); return; }
                long t = phase.ElapsedMilliseconds;
                if (t >= (frame.Ready ? 290 : 7500) || frame.Error != null) motion.Stop();
                else motion.Interval = t < 1500 ? 36 : 85;
                Invalidate();
            };
            tick.Tick += delegate {
                if (App.Stop.WaitOne(0)) { Close(); Application.ExitThread(); return; }
                if (App.Reveal.WaitOne(0)) { hidden = false; open = false; }
                RefreshStrip();
            };
        }

        [System.Runtime.InteropServices.DllImport("user32.dll")]
        private static extern bool DestroyIcon(IntPtr h);
        private static Icon Badge()
        {
            using (var b = new Bitmap(32,32))
            using (var g = Graphics.FromImage(b))
            using (var pen = new Pen(Color.FromArgb(213,255,236),4))
            {
                g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
                using (var brush = new SolidBrush(Color.FromArgb(9,123,94))) g.FillEllipse(brush,0,0,32,32);
                g.DrawArc(pen,7,7,18,18,43,274);
                g.FillEllipse(Brushes.White,18,14,5,5);
                IntPtr h = b.GetHicon();
                try { using (var ico = Icon.FromHandle(h)) return (Icon)ico.Clone(); }
                finally { DestroyIcon(h); }
            }
        }

        public void Begin()
        {
            var handle = Handle;
            tray.Visible = true;
            tick.Start();
            RefreshStrip();
        }
        protected override bool ShowWithoutActivation { get { return true; } }
        protected override CreateParams CreateParams
        {
            get
            {
                var p = base.CreateParams;
                p.ExStyle |= 0x08000000 | 0x00000080; // WS_EX_NOACTIVATE | WS_EX_TOOLWINDOW
                return p;
            }
        }
        private void ReadSettings()
        {
            try {
                if (!File.Exists(settings)) return;
                string[] a = File.ReadAllLines(settings);
                if (a.Length != 4) return;
                int.TryParse(a[0], out dx); int.TryParse(a[1], out dy);
                mini = a[2] == "1"; int.TryParse(a[3], out theme);
                dx = Clamp(dx,-10000,10000); dy = Clamp(dy,-10000,10000);
                theme = Clamp(theme,0,2);
            } catch (IOException) { } catch (UnauthorizedAccessException) { }
        }
        private void Save()
        {
            try { File.WriteAllLines(settings, new[] { dx.ToString(),dy.ToString(),mini ? "1":"0",theme.ToString() }); }
            catch (IOException) { } catch (UnauthorizedAccessException) { }
        }
        private ToolStripMenuItem Item(string text, Action onClick, bool check)
        {
            var action = new ToolStripMenuItem(text) { Checked = check };
            action.Click += delegate { onClick(); Save(); lastPaint = DateTime.MinValue; };
            menu.Items.Add(action);
            return action;
        }
        private void ToggleTitles()
        {
            hideTitles = !hideTitles;
            if (hideTitles) HideMenuTitles(menu);
            tips.Hide(this);
            tips.SetToolTip(this,"");
            lastTip = null;
            UpdateFrame(true);
            if (!TitlePreference.Save(titleSetting,hideTitles))
                tray.ShowBalloonTip(4500, "Ciallo", "未能保存名称设置，本次运行仍会生效。", ToolTipIcon.Warning);
        }

        internal static void HideMenuTitles(ContextMenuStrip target)
        {
            foreach (ToolStripItem item in target.Items)
            {
                var session = item.Tag as Session;
                if (session == null) continue;
                item.Text = SessionLabels.Menu(session,true,null);
                item.ToolTipText = SessionLabels.Tip(session,true);
            }
        }

        // Keep selection tied to the UUID. The rendered text is never parsed
        // to recover an ID, even for identically named sessions.
        internal static ToolStripMenuItem PinItem(Session session, bool hide, Font font, int screenWidth,
            string pinned, Action<string> choose)
        {
            var flags = TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix;
            string suffix = SessionLabels.Menu(session,true,null) + "  ·  ";
            int available = screenWidth - TextRenderer.MeasureText(suffix,font,Size.Empty,flags).Width - 76;
            int nameWidth = Math.Min(font.Height*17, Math.Max(0,available));
            string label = SessionLabels.Menu(session, hide, candidate =>
                TextRenderer.MeasureText(candidate, font, Size.Empty, flags).Width <= nameWidth);
            var item = new ToolStripMenuItem(label) {
                Tag = session, Checked = pinned == session.Id, AutoToolTip = false,
                ToolTipText = SessionLabels.Tip(session,hide)
            };
            item.Click += delegate { choose(session.Id); };
            return item;
        }

        private void BuildMenu()
        {
            for (int i = menu.Items.Count-1; i >= 0; --i) menu.Items[i].Dispose();
            Item(hidden ? "显示用量条" : "隐藏用量条", () => { hidden = !hidden; open = false; }, false);
            Item("精简模式", () => { mini = !mini; open = false; }, mini);
            Item("隐藏会话名称", ToggleTitles, hideTitles);
            Item("外观 · " + new[] {"跟随系统","浅色","深色"}[theme], () => {
                theme = (theme + 1) % 3; nextTheme = DateTime.MinValue;
            }, false);
            Item("重置位置", () => { dx = dy = 0; }, false);
            menu.Items.Add(new ToolStripSeparator());
            Item("跟随当前对话", () => { meter.Pin = null; phase.Restart(); }, meter.Pin == null);
            int screenWidth = Screen.FromPoint(Cursor.Position).WorkingArea.Width;
            foreach (var s in meter.Sessions)
            {
                menu.Items.Add(PinItem(s, hideTitles, menu.Font, screenWidth, meter.Pin, id => {
                    meter.Pin = id; phase.Restart(); lastPaint = DateTime.MinValue;
                }));
            }
            menu.Items.Add(new ToolStripSeparator());
            Item("退出，手动打开后恢复", () => {
                try { File.WriteAllText(App.Pause, "paused"); } catch (IOException) { }
                Close(); Application.ExitThread();
            }, false);
        }

        private static int Clamp(int n, int min, int max) { return Math.Max(min, Math.Min(n,max)); }
        private int Px(int n) { return (int)Math.Round(n * scale); }
        // Route checks run independently of the potentially large session scan.
        // Ignore callbacks from a previous foreground window, even after A/B/A.
        private void TrackWindow(IntPtr window)
        {
            if (host != window)
            {
                host = window;
                hostVersion++;
                meter.Follow(null);
                phase.Restart();
            }
            if (window == IntPtr.Zero || probing) return;
            probing = true;
            int version = hostVersion;
            ThreadPool.QueueUserWorkItem(delegate {
                string id = null;
                try { id = route.Check(version); }
                catch (Exception ex) { if (ex is OutOfMemoryException) throw; }
                try
                {
                    BeginInvoke((Action)delegate {
                        probing = false;
                        if (version != hostVersion || IsDisposed || Disposing) return;
                        if (meter.Follow(id))
                        {
                            phase.Restart();
                            UpdateFrame(true);
                        }
                    });
                }
                catch (InvalidOperationException) { } // Closing the form.
            });
        }

        private void RefreshStrip()
        {
            if (menu.Visible) return;
            IntPtr window = Placement.GetForegroundWindow();
            if (hidden || !place.Locate(window))
            {
                TrackWindow(IntPtr.Zero);
                motion.Stop();
                if (Visible) { Hide(); open = false; hover = false; headerHover = false; }
                return;
            }
            TrackWindow(window);
            DateTime now = DateTime.UtcNow;
            if (now >= nextTheme)
            {
                bool mode = theme == 2 || (theme == 0 && View.IsDark());
                if (mode != dark) { scale = 0; dark = mode; }
                nextTheme = now.AddSeconds(15);
            }
            if (view == null || scale != place.Scale)
            {
                if (view != null) view.Dispose();
                scale = place.Scale;
                view = new View(scale, dark);
                lastPaint = DateTime.MinValue;
            }
            Rectangle b = place.Bounds;
            int fit = (int)(b.Width / scale) - 12;
            if (open && (fit < 325 || b.Height < Px(View.PanelHeight + View.BarHeight + 6))) open = false;
            int space = Math.Min(fit, Math.Max(208,place.Available-18));
            logicalWidth = open ? Math.Min(fit,426) : mini || space < 305 ? Math.Min(fit,222) : space < 425 ? 307 : 425;
            int w = Px(logicalWidth), h = Px(View.BarHeight + (open ? View.PanelHeight : 0));
            int x = Clamp(place.Center - w/2 + Px(dx), b.Left+Px(4), b.Right-w-Px(4));
            int y = Clamp(b.Bottom-h-Px(3)+Px(dy), b.Top+Px(3), b.Bottom-h-Px(2));
            var rect = new Rectangle(x,y,w,h);
            bool resize = Size != rect.Size;
            if (Bounds != rect) Bounds = rect;
            if (resize || Region == null)
            {
                using (var outline = View.Round(new Rectangle(0,0,w,h), Px(open ? 14 : 13)))
                    Region = new Region(outline);
            }
            UpdateFrame(resize || !Visible);
            if (!Visible) Show();
        }

        private void UpdateFrame(bool force)
        {
            var next = meter.Current;
            var now = DateTime.UtcNow;
            if (!force && frame == next && now-lastPaint <= TimeSpan.FromSeconds(1)) return;
            if (frame == null || frame.Ready != next.Ready) phase.Restart();
            frame = next;
            lastPaint = now;
            if (animate && frame.Error == null && phase.ElapsedMilliseconds < (frame.Ready ? 290 : 7500))
            {
                if (phase.ElapsedMilliseconds < 1500) motion.Interval = 36;
                motion.Start();
            }
            else motion.Stop();
            string identity = SessionLabels.Tip(frame.Session,hideTitles);
            string desc = open ? (headerHover && !hideTitles ? identity : "") :
                (meter.Pin == null ? "当前对话" : "固定对话") +
                (identity.Length == 0 ? "" : "  ·  " + identity) +
                (frame.Ready ? "\n本轮缓存命中率 · 估算速度 · 输入 / 输出 · 上下文占用" : "\n" + View.Message(frame)) +
                "\n单击详情，右键设置";
            if (lastTip != desc) { tips.Hide(this); tips.SetToolTip(this,desc); lastTip = desc; }
            Invalidate();
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            if (view != null && frame != null)
            {
                var current = meter.Current;
                view.Draw(e.Graphics,logicalWidth,current,open,mini || logicalWidth < 295,meter.Pin != null,hover,
                    animate ? (frame.Ready != current.Ready ? 0 : phase.ElapsedMilliseconds) : 7500, hideTitles);
                if (!ready && current.Ready) { App.Painted.Set(); ready = true; }
            }
        }
        protected override void OnMouseEnter(EventArgs e) { hover = true; Invalidate(); }
        protected override void OnMouseLeave(EventArgs e)
        {
            hover = false;
            if (headerHover) { headerHover = false; UpdateFrame(true); }
            Invalidate();
        }
        protected override void OnMouseDown(MouseEventArgs e)
        {
            if (e.Button != MouseButtons.Left) return;
            origin = Cursor.Position; old = new Point(dx,dy); moving = false; Capture = true;
        }
        protected override void OnMouseMove(MouseEventArgs e)
        {
            if (!Capture || e.Button != MouseButtons.Left)
            {
                bool header = open && e.Y < Px(43);
                if (headerHover != header) { headerHover = header; UpdateFrame(true); }
                return;
            }
            var p = Cursor.Position;
            if (!moving && Math.Abs(p.X-origin.X)+Math.Abs(p.Y-origin.Y) < Px(4)) return;
            moving = true;
            dx = old.X + (int)((p.X-origin.X)/scale);
            dy = old.Y + (int)((p.Y-origin.Y)/scale);
            RefreshStrip();
        }
        protected override void OnMouseUp(MouseEventArgs e)
        {
            if (e.Button == MouseButtons.Right) { menu.Show(Cursor.Position); return; }
            if (e.Button != MouseButtons.Left) return;
            Capture = false;
            if (moving) { moving = false; Save(); } else open = !open;
            RefreshStrip();
        }
        protected override void Dispose(bool disposing)
        {
            if (disposing) {
                tick.Dispose(); motion.Dispose(); tray.Visible = false;
                if (tray.Icon != null) tray.Icon.Dispose();
                tray.Dispose(); menu.Dispose(); tips.Dispose();
                if (view != null) view.Dispose();
            }
            base.Dispose(disposing);
        }
    }
}

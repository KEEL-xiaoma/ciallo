using System;
using System.Diagnostics;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Threading;
using System.Windows.Forms;
using System.Web.Script.Serialization;
using Timer = System.Windows.Forms.Timer;

namespace Ciallo
{
    internal static class App
    {
        internal static readonly string Folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Ciallo");
        internal static readonly string Hint = Path.Combine(Folder, "session.id");
        internal static readonly string Pause = Path.Combine(Folder, "paused");
        internal static readonly string Home = Environment.GetEnvironmentVariable("CODEX_HOME") ??
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".codex");
        private const string Key = @"Local\Ciallo.Codex.Meter.v1";
        public sealed class HookInput { public string session_id { get; set; } }
        internal static EventWaitHandle Reveal, Stop, Painted;

        private static bool Signal(string name)
        {
            EventWaitHandle h;
            if (!EventWaitHandle.TryOpenExisting(Key + name, out h)) return false;
            using (h) h.Set();
            return true;
        }
        private static void Hook()
        {
            if (File.Exists(Pause)) return;
            // The hook payload is untrusted. Carry only a validated thread GUID
            // into the watcher; never accept a path or execute any payload text.
            var input = new JavaScriptSerializer { MaxJsonLength = 4194304 }.Deserialize<HookInput>(Console.In.ReadToEnd());
            Guid id;
            if (input == null || !Guid.TryParseExact(input.session_id,"D",out id)) return;
            File.WriteAllText(Hint, id.ToString());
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
                if (command == "--resident" && File.Exists(Pause)) return 0;
                if (command == "--show" && File.Exists(Pause)) File.Delete(Pause);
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
                        using (var meter = new Monitor(Home, Hint))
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
                if (command == "--show")
                    MessageBox.Show("Ciallo 无法启动 (" + e.GetType().Name + ")。请重新运行安装程序。", "Ciallo");
                return 1;
            }
        }
    }

    internal sealed class Strip : Form
    {
        private readonly Monitor meter;
        private readonly Placement place = new Placement();
        private readonly Timer tick = new Timer { Interval = 180 };
        private readonly ContextMenuStrip menu = new ContextMenuStrip();
        private readonly NotifyIcon tray = new NotifyIcon();
        private readonly ToolTip tips = new ToolTip { InitialDelay = 650, AutoPopDelay = 7000, ShowAlways = true };
        private readonly string settings = Path.Combine(App.Folder, "layout.txt");
        private bool open, mini, hidden, hover, moving, dark;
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
            tray.Icon = Badge();
            tray.Text = "Ciallo · Codex 用量";
            tray.ContextMenuStrip = menu;
            tray.MouseClick += delegate(object o, MouseEventArgs e) {
                if (e.Button == MouseButtons.Left) { hidden = !hidden; open = false; RefreshStrip(); }
            };
            menu.Opening += delegate { BuildMenu(); };
            menu.Closed += delegate { RefreshStrip(); };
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
        private void BuildMenu()
        {
            for (int i = menu.Items.Count-1; i >= 0; --i) menu.Items[i].Dispose();
            Item(hidden ? "显示用量条" : "隐藏用量条", () => { hidden = !hidden; open = false; }, false);
            Item("精简模式", () => { mini = !mini; open = false; }, mini);
            Item("外观 · " + new[] {"跟随系统","浅色","深色"}[theme], () => {
                theme = (theme + 1) % 3; nextTheme = DateTime.MinValue;
            }, false);
            Item("重置位置", () => { dx = dy = 0; }, false);
            menu.Items.Add(new ToolStripSeparator());
            Item("跟随最近活跃会话", () => meter.Pin = null, meter.Pin == null);
            foreach (var s in meter.Sessions)
            {
                var current = s;
                string name = "固定  " + s.Modified.ToLocalTime().ToString("MM/dd HH:mm") + "  ·  " + s.ShortId;
                Item(name, () => meter.Pin = current.Id, meter.Pin == s.Id);
            }
            menu.Items.Add(new ToolStripSeparator());
            Item("退出，手动打开后恢复", () => {
                try { File.WriteAllText(App.Pause, "paused"); } catch (IOException) { }
                Close(); Application.ExitThread();
            }, false);
        }

        private static int Clamp(int n, int min, int max) { return Math.Max(min, Math.Min(n,max)); }
        private int Px(int n) { return (int)Math.Round(n * scale); }
        private void RefreshStrip()
        {
            if (menu.Visible) return;
            IntPtr window = Placement.GetForegroundWindow();
            if (hidden || !place.Locate(window))
            {
                if (Visible) { Hide(); open = false; hover = false; }
                return;
            }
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
            var next = meter.Current;
            bool update = frame != next || resize || !Visible || now-lastPaint > TimeSpan.FromSeconds(1);
            frame = next;
            if (!Visible) Show();
            if (update)
            {
                lastPaint = now;
                string desc = open ? "" : "本轮缓存命中率 · 估算速度 · 输入 / 输出 · 上下文占用\n" +
                    (meter.Pin == null ? "最近活跃" : "固定会话") +
                    (frame.Session == null ? "" : " " + frame.Session.ShortId) + "    单击详情，右键设置";
                if (lastTip != desc) { tips.SetToolTip(this,desc); lastTip = desc; }
                Invalidate();
            }
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            if (view != null && frame != null) {
                view.Draw(e.Graphics,logicalWidth,frame,open,mini || logicalWidth < 295,meter.Pin != null,hover);
                if (!ready && frame.Data.Turn != null) { App.Painted.Set(); ready = true; }
            }
        }
        protected override void OnMouseEnter(EventArgs e) { hover = true; Invalidate(); }
        protected override void OnMouseLeave(EventArgs e) { hover = false; Invalidate(); }
        protected override void OnMouseDown(MouseEventArgs e)
        {
            if (e.Button != MouseButtons.Left) return;
            origin = Cursor.Position; old = new Point(dx,dy); moving = false; Capture = true;
        }
        protected override void OnMouseMove(MouseEventArgs e)
        {
            if (!Capture || e.Button != MouseButtons.Left) return;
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
                tick.Dispose(); tray.Visible = false;
                if (tray.Icon != null) tray.Icon.Dispose();
                tray.Dispose(); menu.Dispose(); tips.Dispose();
                if (view != null) view.Dispose();
            }
            base.Dispose(disposing);
        }
    }
}

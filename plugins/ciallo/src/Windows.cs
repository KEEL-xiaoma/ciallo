using System;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Automation;

namespace Ciallo
{
    // Passive placement only. Never focus, click, resize or modify the host.
    internal sealed class Placement
    {
        [StructLayout(LayoutKind.Sequential)]
        private struct Rect { public int Left, Top, Right, Bottom; }
        [DllImport("user32.dll")] private static extern bool SetProcessDpiAwarenessContext(IntPtr mode);
        [DllImport("user32.dll")] private static extern bool SetProcessDPIAware();
        [DllImport("user32.dll")] private static extern uint GetDpiForWindow(IntPtr window);
        [DllImport("user32.dll")] internal static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")] private static extern bool IsIconic(IntPtr window);
        [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr window, out uint pid);
        [DllImport("user32.dll")] private static extern bool GetWindowRect(IntPtr window, out Rect rect);
        [DllImport("dwmapi.dll")] private static extern int DwmGetWindowAttribute(IntPtr window, int key, out Rect rect, int cb);
        private IntPtr cached;
        private uint cachedPid;
        private bool isHost;
        private volatile Anchor anchor;
        private int querying;
        private DateTime nextProbe;
        private class Anchor { public IntPtr Window; public int Offset; public int Span; }
        public int Center, Available;
        public float Scale = 1;
        public Rectangle Bounds;

        [DllImport("user32.dll")]
        private static extern bool SystemParametersInfo(uint action, uint unused, out int value, uint flags);
        public static bool MotionAllowed()
        {
            int enabled;
            return !SystemParametersInfo(0x1042, 0, out enabled, 0) || enabled != 0;
        }

        public static void DpiAware()
        {
            try { if (SetProcessDpiAwarenessContext(new IntPtr(-4))) return; }
            catch (EntryPointNotFoundException) { }
            SetProcessDPIAware();
        }

        public static bool Host(Process process)
        {
            string name = process.ProcessName;
            if (name.Equals("Codex", StringComparison.OrdinalIgnoreCase)) return true;
            if (!name.Equals("ChatGPT", StringComparison.OrdinalIgnoreCase)) return false;
            string exe = process.MainModule.FileName;
            return exe.IndexOf("OpenAI.Codex", StringComparison.OrdinalIgnoreCase) >= 0 ||
                String.Equals(Path.GetFileName(Path.GetDirectoryName(exe)), "Codex", StringComparison.OrdinalIgnoreCase);
        }

        public bool Locate(IntPtr window)
        {
            if (window == IntPtr.Zero || IsIconic(window)) return false;
            uint pid;
            GetWindowThreadProcessId(window, out pid);
            if (window != cached || cachedPid != pid)
            {
                isHost = false;
                cached = window;
                cachedPid = pid;
                try { using (var p = Process.GetProcessById((int)pid)) isHost = Host(p); }
                catch (Exception) { return false; }
            }
            if (!isHost) return false;
            Rect r;
            if (DwmGetWindowAttribute(window, 9, out r, Marshal.SizeOf(typeof(Rect))) != 0 &&
                !GetWindowRect(window, out r)) return false;
            Bounds = Rectangle.FromLTRB(r.Left, r.Top, r.Right, r.Bottom);
            try { Scale = Math.Max(1f, GetDpiForWindow(window) / 96f); }
            catch (EntryPointNotFoundException) { Scale = 1; }
            if (Bounds.Width < 210 * Scale || Bounds.Height < 130 * Scale) return false;
            // Snap to the bottom editor when Windows exposes its bounds. Do not
            // request its name, value, text, selection, patterns or keyboard focus.
            var now = DateTime.UtcNow;
            if (now >= nextProbe && Interlocked.CompareExchange(ref querying, 1, 0) == 0)
            {
                nextProbe = now.AddSeconds(8);
                Rectangle rect = Bounds;
                float scale = Scale;
                ThreadPool.QueueUserWorkItem(delegate {
                    try { anchor = FindAnchor(window, rect, scale); }
                    catch (Exception) { anchor = null; }
                    finally { Interlocked.Exchange(ref querying, 0); }
                });
            }
            var a = anchor;
            bool matched = a != null && a.Window == window && a.Offset < Bounds.Width;
            int sidebar = Bounds.Width / Scale > 920 ? (int)(236 * Scale) : 0;
            Center = Bounds.Left + (matched ? a.Offset : (Bounds.Width + sidebar) / 2);
            Available = (int)((matched ? a.Span : Bounds.Width - sidebar) / Scale);
            return true;
        }

        private static Anchor FindAnchor(IntPtr window, Rectangle host, float scale)
        {
            var root = AutomationElement.FromHandle(window);
            if (root == null) return null;
            // Probe a handful of points near the footer. No full accessibility
            // tree walk, which could grow with the length of the conversation.
            var walker = TreeWalker.ControlViewWalker;
            foreach (double frac in new[] { .55, .35, .70 })
            foreach (int offset in new[] { 90, 110, 70 })
            {
                if (GetForegroundWindow() != window) return null;
                var point = new System.Windows.Point(host.Left + host.Width * frac, host.Bottom - offset * scale);
                var item = AutomationElement.FromPoint(point);
                for (int i = 0; i < 5 && item != null && !item.Equals(root); i++)
                {
                    var box = item.Current.BoundingRectangle;
                    if (box.Width >= 180*scale && box.Height <= host.Height*.55 &&
                        box.Left >= host.Left && box.Right <= host.Right && item.Current.ControlType == ControlType.Edit)
                        return new Anchor { Window = window, Offset = (int)(box.Left + box.Width/2) - host.Left, Span = (int)box.Width };
                    item = walker.GetParent(item);
                }
            }
            return null;
        }
    }
}

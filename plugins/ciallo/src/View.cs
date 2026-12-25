using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using Microsoft.Win32;

namespace Ciallo
{
    public sealed class View : IDisposable
    {
        public const int BarHeight = 26;
        public const int PanelHeight = 347;
        private readonly Font normal, strong, title, small;
        private readonly Color bg, edge, ink, gray, accent, tint, track, alert;
        private readonly float scale;
        private Graphics g;

        public static bool IsDark()
        {
            try {
                return Convert.ToInt32(Registry.GetValue(
                    @"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize",
                    "AppsUseLightTheme", 1)) == 0;
            } catch { return false; }
        }
        private static Color C(string hex) { return ColorTranslator.FromHtml("#" + hex); }
        public View(float dpi, bool dark)
        {
            scale = dpi;
            bg = C(dark ? "252627" : "FCFCFC");
            edge = C(dark ? "414345" : "DDDFE1");
            ink = C(dark ? "F1F3F4" : "242729");
            gray = C(dark ? "BDC0C4" : "626870");
            accent = C(dark ? "67DCB2" : "08795D");
            tint = C(dark ? "203D35" : "E4F5EE");
            track = C(dark ? "4B5153" : "DCE3E0");
            alert = C(dark ? "FFC572" : "A3560A");
            normal = FontAt(12, false);
            strong = FontAt(12, true);
            title = FontAt(15, true);
            small = FontAt(11, false);
        }

        private Font FontAt(float size, bool bold)
        {
            return new Font("Microsoft YaHei UI", size * scale, bold ? FontStyle.Bold : FontStyle.Regular, GraphicsUnit.Pixel);
        }
        private int Px(float n) { return (int)Math.Round(n * scale); }
        private Rectangle Box(float x, float y, float w, float h)
        {
            return new Rectangle(Px(x), Px(y), Px(x+w)-Px(x), Px(y+h)-Px(y));
        }
        public static GraphicsPath Round(Rectangle r, int radius)
        {
            var path = new GraphicsPath();
            int d = Math.Min(2 * radius, Math.Min(r.Width, r.Height));
            path.AddArc(r.X,r.Y,d,d,180,90);
            path.AddArc(r.Right-d,r.Y,d,d,270,90);
            path.AddArc(r.Right-d,r.Bottom-d,d,d,0,90);
            path.AddArc(r.X,r.Bottom-d,d,d,90,90);
            path.CloseFigure();
            return path;
        }
        private void Card(Rectangle r, int radius, Color color, bool border)
        {
            r.Width--; r.Height--;
            using (var path = Round(r, Px(radius)))
            using (var b = new SolidBrush(color))
            using (var p = new Pen(edge, Math.Max(1, scale * .8f)))
            {
                g.FillPath(b, path);
                if (border) g.DrawPath(p, path);
            }
        }
        private void Label(string text, Font font, Color color, int x, int y, int w, int h, bool right = false)
        {
            if (w <= 0) return;
            using (var format = new StringFormat(StringFormat.GenericTypographic))
            using (var brush = new SolidBrush(color))
            {
                format.Alignment = right ? StringAlignment.Far : StringAlignment.Near;
                format.LineAlignment = StringAlignment.Center;
                format.Trimming = StringTrimming.EllipsisCharacter;
                format.FormatFlags = StringFormatFlags.NoWrap;
                g.DrawString(text, font, brush, Box(x,y,w,h), format);
            }
        }
        private void Line(int x, int y, int x2, int y2)
        {
            using (var pen = new Pen(edge)) g.DrawLine(pen, Px(x), Px(y), Px(x2), Px(y2));
        }
        private void Ring(int x, int y, int side, double? pct)
        {
            var r = Box(x,y,side,side);
            using (var p = new Pen(track, 2 * scale)) g.DrawEllipse(p,r);
            if (pct > 0)
            {
                using (var p = new Pen(pct > 85 ? alert : accent, 2 * scale))
                {
                    p.StartCap = p.EndCap = LineCap.Round;
                    g.DrawArc(p, r, -90f, (float)Math.Min(360, pct.Value * 3.6));
                }
            }
        }

        public void Draw(Graphics canvas, int width, Snapshot snap, bool open, bool mini, bool pinned, bool hover)
        {
            g = canvas;
            g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(bg);
            var data = snap.Data;
            int y = open ? PanelHeight : 0;
            Card(Box(0, 0, width, y + BarHeight), open ? 14 : 13, bg, true);
            if (open) Details(width, snap, pinned);
            if (open) Line(15, y, width-15, y);
            using (var brush = new SolidBrush(data.Running ? accent : gray))
                g.FillEllipse(brush, Box(11, y + 10, 6, 6));
            if (snap.Error != null || data.Turn == null)
            {
                string msg = snap.Error ?? (data.Running ? "等待本轮用量…" : "等待 Codex 上报用量");
                Label(msg, normal, gray, 25, y, width-35, BarHeight);
                return;
            }

            var t = data.Turn;
            Label("缓存", normal, gray, 24, y, 28, BarHeight);
            Label(Fmt.Percent(t.Hit), strong, accent, 53, y, 55, BarHeight);
            if (width > 180) {
                Line(109,y+7,109,y+19);
                Label(Fmt.Rate(data.TurnSpeed), normal, ink, 119, y, Math.Min(100,width-127), BarHeight);
            }
            if (!mini && width >= 380) {
                Line(218, y+7, 218, y+19);
                Label("↑ " + Fmt.Short(t.input_tokens), normal, gray, 228, y, 61, BarHeight);
                Label("↓ " + Fmt.Short(t.output_tokens), normal, gray, 291, y, 59, BarHeight);
            }
            if (!mini && width >= 295) {
                int x = width-75;
                Line(x-10,y+7,x-10,y+19);
                Ring(x, y+7, 12, data.Context);
                Label(Fmt.Percent(data.Context), normal, ink, x+19, y, 53, BarHeight);
            }
            if (hover || pinned)
            {
                using (var p = new Pen(accent, Math.Max(1,scale)))
                    g.DrawLine(p, Px(width/2-10), Px(y+BarHeight-2), Px(width/2+10), Px(y+BarHeight-2));
            }
        }

        private static string Value(Tokens t, int i)
        {
            if (t == null) return Fmt.Empty;
            switch (i)
            {
                case 0: return Fmt.Percent(t.Hit);
                case 1: return Fmt.Count(t.input_tokens);
                case 2: return Fmt.Count(t.cached_input_tokens);
                case 3: return Fmt.Count(t.Miss);
                case 4: return Fmt.Count(t.cache_write_input_tokens);
                case 5: return Fmt.Count(t.output_tokens);
                case 6: return Fmt.Count(t.reasoning_output_tokens);
                default: return Fmt.Empty;
            }
        }
        private string Quota(Limit l)
        {
            if (l == null || !l.used_percent.HasValue || !l.window_minutes.HasValue) return "";
            var min = l.window_minutes.Value;
            string span = min % 1440 == 0 ? min/1440 + "天" : min%60 == 0 ? min/60+"h" : min+"m";
            return span + " 余 " + Fmt.Percent(Math.Max(0, 100-l.used_percent.Value));
        }
        private void Details(int w, Snapshot snap, bool pinned)
        {
            var d = snap.Data;
            Label("Ciallo", title, ink, 16, 9, 65, 24);
            string state = d.Aborted ? "已中断" : d.Running ? "生成中" : d.Updated.HasValue ? "已完成" : "等待中";
            string source = (pinned ? "已固定" : "最近活跃") + (snap.Session == null ? "" : "  ·  " + snap.Session.ShortId);
            Label(state + "  ·  " + d.Steps + " 步", small, gray, 80, 10, 120, 24);
            Label(source, small, gray, w-164, 10, 148, 24, true);

            int col = (w - 104) / 3, first = w-16-col*3;
            var groups = new[] { d.Last, d.Turn, d.Total };
            string[] labels = { "最近请求", "本轮", "整个会话" };
            string[] names = { "缓存命中", "输入", "缓存读取", "未命中", "缓存写入", "输出", "推理" };
            Label("Token", small, gray, 16, 43, 72, 20);
            for (int i=0; i<3; i++) Label(labels[i],small,gray,first+i*col,43,col,20,true);
            Card(Box(9, 67, w-18, 25), 7, tint, false);
            for (int r=0; r<7; r++)
            {
                int y = 68 + r*23;
                Label(names[r],normal,r==0 ? accent : gray,16,y,70,22);
                for (int i=0; i<3; i++)
                    Label(Value(groups[i],r), r==0 ? strong : normal, r==0 ? accent : ink, first+i*col,y,col,22,true);
            }
            Line(16,235,w-16,235);
            Ring(18,249,14,d.Context);
            string ctx = "上下文 " + Fmt.Percent(d.Context);
            if (w >= 375 && d.Last != null && d.Window > 0)
                ctx += "  ·  " + Fmt.Short(d.Last.total_tokens ?? (d.Last.input_tokens + d.Last.output_tokens)) + " / " + Fmt.Short(d.Window);
            Label(ctx,normal,ink,42,244,w-154,23);
            Label(Fmt.Rate(d.TurnSpeed),normal,ink,w-116,244,100,23,true);
            Label("首 token  " + Fmt.Time(d.FirstMs),normal,gray,16,269,w/2-16,22);
            Label("本轮用时  " + Fmt.Time(d.Duration(DateTimeOffset.UtcNow)),normal,gray,w/2,269,w/2-16,22,true);
            string quota = d.Quota == null ? "" : (Quota(d.Quota.primary) + "    " + Quota(d.Quota.secondary)).Trim();
            Label(quota == "" ? "速度为估算值，含首字等待，不计工具执行。" : quota,small,gray,16,297,w-32,19);
            Label("单击收起    ·    拖动定位    ·    右键设置",small,gray,16,319,w-32,19);
        }
        public void Dispose() { normal.Dispose(); strong.Dispose(); title.Dispose(); small.Dispose(); }
    }
}

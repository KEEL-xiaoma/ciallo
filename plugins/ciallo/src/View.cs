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
        private bool hideTitles;
        private string lastName, fittedName;
        private int lastRoom;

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

        public static string Message(Snapshot s)
        {
            if (s.Error != null) return s.Error;
            if (s.Selecting) return "等待识别对话";
            if (s.Session == null) return "正在同步用量";
            if (s.Data.Running) return "等待本轮用量";
            return "本轮暂无用量";
        }

        private void Header(int w, Snapshot s, bool pinned)
        {
            var d = s.Data;
            string scope = pinned ? "固定对话" : "当前对话";
            string status = "";
            if (s.Ready)
            {
                string state = d.Aborted ? "已中断" : d.Running ? "生成中" : "已完成";
                status = state + "  ·  " + d.Steps + " 步";
            }
            string name = SessionLabels.Name(s.Session, hideTitles);
            if (!String.IsNullOrEmpty(name))
            {
                // Reserve the ID independently so a long title can never push
                // the only unambiguous identifier out of a narrow panel.
                int room = w-98;
                if (name != lastName || room != lastRoom)
                {
                    using (var format = new StringFormat(StringFormat.GenericTypographic))
                    {
                        format.FormatFlags = StringFormatFlags.NoWrap;
                        fittedName = SessionLabels.Fit(name, 48, candidate =>
                            g.MeasureString(candidate, title, 32767, format).Width <= Px(room-3));
                    }
                    lastName = name;
                    lastRoom = room;
                }
                Label(fittedName, title, ink, 16, 5, room, 21);
                Label(s.Session.ShortId, normal, gray, w-77, 5, 61, 21, true);
                Label(scope, small, pinned ? accent : gray, 16, 25, 55, 17);
                Label(status, small, gray, 75, 25, w-91, 17);
                return;
            }
            Label(scope, title, ink, 16, 9, 72, 24);
            Label(status, small, gray, 94, 10, w-226, 24);
            string source = s.Session == null ? "Ciallo" : "Ciallo  ·  " + s.Session.ShortId;
            Label(source, small, gray, w-132, 10, 116, 24, true);
        }

        private void Center(string text, Font font, Color color, int w, int y, int h)
        {
            using (var format = new StringFormat(StringFormat.GenericTypographic))
            using (var brush = new SolidBrush(color))
            {
                format.Alignment = format.LineAlignment = StringAlignment.Center;
                format.FormatFlags = StringFormatFlags.NoWrap;
                g.DrawString(text, font, brush, Box(10,y,w-20,h), format);
            }
        }

        // Draw in logical pixels. The strip and the panel use the same orbit;
        // there are no external assets, animation frames or simulated progress.
        private void Spark(float x, float y, float r, Color color)
        {
            float k = r * .14f, h = r * 1.18f;
            using (var path = new GraphicsPath())
            using (var b = new SolidBrush(color))
            {
                path.AddBezier(x,y-h, x+k,y-k, x+k,y-k, x+r,y);
                path.AddBezier(x+r,y, x+k,y+k, x+k,y+k, x,y+h);
                path.AddBezier(x,y+h, x-k,y+k, x-k,y+k, x-r,y);
                path.AddBezier(x-r,y, x-k,y-k, x-k,y-k, x,y-h);
                path.CloseFigure();
                g.FillPath(b,path);
            }
        }

        private void Orbit(float x, float y, float rx, float ry, bool panel, long elapsed)
        {
            var state = g.Save();
            try
            {
                g.ScaleTransform(scale,scale);
                g.TranslateTransform(x,y);
                double t = Math.Min(7500,elapsed) * .001;
                double sweep = 1 - Math.Pow(Math.Max(0,1-t/1.12),3);
                float pulse = (float)(.5 + .5 * Math.Sin(t*3.8 - .9));
                float size = (panel ? 19f : 6.3f) * (.72f + .26f*(float)sweep + .12f*pulse);
                float lift = panel ? 20f : 4.5f;
                float slope = -lift / rx;
                float halo = size * (panel ? 2.65f : 1.8f);
                using (var path = new GraphicsPath())
                {
                    path.AddEllipse(-halo,-halo,halo*2,halo*2);
                    using (var glow = new PathGradientBrush(path))
                    {
                        glow.CenterColor = Color.FromArgb(58,accent);
                        glow.SurroundColors = new[] {Color.FromArgb(0,accent)};
                        g.FillPath(glow,path);
                    }
                }
                using (var path = new GraphicsPath())
                using (var pen = new Pen(Color.FromArgb(panel ? 94 : 106,accent),panel ? 1 : .85f))
                {
                    path.AddEllipse(-rx,-ry,rx*2,ry*2);
                    using (var shear = new Matrix(1,slope,0,1,0,0)) path.Transform(shear);
                    g.DrawPath(pen,path);
                    if (panel)
                    {
                        using (var second = new Matrix(1.12f,-slope*1.85f,0,.72f,0,0)) path.Transform(second);
                        pen.Color = Color.FromArgb(43,accent);
                        g.DrawPath(pen,path);
                    }
                }
                for (int i=0; i<3; i++)
                {
                    double a = i*2.094 + .7 + sweep*4.9 + t*1.12;
                    float reach = i==0 ? 1f : (float)(1-sweep);
                    if (i!=0 && reach*rx < size*.85f) continue;
                    Color c = i==1 ? alert : accent;
                    float r = (panel ? 2.8f : 1.5f) * (i==0 ? 1f : .73f);
                    using (var dot = new SolidBrush(c))
                    {
                        for (int j=6;j>=0;j--)
                        {
                            double angle = a - j*.092;
                            float xx = reach * rx * (float)Math.Cos(angle);
                            float yy = reach * ry * (float)Math.Sin(angle) + xx*slope;
                            float radius = r * (1-j*.125f);
                            dot.Color = Color.FromArgb(245-j*34,c);
                            g.FillEllipse(dot,xx-radius,yy-radius,2*radius,2*radius);
                        }
                    }
                }
                Spark(0,0,size,accent);
                if (panel)
                {
                    Spark(0,0,size*.36f,bg);
                    Spark(rx*.64f,-34,3+pulse*2,alert);
                    Spark(-rx*.72f,31,4-pulse,accent);
                    Spark(-rx*.40f,-32,2.6f,Color.FromArgb(150,accent));
                    Spark(rx*.42f,34,2.2f,Color.FromArgb(160,accent));
                }
                else if (rx >= 23)
                {
                    Spark(rx*.46f,-5,1.8f+pulse*.7f,alert);
                    Spark(-rx*.56f,5,1.7f,accent);
                }
            }
            finally { g.Restore(state); }
        }

        private void Waiting(int w, int y, Snapshot s, bool pinned, long elapsed)
        {
            string msg = Message(s);
            if (elapsed >= 7500 && s.Error == null && s.Session == null)
                msg = s.Selecting ? "右键固定对话" : "等待本地记录";
            if (y > 0)
            {
                Header(w,s,pinned);
                Orbit(w/2f,133,Math.Min(104,w/3f),22,true,elapsed);
                Center(msg,title,s.Error == null ? ink : alert,w,196,26);
                string note = s.Selecting ? "打开本地对话，或右键固定会话" :
                    s.Error != null ? "正在重试，可右键切换会话" :
                    s.Session == null ? "等待本地会话记录" : "收到新的用量记录后自动显示";
                Center(note,normal,gray,w,226,22);
                Label("单击收起    ·    拖动定位    ·    右键设置",small,gray,16,319,w-32,19);
                Line(15,y,w-15,y);
            }
            Label(pinned ? "固定对话" : "当前对话",strong,ink,13,y,55,BarHeight);
            float end = w - (s.Error == null ? 94 : 105);
            float start = 75;
            if (end > start + 26) Orbit((end+start)/2,y+13,Math.Min(61,(end-start)/2),5.1f,false,elapsed);
            else Spark((end+start)*scale/2,(y+13)*scale,5*scale,accent);
            Label(msg,normal,s.Error == null ? gray : alert,w-111,y,98,BarHeight,true);
        }

        public void Draw(Graphics canvas, int width, Snapshot snap, bool open, bool mini, bool pinned, bool hover,
            long elapsed = 7500, bool hideNames = false)
        {
            g = canvas;
            hideTitles = hideNames;
            if (hideTitles || snap.Session == null) lastName = fittedName = null;
            g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(bg);
            var data = snap.Data;
            int y = open ? PanelHeight : 0;
            Card(Box(0, 0, width, y + BarHeight), open ? 14 : 13, bg, true);
            if (!snap.Ready)
            {
                Waiting(width,y,snap,pinned,elapsed);
                return;
            }
            if (open) Details(width, snap, pinned);
            if (open) Line(15, y, width-15, y);
            if (elapsed < 290)
            {
                float fade = 1 - elapsed/290f;
                Spark(14*scale,(y+13)*scale,(3+4.5f*fade)*scale,accent);
            }
            else
                using (var brush = new SolidBrush(data.Running ? accent : gray))
                    g.FillEllipse(brush, Box(11, y + 10, 6, 6));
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
            Header(w,snap,pinned);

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

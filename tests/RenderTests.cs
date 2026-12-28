using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Runtime.InteropServices;
using Ciallo;

class RenderTests
{
    // Deterministic local render of the real control using only synthetic counts.
    static Tokens Tokens(long n, long hit, long output, long reasoning)
    {
        return new Tokens { input_tokens=n, cached_input_tokens=hit, cache_write_input_tokens=0,
            output_tokens=output, reasoning_output_tokens=reasoning, total_tokens=n+output };
    }
    static Bitmap Frame(int w, bool open, float scale, bool dark, Snapshot sample, long ms,
        bool hide = false, bool pinned = false)
    {
        int h = View.BarHeight + (open ? View.PanelHeight : 0);
        var image = new Bitmap((int)Math.Round(w*scale), (int)Math.Round(h*scale),PixelFormat.Format24bppRgb);
        using (var canvas = Graphics.FromImage(image))
        using (var renderer = new View(scale,dark))
            renderer.Draw(canvas,w,sample,open,w<=222,pinned,false,ms,hide);
        return image;
    }
    static bool Same(Bitmap a, Bitmap b)
    {
        return SameArea(a,b,new Rectangle(0,0,a.Width,a.Height));
    }
    static bool SameArea(Bitmap a, Bitmap b, Rectangle area)
    {
        var first = a.LockBits(area,ImageLockMode.ReadOnly,PixelFormat.Format24bppRgb);
        var second = b.LockBits(area,ImageLockMode.ReadOnly,PixelFormat.Format24bppRgb);
        try
        {
            int length = area.Width*3;
            var one = new byte[length];
            var two = new byte[length];
            for (int row=0; row<area.Height; row++)
            {
                Marshal.Copy(IntPtr.Add(first.Scan0, first.Stride*row),one,0,length);
                Marshal.Copy(IntPtr.Add(second.Scan0, second.Stride*row),two,0,length);
                for (int i=0; i<length; i++) if (one[i]!=two[i]) return false;
            }
            return true;
        }
        finally { a.UnlockBits(first); b.UnlockBits(second); }
    }

    static void Named(string dest, Snapshot ready)
    {
        const string longName = "跨年短片校对 · 字幕、节奏与片尾动画的最后一轮调整 🎞️";
        using (var shared = new View(1f,false))
        {
            string id = ready.Session.Id;
            for (int i=0; i<6; i++)
            {
                if (i == 2) id = "00000000-0000-0000-0000-000000123abc";
                string name = i<2 ? "海报 · 版式与配色" : i==2 ? "片头" : longName;
                bool hide = i==1;
                int w = i==4 ? 325 : 426;
                var frame = new Snapshot(new Session { Id=id, Name=name }, ready.Data);
                using (var expected=Frame(w,true,1f,false,frame,685,hide))
                using (var actual = new Bitmap(w,expected.Height,PixelFormat.Format24bppRgb))
                {
                    using (var canvas = Graphics.FromImage(actual))
                        shared.Draw(canvas,w,frame,true,false,false,false,685,hide);
                    if (!Same(actual,expected)) throw new Exception("Stale title after privacy, route, rename or width change.");
                }
            }
        }
        int count = 0;
        foreach (bool dark in new[] {true,false})
        foreach (float scale in new[] {1f,1.25f,1.5f,2f})
        foreach (int width in new[] {325,426})
        foreach (bool waiting in new[] {false,true})
        {
            Meter data = waiting ? new Meter { Running=true } : ready.Data;
            var original = new Snapshot(ready.Session,data);
            var named = new Snapshot(new Session { Id=ready.Session.Id, Name=longName },data);
            var shorter = new Snapshot(new Session { Id=ready.Session.Id, Name="封面排版" },data);
            var different = new Snapshot(new Session { Id="00000000-0000-0000-0000-000000123abc", Name=longName },data);
            int right = (int)Math.Round(72*scale);
            var nameArea = new Rectangle((int)Math.Round(width*scale)-right,0,right,(int)Math.Round(35*scale));
            var scopeArea = new Rectangle(0,0,(int)Math.Round(80*scale),(int)Math.Round(41*scale));
            using (var standard=Frame(width,true,scale,dark,original,685,false,true))
            using (var shown=Frame(width,true,scale,dark,named,685,false,true))
            using (var hidden=Frame(width,true,scale,dark,named,685,true,true))
            using (var alternate=Frame(width,true,scale,dark,shorter,685,false,true))
            using (var another=Frame(width,true,scale,dark,different,685,false,true))
            using (var privateOther=Frame(width,true,scale,dark,shorter,685,true,true))
            using (var hiddenID=Frame(width,true,scale,dark,different,685,true,true))
            using (var noID=Frame(width,true,scale,dark,new Snapshot(new Session {Id=different.Session.Id},data),685,false,true))
            {
                if (!Same(privateOther,hidden) || !Same(hiddenID,hidden) || Same(shown,hidden))
                    throw new Exception("Private panel should hide both names and identifiers.");
                if (SameArea(shown,alternate,nameArea) || SameArea(alternate,standard,nameArea))
                    throw new Exception("Expected the conversation name at the right edge.");
                if (!SameArea(shown,alternate,scopeArea) || !SameArea(shown,standard,scopeArea))
                    throw new Exception("The title overlapped the conversation mode or status.");
                if (!Same(shown,another) || !Same(standard,noID))
                    throw new Exception("An ID changed the pixels of the details panel.");
                int below = (int)Math.Ceiling(43*scale);
                if (!SameArea(shown,hidden,new Rectangle(0,below,shown.Width,shown.Height-below)))
                    throw new Exception("Name changed usage table or waiting content.");
                if (scale == 1.5f || scale == 1f)
                {
                    string path = Path.Combine(dest,"title-"+(dark?"night":"day")+"-"+width+"-"+(int)(scale*100));
                    shown.Save(path+(waiting?"-waiting":"")+".png",ImageFormat.Png);
                    if (!waiting && width==426) hidden.Save(path+"-hidden.png",ImageFormat.Png);
                }
                count++;
            }
        }
        using (var sheet = new Bitmap(1596,572))
        using (var canvas = Graphics.FromImage(sheet))
        {
            canvas.Clear(Color.FromArgb(230,235,233));
            int x = 25;
            for (int n=0; n<3; ++n)
            {
                var session = new Session { Id=ready.Session.Id, Name=n==0 ? "海报 · 版式与配色" : longName };
                var sample = new Snapshot(session, ready.Data);
                using (var b=Frame(n==0?426:325,true,1.4f,n==1,sample,685,n==2,n==1))
                {
                    var state = canvas.Save();
                    using (var outline=View.Round(new Rectangle(x,25,b.Width,b.Height),20))
                        canvas.SetClip(outline);
                    canvas.DrawImageUnscaled(b,x,25);
                    canvas.Restore(state);
                    x += b.Width+20;
                }
            }
            sheet.Save(Path.Combine(dest,"title-preview.png"),ImageFormat.Png);
        }
        Console.WriteLine("{0} title layouts passed top-right name, privacy and content pixel checks.",count);
    }
    static void Waiting(string dest, Snapshot ready)
    {
        var syncing = new Snapshot { Selecting=false };
        var waiting = new Snapshot(ready.Session,new Meter { Running=true });
        var stale = new Snapshot(ready.Session,new Meter { Running=true, Last=ready.Data.Last,
            Total=ready.Data.Total, Steps=72, FirstMs=1234, Window=5000 });
        using (var clean=Frame(426,true,1,true,waiting,470))
        using (var hidden=Frame(426,true,1,true,stale,470))
        using (var later=Frame(426,true,1,true,waiting,940))
        {
            if (!Same(clean,hidden)) throw new Exception("Waiting panel exposed stale fields.");
            if (Same(clean,later)) throw new Exception("Animation did not advance.");
        }
        int count=0;
        foreach (bool dark in new[] {true,false})
        foreach (float scale in new[] {1f,1.25f,1.5f,2f})
        foreach (int w in new[] {198,222,307,425,325,426})
        foreach (var s in new[] {syncing, waiting, new Snapshot(), new Snapshot { Error="暂时读不到用量" }})
        {
            using (var b=Frame(w,w==325 || w==426,scale,dark,s,820))
            {
                if (s==syncing && (scale==1 || (scale==1.5f && w==325)))
                    b.Save(Path.Combine(dest,(dark?"night":"day")+"-sync-"+w+"-"+(int)(scale*100)+".png"),ImageFormat.Png);
                count++;
            }
        }
        using (var sheet = new Bitmap(898,504))
        using (var canvas = Graphics.FromImage(sheet))
        {
            canvas.Clear(Color.FromArgb(225,230,228));
            for (int i=0;i<2;i++)
            {
                int x=16+i*440;
                using (var b=Frame(426,true,1,i==0,i==0?syncing:ready,685))
                    canvas.DrawImageUnscaled(b,x,14);
                using (var b=Frame(425,false,1,i==0,waiting,620))
                    canvas.DrawImageUnscaled(b,x,402);
                using (var b=Frame(222,false,1,i==0,syncing,170))
                    canvas.DrawImageUnscaled(b,x,439);
                using (var b=Frame(198,false,1,i==0,new Snapshot { Error="暂时读不到用量" },7500))
                    canvas.DrawImageUnscaled(b,x+228,439);
            }
            sheet.Save(Path.Combine(dest,"preview.png"),ImageFormat.Png);
        }
        Console.WriteLine("{0} waiting layouts, animated frames and stale-data mask passed.",count);
    }
    static void Main(string[] args)
    {
        var d = new Meter { Last=Tokens(60128,57920,376,102), Turn=Tokens(319744,299648,2396,640),
            Total=Tokens(1406528,1216512,12875,4138), Window=258400, FirstMs=845, ElapsedMs=89216,
            Updated=DateTimeOffset.UtcNow, Steps=6 };
        var sample = new Snapshot(new Session { Id="00000000-0000-0000-0000-00000000c1a0" },d);
        // Supply timing via real event decoding and retain a synthetic multi-step table.
        var time = new Meter();
        time.Feed("{\"type\":\"event_msg\",\"timestamp\":\"2026-02-01T00:00:00Z\",\"payload\":{\"type\":\"task_started\"}}");
        time.Feed("{\"type\":\"response_item\",\"timestamp\":\"2026-02-01T00:00:10Z\",\"payload\":{\"type\":\"message\",\"role\":\"assistant\"}}");
        time.Feed("{\"type\":\"event_msg\",\"timestamp\":\"2026-02-01T00:00:10Z\",\"payload\":{\"type\":\"token_count\",\"info\":{\"last_token_usage\":{\"input_tokens\":1234,\"output_tokens\":376}}}}");
        time.Turn = d.Turn; time.Total=d.Total; time.Last=d.Last; time.Window=d.Window;
        time.FirstMs=d.FirstMs; time.ElapsedMs=d.ElapsedMs; time.Steps=6; time.Running=false;
        sample.Data=time;
        foreach (bool dark in new[] {true,false})
        foreach (float scale in new[] {1f,1.25f,1.5f,2f})
        foreach (int width in new[] {222,307,425,426,325})
        {
            bool open = width==426 || width==325;
            int h = View.BarHeight + (open ? View.PanelHeight : 0);
            using (var image = new Bitmap((int)Math.Round(width*scale),(int)Math.Round(h*scale),PixelFormat.Format24bppRgb))
            using (var canvas=Graphics.FromImage(image))
            using (var v=new View(scale,dark))
            {
                v.Draw(canvas,width,sample,open,width==222,false,false);
                if (scale==1 || (scale==1.5f && width==426))
                    image.Save(Path.Combine(args[0], (dark?"dark":"light")+"-"+width+"-"+((int)(scale*100))+".png"),ImageFormat.Png);
            }
        }
        Console.WriteLine("40 layout renders completed.");
        Waiting(args[0],sample);
        Named(args[0],sample);
    }
}

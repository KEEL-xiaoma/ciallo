using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using Ciallo;

class RenderTests
{
    // Deterministic local render of the real control using only synthetic counts.
    static Tokens Tokens(long n, long hit, long output, long reasoning)
    {
        return new Tokens { input_tokens=n, cached_input_tokens=hit, cache_write_input_tokens=0,
            output_tokens=output, reasoning_output_tokens=reasoning, total_tokens=n+output };
    }
    static Bitmap Frame(int w, bool open, float scale, bool dark, Snapshot sample, long ms)
    {
        int h = View.BarHeight + (open ? View.PanelHeight : 0);
        var image = new Bitmap((int)Math.Round(w*scale), (int)Math.Round(h*scale),PixelFormat.Format24bppRgb);
        using (var canvas = Graphics.FromImage(image))
        using (var renderer = new View(scale,dark))
            renderer.Draw(canvas,w,sample,open,w<=222,false,false,ms);
        return image;
    }
    static bool Same(Bitmap a, Bitmap b)
    {
        for (int y=0; y<a.Height; y++)
        for (int x=0; x<a.Width; x++)
            if (a.GetPixel(x,y) != b.GetPixel(x,y)) return false;
        return true;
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
    }
}

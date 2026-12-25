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
    }
}

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Text;
using System.Threading;
using System.Windows.Forms;
using System.Web.Script.Serialization;
using Ciallo;
using Reader = Ciallo.Monitor;

internal static class TitleTests
{
    private static readonly Encoding Utf8 = new UTF8Encoding(false);
    private static readonly string A = "04030201-0000-0000-0000-000000a1b2c3";
    private static readonly string B = "04030201-0000-0000-0000-000000a1b2c4";
    private static int checks;
    private static void Check(bool ok, string name)
    {
        if (!ok) throw new Exception("Failed: " + name);
        checks++;
    }
    private static void Await(Func<bool> ok, string name)
    {
        var timer = Stopwatch.StartNew();
        while (!ok() && timer.ElapsedMilliseconds < 4500) Thread.Sleep(15);
        Check(ok(), name);
    }
    private static string Row(string id, string name)
    {
        return new JavaScriptSerializer().Serialize(new { id=id, thread_name=name }) + "\n";
    }
    private static void RawIndex(string home, string index)
    {
        var session = new Session { Id=A, File="synthetic" };
        var list = new List<Session> { session, new Session { Id=B } };
        var titles = new NameIndex(home);
        Check(titles.Attach(list)==list && !File.Exists(index), "missing optional index");
        File.WriteAllText(index, "\ufeff" + Row(B,"资料 B") + Row(A,"曾用名") +
            "{\"thread_name\":\"中\\u6587 \\\"A\\\" \\\\ 路径\",\"id\":\""+A.ToUpperInvariant()+"\"}\r\n" +
            "{bad}\n" + Row("invalid-id","错名") + "{\"id\":\"" + A + "\",\"thread_name\":42}\n" +
            "{\"id\":\"" + A + "\",\"thread_name\":\"尚未写完", Utf8);
        var named = titles.Attach(new List<Session>(list));
        Check(named[0].Name=="中文 \"A\" \\ 路径", "escapes, upper-case UUID and incomplete EOF");
        Check(named[1].Name=="资料 B", "independent title and BOM");
        Check(session.Name == null && named[0].File=="synthetic", "old frame remains immutable");
        Check(titles.Attach(named)==named, "unchanged list kept");
        File.AppendAllText(index, "\"}", Utf8);
        Check(titles.Attach(new List<Session>(list))[0].Name=="尚未写完", "complete last line without LF");
        File.AppendAllText(index, "\n"+Row(A,"  ") + Row(B,"跨行\n换行\t测试"), Utf8);
        var cleared = titles.Attach(new List<Session>(list));
        Check(cleared[0].Name==null && cleared[1].Name=="跨行 换行 测试", "empty rename clears prior name");
        File.WriteAllText(index, Row(A,"有效旧名") + Row(A,new string('x',33000)) +
            "{\"id\":\""+A+"\",\"thread_name\":\"深层\",\"x\":[[[[[[[[[[[[3]]]]]]]]]]]]}\n", Utf8);
        using (var stream = new FileStream(index, FileMode.Append, FileAccess.Write, FileShare.ReadWrite))
            stream.Write(new byte[] { 123, 34, 255, 34, 125, 10 },0,6);
        Check(titles.Attach(new List<Session>(list))[0].Name=="有效旧名", "bad UTF-8, oversized and deep rows skipped");
        using (var locked = new FileStream(index,FileMode.Open,FileAccess.ReadWrite,FileShare.None))
        {
            locked.SetLength(0);
            Check(titles.Attach(new List<Session>(named))[0].Name==null, "busy index falls back");
        }
        File.WriteAllText(index,"",Utf8);
        Check(titles.Attach(new List<Session>(named))[0].Name==null, "empty index clears cached name");
    }
    private static void Presentation(string home)
    {
        Check(SessionLabels.Clean("  \t行\n内\r\n空\u202e格  \u0007 ")=="行 内 空格", "clean direction and controls");
        Check(SessionLabels.Clean("\udc01坏\ud801")=="坏", "strip orphan surrogates");
        Check(SessionLabels.Clean(" \t ") == null, "blank label");
        Check(SessionLabels.Clean("A"+new string('\u0301',16000)).Length<=384, "hard bound on combining marks");
        Check(SessionLabels.Fit("中😀文字",2,null)=="中😀…", "preserve emoji");
        Check(SessionLabels.Fit("中e\u0301文字",2,null)=="中e\u0301…", "preserve combining sequence");
        Check(SessionLabels.Fit("中👩‍💻文字",2,null)=="中…", "do not split a joined emoji");
        var a = new Session { Id=A, Name="海报 & 图标", Modified=new DateTime(2026,2,1,13,25,0,DateTimeKind.Local) };
        var b = new Session { Id=B, Name=a.Name, Modified=a.Modified };
        string label = SessionLabels.Menu(a,false,null);
        Check(label=="固定  海报 && 图标  ·  02/01 13:25  ·  a1b2c3", "literal ampersand and unambiguous time");
        Check(SessionLabels.Menu(b,false,null)!=label, "same title and minute, different ID");
        Check(SessionLabels.Panel(a,false)=="海报 & 图标", "panel uses only the human-readable name");
        Check(SessionLabels.Panel(a,false)==SessionLabels.Panel(b,false), "IDs never leak into duplicate titles");
        Check(SessionLabels.Panel(a,true)=="名称已隐藏", "private header never reveals name or ID");
        Check(SessionLabels.Panel(new Session { Id=A },false)=="暂无名称" &&
            SessionLabels.Panel(new Session { Id=B, Name="   " },false)=="暂无名称", "missing name without ID fallback");
        Check(SessionLabels.Panel(null,false)=="Ciallo", "no session while selecting");
        Check(SessionLabels.Tip(a,false)=="海报 & 图标  ·  a1b2c3", "tooltip needs no shortcut escaping");
        Check(SessionLabels.Menu(a,true,null)=="固定  02/01 13:25  ·  a1b2c3" &&
            SessionLabels.Tip(a,true)=="a1b2c3" && SessionLabels.Name(a,true)==null, "hide across surfaces");
        Check(SessionLabels.Tip(null,false)=="", "no title before target is known");
        a.Name = SessionLabels.Clean(new string('长',700));
        Check(a.Name.Length<=101 && SessionLabels.Tip(a,false).Length<80, "bounded tooltip and cached title");
        Check(SessionLabels.Menu(a,false,s => s.Length<=8).Contains("长长长长长长长…  ·  02/01"), "narrow menu budget");
        Check(SessionLabels.Menu(a,false,s => false)==SessionLabels.Menu(a,true,null), "always leave room for identity");
        string pref = Path.Combine(home,"synthetic-setting.txt");
        Check(!TitlePreference.Read(pref) && !File.Exists(pref), "default without creating a file");
        Check(TitlePreference.Save(pref,true) && TitlePreference.Read(pref) && File.ReadAllText(pref)=="hidden",
            "persist only the privacy flag");
        Check(TitlePreference.Save(pref,false) && !TitlePreference.Read(pref),"persist visible preference");
        using (var locked = new FileStream(pref, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
            Check(TitlePreference.Read(pref) && !TitlePreference.Save(pref,false), "fail private on locked preference");
        string pause = Path.Combine(home,"synthetic-pause");
        Check(!App.Paused(pause), "missing pause marker");
        File.WriteAllText(pause,"paused",Utf8);
        Check(App.Paused(pause), "read old pause marker");
        File.WriteAllText(pause,"resumed",Utf8);
        Check(!App.Paused(pause) && File.Exists(pause), "resume without deleting marker");
    }
    private static void LiveUpdates(string home, string index)
    {
        string dir = Directory.CreateDirectory(Path.Combine(home,"sessions","2026","06","17")).FullName;
        string metadata = "{\"type\":\"session_meta\",\"payload\":{\"originator\":\"codex_work_desktop\",\"id\":\"";
        string usage = "{\"type\":\"event_msg\",\"timestamp\":\"2026-06-17T00:00:01Z\",\"payload\":{\"type\":\"token_count\","+
            "\"info\":{\"last_token_usage\":{\"input_tokens\":112,\"output_tokens\":3}}}}\n";
        string file = Path.Combine(dir,"rollout-"+A+".jsonl");
        File.WriteAllText(file,metadata+A+"\"}}\n"+usage,Utf8);
        File.WriteAllText(Path.Combine(dir,"rollout-"+B+".jsonl"),metadata+B+"\"}}\n",Utf8);
        File.WriteAllText(index, Row(A,"海报")+Row(B,"图标"), Utf8);
        using (var monitor = new Reader(home))
        {
            monitor.Follow(A);
            Await(() => monitor.Current.Ready && monitor.Current.Session.Name=="海报","named active session");
            var old = monitor.Current;
            File.AppendAllText(index,Row(A,"海报修订"),Utf8);
            Await(() => monitor.Current.Ready && monitor.Current.Session.Name=="海报修订","rename with no new usage");
            Check(SessionLabels.Panel(monitor.Current.Session,false)=="海报修订","renamed title in active panel");
            Check(old.Session.Name=="海报" && monitor.Current.Data.Turn.input_tokens==112 &&
                monitor.Current.Data.Steps==1, "rename preserves token accounting and previous frame");
            monitor.Pin=B;
            Await(() => monitor.Current.Session!=null && monitor.Current.Session.Name=="图标","show title while waiting");
            Check(SessionLabels.Panel(monitor.Current.Session,false)=="图标","pending title switches with UUID");
            monitor.Follow(A);
            File.AppendAllText(index,Row(B,"海报修订"),Utf8);
            Await(() => monitor.Current.Session!=null && monitor.Current.Session.Name=="海报修订","pinned rename without usage");
            Check(!monitor.Current.Ready && monitor.Current.Session.Id==B && monitor.Pin==B, "titles never choose a session");
            monitor.Pin=null;
            Await(() => monitor.Current.Ready && monitor.Current.Session.Id==A,"unpin follows selected UUID");
            using (var locked = new FileStream(index,FileMode.Open,FileAccess.ReadWrite,FileShare.None))
            {
                locked.Position = locked.Length;
                locked.WriteByte(10);
                locked.Flush();
                File.AppendAllText(file,usage,Utf8);
                Await(() => monitor.Current.Ready && monitor.Current.Data.Steps==2 &&
                    monitor.Current.Session.Name==null,"locked index does not block updates");
            }
            Await(() => monitor.Current.Ready && monitor.Current.Session.Name=="海报修订","recover after writer release");
            File.WriteAllText(index,"",Utf8);
            Await(() => monitor.Current.Ready && monitor.Current.Session.Name==null,"drop title after index reset");
            Check(monitor.Current.Data.Turn.input_tokens==224,"index reset preserves usage");
        }
    }
    // Exercise the real menu items entirely off screen. No application window,
    // notification icon, system input, real account data or desktop state.
    private static void Menu(string output)
    {
        var now = new DateTime(2026,12,28,18,10,00,DateTimeKind.Local);
        var sessions = new[] {
            new Session { Id=A, Modified=now, Name="海报 & 图标" },
            new Session { Id=B, Modified=now, Name="海报 & 图标" },
            new Session { Id="00000000-0000-0000-0000-000000f0a144", Modified=now.AddMinutes(-7),
                Name="跨年短片校对 · 字幕、节奏与片尾动画的最后一轮调整" },
            new Session { Id="00000000-0000-0000-0000-000000f0a123", Modified=now.AddDays(-1) }
        };
        string selected = null;
        using (var menu = new ContextMenuStrip { ShowItemToolTips=true })
        {
            var privacy = new ToolStripMenuItem("隐藏会话名称");
            menu.Items.Add(privacy);
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add("跟随当前对话");
            foreach (var s in sessions)
                menu.Items.Add(Strip.PinItem(s,false,menu.Font,455,B,id => selected=id));
            var one = (ToolStripMenuItem)menu.Items[3];
            var two = (ToolStripMenuItem)menu.Items[4];
            Check(one.Text.Contains("&&") && one.ToolTipText.Contains(" & "),"menu shortcuts do not corrupt labels");
            Check(two.Checked && !one.Checked && two.ToolTipText.EndsWith("a1b2c4"),"correct duplicate-name selection");
            one.PerformClick();
            Check(selected==A,"pin callback resolves exact UUID");
            two.PerformClick();
            Check(selected==B,"second duplicate pins independently");
            Check(menu.Items[5].Text.Contains("…") && menu.Items[5].ToolTipText.Contains("最后一轮"),
                "menu width clipped independently of tooltip");
            Check(menu.Items[6].Text=="固定  12/27 18:10  ·  f0a123","nameless fallback");
            RenderMenu(menu,Path.Combine(output,"menu.png"));
            Strip.HideMenuTitles(menu);
            privacy.Checked=true;
            for (int i=0; i<sessions.Length; ++i)
            {
                var item = menu.Items[i+3];
                Check(item.Text==SessionLabels.Menu(sessions[i],true,null) && item.ToolTipText==sessions[i].ShortId,
                    "immediate removal of old menu captions");
            }
            RenderMenu(menu,Path.Combine(output,"menu-private.png"));
        }
    }
    private static void RenderMenu(ContextMenuStrip menu, string file)
    {
        menu.PerformLayout();
        var size = menu.GetPreferredSize(Size.Empty);
        menu.Size = size;
        menu.PerformLayout();
        using (var image = new Bitmap(menu.Width,menu.Height,PixelFormat.Format24bppRgb))
        {
            menu.DrawToBitmap(image, new Rectangle(Point.Empty, image.Size));
            image.Save(file,ImageFormat.Png);
        }
    }
    [STAThread]
    public static void Main()
    {
        string home = Directory.CreateDirectory(Path.Combine(AppDomain.CurrentDomain.BaseDirectory,
            "名称-" + Guid.NewGuid().ToString("N"))).FullName;
        string index = Path.Combine(home,"session_index.jsonl");
        RawIndex(home,index);
        Presentation(home);
        Menu(AppDomain.CurrentDomain.BaseDirectory);
        LiveUpdates(home,index);
        Console.WriteLine("{0} title, privacy and integration checks passed.",checks);
    }
}

using System;
using System.Collections.Generic;
using System.Drawing;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Threading;
using System.Windows.Forms;

namespace BatchVideoTranscoder
{
    // Exercises only this application's own forms; no desktop input or other apps.
    static class LayoutTests
    {
        static IEnumerable<Control> Descendants(Control parent)
        {
            foreach(Control child in parent.Controls)
            {
                yield return child;
                foreach(Control nested in Descendants(child)) yield return nested;
            }
        }
        static void Check(bool condition,string name,List<string> lines,ref int errors)
        {
            lines.Add((condition?"PASS: ":"FAIL: ")+name); if(!condition) errors++;
        }
        static bool Busy(MainForm form)
        {
            return (bool)typeof(MainForm).GetField("busy",BindingFlags.Instance|BindingFlags.NonPublic).GetValue(form);
        }
        static void WaitForIdle(MainForm form)
        {
            var timer=Stopwatch.StartNew();
            do { Application.DoEvents(); Thread.Sleep(20); if(timer.ElapsedMilliseconds>120000) throw new TimeoutException("UI test exceeded two minutes"); } while(Busy(form));
            Application.DoEvents();
        }
        static void ExportFlow(string directory,List<string> lines,ref int errors)
        {
            string root=Path.Combine(directory,"批量流程测试");
            string[] folders={Path.Combine(root,"普通作品"),Path.Combine(root,"方形作品")};
            for(int i=0;i<folders.Length;i++)
            {
                Directory.CreateDirectory(folders[i]);
                var result=Engine.Run("-hide_banner -loglevel error -nostdin -n -f lavfi -i testsrc2=size="+(i==0?"320x180":"256x256")+":rate=30 -t 2 -c:v libx264 -preset ultrafast "+Engine.Q(Path.Combine(folders[i],"测试.mp4")),CancellationToken.None,null,30000);
                if(result.Code!=0) throw new Exception(result.Error);
            }
            using(var form=new MainForm(folders))
            {
                form.Show(); WaitForIdle(form);
                var controls=Descendants(form).ToArray();
                var list=controls.OfType<ListView>().Single();
                var start=controls.OfType<Button>().Single(c=>c.Text.StartsWith("开始导出"));
                var clear=controls.OfType<Button>().Single(c=>c.Text=="清空列表");
                var banner=controls.OfType<Label>().Single(c=>c.AllowDrop);
                var rootBox=controls.OfType<TextBox>().Single(c=>c.AccessibleName=="统一汇总位置");
                Check(rootBox.Text==root && list.Items.Count==3,"UI 导入同级作品自动定位共同父目录并分流三项",lines,ref errors);
                start.PerformClick(); WaitForIdle(form);
                Check(banner.Text.Contains("本次输出已完成") && banner.Parent.BackColor==Color.FromArgb(211,242,223),"实际导出结束后顶部显示绿色本次完成确认",lines,ref errors);
                Check(start.Text=="本次已完成" && !start.Enabled && clear.Enabled,"完成按钮状态变化并允许清空列表",lines,ref errors);
                Check(list.Items.Cast<ListViewItem>().All(r=>r.SubItems[6].Text=="完成"),"实际导出三项清单均显示完成",lines,ref errors);
                Check(new[]{"720","2160","POV"}.All(p=>Directory.GetFiles(Path.Combine(root,p),"*.mp4").Length==1 && Directory.GetDirectories(Path.Combine(root,p)).Length==0),"UI 实际成品平铺于共同父目录的三个输出文件夹",lines,ref errors);
                Inspect(form,"completed",directory,lines,ref errors);
                form.Size=form.MinimumSize; Inspect(form,"completed-minimum",directory,lines,ref errors);
                form.Show(); clear.PerformClick();
                Check(list.Items.Count==0 && rootBox.Text=="" && banner.Text.StartsWith("把多个作品文件夹") && !start.Enabled,"清空列表恢复下一批状态且不删除成品",lines,ref errors);
                form.ShowBatchResult(new BatchResult {Total=3,Completed=2,Failed=1});
                Check(banner.Text.Contains("有失败") && banner.Parent.BackColor==Color.FromArgb(255,237,205),"失败使用琥珀色提示而非绿色成功",lines,ref errors);
                Inspect(form,"failed-minimum",directory,lines,ref errors);
                form.ShowBatchResult(new BatchResult {Total=3,Completed=1,Stopped=true});
                Check(banner.Text.Contains("已停止") && start.Text=="继续 / 重试未完成","停止有单独明确提示",lines,ref errors);
                form.Hide();
            }
        }
        static void Inspect(Form form,string name,string directory,List<string> lines,ref int errors)
        {
            form.Show(); Application.DoEvents(); form.PerformLayout(); Application.DoEvents();
            float dpi; using(Graphics g=form.CreateGraphics()) dpi=g.DpiX;
            lines.Add(name+": client="+form.ClientSize+" dpi="+dpi+" autoscale="+form.AutoScaleMode+" baseline="+form.AutoScaleDimensions);
            foreach(Control c in Descendants(form))
            {
                if(!c.Visible) continue;
                string label=c.Text.Replace("\r\n"," / ");
                if(c is Button || c is CheckBox || c is Label || c is TextBox || c is NumericUpDown)
                {
                    lines.Add(c.GetType().Name+" "+label+" bounds="+c.Bounds+" parent="+c.Parent.ClientSize+" font="+c.Font.Size);
                    if(c is Button || c is CheckBox)
                    {
                        Size measured=TextRenderer.MeasureText(c.Text,c.Font,new Size(Math.Max(1,c.ClientSize.Width-8),int.MaxValue),TextFormatFlags.WordBreak);
                        if(measured.Height+4>c.ClientSize.Height) { lines.Add("FAIL clipped button: "+label); errors++; }
                    }
                    if(c.Bottom>c.Parent.ClientSize.Height+1 || c.Right>c.Parent.ClientSize.Width+1) { lines.Add("FAIL control outside parent: "+label); errors++; }
                }
                var list=c as ListView;
                if(list!=null) foreach(ColumnHeader column in list.Columns)
                {
                    if(TextRenderer.MeasureText(column.Text,list.Font).Width+12>column.Width) { lines.Add("FAIL clipped column title: "+column.Text); errors++; }
                }
            }
            if(form is MainForm && form.ClientSize.Width/dpi*96<970) { lines.Add("FAIL unexpectedly shrunken main form"); errors++; }
            if(form is MainForm)
            {
                var all=Descendants(form).ToArray();
                var banner=all.OfType<Label>().Single(c=>c.AllowDrop);
                Size measured=TextRenderer.MeasureText(banner.Text,banner.Font,banner.ClientSize,TextFormatFlags.WordBreak);
                Check(measured.Height<=banner.ClientSize.Height,"顶部提示文字完整显示："+name,lines,ref errors);
                var open=all.OfType<Button>().Single(c=>c.Text=="打开汇总文件夹");
                var logs=all.OfType<Button>().Single(c=>c.Text=="查看日志");
                var stop=all.OfType<Button>().Single(c=>c.Text=="停止");
                var start=all.OfType<Button>().Single(c=>c.Parent==stop.Parent && c!=stop);
                Check(open.PointToScreen(Point.Empty).X<logs.PointToScreen(Point.Empty).X && logs.PointToScreen(new Point(logs.Width,0)).X<start.PointToScreen(Point.Empty).X && start.PointToScreen(Point.Empty).X<stop.PointToScreen(Point.Empty).X,"底部文件操作在左、开始和停止在右："+name,lines,ref errors);
            }
            using(var bitmap=new Bitmap(form.Width,form.Height)) { form.DrawToBitmap(bitmap,new Rectangle(Point.Empty,bitmap.Size)); bitmap.Save(Path.Combine(directory,name+".png")); }
            form.Hide();
        }
        public static int Run(string directory)
        {
            Directory.CreateDirectory(directory);var lines=new List<string>();int errors=0;
            using(var main=new MainForm(new string[0]))
            {
                Inspect(main,"main",directory,lines,ref errors);
                main.Size=main.MinimumSize;
                Inspect(main,"main-minimum",directory,lines,ref errors);
            }
            using(var settings=new SettingsForm(Settings.Defaults())) Inspect(settings,"settings",directory,lines,ref errors);
            try { ExportFlow(directory,lines,ref errors); }
            catch(Exception ex) { lines.Add("FAIL: UI export flow "+ex); errors++; }
            lines.Add("LAYOUT_ERRORS="+errors);File.WriteAllLines(Path.Combine(directory,"layout-report.txt"),lines,Encoding.UTF8);
            return errors==0?0:1;
        }
    }
}

using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace BatchVideoTranscoder
{
    public sealed class MainForm : Form
    {
        readonly string configPath=Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"settings.json");
        readonly string logs=Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"logs");
        Settings settings;
        List<string> inputs=new List<string>();
        List<Media> media=new List<Media>();
        List<Job> jobs=new List<Job>();
        readonly CheckBox[] choices=new CheckBox[3];
        readonly List<Button> idleButtons=new List<Button>();
        readonly TextBox rootBox=new TextBox();
        readonly ListView list=new ListView();
        readonly Label dropLabel=new Label(), summary=new Label(), status=new Label();
        readonly Panel dropPanel=new Panel();
        readonly Label engineLabel=new Label();
        readonly ProgressBar progress=new ProgressBar();
        readonly Button start=new Button(), stop=new Button();
        CancellationTokenSource cancel;
        bool busy, rootUpdating;

        public MainForm(string[] initial)
        {
            SuspendLayout();
            AutoScaleMode=AutoScaleMode.None;
            Text="视频批量转码助手";
            Font=new Font("Microsoft YaHei UI",10F);
            StartPosition=FormStartPosition.CenterScreen;
            ClientSize=new Size(1180,780); MinimumSize=new Size(1000,740);
            BackColor=Color.FromArgb(245,247,251); AllowDrop=true;
            try { settings=Settings.Load(configPath); }
            catch(Exception ex) { MessageBox.Show("设置读取失败，暂用默认值；原设置文件未改动。\r\n"+ex.Message); settings=Settings.Defaults(); }
            var layout=new TableLayoutPanel { Dock=DockStyle.Fill,Padding=new Padding(22,16,22,16),ColumnCount=1,RowCount=9 };
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute,72));
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute,82));
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute,48));
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute,108));
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute,48));
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute,34));
            layout.RowStyles.Add(new RowStyle(SizeType.Percent,100));
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute,74));
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute,54));
            Controls.Add(layout);
            var titlePanel=new Panel { Dock=DockStyle.Fill };
            titlePanel.Controls.Add(new Label { Text="网站视频 · 批量压缩",AutoSize=true,Font=new Font(Font.FontFamily,21,FontStyle.Bold),Location=new Point(0,0) });
            titlePanel.Controls.Add(new Label { Text="① 拖入文件夹    ② 选择导出版本    ③ 开始导出",AutoSize=true,ForeColor=Color.FromArgb(75,85,105),Location=new Point(2,46) });
            layout.Controls.Add(titlePanel,0,0);
            var drop=dropPanel;
            drop.Dock=DockStyle.Fill; drop.BackColor=Color.FromArgb(229,238,255); drop.Margin=new Padding(0,3,0,7); drop.AllowDrop=true;
            dropLabel.Text="把多个作品文件夹拖到这里\r\n自动找视频、忽略图片；原视频不会改动";
            dropLabel.Dock=DockStyle.Fill; dropLabel.TextAlign=ContentAlignment.MiddleCenter; dropLabel.Font=new Font(Font.FontFamily,11);
            drop.Controls.Add(dropLabel); layout.Controls.Add(drop,0,1);
            dropLabel.AllowDrop=true; dropLabel.DragEnter+=OnDragEnter; dropLabel.DragDrop+=OnDragDrop;
            DragEnter+=OnDragEnter; DragDrop+=OnDragDrop; drop.DragEnter+=OnDragEnter; drop.DragDrop+=OnDragDrop;
            var toolbar=new FlowLayoutPanel { Dock=DockStyle.Fill,WrapContents=false,Padding=new Padding(0,3,0,0) };
            toolbar.Controls.Add(MakeButton("添加文件夹",()=>{ using(var d=new FolderBrowserDialog { Description="选一个父文件夹，可自动读取其中所有作品；也支持直接拖入多个作品文件夹。",ShowNewFolderButton=false }) if(d.ShowDialog(this)==DialogResult.OK) AddInputs(new[]{d.SelectedPath}); }));
            toolbar.Controls.Add(MakeButton("添加视频",()=>{ using(var d=new OpenFileDialog { Multiselect=true,Filter="视频文件|*.mp4;*.mov;*.mkv;*.avi;*.wmv;*.m4v;*.mts;*.m2ts;*.ts;*.webm;*.mpg;*.mpeg;*.flv;*.vob;*.3gp;*.mxf|全部文件|*.*" }) if(d.ShowDialog(this)==DialogResult.OK) AddInputs(d.FileNames); }));
            toolbar.Controls.Add(MakeButton("粘贴已复制的文件",()=>{ if(Clipboard.ContainsFileDropList()) AddInputs(Clipboard.GetFileDropList().Cast<string>().ToArray()); else MessageBox.Show(this,"请先在资源管理器中复制文件夹或视频，再点此按钮。"); },166));
            toolbar.Controls.Add(MakeButton("清空列表",ClearInputs));
            toolbar.Controls.Add(MakeButton("修改并保存方案",EditSettings,170));
            layout.Controls.Add(toolbar,0,2);
            var presets=new TableLayoutPanel { Dock=DockStyle.Fill,ColumnCount=3,RowCount=1,Margin=new Padding(0) };
            for(int i=0;i<3;i++)
            {
                presets.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,33.333F));
                var c=new CheckBox { Appearance=Appearance.Button,Checked=true,Dock=DockStyle.Fill,TextAlign=ContentAlignment.MiddleCenter,FlatStyle=FlatStyle.Flat,Margin=new Padding(i==0?0:6,5,i==2?0:6,7),Font=new Font(Font.FontFamily,10),BackColor=Color.White };
                c.FlatAppearance.CheckedBackColor=Color.FromArgb(218,234,255); c.FlatAppearance.BorderColor=Color.FromArgb(173,193,220);
                c.CheckedChanged+=(s,e)=>{UpdatePresetText(); RefreshPlan();}; choices[i]=c; presets.Controls.Add(c,i,0);
            }
            UpdatePresetText(); layout.Controls.Add(presets,0,3);
            var rootRow=new TableLayoutPanel { Dock=DockStyle.Fill,ColumnCount=3,RowCount=1,Margin=new Padding(0),Padding=new Padding(0,7,0,0) };
            rootRow.RowStyles.Add(new RowStyle(SizeType.Percent,100));
            rootRow.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute,130)); rootRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100)); rootRow.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute,120));
            rootRow.Controls.Add(new Label { Text="统一输出位置：",AutoSize=true,Padding=new Padding(0,4,0,0) },0,0);
            rootBox.Dock=DockStyle.Fill; rootBox.AccessibleName="统一汇总位置"; rootBox.TextChanged+=(s,e)=>{if(!rootUpdating) RefreshPlan();}; rootRow.Controls.Add(rootBox,1,0);
            var choose=MakeButton("更换位置",()=>{using(var d=new FolderBrowserDialog { Description="720、2160、POV 都将建在这个文件夹内，不按作品另建子目录。" }) if(d.ShowDialog(this)==DialogResult.OK) rootBox.Text=d.SelectedPath;},110);
            choose.Dock=DockStyle.Fill; rootRow.Controls.Add(choose,2,0); layout.Controls.Add(rootRow,0,4);
            summary.Dock=DockStyle.Fill; summary.TextAlign=ContentAlignment.MiddleLeft; summary.Font=new Font(Font,FontStyle.Bold); layout.Controls.Add(summary,0,5);
            list.Dock=DockStyle.Fill; list.View=View.Details; list.FullRowSelect=true; list.GridLines=true; list.HideSelection=false; list.BackColor=Color.White; list.AccessibleName="导出任务预览";
            foreach(var column in new[]{new ColumnHeader { Text="作品 / 原文件",Width=172 },new ColumnHeader { Text="分类",Width=116 },new ColumnHeader { Text="源编码尺寸",Width=106 },new ColumnHeader { Text="方案",Width=64 },new ColumnHeader { Text="实际输出尺寸",Width=116 },new ColumnHeader { Text="视频码率",Width=80 },new ColumnHeader { Text="状态",Width=120 },new ColumnHeader { Text="输出完整路径（可横向滚动）",Width=580 }}) list.Columns.Add(column);
            list.AllowDrop=true; list.DragEnter+=OnDragEnter; list.DragDrop+=OnDragDrop;
            list.DoubleClick+=(s,e)=>{ if(list.SelectedItems.Count>0) { string dir=Path.GetDirectoryName(((Job)list.SelectedItems[0].Tag).Output); if(Directory.Exists(dir)) OpenFolder(dir); } };
            layout.Controls.Add(list,0,6);
            var progressPanel=new TableLayoutPanel { Dock=DockStyle.Fill,RowCount=2,ColumnCount=1,Padding=new Padding(0,10,0,0),Margin=new Padding(0) };
            progressPanel.RowStyles.Add(new RowStyle(SizeType.Percent,100)); progressPanel.RowStyles.Add(new RowStyle(SizeType.Absolute,20));
            status.Dock=DockStyle.Fill; status.Text="尚未导入。这里只做预览，点击“开始导出”才会转码。"; status.AutoEllipsis=true; progress.Dock=DockStyle.Fill; progress.Maximum=1000;
            progressPanel.Controls.Add(status,0,0); progressPanel.Controls.Add(progress,0,1); layout.Controls.Add(progressPanel,0,7);
            var bottom=new TableLayoutPanel { Dock=DockStyle.Fill,ColumnCount=3,RowCount=1,Padding=new Padding(0,8,0,0),Margin=new Padding(0) };
            bottom.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute,304));
            bottom.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));
            bottom.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute,372));
            bottom.RowStyles.Add(new RowStyle(SizeType.Percent,100));
            var files=new FlowLayoutPanel { Dock=DockStyle.Fill,WrapContents=false,Margin=new Padding(0) };
            var actions=new FlowLayoutPanel { Dock=DockStyle.Fill,FlowDirection=FlowDirection.RightToLeft,WrapContents=false,Margin=new Padding(0) };
            start.Text="开始导出"; start.Size=new Size(260,38); start.BackColor=Color.FromArgb(41,105,209); start.ForeColor=Color.White; start.FlatStyle=FlatStyle.Flat; start.Font=new Font(Font,FontStyle.Bold); start.Click+=(s,e)=>StartExport();
            stop.Text="停止"; stop.Size=new Size(90,38); stop.Enabled=false; stop.Click+=(s,e)=>{if(cancel!=null) {cancel.Cancel(); status.Text="正在停止当前任务；完成的文件保留，未完成临时文件清理。";}};
            start.Margin=new Padding(0,0,8,0); stop.Margin=new Padding(0);
            actions.Controls.Add(stop); actions.Controls.Add(start);
            files.Controls.Add(MakeButton("打开汇总文件夹",()=>OpenFolder(rootBox.Text),166,false));
            files.Controls.Add(MakeButton("查看日志",()=>{Directory.CreateDirectory(logs); OpenFolder(logs);},120,false));
            engineLabel.Text="显卡优先 · CPU 自动备用\r\nMP4 / H.264 · AAC 128k"; engineLabel.Dock=DockStyle.Fill; engineLabel.TextAlign=ContentAlignment.MiddleCenter; engineLabel.ForeColor=Color.DimGray;
            bottom.Controls.Add(files,0,0); bottom.Controls.Add(engineLabel,1,0); bottom.Controls.Add(actions,2,0);
            layout.Controls.Add(bottom,0,8);
            FormClosing+=(s,e)=>{if(busy) { e.Cancel=true; MessageBox.Show(this,"请先点击“停止”，等当前任务停止后再关闭。"); }};
            Shown+=(s,e)=>{ if(initial.Length>0) AddInputs(initial); };
            RefreshPlan();
            // All dimensions above are authored at 96 DPI. Scale the whole tree once,
            // after construction, instead of adopting the runtime font size as baseline.
            AutoScaleMode=AutoScaleMode.Dpi;
            AutoScaleDimensions=new SizeF(96F,96F);
            ResumeLayout(true);
            foreach(ColumnHeader column in list.Columns) column.Width=(int)Math.Round(column.Width*CurrentAutoScaleDimensions.Width/96F);
        }
        Button MakeButton(string text, Action action, int width=125, bool idle=true)
        {
            var b=new Button { Text=text,Size=new Size(width,34),FlatStyle=FlatStyle.Flat,BackColor=Color.White,Margin=new Padding(0,0,8,0) };
            b.FlatAppearance.BorderColor=Color.FromArgb(196,205,218); b.Click+=(s,e)=>action(); if(idle) idleButtons.Add(b); return b;
        }
        void SetNotice(string text,Color background,Color foreground,bool bold)
        {
            dropLabel.Text=text; dropPanel.BackColor=background; dropLabel.ForeColor=foreground;
            var old=dropLabel.Font; dropLabel.Font=new Font(Font.FontFamily,11,bold?FontStyle.Bold:FontStyle.Regular); old.Dispose();
        }
        void ClearInputs()
        {
            inputs.Clear(); media.Clear(); jobs.Clear(); list.Items.Clear(); rootBox.Text="";
            SetNotice("把多个作品文件夹拖到这里\r\n自动找视频、忽略图片；原视频不会改动",Color.FromArgb(229,238,255),Color.Black,false);
            progress.Value=0; status.Text="列表已清空，可以拖入下一批作品文件夹。"; RefreshPlan();
        }
        internal void ShowBatchResult(BatchResult result)
        {
            Color background=result.Successful?Color.FromArgb(211,242,223):Color.FromArgb(255,237,205);
            Color foreground=result.Successful?Color.FromArgb(23,100,54):Color.FromArgb(131,76,7);
            SetNotice(result.Title+"\r\n"+result.Detail,background,foreground,true);
            status.Text=DateTime.Now.ToString("HH:mm:ss")+"  "+result.Title+"；"+result.Detail;
            if(result.Successful) { start.Text="本次已完成"; start.Enabled=false; }
            else if(result.Failed>0 || result.Stopped) start.Text="继续 / 重试未完成";
        }
        void UpdatePresetText()
        {
            if(choices.Any(c=>c==null)) return;
            string[] names={"720 · 轻量版","2160 · 高清版","POV · 方形仅导一次"};
            for(int i=0;i<3;i++)
            {
                Preset p=settings.Presets[i];
                string size=p.LongEdge==0?"保持原尺寸":"最长边 "+p.LongEdge+(p.ShortEdge>0?" / 另一边 "+p.ShortEdge:"");
                choices[i].Text=(choices[i].Checked?"✓ ":"未选择 · ")+names[i]+"\r\n"+size+" · "+p.Mbps+"M\r\n输出到："+p.Folder+" 文件夹";
            }
        }
        void EditSettings()
        {
            using(var dialog=new SettingsForm(settings)) if(dialog.ShowDialog(this)==DialogResult.OK)
            {
                try { dialog.Result.Save(configPath); settings=dialog.Result; UpdatePresetText(); RefreshPlan(); status.Text="三个方案已保存。下次打开会自动读取。"; }
                catch(Exception ex) { MessageBox.Show(this,"设置未保存："+ex.Message); }
            }
        }
        void OnDragEnter(object s,DragEventArgs e) { e.Effect=!busy && e.Data.GetDataPresent(DataFormats.FileDrop)?DragDropEffects.Copy:DragDropEffects.None; }
        void OnDragDrop(object s,DragEventArgs e) { if(!busy && e.Data.GetDataPresent(DataFormats.FileDrop)) AddInputs((string[])e.Data.GetData(DataFormats.FileDrop)); }
        void SetBusy(bool value)
        {
            busy=value; foreach(var b in idleButtons) b.Enabled=!value; foreach(var c in choices) c.Enabled=!value; rootBox.ReadOnly=value; stop.Enabled=value; start.Enabled=!value && jobs.Any(j=>!File.Exists(j.Output));
        }
        void UI(Action action) { if(!IsDisposed && IsHandleCreated) BeginInvoke(action); }
        async void AddInputs(string[] paths)
        {
            if(busy) return;
            inputs=inputs.Concat(paths).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            SetNotice("正在读取作品文件夹…\r\n只做预览，尚未开始导出",Color.FromArgb(229,238,255),Color.Black,false);
            SetBusy(true); cancel=new CancellationTokenSource(); progress.Value=0;
            var notes=new List<string>();
            try
            {
                var result=await Task.Run(()=>{
                    var files=Engine.Discover(inputs,settings,notes); var items=new List<Media>();
                    for(int i=0;i<files.Count;i++)
                    {
                        cancel.Token.ThrowIfCancellationRequested(); string file=files[i]; int index=i;
                        UI(()=>{status.Text="正在读取 "+(index+1)+" / "+files.Count+"："+Path.GetFileName(file);});
                        try { items.Add(Engine.Probe(file,cancel.Token)); }
                        catch(OperationCanceledException) { throw; }
                        catch(Exception ex) { notes.Add(ex.Message); }
                    }
                    return items;
                });
                media=result;
                string inferred=Engine.InferRoot(inputs);
                rootUpdating=true; rootBox.Text=inferred; rootUpdating=false;
                SetNotice("已导入 "+media.Count+" 个视频 · "+media.Count(m=>m.Square)+" 个方形 · 图片自动忽略\r\n继续拖入可追加；已有导出目录不会重复扫描",Color.FromArgb(229,238,255),Color.Black,false);
                RefreshPlan();
                status.Text=inferred==""?"这些输入不在同一层。请选择一个统一汇总位置，全部成品仍集中在三个目录。":"预览已生成；尚未开始转码。方形只出 POV，普通作品出已勾选的两套。";
                if(notes.Count>0) { Directory.CreateDirectory(logs); File.WriteAllLines(Path.Combine(logs,"last-scan.txt"),notes, System.Text.Encoding.UTF8); status.Text+=" 扫描说明 "+notes.Count+" 条，见日志 last-scan.txt。"; }
            }
            catch(OperationCanceledException) { status.Text="扫描已停止，未启动转码。"; SetNotice(status.Text,Color.FromArgb(255,237,205),Color.FromArgb(131,76,7),true); }
            catch(Exception ex) { status.Text="导入失败："+ex.Message; SetNotice("导入失败，请查看下方说明",Color.FromArgb(255,237,205),Color.FromArgb(131,76,7),true); }
            finally { SetBusy(false); cancel.Dispose(); cancel=null; }
        }
        void RefreshPlan()
        {
            if(choices.Any(c=>c==null)) return;
            if(!busy) { dropPanel.BackColor=Color.FromArgb(229,238,255); dropLabel.ForeColor=Color.Black;
                if(media.Count>0) dropLabel.Text="已导入 "+media.Count+" 个视频 · "+media.Count(m=>m.Square)+" 个方形\r\n请核对下方清单，点击右下角“开始导出”启动本批。"; }
            list.Items.Clear(); jobs.Clear();
            var selected=settings.Presets.Where((p,i)=>choices[i].Checked).Select(p=>p.Id).ToArray();
            if(media.Count>0 && !string.IsNullOrWhiteSpace(rootBox.Text))
            {
                try { jobs=Engine.Plan(media,settings,rootBox.Text,selected); }
                catch(Exception ex) { status.Text=ex.Message; }
            }
            list.BeginUpdate();
            foreach(var j in jobs)
            {
                var row=new ListViewItem(new[]{Path.GetFileName(j.Source.Path),j.Source.Kind,j.Source.Width+"×"+j.Source.Height,j.Preset.Id,j.Width+"×"+j.Height,j.Preset.Mbps+"M",j.Status,j.Output}) { Tag=j };
                if(j.Source.Square) row.BackColor=Color.FromArgb(241,236,255); list.Items.Add(row);
            }
            list.EndUpdate();
            int skip=jobs.Count(j=>File.Exists(j.Output));
            summary.Text=media.Count==0?"尚未添加视频 — 拖入文件夹后，这里显示导出清单。":media.Count+" 个原视频 → "+jobs.Count+" 个输出（720："+jobs.Count(j=>j.Preset.Id=="720")+" / 2160："+jobs.Count(j=>j.Preset.Id=="2160")+" / POV："+jobs.Count(j=>j.Preset.Id=="POV")+"）"+(skip>0?"；已存在跳过 "+skip+" 个":"");
            start.Text="开始导出 · "+(jobs.Count-skip)+" 个文件"; start.Enabled=!busy && jobs.Count>skip;
        }
        async void StartExport()
        {
            if(busy) return; RefreshPlan(); if(jobs.Count==0) return;
            SetBusy(true); cancel=new CancellationTokenSource(); progress.Value=0;
            int done=0,failed=0,skipped=0; bool stopped=false; string batchError=null; var failures=new List<string>();
            SetNotice("正在导出，请稍候…\r\n本批共 "+jobs.Count+" 个输出；结束后这里会显示明确的完成结果。",Color.FromArgb(229,238,255),Color.FromArgb(31,75,141),true);
            try
            {
                status.Text="检测 GPU 编码能力…";
                bool gpu=await Task.Run(()=>Engine.Nvenc(cancel.Token));
                engineLabel.Text=gpu?"显卡编码（NVENC）\r\nCPU 辅助音频 / 缩放":"CPU 编码（显卡暂不可用）\r\n本批自动使用 CPU 完成";
                for(int index=0;index<jobs.Count;index++)
                {
                    cancel.Token.ThrowIfCancellationRequested(); var j=jobs[index]; int row=index;
                    if(File.Exists(j.Output)) { skipped++; list.Items[row].SubItems[6].Text="已存在：跳过"; continue; }
                    j.Status="转码中"; list.Items[row].SubItems[6].Text=j.Status; list.EnsureVisible(row);
                    status.Text="["+(index+1)+"/"+jobs.Count+"] "+(gpu?"GPU":"CPU")+" · "+Path.GetFileName(j.Output);
                    try
                    {
                        await Task.Run(()=>{
                            Action<double> update=f=>UI(()=>{ if(!busy || j.Status!="转码中") return; progress.Value=Math.Max(0,Math.Min(1000,(int)((row+f)/jobs.Count*1000))); list.Items[row].SubItems[6].Text="转码 "+(int)(f*100)+"%"; });
                            try { Engine.Convert(j,gpu,cancel.Token,update,logs,0); }
                            catch(GpuUnavailableException)
                            {
                                gpu=false; j.Status="转码中";
                                UI(()=>{engineLabel.Text="CPU 编码（显卡暂不可用）\r\n已自动切换，无需重新添加"; status.Text="显卡编码暂不可用，正在用 CPU 重试："+Path.GetFileName(j.Output);});
                                Engine.Convert(j,false,cancel.Token,update,logs,0);
                            }
                        });
                        if(j.Status=="已存在：跳过") skipped++; else done++;
                    }
                    catch(OperationCanceledException) { list.Items[row].SubItems[6].Text=j.Status; throw; }
                    catch(Exception ex) { j.Status="失败"; failed++; failures.Add(j.Source.Path+"\r\n"+ex.Message); }
                    list.Items[row].SubItems[6].Text=j.Status;
                }
                progress.Value=1000;
            }
            catch(OperationCanceledException) { stopped=true; }
            catch(Exception ex) { batchError=ex.Message; }
            finally
            {
                try { if(failures.Count>0) { Directory.CreateDirectory(logs); File.WriteAllLines(Path.Combine(logs,"last-errors.txt"),failures,System.Text.Encoding.UTF8); } }
                catch(Exception ex) { batchError="失败汇总日志未能保存："+ex.Message; }
                SetBusy(false); cancel.Dispose(); cancel=null;
                ShowBatchResult(new BatchResult { Total=jobs.Count,Completed=done,Failed=failed,Skipped=skipped,Stopped=stopped });
                if(batchError!=null) status.Text+=" 原因："+batchError;
            }
        }
        void OpenFolder(string path)
        {
            if(!Directory.Exists(path)) { MessageBox.Show(this,"此文件夹尚不存在。请先选择汇总位置或完成导出。"); return; }
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("explorer.exe",Engine.Q(Path.GetFullPath(path))) { UseShellExecute=true });
        }
    }

    public sealed class SettingsForm : Form
    {
        public Settings Result;
        readonly TextBox[,] text=new TextBox[3,2];
        readonly NumericUpDown[,] numbers=new NumericUpDown[3,4];
        public SettingsForm(Settings current)
        {
            SuspendLayout(); AutoScaleMode=AutoScaleMode.None;
            Text="三个压缩方案 · 修改并保存"; Font=new Font("Microsoft YaHei UI",10); StartPosition=FormStartPosition.CenterParent;
            ClientSize=new Size(900,398); FormBorderStyle=FormBorderStyle.FixedDialog; MaximizeBox=false; MinimizeBox=false;
            var table=new TableLayoutPanel { Dock=DockStyle.Top,ColumnCount=7,RowCount=4,Height=212,Padding=new Padding(16) };
            string[] heads={"方案","输出文件夹","文件名后缀","最长边上限","另一边上限","视频码率 M","最高帧率"};
            for(int col=0;col<7;col++) { table.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100F/7)); table.Controls.Add(new Label{Text=heads[col],AutoSize=true},col,0); }
            for(int row=0;row<3;row++)
            {
                Preset p=current.Presets[row]; table.Controls.Add(new Label { Text=p.Id,AutoSize=true,Padding=new Padding(0,6,0,0) },0,row+1);
                for(int col=0;col<2;col++) { var t=new TextBox { Text=col==0?p.Folder:p.Suffix,Dock=DockStyle.Top,AccessibleName=p.Id+heads[col+1] }; text[row,col]=t; table.Controls.Add(t,col+1,row+1); }
                decimal[] values={p.LongEdge,p.ShortEdge,p.Mbps,p.Fps};
                for(int col=0;col<4;col++) { var n=new NumericUpDown { Minimum=col==2?0.1m:0, Maximum=col==2?100:col==3?120:8192,DecimalPlaces=col==2?1:0,Increment=col==2?0.1m:1,Value=values[col],Dock=DockStyle.Top,AccessibleName=p.Id+heads[col+3] }; numbers[row,col]=n; table.Controls.Add(n,col+3,row+1); }
            }
            Controls.Add(table);
            Controls.Add(new Label { Text="尺寸 0 = 不限制；POV 两项均为 0 时保持原尺寸。只缩小、不放大；横竖自动适配、保留比例。\r\n帧率 0 = 保持原帧率；30 = 最高 30 fps（低帧率原片不会被提升）。\r\nM 沿用格式工厂的设置单位（1M = 1,048,576 bit/s），实际平均码率会浮动。\r\n音频固定沿用 AAC / 128k / 44.1kHz / 双声道。改变设置不覆盖旧成品；请换文件夹名或后缀。",Location=new Point(20,220),Size=new Size(860,105) });
            var save=new Button { Text="保存并使用",Location=new Point(620,342),Size=new Size(132,36) }; var close=new Button { Text="取消",Location=new Point(764,342),Size=new Size(110,36),DialogResult=DialogResult.Cancel };
            save.Click+=(s,e)=>{
                try
                {
                    Result=new Settings { Presets=new List<Preset>() };
                    for(int r=0;r<3;r++) Result.Presets.Add(new Preset { Id=current.Presets[r].Id,Folder=text[r,0].Text.Trim(),Suffix=text[r,1].Text.Trim(),LongEdge=(int)numbers[r,0].Value,ShortEdge=(int)numbers[r,1].Value,Mbps=numbers[r,2].Value,Fps=(int)numbers[r,3].Value });
                    Result.Validate(); DialogResult=DialogResult.OK; Close();
                } catch(Exception ex) { MessageBox.Show(this,ex.Message,"请检查设置"); }
            };
            Controls.Add(save); Controls.Add(close); AcceptButton=save; CancelButton=close;
            AutoScaleMode=AutoScaleMode.Dpi; AutoScaleDimensions=new SizeF(96F,96F);
            ResumeLayout(true);
        }
    }
}

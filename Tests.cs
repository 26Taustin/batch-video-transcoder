using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;

namespace BatchVideoTranscoder
{
    static class Tests
    {
        static int passed;
        static readonly List<string> report=new List<string>();
        static void Check(bool condition,string name) { if(!condition) throw new Exception("FAIL: "+name); passed++; report.Add("PASS: "+name); }
        static Media Fake(string path,int w,int h) { return new Media {Path=path,Width=w,Height=h,Duration=2,Fps=60}; }
        static void SizeIs(Media m,Preset p,int w,int h,string name) { int[] s=Engine.Size(m,p); Check(s[0]==w && s[1]==h,name+" -> "+s[0]+"x"+s[1]); }
        static void Generate(string path,string size)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            var r=Engine.Run("-hide_banner -loglevel error -nostdin -n -f lavfi -i testsrc2=size="+size+":rate=30 -f lavfi -i sine=frequency=440:sample_rate=48000 -t 2 -c:v libx264 -preset ultrafast -threads 2 -pix_fmt yuv420p -c:a aac -b:a 128k -shortest "+Engine.Q(path),CancellationToken.None,null,60000);
            Check(r.Code==0,"生成测试片 "+size+" "+r.Error);
        }
        public static int Run(string directory)
        {
            Directory.CreateDirectory(directory); passed=0; report.Clear();
            try
            {
                Settings s=Settings.Defaults(); s.Validate();
                var complete=new BatchResult { Total=11,Completed=11 };
                Check(complete.Successful && complete.Title.Contains("本次输出已完成") && complete.Detail.Contains("清空列表"),"完整成功显示明确的本次完成确认");
                Check(new BatchResult {Total=11,Completed=6,Skipped=5}.Successful,"部分既有成品跳过后其余全部成功仍可确认完成");
                var existing=new BatchResult {Total=11,Skipped=11};
                Check(!existing.Successful && existing.Title.Contains("全部为已有文件"),"全部跳过不冒充本次新导出成功");
                var failed=new BatchResult {Total=11,Completed=10,Failed=1};
                Check(!failed.Successful && failed.Title.Contains("有失败"),"有失败时不得显示全部完成");
                var stoppedBatch=new BatchResult {Total=11,Completed=2,Stopped=true};
                Check(!stoppedBatch.Successful && stoppedBatch.Title.Contains("已停止"),"中途停止与成功区分");
                Check(!new BatchResult {Total=11,Completed=2}.Successful && !new BatchResult().Successful,"未处理完或空批次不显示成功");
                Check(Engine.IsGpuUnavailable("OpenEncodeSessionEx failed: out of memory (10)") && Engine.IsGpuUnavailable("CUDA_ERROR_OUT_OF_MEMORY"),"显卡资源不可用可自动走CPU备用");
                Check(!Engine.IsGpuUnavailable("Invalid data found when processing input") && !Engine.IsGpuUnavailable("No space left on device"),"损坏视频和磁盘错误不误判为显卡故障");
                string config=Path.Combine(directory,"settings-test.json"); s.Save(config);
                Check(Settings.Load(config).Presets[0].LongEdge==1080,"默认轻量档设置持久化");
                s.Presets[1].Mbps=4.5m; s.Save(config); Check(Settings.Load(config).Presets[1].Mbps==4.5m,"修改、覆盖保存和重新读取"); s=Settings.Defaults();
                bool rejected=false; try {var invalid=Settings.Defaults();invalid.Presets[0].Folder="..";invalid.Validate();}catch{rejected=true;} Check(rejected,"拒绝输出目录穿越");
                rejected=false;try{var invalid=Settings.Defaults();invalid.Presets[2].Folder="720";invalid.Validate();}catch{rejected=true;}Check(rejected,"拒绝重复方案目录");
                SizeIs(Fake("a",3840,2160),s.Presets[0],1080,608,"16:9 轻量档");
                SizeIs(Fake("a",2160,3840),s.Presets[0],608,1080,"9:16 轻量档");
                SizeIs(Fake("a",4000,3000),s.Presets[0],960,720,"4:3 轻量档");
                SizeIs(Fake("a",3000,4000),s.Presets[0],720,960,"3:4 轻量档");
                SizeIs(Fake("a",3840,2160),s.Presets[1],2160,1216,"16:9 高清最长边2160");
                SizeIs(Fake("a",2160,3840),s.Presets[1],1216,2160,"9:16 高清最长边2160");
                SizeIs(Fake("a",1080,1080),s.Presets[2],1080,1080,"POV保持1080方形");
                SizeIs(Fake("a",640,360),s.Presets[0],640,360,"不放大小尺寸原片");
                var anamorphic=Engine.Parse("old.mp4","Duration: 00:47:20.47\n  Stream #0:0: Video: h264, yuv420p, 720x720 [SAR 16:9 DAR 16:9], 1005 kb/s, 30 fps\n  Stream #0:1: Audio: aac");
                Check(!anamorphic.Square && Math.Abs(anamorphic.DisplayWidth/anamorphic.DisplayHeight-16.0/9)<0.001,"旧版非方形像素视频不会被误判为POV");
                SizeIs(anamorphic,s.Presets[0],1080,608,"旧版显示比例被正确还原");
                var rotated=Engine.Parse("rot.mp4","Duration: 00:00:02.00\n Stream #0:0: Video: h264, yuv420p, 1920x1080 [SAR 1:1 DAR 16:9], 30 fps\n Side data:\n displaymatrix: rotation of -90.00 degrees\n Stream #0:1: Audio: aac");
                SizeIs(rotated,s.Presets[0],608,1080,"旋转元数据正确识别竖屏");
                string fixture=Path.Combine(directory,"原作品");Directory.CreateDirectory(fixture);
                string first=Path.Combine(fixture,"作品1","作品1.mp4");Generate(first,"1280x720");
                var folders=new List<string>();
                for(int i=1;i<=5;i++) {string d=Path.Combine(fixture,"作品"+i);Directory.CreateDirectory(d);folders.Add(d);if(i>1)File.Copy(first,Path.Combine(d,"作品"+i+".mp4"));File.WriteAllText(Path.Combine(d,"封面.jpg"),"test fixture - not an image");}
                string pov=Path.Combine(fixture,"方形原片","方形原片.mp4");Generate(pov,"1080x1080");folders.Add(Path.GetDirectoryName(pov));
                foreach(string old in new[]{"640","2126","720","2160","POV","_thumbs"}) {Directory.CreateDirectory(Path.Combine(fixture,old));File.Copy(first,Path.Combine(fixture,old,"不要重复.mp4"));}
                var notes=new List<string>();var paths=Engine.Discover(new[]{fixture},s,notes);
                Check(paths.Count==6,"父目录导入只识别六个原视频，图片和已有输出被排除");
                Check(Engine.Discover(folders.Concat(new[]{first}),s,new List<string>()).Count==6,"多个文件夹和重叠输入去重");
                Check(Engine.InferRoot(folders)==fixture,"多个同级作品自动汇总到父目录");
                Check(Engine.InferRoot(new[]{fixture})==fixture,"拖入整个父目录仍在其中汇总");
                Check(Engine.InferRoot(new[]{folders[0]})==fixture,"单个作品文件夹输出到上一层");
                Check(Engine.InferRoot(new[]{folders[0],directory})=="","跨父目录不猜测汇总位置");
                List<Media> media=paths.Select(p=>Engine.Probe(p,CancellationToken.None)).ToList();
                string output=Path.Combine(directory,"成品");Directory.CreateDirectory(output);
                var jobs=Engine.Plan(media,s,output,new[]{"720","2160","POV"});
                Check(jobs.Count==11,"五个普通作品双版本加一个POV，共11个输出");
                Check(jobs.Count(j=>j.Source.Square)==1 && jobs.Single(j=>j.Source.Square).Preset.Id=="POV","方形只导出一次，排除720和2160");
                Check(jobs.All(j=>Path.GetDirectoryName(Path.GetDirectoryName(j.Output))==output),"全部成品集中在三个目录，不创建作品子目录");
                Check(Engine.Plan(media,s,output,new[]{"720"}).Count==5,"可单独选择720档，不误转方形");
                Check(Engine.Plan(media,s,output,new[]{"POV"}).Count==1,"可单独选择POV档");
                var duplicates=new List<Media>{Fake(Path.Combine(fixture,"A","same.mp4"),1280,720),Fake(Path.Combine(fixture,"B","same.mp4"),1280,720)};
                var duplicateJobs=Engine.Plan(duplicates,s,output,new[]{"720"}); Check(duplicateJobs.Select(j=>j.Output).Distinct(StringComparer.OrdinalIgnoreCase).Count()==2,"同名来源生成不同文件名");
                bool gpu=Engine.Nvenc(CancellationToken.None);report.Add("Encoder: "+(gpu?"h264_nvenc":"libx264"));
                foreach(Job j in new[]{jobs.First(j=>j.Preset.Id=="720"),jobs.First(j=>j.Preset.Id=="2160"),jobs.First(j=>j.Preset.Id=="POV")})
                {
                    Engine.Convert(j,gpu,CancellationToken.None,f=>{},Path.Combine(directory,"logs"),0);
                    Check(File.Exists(j.Output)&&j.Status=="完成","实际转码成功 "+j.Preset.Id);
                    string details=Engine.Run("-hide_banner -i "+Engine.Q(j.Output),CancellationToken.None,null,30000).Error;
                    Media actual=Engine.Parse(j.Output,details);
                    Check(actual.Width==j.Width && actual.Height==j.Height && actual.Sar==1,"成品尺寸和方形像素校验 "+j.Preset.Id);
                    Check(details.Contains("Audio: aac") && details.Contains("44100 Hz") && details.Contains("stereo"),"AAC/44.1kHz/双声道保持 "+j.Preset.Id);
                    DateTime original=File.GetLastWriteTimeUtc(j.Output);Engine.Convert(j,gpu,CancellationToken.None,f=>{},Path.Combine(directory,"logs"),0);
                    Check(j.Status=="已存在：跳过" && File.GetLastWriteTimeUtc(j.Output)==original,"重复运行不覆盖 "+j.Preset.Id);
                }
                string cpuRoot=Path.Combine(directory,"CPU-备用"); Directory.CreateDirectory(cpuRoot);
                var cpuJob=Engine.Plan(media.Where(m=>!m.Square).Take(1).ToList(),s,cpuRoot,new[]{"720"}).Single();
                Engine.Convert(cpuJob,false,CancellationToken.None,f=>{},Path.Combine(directory,"logs"),0);
                Check(cpuJob.Status=="完成" && File.Exists(cpuJob.Output),"CPU 备用编码路径实际转码成功");
                var cancelJob=jobs.First(j=>j.Source.Path!=first && !j.Source.Square && !File.Exists(j.Output));
                var cts=new CancellationTokenSource();cts.Cancel();bool stopped=false;try{Engine.Convert(cancelJob,gpu,cts.Token,f=>{},Path.Combine(directory,"logs"),0);}catch(OperationCanceledException){stopped=true;}
                Check(stopped && !File.Exists(cancelJob.Output),"取消不留下假成品");
                var activeCancel=new CancellationTokenSource(); activeCancel.CancelAfter(500); stopped=false;
                try { Engine.Run("-hide_banner -loglevel error -nostdin -re -f lavfi -i color=size=512x288:rate=30 -t 30 -f null -",activeCancel.Token,null,0); } catch(OperationCanceledException) { stopped=true; }
                Check(stopped,"运行中的编码进程可被取消并回收");
                Check(Directory.GetFiles(output,"*.partial-*",SearchOption.AllDirectories).Length==0,"临时文件已清理");
                report.Add("TOTAL PASS: "+passed); File.WriteAllLines(Path.Combine(directory,"test-report.txt"),report,Encoding.UTF8);return 0;
            }
            catch(Exception ex) { report.Add(ex.ToString());File.WriteAllLines(Path.Combine(directory,"test-report.txt"),report,Encoding.UTF8);return 1; }
        }
        public static int Samples(string sourceRoot,string directory)
        {
            Directory.CreateDirectory(directory);report.Clear();passed=0;
            try
            {
                var s=Settings.Defaults();var notes=new List<string>();
                var media=Engine.Discover(new[]{sourceRoot},s,notes).Select(p=>Engine.Probe(p,CancellationToken.None)).ToList();
                var jobs=Engine.Plan(media,s,directory,new[]{"720","2160","POV"});
                File.WriteAllLines(Path.Combine(directory,"完整任务预览.tsv"),new[]{"原视频\t方案\t尺寸\t视频码率\t输出"}.Concat(jobs.Select(j=>j.Source.Path+"\t"+j.Preset.Id+"\t"+j.Width+"x"+j.Height+"\t"+j.Preset.Mbps+"M\t"+j.Output)),Encoding.UTF8);
                Check(media.Count==6 && jobs.Count==11,"真实六个原视频生成11个计划，POV仅一次");
                bool gpu=Engine.Nvenc(CancellationToken.None);report.Add("Encoder: "+(gpu?"h264_nvenc":"libx264"));
                foreach(var j in new[]{jobs.First(j=>j.Preset.Id=="720"),jobs.First(j=>j.Preset.Id=="2160"),jobs.First(j=>j.Preset.Id=="POV")})
                {
                    Engine.Convert(j,gpu,CancellationToken.None,f=>{},Path.Combine(directory,"logs"),3);
                    Check(File.Exists(j.Output),"3秒真实样片完成 "+j.Preset.Id+" "+j.Width+"x"+j.Height);
                    report.Add(Engine.Run("-hide_banner -i "+Engine.Q(j.Output),CancellationToken.None,null,30000).Error);
                }
                File.WriteAllLines(Path.Combine(directory,"sample-report.txt"),report,Encoding.UTF8);return 0;
            }
            catch(Exception ex){report.Add(ex.ToString());File.WriteAllLines(Path.Combine(directory,"sample-report.txt"),report,Encoding.UTF8);return 1;}
        }
    }
}

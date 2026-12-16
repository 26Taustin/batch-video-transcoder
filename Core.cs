using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;

namespace BatchVideoTranscoder
{
    public sealed class Preset
    {
        public string Id { get; set; }
        public string Folder { get; set; }
        public string Suffix { get; set; }
        public int LongEdge { get; set; }
        public int ShortEdge { get; set; }
        public decimal Mbps { get; set; }
        public int Fps { get; set; }
        public string Description()
        {
            string size = LongEdge == 0 ? "保持原尺寸" : "最长边 " + LongEdge + (ShortEdge > 0 ? " / 另一边 " + ShortEdge : "");
            return size + " · " + Mbps + "M · " + (Fps == 0 ? "原帧率" : "最高 " + Fps + " fps");
        }
    }

    public sealed class Settings
    {
        public List<Preset> Presets { get; set; }
        public static Settings Defaults()
        {
            return new Settings { Presets = new List<Preset> {
                new Preset { Id="720", Folder="720", Suffix="_720", LongEdge=1080, ShortEdge=720, Mbps=1, Fps=30 },
                new Preset { Id="2160", Folder="2160", Suffix="_2160", LongEdge=2160, ShortEdge=0, Mbps=5, Fps=30 },
                new Preset { Id="POV", Folder="POV", Suffix="_POV", LongEdge=0, ShortEdge=0, Mbps=1, Fps=30 }
            }};
        }
        public void Validate()
        {
            if (Presets == null || Presets.Count != 3 || !Presets.Select(p=>p.Id).SequenceEqual(new[]{"720","2160","POV"}))
                throw new Exception("设置必须包含 720、2160、POV 三个方案。");
            var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (Preset p in Presets)
            {
                if (!ValidName(p.Folder) || !names.Add(p.Folder)) throw new Exception("输出文件夹名称无效或重复。");
                if (string.IsNullOrWhiteSpace(p.Suffix) || p.Suffix.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 || p.Suffix.EndsWith(".") || p.Suffix.EndsWith(" "))
                    throw new Exception("文件名后缀不能为空，也不能包含路径符号。");
                if (p.LongEdge < 0 || p.LongEdge > 8192 || (p.LongEdge > 0 && p.LongEdge < 16) || p.ShortEdge < 0 || p.ShortEdge > 8192 || (p.ShortEdge > 0 && p.ShortEdge < 16))
                    throw new Exception("尺寸需为 16–8192；0 表示不限制。");
                if (p.ShortEdge > 0 && (p.LongEdge == 0 || p.ShortEdge > p.LongEdge)) throw new Exception("另一边限制不能大于最长边；保持原尺寸时请把两项都设为 0。");
                if (p.Mbps < 0.1m || p.Mbps > 100 || p.Fps < 0 || p.Fps > 120) throw new Exception("码率范围为 0.1–100M；帧率范围为 0–120。");
            }
        }
        public static bool ValidName(string s)
        {
            return !string.IsNullOrWhiteSpace(s) && s != "." && s != ".." && s.IndexOfAny(Path.GetInvalidFileNameChars()) < 0 && !s.EndsWith(".") && !s.EndsWith(" ") &&
                !Regex.IsMatch(s, @"^(CON|PRN|AUX|NUL|COM[1-9]|LPT[1-9])($|\.)", RegexOptions.IgnoreCase);
        }
        public static Settings Load(string path)
        {
            if (!File.Exists(path)) return Defaults();
            var s = new JavaScriptSerializer().Deserialize<Settings>(File.ReadAllText(path, Encoding.UTF8));
            if (s == null) throw new Exception("设置文件为空。");
            s.Validate(); return s;
        }
        public void Save(string path)
        {
            Validate();
            string temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
            File.WriteAllText(temp, new JavaScriptSerializer().Serialize(this), new UTF8Encoding(true));
            if (File.Exists(path)) File.Replace(temp, path, path + ".bak"); else File.Move(temp, path);
        }
    }

    public sealed class Media
    {
        public string Path;
        public int Width, Height, Stream;
        public double Sar = 1, Rotation, Duration, Fps;
        public double DisplayWidth { get { return Math.Abs(Rotation % 180) > 45 ? Height : Width * Sar; } }
        public double DisplayHeight { get { return Math.Abs(Rotation % 180) > 45 ? Width * Sar : Height; } }
        public bool Square { get { return Math.Abs(DisplayWidth / DisplayHeight - 1) < 0.005; } }
        public string Kind { get { return Square ? "方形 → 仅 POV" : DisplayWidth > DisplayHeight ? "横屏 → 两套" : "竖屏 → 两套"; } }
    }
    public sealed class Job
    {
        public Media Source;
        public Preset Preset;
        public string Output;
        public int Width, Height;
        public string Status = "待导出";
    }
    public sealed class ProcessResult { public int Code; public string Error, Output; }
    public sealed class GpuUnavailableException : Exception
    {
        public GpuUnavailableException(string message) : base(message) { }
    }
    public sealed class BatchResult
    {
        public int Total, Completed, Skipped, Failed;
        public bool Stopped;
        public bool Successful { get { return !Stopped && Failed==0 && Completed>0 && Completed+Skipped==Total; } }
        public string Title
        {
            get
            {
                if(Stopped) return "本次输出已停止";
                if(Failed>0) return "本次输出有失败，请查看日志";
                if(Successful) return "✓ 本次输出已完成";
                if(Total>0 && Skipped==Total) return "本次任务已结束（全部为已有文件）";
                return "本次输出未完成";
            }
        }
        public string Detail
        {
            get { return "完成 "+Completed+" 个 · 已存在跳过 "+Skipped+" 个 · 失败 "+Failed+" 个"+
                (Successful?"。可以点击“清空列表”开始下一批。":" · 未完成 "+Math.Max(0,Total-Completed-Skipped-Failed)+" 个。"); }
        }
    }

    public static class Engine
    {
        public static string Ffmpeg = System.IO.Path.GetFullPath(System.IO.Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "ffmpeg.exe"));
        static readonly HashSet<string> Extensions = new HashSet<string>(".mp4 .mov .mkv .avi .wmv .m4v .mts .m2ts .ts .webm .mpg .mpeg .flv .vob .3gp .mxf".Split(' '), StringComparer.OrdinalIgnoreCase);
        public static string Q(string s) { return "\"" + s.Replace("\"", "\\\"").TrimEnd('\\') + "\""; }
        public static ProcessResult Run(string args, CancellationToken cancel, Action<string> progress, int timeoutMs)
        {
            cancel.ThrowIfCancellationRequested();
            var error = new StringBuilder(); var output = new StringBuilder();
            using (var p = new Process())
            {
                p.StartInfo = new ProcessStartInfo(Ffmpeg, args) { UseShellExecute=false, CreateNoWindow=true, RedirectStandardError=true, RedirectStandardOutput=true, StandardErrorEncoding=Encoding.UTF8, StandardOutputEncoding=Encoding.UTF8 };
                p.ErrorDataReceived += (s,e) => { if (e.Data != null) lock(error) { if(error.Length > 131072) error.Remove(0,65536); error.AppendLine(e.Data); } };
                p.OutputDataReceived += (s,e) => { if (e.Data != null) { lock(output) { if(output.Length > 65536) output.Remove(0,32768); output.AppendLine(e.Data); } if(progress != null) progress(e.Data); } };
                p.Start(); p.BeginErrorReadLine(); p.BeginOutputReadLine();
                var clock = Stopwatch.StartNew();
                try
                {
                    while (!p.WaitForExit(100))
                    {
                        cancel.ThrowIfCancellationRequested();
                        if (timeoutMs > 0 && clock.ElapsedMilliseconds > timeoutMs) throw new TimeoutException("读取媒体超时。");
                    }
                    p.WaitForExit(); cancel.ThrowIfCancellationRequested();
                    return new ProcessResult { Code=p.ExitCode, Error=error.ToString(), Output=output.ToString() };
                }
                finally { if (!p.HasExited) { p.Kill(); p.WaitForExit(); } }
            }
        }
        static double Number(string s) { return double.Parse(s, CultureInfo.InvariantCulture); }
        public static Media Parse(string path, string info)
        {
            string[] lines = info.Split('\n');
            string line = lines.FirstOrDefault(l=>Regex.IsMatch(l,@"Stream #0:\d+.*Video:") && !l.Contains("attached pic"));
            if(line == null) throw new Exception("未找到视频流：" + System.IO.Path.GetFileName(path));
            Match size = Regex.Match(line, @"(?<![\w])(?<w>\d{2,5})x(?<h>\d{2,5})(?![\w])");
            if(!size.Success) throw new Exception("无法读取视频尺寸：" + System.IO.Path.GetFileName(path));
            var m = new Media { Path=path, Width=int.Parse(size.Groups["w"].Value), Height=int.Parse(size.Groups["h"].Value), Stream=int.Parse(Regex.Match(line,@"Stream #0:(\d+)").Groups[1].Value) };
            Match sar = Regex.Match(line,@"SAR (\d+):(\d+)");
            if(sar.Success && Number(sar.Groups[2].Value)>0 && Number(sar.Groups[1].Value)>0) m.Sar=Number(sar.Groups[1].Value)/Number(sar.Groups[2].Value);
            Match fps = Regex.Match(line,@"([\d.]+) fps"); if(fps.Success) m.Fps=Number(fps.Groups[1].Value);
            Match dur = Regex.Match(info,@"Duration: (\d+):(\d+):([\d.]+)"); if(dur.Success) m.Duration=Number(dur.Groups[1].Value)*3600+Number(dur.Groups[2].Value)*60+Number(dur.Groups[3].Value);
            int start=Array.IndexOf(lines,line); var extras = new StringBuilder();
            for(int i=start+1; i<lines.Length && !lines[i].Contains("Stream #"); i++) extras.AppendLine(lines[i]);
            Match rot=Regex.Match(extras.ToString(),@"rotation of (-?[\d.]+)");
            if(!rot.Success) rot=Regex.Match(extras.ToString(),@"rotate\s*:\s*(-?[\d.]+)");
            if(rot.Success) m.Rotation=Number(rot.Groups[1].Value);
            return m;
        }
        public static Media Probe(string path, CancellationToken cancel)
        {
            return Parse(path, Run("-hide_banner -nostdin -i " + Q(path),cancel,null,30000).Error);
        }
        public static List<string> Discover(IEnumerable<string> inputs, Settings settings, List<string> notes)
        {
            var ignored=new HashSet<string>(new[]{"640","720","1080","2126","2160","POV","thumbs","_thumbs"},StringComparer.OrdinalIgnoreCase);
            foreach(var p in settings.Presets) ignored.Add(p.Folder);
            var found=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            Action<string> visit=null;
            visit=path=> {
                if(File.Exists(path)) { if(Extensions.Contains(System.IO.Path.GetExtension(path)) && !System.IO.Path.GetFileName(path).Contains(".partial-")) found.Add(System.IO.Path.GetFullPath(path)); return; }
                if(!Directory.Exists(path)) { notes.Add("路径不存在："+path); return; }
                var dir=new DirectoryInfo(path);
                if(ignored.Contains(dir.Name) || (dir.Attributes & FileAttributes.ReparsePoint)!=0) { notes.Add("跳过导出/缩略图/链接目录："+path); return; }
                try { foreach(string file in Directory.GetFiles(path)) visit(file); foreach(string sub in Directory.GetDirectories(path)) visit(sub); }
                catch(UnauthorizedAccessException) { notes.Add("没有读取权限："+path); }
                catch(IOException ex) { notes.Add("目录读取失败："+path+"；"+ex.Message); }
            };
            foreach(string p in inputs) visit(p);
            return found.OrderBy(p=>p,StringComparer.OrdinalIgnoreCase).ToList();
        }
        public static string InferRoot(IEnumerable<string> inputs)
        {
            string[] paths=inputs.Select(p=>System.IO.Path.GetFullPath(p).TrimEnd('\\')).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
            if(paths.Length==0) return "";
            if(paths.Length==1 && Directory.Exists(paths[0]) && !Directory.GetFiles(paths[0]).Any(f=>Extensions.Contains(System.IO.Path.GetExtension(f)))) return paths[0];
            string[] parents=paths.Select(p=>System.IO.Path.GetDirectoryName(p)).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
            return parents.Length==1 ? parents[0] : "";
        }
        public static int[] Size(Media m, Preset p)
        {
            double w=m.DisplayWidth,h=m.DisplayHeight,scale=1;
            if(p.LongEdge>0) scale=Math.Min(scale,p.LongEdge/Math.Max(w,h));
            if(p.ShortEdge>0) scale=Math.Min(scale,p.ShortEdge/Math.Min(w,h));
            int ow=Math.Max(2,(int)Math.Round(w*scale/2,MidpointRounding.AwayFromZero)*2);
            int oh=Math.Max(2,(int)Math.Round(h*scale/2,MidpointRounding.AwayFromZero)*2);
            if(p.LongEdge>0 && Math.Max(ow,oh)>p.LongEdge) { if(ow>=oh) ow-=2; else oh-=2; }
            if(p.ShortEdge>0 && Math.Min(ow,oh)>p.ShortEdge) { if(ow<=oh) ow-=2; else oh-=2; }
            return new[]{ow,oh};
        }
        public static List<Job> Plan(List<Media> media, Settings settings, string root, IEnumerable<string> selected)
        {
            settings.Validate();
            if(string.IsNullOrWhiteSpace(root) || !Directory.Exists(root)) throw new Exception("请选择一个已存在的汇总位置。");
            root=System.IO.Path.GetFullPath(root);
            var used=new HashSet<string>(StringComparer.OrdinalIgnoreCase); var sources=new HashSet<string>(media.Select(m=>System.IO.Path.GetFullPath(m.Path)),StringComparer.OrdinalIgnoreCase);
            var jobs=new List<Job>();
            foreach(var m in media.OrderBy(m=>m.Path,StringComparer.OrdinalIgnoreCase)) foreach(var p in settings.Presets.Where(p=>selected.Contains(p.Id) && (m.Square ? p.Id=="POV" : p.Id!="POV")))
            {
                string stem=System.IO.Path.GetFileNameWithoutExtension(m.Path), folder=System.IO.Path.Combine(root,p.Folder);
                string output=System.IO.Path.Combine(folder,stem+p.Suffix+".mp4");
                // Same-named source clips are disambiguated in this flat output folder, never overwritten.
                for(int n=2; !used.Add(output); n++) output=System.IO.Path.Combine(folder,stem+"_"+n+p.Suffix+".mp4");
                if(sources.Contains(output)) throw new Exception("输出与原视频重合，请更换汇总位置或后缀："+output);
                int[] size=Size(m,p);
                jobs.Add(new Job { Source=m,Preset=p,Output=output,Width=size[0],Height=size[1],Status=File.Exists(output)?"已存在：跳过":"待导出" });
            }
            return jobs;
        }
        public static bool Nvenc(CancellationToken cancel)
        {
            return Run("-hide_banner -loglevel error -nostdin -f lavfi -i color=size=512x288:rate=30 -frames:v 1 -c:v h264_nvenc -f null -",cancel,null,30000).Code==0;
        }
        public static bool IsGpuUnavailable(string error)
        {
            return Regex.IsMatch(error,@"OpenEncodeSessionEx failed|InitializeEncoder failed|No NVENC capable|Cannot load (nvcuda|nvEncodeAPI)|Driver does not support|No capable devices|CUDA_ERROR_(OUT_OF_MEMORY|NO_DEVICE|NOT_INITIALIZED)|unsupported device",RegexOptions.IgnoreCase);
        }
        public static string Arguments(Job j, string temp, bool gpu, double sampleSeconds)
        {
            long rate=(long)(j.Preset.Mbps*1048576m);
            double fps=j.Preset.Fps==0 ? 0 : j.Source.Fps>0 ? Math.Min(j.Preset.Fps,j.Source.Fps) : j.Preset.Fps;
            // Drop unneeded frames before the expensive resize (e.g. 60 fps -> 30 fps).
            string vf=(fps>0?"fps="+fps.ToString("0.######",CultureInfo.InvariantCulture)+",":"")+"scale="+j.Width+":"+j.Height+":flags=lanczos,setsar=1";
            return "-hide_banner -nostdin -n -i "+Q(j.Source.Path)+(sampleSeconds>0?" -t "+sampleSeconds.ToString(CultureInfo.InvariantCulture):"")+" -map 0:"+j.Source.Stream+" -map 0:a:0? -sn -dn -map_metadata -1 -vf "+Q(vf)+
                (gpu?" -c:v h264_nvenc -preset p4 -rc vbr":" -c:v libx264 -preset veryfast")+" -b:v "+rate+" -maxrate "+(rate*3/2)+" -bufsize "+(rate*2)+
                " -pix_fmt yuv420p -c:a aac -b:a 131072 -ar 44100 -ac 2 -metadata:s:v:0 rotate=0 -movflags +faststart -progress pipe:1 -nostats -f mp4 "+Q(temp);
        }
        public static void Convert(Job j, bool gpu, CancellationToken cancel, Action<double> progress, string logDir, double sampleSeconds)
        {
            if(File.Exists(j.Output)) { j.Status="已存在：跳过"; return; }
            Directory.CreateDirectory(System.IO.Path.GetDirectoryName(j.Output));
            Directory.CreateDirectory(logDir);
            string temp=System.IO.Path.Combine(System.IO.Path.GetDirectoryName(j.Output),"."+System.IO.Path.GetFileNameWithoutExtension(j.Output)+".partial-"+Guid.NewGuid().ToString("N")+".mp4");
            string log=System.IO.Path.Combine(logDir,DateTime.Now.ToString("yyyyMMdd-HHmmss-fff")+"-"+Guid.NewGuid().ToString("N").Substring(0,6)+".log");
            string args=Arguments(j,temp,gpu,sampleSeconds);
            File.WriteAllText(log,"SOURCE: "+j.Source.Path+"\r\nOUTPUT: "+j.Output+"\r\n"+args+"\r\n",Encoding.UTF8);
            try
            {
                double duration=sampleSeconds>0?Math.Min(sampleSeconds,j.Source.Duration):j.Source.Duration;
                var result=Run(args,cancel,line=>{ if(line.StartsWith("out_time_us=") && duration>0) { double us; if(double.TryParse(line.Substring(12),NumberStyles.Float,CultureInfo.InvariantCulture,out us)) progress(Math.Min(0.99,us/1000000/duration)); } },0);
                File.AppendAllText(log,result.Error,Encoding.UTF8);
                if(result.Code!=0 && gpu && IsGpuUnavailable(result.Error)) throw new GpuUnavailableException("显卡编码暂不可用，将使用 CPU 重试。日志："+log);
                if(result.Code!=0) throw new Exception("转码失败（退出码 "+result.Code+"），详见日志："+log);
                Media check=Probe(temp,cancel);
                if(check.Width!=j.Width || check.Height!=j.Height || Math.Abs(check.Sar-1)>0.001 || check.Duration<=0 || (duration>0 && Math.Abs(check.Duration-duration)>Math.Max(1,duration*0.001)))
                    throw new Exception("成品的尺寸、比例或时长校验未通过，未登记为完成。日志："+log);
                cancel.ThrowIfCancellationRequested();
                File.Move(temp,j.Output); // Atomic final name; never replace an existing output.
                j.Status="完成"; progress(1);
            }
            catch(OperationCanceledException) { j.Status="已停止"; File.AppendAllText(log,"\r\nCANCELLED",Encoding.UTF8); throw; }
            catch(Exception ex) { j.Status="失败"; File.AppendAllText(log,"\r\nERROR: "+ex.Message,Encoding.UTF8); throw; }
            finally { if(File.Exists(temp)) File.Delete(temp); }
        }
    }
}

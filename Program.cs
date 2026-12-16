using System;
using System.IO;
using System.Threading;
using System.Windows.Forms;

namespace BatchVideoTranscoder
{
    static class Program
    {
        [STAThread]
        static int Main(string[] args)
        {
            if(args.Length>0 && args[0]=="--ui-self-test")
            {
                Application.EnableVisualStyles(); Application.SetCompatibleTextRenderingDefault(false);
                int result=1;
                // Keep the normal WinForms UI context alive during asynchronous tests.
                using(var host=new Form { ShowInTaskbar=false,Opacity=0 })
                {
                    host.Shown+=(s,e)=>{ result=LayoutTests.Run(args[1]); host.Close(); };
                    Application.Run(host);
                }
                return result;
            }
            if(args.Length>0 && args[0]=="--self-test") return Tests.Run(args.Length>1?args[1]:Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"test-output"));
            if(args.Length>0 && args[0]=="--sample-test") return Tests.Samples(args[1],args[2]);
            bool owner;
            using(var mutex=new Mutex(true,"Local\\PublicBatchVideoTranscoder",out owner))
            {
                if(!owner) { MessageBox.Show("批量助手已经打开，请使用现有窗口，避免重复转码。","视频批量转码助手"); return 0; }
                Application.EnableVisualStyles(); Application.SetCompatibleTextRenderingDefault(false);
                if(!File.Exists(Engine.Ffmpeg)) { MessageBox.Show("找不到 ffmpeg.exe。请将您自行安装的 FFmpeg 放到本程序目录。"); return 1; }
                Application.Run(new MainForm(args));
            }
            return 0;
        }
    }
}

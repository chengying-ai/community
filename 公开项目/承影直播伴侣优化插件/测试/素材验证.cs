using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;

namespace Chengying.Tests
{
    public static class MediaTests
    {
        static void Require(bool ok, string reason)
        {
            if (!ok) throw new InvalidDataException("素材验证失败。" + reason);
        }

        static void Draw(string path, int width, Color fill, int x)
        {
            using (var image = new Bitmap(width, 40, PixelFormat.Format32bppArgb))
            {
                using (Graphics g = Graphics.FromImage(image))
                using (var brush = new SolidBrush(fill)) g.FillRectangle(brush, x, 10, 20, 20);
                image.Save(path, ImageFormat.Png);
            }
        }

        static void Fixture(string command, string file)
        {
            MediaWorkshop.RunTool("ffmpeg", "-v error -nostdin -n " + command + " \"" + file + "\"");
        }

        static void CheckVideo(string file, int width, int height, int fps, bool audio, string pixelFormat)
        {
            string doc = MediaWorkshop.RunTool("ffprobe",
                "-v error -count_frames -show_entries stream=codec_type,width,height,pix_fmt,nb_read_frames -of json \"" + file + "\"");
            var data = new JavaScriptSerializer().Deserialize<Dictionary<string, object>>(doc);
            var streams = ((System.Collections.IEnumerable)data["streams"]).Cast<Dictionary<string, object>>().ToArray();
            var video = streams.Single(s => s["codec_type"].ToString() == "video");
            Require(Convert.ToInt32(video["width"]) == width && Convert.ToInt32(video["height"]) == height, "缩放尺寸不符");
            Require(Convert.ToInt32(video["nb_read_frames"]) == fps, "一秒内的帧数不符");
            Require(video["pix_fmt"].ToString() == pixelFormat, "像素格式或透明通道不符");
            Require(streams.Any(s => s["codec_type"].ToString() == "audio") == audio, "音轨不符");
        }

        static void Cancellations(string dir, string source, string[] layers)
        {
            using(var beforeStart=new CancellationTokenSource())
            {
                beforeStart.Cancel();
                bool mergeCancelled=false,videoCancelled=false;
                try { MediaWorkshop.Merge(layers, dir, beforeStart.Token); }
                catch(OperationCanceledException) { mergeCancelled=true; }
                try { MediaWorkshop.Optimize(source,dir,100,80,15,false,true,beforeStart.Token); }
                catch(OperationCanceledException) { videoCancelled=true; }
                Require(mergeCancelled && videoCancelled,"开始前的取消请求未生效");
            }
            using(var cancel=new CancellationTokenSource())
            {
                bool stopped=false;
                try
                {
                    MediaWorkshop.Publish(dir,"禁止提交",".tmp",file=>{
                        File.WriteAllText(file,"已生成但取消");
                        cancel.Cancel();
                    },cancel.Token);
                }
                catch(OperationCanceledException) { stopped=true; }
                Require(stopped && !File.Exists(Path.Combine(dir,"禁止提交.tmp")),"已取消的文件仍然提交");
            }
            bool rejected=false;
            try
            {
                MediaWorkshop.Publish(dir,"失败结果",".tmp",file=>{
                    File.WriteAllText(file,"校验不通过");
                    throw new InvalidDataException("模拟校验失败");
                },CancellationToken.None);
            }
            catch(InvalidDataException) { rejected=true; }
            Require(rejected && !File.Exists(Path.Combine(dir,"失败结果.tmp")),"校验错误仍然提交");
            Require(Directory.GetFiles(dir,"承影处理中-*").Length==0,"失败或提交前取消遗留临时文件");

            const string generator="-v error -nostdin -n -re -f lavfi -i testsrc2=s=80x40:r=10:d=";
            using(var cancel=new CancellationTokenSource())
            {
                // 同时运行两个本测试自己启动的 FFmpeg，仅取消其中一个。
                Task<string> other=Task.Run(()=>MediaWorkshop.RunTool("ffmpeg",generator+"1 -f null -"));
                Task<string> job=Task.Run(()=>MediaWorkshop.Publish(dir,"取消样本",".mp4",file=>{
                    MediaWorkshop.RunTool("ffmpeg",generator+"15 -c:v libx264 \""+file+"\"",cancel.Token);
                },cancel.Token),cancel.Token);
                bool started=SpinWait.SpinUntil(()=>Directory.GetFiles(dir,"承影处理中-*.mp4").Length>0,5000);
                cancel.Cancel();
                bool ended=SpinWait.SpinUntil(()=>job.IsCompleted,4000);
                other.GetAwaiter().GetResult();
                Require(started && ended && job.IsCanceled,"运行中的 FFmpeg 未能按任务停止");
                Require(!File.Exists(Path.Combine(dir,"取消样本.mp4")) && Directory.GetFiles(dir,"承影处理中-*").Length==0,
                    "运行中取消遗留副本或临时文件");
            }
        }

        static void RejectInvalidCopy(string file)
        {
            bool rejected=false;
            try { MediaWorkshop.ValidateVideoCopy(file); }
            catch(InvalidDataException) { rejected=true; }
            Require(rejected,"无效视频副本未被拦截");
        }

        public static void Run(string tempRoot)
        {
            string dir = Directory.CreateDirectory(Path.Combine(tempRoot, "素材样本-" + Guid.NewGuid().ToString("N"))).FullName;
            string bottom = Path.Combine(dir, "底层.png"), top = Path.Combine(dir, "顶层.png"), other = Path.Combine(dir, "异尺寸.png");
            Draw(bottom, 50, Color.Red, 10);
            Draw(top, 50, Color.FromArgb(128, 0, 0, 255), 20);
            Draw(other, 54, Color.Lime, 10);
            string merged = MediaWorkshop.Merge(new[] { bottom, top }, dir);
            using (var image = new Bitmap(merged))
            {
                Color overlap = image.GetPixel(25, 20);
                Require(image.GetPixel(0, 0).A == 0 && image.GetPixel(37, 15).A == 128, "合图透明度改变");
                Require(overlap.A == 255 && overlap.B == 128 && overlap.R == 127, "图层叠加顺序或透明混合异常");
            }
            bool rejected = false;
            try { MediaWorkshop.Merge(new[] { bottom, other }, dir); }
            catch (InvalidDataException) { rejected = true; }
            Require(rejected, "尺寸不一致的图层未被拦截");
            string tools = MediaWorkshop.CheckTools();
            if (tools.Length > 0) throw new FileNotFoundException(tools);
            string savedPath = Environment.GetEnvironmentVariable("PATH");
            string originalFFmpeg = MediaWorkshop.FindTool("ffmpeg");
            string originalProbe = MediaWorkshop.FindTool("ffprobe");
            // 空文件只验证查找顺序，不执行。
            string testProbe = Path.Combine(dir, "ffprobe.exe");
            File.WriteAllBytes(testProbe, new byte[0]);
            try
            {
                MediaWorkshop.SetToolDirectory(dir);
                Require(MediaWorkshop.FindTool("ffprobe") == testProbe &&
                    MediaWorkshop.FindTool("ffmpeg") == originalFFmpeg, "自定义目录无法单独补齐 ffprobe");
                MediaWorkshop.SetToolDirectory(Path.Combine(dir, "已失效的路径"));
                Require(MediaWorkshop.FindTool("ffprobe") == originalProbe, "工具目录失效后没有回落");
            }
            finally { MediaWorkshop.SetToolDirectory(null); File.Delete(testProbe); }
            Require(Environment.GetEnvironmentVariable("PATH") == savedPath, "选择工具目录改变了 PATH");
            string video = Path.Combine(dir, "游戏角标 & 屏幕 100%.mp4");
            Fixture("-f lavfi -i testsrc2=s=320x180:r=60:d=1 -f lavfi -i sine=frequency=350:duration=1 -c:v libx264 -c:a aac", video);
            byte[] original = File.ReadAllBytes(video);
            string muted = MediaWorkshop.Optimize(video, dir, 160, 160, 30, true, true);
            CheckVideo(muted, 160, 90, 30, false, "yuv420p");
            byte[] mutedBytes = File.ReadAllBytes(muted);
            string withSound = MediaWorkshop.Optimize(video, dir, 160, 160, 20, false, true);
            CheckVideo(withSound, 160, 90, 20, true, "yuv420p");
            Require(muted != withSound && mutedBytes.SequenceEqual(File.ReadAllBytes(muted)), "重名副本被覆盖");
            Require(original.SequenceEqual(File.ReadAllBytes(video)), "原视频被改变");
            string still = Path.Combine(dir, "静止透明.mov");
            Fixture("-f lavfi -i color=c=red@0.5:s=96x54:r=12:d=1,format=rgba -c:v qtrle -pix_fmt argb", still);
            string png = MediaWorkshop.Optimize(still, dir, 192, 108, 30, false, true);
            Require(Path.GetExtension(png) == ".png", "透明静止视频未转成 PNG");
            using (var picture = new Bitmap(png))
                Require(picture.Width == 96 && picture.Height == 54 && Math.Abs(picture.GetPixel(10, 10).A - 128) <= 1, "静帧放大或透明度丢失");
            string anim = Path.Combine(dir, "透明动图.mov");
            Fixture("-f lavfi -i testsrc2=s=192x108:r=20:d=1,format=rgba,colorchannelmixer=aa=0.65 -c:v qtrle -pix_fmt argb", anim);
            string alpha = MediaWorkshop.Optimize(anim, dir, 96, 54, 10, false, true);
            CheckVideo(alpha, 96, 54, 10, false, "argb");
            MediaWorkshop.ValidateVideoCopy(alpha);
            MediaWorkshop.ValidateVideoCopy(muted);
            RejectInvalidCopy(png);
            string fake = Path.Combine(dir,"伪装视频.mp4");
            File.Copy(png,fake);
            RejectInvalidCopy(fake);
            string longer = Path.Combine(dir,"超长测试.mp4");
            Fixture("-f lavfi -i color=s=64x32:r=1:d=91 -c:v libx264",longer);
            RejectInvalidCopy(longer);
            string sound = Path.Combine(dir, "静止有声.mov");
            Fixture("-f lavfi -i color=c=blue:s=96x54:r=12:d=1 -f lavfi -i sine=frequency=420:duration=1 -c:v libx264 -c:a aac", sound);
            CheckVideo(MediaWorkshop.Optimize(sound, dir, 192, 108, 30, false, true), 96, 54, 12, true, "yuv420p");
            Cancellations(dir,video,new[]{bottom,top});
            Require(original.SequenceEqual(File.ReadAllBytes(video)) && mutedBytes.SequenceEqual(File.ReadAllBytes(muted)),
                "取消影响了原视频或已完成的副本");
            Require(Directory.GetFiles(dir, "承影处理中-*").Length == 0, "临时文件残留");
#if WITH_UI
            ControlDesk.TestMediaFlow(muted);
#endif
        }
    }
}

#if WITH_UI
namespace Chengying
{
    using System.Windows.Threading;
    internal sealed partial class ControlDesk
    {
        static void WaitForMedia(Task task)
        {
            var frame = new DispatcherFrame();
            var timer = new DispatcherTimer {Interval=TimeSpan.FromSeconds(5)};
            timer.Tick+=(s,e)=>frame.Continue=false;
            timer.Start();
            task.GetAwaiter().OnCompleted(()=>frame.Continue=false);
            Dispatcher.PushFrame(frame);
            timer.Stop();
            if(!task.IsCompleted)throw new TimeoutException("素材界面未收到任务完成通知。");
            task.GetAwaiter().GetResult();
        }

        internal static void TestMediaFlow(string previous)
        {
            var old=SynchronizationContext.Current;
            SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(Dispatcher.CurrentDispatcher));
            var desk=new ControlDesk(true);
            try
            {
                desk.result=previous;
                desk.mediaError="旧错误";
                var failed=desk.Make(token=>{throw new InvalidDataException("本次生成失败");});
                if(desk.result!=previous || desk.mediaError!="旧错误")throw new Exception("开始处理时抹除了上次结果。");
                desk.Navigate(6);
                desk.Info("保留诊断提示");
                WaitForMedia(failed);
                if(desk.current!=6 || desk.feedback.Text!="保留诊断提示" || desk.mediaError!="本次生成失败" ||
                    desk.result!=previous || desk.working) throw new Exception("失败后跨页反馈或历史结果异常。");
                var stop=desk.Make(token=>{token.WaitHandle.WaitOne(2000);token.ThrowIfCancellationRequested();return "异常结果";});
                desk.ResetMedia();
                if(!desk.working || desk.result!=previous)throw new Exception("返回时丢弃了运行中的任务。");
                desk.CancelMedia();desk.CancelMedia();
                WaitForMedia(stop);
                if(desk.working || desk.result!=previous || desk.mediaError!="本次生成失败" ||
                    String.IsNullOrEmpty(desk.mediaNotice)) throw new Exception("取消后历史结果、错误或状态异常。");
                var success=desk.Make(token=>previous);
                desk.Navigate(6);
                desk.Info("第二次诊断");
                WaitForMedia(success);
                if(desk.feedback.Text!="第二次诊断" || desk.result!=previous || desk.mediaError!=null || desk.working)
                    throw new Exception("成功后覆盖其他页提示或未清除历史错误。");
                desk.ResetMedia();
                if(desk.result!=null || desk.movie!=null || desk.mediaError!=null || desk.mute || !desk.still ||
                    desk.widthText!="640" || desk.heightText!="360" || desk.fpsText!="30")
                    throw new Exception("素材输入未恢复默认值。");
            }
            finally {desk.Close();SynchronizationContext.SetSynchronizationContext(old);}
        }
    }
}
#endif

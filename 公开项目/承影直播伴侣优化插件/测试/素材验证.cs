using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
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
            string sound = Path.Combine(dir, "静止有声.mov");
            Fixture("-f lavfi -i color=c=blue:s=96x54:r=12:d=1 -f lavfi -i sine=frequency=420:duration=1 -c:v libx264 -c:a aac", sound);
            CheckVideo(MediaWorkshop.Optimize(sound, dir, 192, 108, 30, false, true), 96, 54, 12, true, "yuv420p");
            Require(Directory.GetFiles(dir, "承影处理中-*").Length == 0, "临时文件残留");
        }
    }
}

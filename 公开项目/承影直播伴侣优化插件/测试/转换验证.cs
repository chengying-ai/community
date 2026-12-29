using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;

namespace Chengying.Tests
{
    public static class ArtTests
    {
        static readonly CancellationToken Token = CancellationToken.None;
        static readonly JsonPart Settings = JsonPart.Parse("{\"resolution\":[1280,720]}");
        const string Plain = @"{""type"":""source"",""text"":""LIVE"",""fontFamily"":""Arial"",""fontSize"":24,
            ""bold"":true,""color"":""#FFFFFF"",""hAlign"":4,""outline"":true,""outlineColor"":""#000000"",
            ""outlineSize"":1,""background"":true,""bgColor"":""#204060"",""bgOpacity"":110,""xSpeed"":0}";

        static void Check(bool ok, string message)
        {
            if (!ok) throw new InvalidDataException("图文或循环视频转换失败。" + message);
        }

        static string Item(string id, string type, string payload, int width, int height, int x, int y, string scale)
        {
            string key = JsonPart.Quote(id);
            return key + ":{\"type\":" + JsonPart.Quote(type) + ",\"payload\":" + payload +
                ",\"id\":" + key + ",\"visible\":true,\"keep\":900719925474099312345,\"transform\":" +
                "{\"layout\":0,\"scaleX\":" + scale + ",\"scaleY\":" + scale + ",\"translateX\":" + x + ",\"translateY\":" + y +
                ",\"size\":{\"x\":" + width + ",\"y\":" + height + "},\"output\":{\"LEFT\":0,\"TOP\":0,\"RIGHT\":640,\"BOTTOM\":360}}}";
        }
        static SceneArt.Job[] Plan(params string[] nodes)
        {
            string text = "{" + String.Join(",", nodes.Where(n => n != null)) + "}";
            var data = JsonPart.Parse(text);
            int index = 0;
            return SceneArt.Plan(nodes.Select(n => n == null ? null : data.Children[index++]).ToArray(), text, Settings).ToArray();
        }
        static string Picture(string folder, string name, Color color, int x)
        {
            string file = Path.Combine(folder, name + ".png");
            using (var image = new Bitmap(80, 40, PixelFormat.Format32bppArgb))
            {
                using (var g = Graphics.FromImage(image))
                using (var fill = new SolidBrush(color)) g.FillRectangle(fill, x, 5, 35, 25);
                image.Save(file, ImageFormat.Png);
            }
            return Item(name, "image", "{\"file\":" + JsonPart.Quote(file) + "}", 80, 40, 10, 20, "0.5");
        }

        public static void RunImages(string tempRoot)
        {
            string dir = Directory.CreateDirectory(Path.Combine(tempRoot, "图文样本-" + Guid.NewGuid().ToString("N"))).FullName;
            string bottom = Picture(dir, "图一",Color.Red, 5);
            string top = Picture(dir, "图二",Color.FromArgb(128, 0, 0, 255), 22);
            string caption = Item("文字一","text",Plain,100,40,60,20,"0.5");
            var job = Plan(bottom, top, caption).Single();
            Check(job.Ids.SequenceEqual(new[]{"图一","图二","文字一"}) && !job.Video, "图文顺序错误");
            string json = job.Build(dir, Token);
            var item = JsonPart.Parse(json);
            var transform = item["transform"];
            Check(item["type"].Value == "image" && item["id"].Value == "图一" &&
                item["keep"].Value == "900719925474099312345", "未保留首层 ID 或原始数字");
            Check(transform["size"]["x"].Value == "200" && transform["size"]["y"].Value == "40" &&
                transform["scaleX"].Value == "0.5" && transform["translateX"].Value == "10", "图层位置或画布尺寸错误");
            using (var picture = new Bitmap(item["payload"]["file"].Value))
            {
                Check(picture.GetPixel(0, 0).A == 0 && picture.GetPixel(51, 15).A == 128, "透明区域丢失");
                var overlap = picture.GetPixel(27, 15);
                Check(overlap.A == 255 && overlap.R == 127 && overlap.B == 128, "上下顺序或透明混合错误");
                Check(picture.GetPixel(101, 1).A == 110, "文字背景透明度错误");
                int ink = 0, outline = 0;
                for (int y = 0; y < 40; y++) for (int x = 100; x < 200; x++)
                {
                    Color c = picture.GetPixel(x,y);
                    if (c.A == 255 && c.R > 225) ink++;
                    if (c.A > 220 && c.B < 25) outline++;
                }
                Check(ink > 20 && outline > 10, "文字或描边未画出");
            }
            var single = JsonPart.Parse(Plan(caption).Single().Build(dir, Token));
            Check(single["type"].Value == "image" && single["id"].Value == "文字一" && single["payload"]["text"] == null,
                "单独的文字未转换为图片");
            Check(Plan(bottom, null, top).Length == 0, "越过受保护层合并了图片");
            Check(Plan(bottom, caption.Replace("\"xSpeed\":0","\"xSpeed\":2"), top).Length == 0, "滚动字幕被当成静态文字");
            Check(Plan(bottom, top.Replace("\"layout\":0","\"layout\":2")).Length == 0, "不支持的布局被合并");
            Check(Plan(caption.Replace("\"visible\":true","\"visible\":false")).Length == 0, "误处理隐藏图层");
            int before = Directory.GetFiles(dir).Length;
            bool cancelled = false, missing = false, stale = false;
            try { job.Build(dir, new CancellationToken(true)); } catch (OperationCanceledException) { cancelled = true; }
            try { Plan(caption.Replace("Arial", "不存在的字体64256")).Single().Build(dir, Token); }
            catch (InvalidDataException) { missing = true; }
            try { Plan(bottom,top.Replace("\"x\":80","\"x\":82")).Single().Build(dir, Token); }
            catch (InvalidDataException) { stale = true; }
            Check(cancelled && missing && stale && Directory.GetFiles(dir).Length == before, "取消、缺字体或尺寸变动后留下了副本");
            string brokenFile = Path.Combine(dir,"坏图.png");
            File.WriteAllText(brokenFile,"故意损坏的图片");
            bool invalid = false;
            try { Plan(bottom,top.Replace("图二.png","坏图.png")).Single().Build(dir, Token); }
            catch (InvalidDataException) { invalid = true; }
            Check(invalid && Directory.GetFiles(dir).Length == before + 1, "损坏图片未被安全跳过");
        }

        static string Loop(string path, string level)
        {
            return Item("视频一", "media", "{\"loop\":true,\"file\":" + JsonPart.Quote(path) +
                ",\"audio\":{\"setting\":{\"volume\":" + level + "}}}", 320, 180, 12, 30, "0.25");
        }
        static void Fixture(string path, string source, string encoding)
        {
            MediaWorkshop.RunTool("ffmpeg", "-nostdin -v error -n -f lavfi -i " + source + " " + encoding + " \"" + path + "\"");
        }
        public static void Run(string tempRoot)
        {
            RunImages(tempRoot);
            string dir = Directory.CreateDirectory(Path.Combine(tempRoot, "循环样本-" + Guid.NewGuid().ToString("N"))).FullName;
            string movie = Path.Combine(dir, "装饰视频.mp4");
            Fixture(movie, "testsrc2=s=320x180:r=60:d=1", "-f lavfi -i sine=frequency=435:duration=1 -c:v libx264 -c:a aac");
            string muted = Loop(movie,"0");
            Check(Plan(Loop(movie,"1")).Length == 0 && Plan(muted.Replace("\"loop\":true","\"loop\":false")).Length == 0,
                "误处理有声视频或非循环视频");
            Check(Plan(muted.Replace("\"volume\":0","\"volume\":0,\"monitorType\":1")).Length == 0,
                "开启监听时仍移除音轨");
            var job = Plan(muted).Single();
            var converted = JsonPart.Parse(job.Build(dir, Token));
            var file = converted["payload"]["file"].Value;
            var clip = MediaWorkshop.Probe(file, Token);
            Check(job.Video && converted["type"].Value == "media" && converted["payload"]["loop"].Kind == 't' &&
                file != movie && clip.Width == 160 && clip.Height == 90 && clip.Fps == 30 && clip.AudioCount == 0,
                "循环视频的音轨、帧率或尺寸错误");
            Check(Double.Parse(converted["transform"]["scaleX"].Value,CultureInfo.InvariantCulture)*clip.Width == 80 &&
                MediaWorkshop.Probe(movie, Token).AudioCount == 1, "原视频声音或场景显示尺寸被改变");
            string still = Path.Combine(dir,"透明静帧.mov");
            Fixture(still,"color=c=red@0.5:s=320x180:r=10:d=1,format=rgba","-c:v qtrle -pix_fmt argb");
            var flat = JsonPart.Parse(Plan(Loop(still,"0")).Single().Build(dir, Token));
            Check(flat["type"].Value == "image" && flat["payload"]["loop"] == null && flat["payload"]["audio"] == null,
                "纯静态装饰未切换为图片类型");
            using (var picture = new Bitmap(flat["payload"]["file"].Value))
                Check(picture.Width == 160 && Math.Abs(picture.GetPixel(20, 10).A - 128) <= 1, "静帧透明度异常");
        }
    }
}

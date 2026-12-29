using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;

namespace Chengying
{
    // 所有入口只生成独立文件。程序不接管直播伴侣的素材目录或场景。
    public static class MediaWorkshop
    {
        const string Formats = "mov,mp4,m4a,3gp,3g2,mj2,avi,matroska,webm,flv";
        const string ReadLocal = "-protocol_whitelist file -format_whitelist " + Formats + " ";
        const string Command = "-nostdin -hide_banner -v error -xerror -n ";
        static readonly CultureInfo Invariant = CultureInfo.InvariantCulture;
        static volatile string preferredDirectory = "";

        // 只影响本程序。两个工具分别查找，可单独补齐缺少的 ffprobe。
        public static void SetToolDirectory(string directory)
        {
            preferredDirectory = (directory ?? "").Trim().Trim('"');
        }

        internal static string FindTool(string name)
        {
            string here = AppDomain.CurrentDomain.BaseDirectory;
            var paths = new[] { preferredDirectory, Path.Combine(here, "工具"), here }
                .Concat((Environment.GetEnvironmentVariable("PATH") ?? "").Split(';'));
            foreach (var entry in paths)
            {
                string directory = entry.Trim().Trim('"');
                // 不从素材所在目录或相对路径加载程序。
                if (directory.Length < 3 || directory[1] != ':' ||
                    (directory[2] != '\\' && directory[2] != '/')) continue;
                if (directory.IndexOfAny(Path.GetInvalidPathChars()) >= 0 || !Directory.Exists(directory)) continue;
                string file = Path.Combine(directory, name + ".exe");
                if (File.Exists(file)) return file;
            }
            throw new FileNotFoundException("找不到 " + name + ".exe。请选择该程序所在目录，或将它放在插件旁的“工具”目录。合图无需安装。");
        }

        public static string CheckTools()
        {
            try { FindTool("ffmpeg"); FindTool("ffprobe"); return ""; }
            catch (Exception e) { return e.Message; }
        }

        // 文件名在 Windows 上不能有双引号。传给进程的是完整文件路径，不经命令解释器。
        static string Quote(string file)
        {
            if (file.IndexOf('"') >= 0 || file.EndsWith("\\")) throw new ArgumentException("无效的文件路径。");
            return "\"" + file + "\"";
        }

        internal static string RunTool(string name, string arguments, CancellationToken token = default(CancellationToken))
        {
            token.ThrowIfCancellationRequested();
            var start = new ProcessStartInfo(FindTool(name), arguments) {
                CreateNoWindow = true, UseShellExecute = false,
                RedirectStandardOutput = true, RedirectStandardError = true,
                StandardOutputEncoding = Encoding.UTF8, StandardErrorEncoding = Encoding.UTF8,
                WorkingDirectory = AppDomain.CurrentDomain.BaseDirectory
            };
            using (var process = Process.Start(start))
            {
                // 在本次后台任务中等待，取消不阻塞 UI，也不会按名称结束其他转码进程。
                try
                {
                    Task<string> output = process.StandardOutput.ReadToEndAsync();
                    Task<string> errors = process.StandardError.ReadToEndAsync();
                    var timer = Stopwatch.StartNew();
                    int limit = name == "ffprobe" ? 30000 : 300000;
                    while (!process.WaitForExit(80))
                    {
                        token.ThrowIfCancellationRequested();
                        if (timer.ElapsedMilliseconds >= limit)
                            throw new TimeoutException("处理素材超时，请改用较短或较小的文件。");
                    }
                    token.ThrowIfCancellationRequested();
                    string error = errors.GetAwaiter().GetResult().Trim();
                    if (process.ExitCode != 0)
                        throw new InvalidDataException(name + " 处理失败。" +
                            (error.Length > 400 ? error.Substring(0, 400) : error));
                    return output.GetAwaiter().GetResult();
                }
                finally
                {
                    if (!process.HasExited)
                    {
                        try { process.Kill(); }
                        catch (InvalidOperationException) { if (!process.HasExited) throw; }
                        catch (System.ComponentModel.Win32Exception) { if (!process.HasExited) throw; }
                        // 进程退出前不能删除其正在写入的文件。
                        if (!process.WaitForExit(5000)) throw new IOException("工具未能及时退出，请检查临时文件。");
                    }
                }
            }
        }

        static string LocalFile(string path)
        {
            if (String.IsNullOrWhiteSpace(path)) throw new ArgumentException("请先选择本地素材。");
            string full = Path.GetFullPath(path);
            if (full.StartsWith("\\\\") || full.IndexOf(':', 2) >= 0 || !File.Exists(full))
                throw new FileNotFoundException("请选择存在的本地素材文件。");
            return full;
        }

        // 在目标目录生成临时文件，校验通过后才原子改名。File.Move 不覆盖已有文件。
        internal static string Publish(string directory, string stem, string extension, Action<string> writeAndVerify, CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            if (String.IsNullOrWhiteSpace(directory)) throw new ArgumentException("请选择副本保存目录。");
            directory = Path.GetFullPath(directory);
            if (directory.StartsWith("\\\\") || !Directory.Exists(directory))
                throw new DirectoryNotFoundException("请选择存在的本地目录。");
            string temp = Path.Combine(directory, "承影处理中-" + Guid.NewGuid().ToString("N") + extension);
            try
            {
                writeAndVerify(temp);
                for (int i = 1; i <= 9999; i++)
                {
                    token.ThrowIfCancellationRequested();
                    string suffix = i == 1 ? "" : "（" + i + "）";
                    string target = Path.Combine(directory, stem + suffix + extension);
                    if (File.Exists(target) || Directory.Exists(target)) continue;
                    try { File.Move(temp, target); return target; }
                    catch (IOException) { if (!File.Exists(target)) throw; }
                }
                throw new IOException("同名副本过多，请换一个保存目录。");
            }
            finally
            {
                for (int attempt = 0; File.Exists(temp); attempt++)
                {
                    try { File.Delete(temp); break; }
                    catch (IOException) { if (attempt >= 4) throw; Thread.Sleep(80); }
                }
            }
        }

        // 静态图按原像素对齐，拒绝把动画 PNG 静默压成首帧。
        internal static void CheckPng(FileStream stream)
        {
            using (var reader = new BinaryReader(stream, Encoding.ASCII, true))
            {
                if (reader.ReadUInt64() == 0x0A1A0A0D474E5089UL)
                {
                    while (stream.Position + 8 <= stream.Length)
                    {
                        int count = System.Net.IPAddress.NetworkToHostOrder(reader.ReadInt32());
                        string chunk = Encoding.ASCII.GetString(reader.ReadBytes(4));
                        if (count < 0 || stream.Position + count + 4 > stream.Length)
                            throw new InvalidDataException("PNG 文件不完整。");
                        if (chunk == "acTL") throw new InvalidDataException("动画 PNG 不能按静态图层合并。");
                        if (chunk == "IDAT") break;
                        stream.Position += count + 4L;
                    }
                }
                stream.Position = 0;
            }
        }

        public static string Merge(string[] layersBottomToTop, string outputDirectory, CancellationToken token = default(CancellationToken))
        {
            token.ThrowIfCancellationRequested();
            if (layersBottomToTop == null || layersBottomToTop.Length < 2)
                throw new ArgumentException("请从底层到顶层选择至少两张同尺寸图片。");
            string[] files = layersBottomToTop.Select(f => { token.ThrowIfCancellationRequested(); return LocalFile(f); }).ToArray();
            return Publish(outputDirectory, "承影合并图层", ".png", delegate(string temp)
            {
                Bitmap canvas = null;
                try
                {
                    foreach (var file in files)
                    using (var input = File.OpenRead(file))
                    {
                        token.ThrowIfCancellationRequested();
                        CheckPng(input);
                        using (var layer = Image.FromStream(input, false, true))
                        {
                            Guid format = layer.RawFormat.Guid;
                            if (format != ImageFormat.Png.Guid && format != ImageFormat.Jpeg.Guid && format != ImageFormat.Bmp.Guid)
                                throw new InvalidDataException("仅支持静态 PNG、JPG 和 BMP 图层。");
                            if (layer.Width > 8192 || layer.Height > 8192)
                                throw new InvalidDataException("合图画布的宽高均不能超过 8192 像素。");
                            if (canvas == null) canvas = new Bitmap(layer.Width, layer.Height, PixelFormat.Format32bppArgb);
                            if (canvas.Size != layer.Size)
                                throw new InvalidDataException(Path.GetFileName(file) + " 的尺寸不同，请将所有图层导出为相同尺寸的画布。");
                            using (Graphics graphics = Graphics.FromImage(canvas))
                            {
                                graphics.CompositingMode = CompositingMode.SourceOver;
                                graphics.DrawImageUnscaled(layer, 0, 0);
                            }
                        }
                    }
                    token.ThrowIfCancellationRequested();
                    using (var output = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                        canvas.Save(output, ImageFormat.Png);
                    VerifyPng(temp, canvas.Size, true);
                }
                finally { if (canvas != null) canvas.Dispose(); }
            }, token);
        }

        internal static void VerifyPng(string file, Size size, bool alpha)
        {
            using (var stream = File.OpenRead(file))
            using (var image = Image.FromStream(stream, false, true))
                if (image.RawFormat.Guid != ImageFormat.Png.Guid || image.Size != size ||
                    (alpha && !Image.IsAlphaPixelFormat(image.PixelFormat)))
                    throw new InvalidDataException("图片尺寸或透明通道校验未通过。");
        }

        internal sealed class Clip
        {
            public int Width, Height, AudioCount, Frames;
            public double Duration, Fps;
            public bool Alpha, CanCopyVideo;
            public string Decoder = "";
        }

        static string Field(Dictionary<string, object> row, string key)
        {
            object value;
            return row.TryGetValue(key, out value) ? Convert.ToString(value, Invariant) : "";
        }

        static double Number(string input)
        {
            double number;
            return Double.TryParse(input, NumberStyles.Float, Invariant, out number) &&
                !Double.IsInfinity(number) && !Double.IsNaN(number) ? number : 0;
        }

        static double Rate(string input)
        {
            string[] parts = input.Split('/');
            return parts.Length == 2 && Number(parts[1]) > 0 ? Number(parts[0]) / Number(parts[1]) : 0;
        }

        internal static Clip Probe(string path, CancellationToken token)
        {
            string data = RunTool("ffprobe", "-v error " + ReadLocal +
                "-show_entries format=duration:stream=codec_type,codec_name,pix_fmt,width,height," +
                "sample_aspect_ratio,avg_frame_rate,r_frame_rate,nb_frames,duration,color_transfer,color_primaries:" +
                "stream_tags=alpha_mode:stream_disposition=attached_pic:stream_side_data=rotation,side_data_type -of json " + Quote(path), token);
            var root = new JavaScriptSerializer().Deserialize<Dictionary<string, object>>(data);
            if (!root.ContainsKey("streams")) throw new InvalidDataException("文件中没有可识别的视频。");
            var streams = ((System.Collections.IEnumerable)root["streams"]).Cast<Dictionary<string, object>>().ToList();
            var videos = streams.Where(s => Field(s, "codec_type") == "video").ToList();
            if (videos.Count != 1) throw new InvalidDataException("只支持单画面视频，不能带封面或多路视频。");
            var video = videos[0];
            if (video.ContainsKey("disposition") && Field((Dictionary<string, object>)video["disposition"], "attached_pic") == "1")
                throw new InvalidDataException("只有封面，无法制作视频副本。");
            string transfer = Field(video, "color_transfer");
            if (transfer == "smpte2084" || transfer == "arib-std-b67" || Field(video, "color_primaries") == "bt2020")
                throw new InvalidDataException("暂不转换 HDR 或 BT.2020 素材，以保留原始颜色。");
            string aspect = Field(video, "sample_aspect_ratio");
            if (aspect != "" && aspect != "1:1" && aspect != "N/A")
                throw new InvalidDataException("仅支持方形像素视频。");
            var clip = new Clip {
                Width = (int)Number(Field(video, "width")), Height = (int)Number(Field(video, "height")),
                Fps = Rate(Field(video, "avg_frame_rate")), Frames = (int)Number(Field(video, "nb_frames")),
                Duration = Number(Field(video, "duration")), AudioCount = streams.Count(s => Field(s, "codec_type") == "audio")
            };
            if (clip.Fps <= 0) clip.Fps = Rate(Field(video, "r_frame_rate"));
            if (clip.Duration <= 0 && root.ContainsKey("format"))
                clip.Duration = Number(Field((Dictionary<string, object>)root["format"], "duration"));
            if (clip.Duration <= 0 || clip.Fps <= 0 || clip.Width < 2 || clip.Height < 2)
                throw new InvalidDataException("无法确认视频时长、帧率或尺寸。");
            if (video.ContainsKey("side_data_list"))
            foreach (Dictionary<string, object> side in (System.Collections.IEnumerable)video["side_data_list"])
            {
                if (Field(side, "side_data_type").Contains("DOVI"))
                    throw new InvalidDataException("暂不转换杜比视界素材。");
                double rotation = Math.Abs(Number(Field(side, "rotation")));
                if (rotation % 90 != 0) throw new InvalidDataException("暂不转换倾斜旋转的视频。");
                if (rotation % 180 == 90) { int width = clip.Width; clip.Width = clip.Height; clip.Height = width; }
            }
            string pixel = Field(video, "pix_fmt");
            string codec = Field(video, "codec_name");
            if (String.IsNullOrEmpty(pixel)) throw new InvalidDataException("无法确认视频像素格式。");
            clip.CanCopyVideo = codec == "h264" && pixel == "yuv420p" && !video.ContainsKey("side_data_list");
            clip.Alpha = new[] { "yuva", "rgba", "argb", "bgra", "abgr", "gbrap", "ya", "ayuv", "pal8" }
                .Any(prefix => pixel.StartsWith(prefix, StringComparison.Ordinal));
            if (video.ContainsKey("tags"))
            foreach (var tag in (Dictionary<string, object>)video["tags"])
            {
                if (!tag.Key.Equals("alpha_mode", StringComparison.OrdinalIgnoreCase) || tag.Value.ToString() != "1") continue;
                clip.Alpha = true;
                if (codec == "vp9" || codec == "vp8") clip.Decoder = codec == "vp9" ? "-c:v libvpx-vp9 " : "-c:v libvpx ";
                else throw new InvalidDataException("无法可靠读取此编码的透明层。");
            }
            return clip;
        }

        internal static void ValidateVideoCopy(string path)
        {
            ValidateVideoCopy(path, CancellationToken.None);
        }

        internal static void ValidateVideoCopy(string path, CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            string file = LocalFile(path);
            string extension = Path.GetExtension(file).ToLowerInvariant();
            if (extension != ".mov" && extension != ".mp4")
                throw new InvalidDataException("直播视频素材仅可替换为 MP4 或 MOV 副本，PNG 请单独添加为图片。");
            using (File.OpenRead(file))
            {
                Clip clip = Probe(file, token);
                if (clip.Duration > 90.1 || clip.Width > 8192 || clip.Height > 8192)
                    throw new InvalidDataException("请使用不超过 90 秒、宽高均不超过 8192 像素的视频副本。");
            }
        }

        static string Input(Clip clip, string path)
        {
            return Command + ReadLocal + clip.Decoder + "-i " + Quote(path) + " -map 0:v:0 ";
        }

        // 不以采样帧、平均亮度或缩放后的画面判静。所有解码帧相同才转换为 PNG。
        static string[] FrameHashes(string input, string filter, CancellationToken token)
        {
            string result = RunTool("ffmpeg", input + "-an " + filter +
                " -fps_mode passthrough -c:v rawvideo -threads:v 1 -f framehash -hash sha256 pipe:1", token);
            var rows = result.Split('\n').Where(s => !String.IsNullOrWhiteSpace(s) && s[0] != '#')
                .Select(s => s.Split(',').Last().Trim()).ToArray();
            if (rows.Length == 0 || rows.Any(s => s.Length != 64))
                throw new InvalidDataException("未能核对所有视频帧。");
            return rows;
        }

        public static string Optimize(string input, string outputDirectory, int maxWidth, int maxHeight,
            int maxFps, bool mute, bool stillToPng, CancellationToken token = default(CancellationToken))
        {
            token.ThrowIfCancellationRequested();
            if (maxWidth < 2 || maxHeight < 2 || maxWidth > 8192 || maxHeight > 8192 || maxFps < 1 || maxFps > 60)
                throw new ArgumentException("宽高上限应为 2 到 8192 像素，帧率上限应为 1 到 60。");
            input = LocalFile(input);
            string tools = CheckTools();
            if (tools.Length > 0) throw new FileNotFoundException(tools);
            using (File.Open(input, FileMode.Open, FileAccess.Read, FileShare.Read))
            {
                Clip source = Probe(input, token);
                if (source.Duration > 90.001 || source.Width > 8192 || source.Height > 8192)
                    throw new InvalidDataException("轻量副本仅用于不超过 90 秒、宽高均不超过 8192 像素的装饰视频。");
                bool keepAudio = !mute && source.AudioCount > 0;
                string read = Input(source, input);
                bool still = false;
                if (stillToPng && !keepAudio)
                {
                    string[] hashes = FrameHashes(read, "", token);
                    if (source.Frames > 0 && hashes.Length != source.Frames)
                        throw new InvalidDataException("视频帧数与文件记录不符，已跳过转换。");
                    still = hashes.All(h => h == hashes[0]);
                }
                double factor = Math.Min(1, Math.Min((double)maxWidth / source.Width, (double)maxHeight / source.Height));
                int step = still || source.Alpha ? 1 : 2;
                int width = (int)Math.Round(factor * source.Width) / step * step;
                int height = (int)Math.Round(factor * source.Height) / step * step;
                if (width < 2 || height < 2) throw new ArgumentException("所选尺寸太小，请提高宽高上限。");
                string resize = "scale=" + width + ":" + height + ":flags=lanczos,setsar=1";
                string filter = (source.Fps > maxFps ? "fps=" + maxFps + "," : "") + resize;
                string stem = Path.GetFileNameWithoutExtension(input);
                if (still)
                    return Publish(outputDirectory, stem + "（静帧）", ".png", delegate(string temp)
                    {
                        RunTool("ffmpeg", read + "-an -vf " + resize + " -frames:v 1 -pix_fmt rgba -update 1 " + Quote(temp), token);
                        VerifyPng(temp, new Size(width, height), source.Alpha);
                        if (source.Alpha)
                        {
                            string expected = FrameHashes(read, "-frames:v 1 -vf " + resize + ",format=rgba,alphaextract", token)[0];
                            string actual = FrameHashes(Command + "-protocol_whitelist file -f image2 -pattern_type none -i " +
                                Quote(temp) + " -map 0:v:0 ", "-vf alphaextract", token)[0];
                            if (actual != expected) throw new InvalidDataException("静帧透明度校验未通过。");
                        }
                    }, token);

                string audio = keepAudio ? "-map 0:a -c:a aac -b:a 160k " : "-an ";
                bool copy = source.CanCopyVideo && !source.Alpha && source.Fps <= maxFps &&
                    width == source.Width && height == source.Height;
                string encode = copy ? "-c:v copy " : "-vf " + filter + " -fps_mode passthrough " +
                    (source.Alpha ? "-c:v qtrle -pix_fmt argb " : "-c:v libx264 -preset veryfast -crf 20 -pix_fmt yuv420p ");
                return Publish(outputDirectory, stem + "（轻量副本）", source.Alpha ? ".mov" : ".mp4", delegate(string temp)
                {
                    RunTool("ffmpeg", read + audio + "-map_metadata -1 -map_chapters -1 " + encode +
                        "-movflags +faststart " + Quote(temp), token);
                    Clip result = Probe(temp, token);
                    double tolerance = Math.Max(0.1, 1.1 / Math.Min(source.Fps, maxFps));
                    if (result.Width != width || result.Height != height || result.Fps > maxFps + 0.01 ||
                        result.AudioCount != (keepAudio ? source.AudioCount : 0) || result.Alpha != source.Alpha ||
                        Math.Abs(result.Duration - source.Duration) > tolerance)
                        throw new InvalidDataException("副本的尺寸、时长、帧率、音轨或透明通道与预期不符，未保留副本。");
                    string decoded = Input(result, temp);
                    if (source.Alpha)
                    {
                        string[] expected = FrameHashes(read, "-vf " + filter + ",format=argb,alphaextract", token);
                        string[] actual = FrameHashes(decoded, "-vf alphaextract", token);
                        if (!expected.SequenceEqual(actual)) throw new InvalidDataException("透明层逐帧校验未通过。");
                    }
                    RunTool("ffmpeg", decoded + "-map 0:a? -f null -", token);
                }, token);
            }
        }
    }
}

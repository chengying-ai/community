using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;

namespace Chengying
{
    // 仅处理当前画布。预览计划时不打开素材，确认生成时才读取文件。
    internal static class SceneArt
    {
        static readonly CultureInfo Culture = CultureInfo.InvariantCulture;

        internal sealed class Layer
        {
            internal JsonPart Item, Payload;
            internal string Type, File;
            internal int Width, Height, CanvasW, CanvasH;
            internal double FactorX, FactorY;
            internal RectangleF Box;
        }

        internal sealed class Job
        {
            internal string[] Ids;
            internal bool Video;
            internal string Name;
            readonly Layer[] layers;
            readonly string raw;

            internal Job(IEnumerable<Layer> group, string text)
            {
                raw = text;
                layers = group.ToArray();
                Ids = layers.Select(l => l.Item.Name).ToArray();
                Video = layers[0].Type == "media";
                string title = Str(layers[0].Item, "name");
                if (title.Length == 0) title = Video ? Path.GetFileName(layers[0].File) :
                    layers[0].Type == "text" ? "文字" : "图片";
                Name = Video ? title + "（静音循环）" : layers.Length == 1 ?
                    title + "（文字转图片）" : title + " 等 " + layers.Length + " 层图文";
            }

            // 成功后文件交给场景事务管理。本方法不写配置、不删除原素材。
            internal string Build(string folder, CancellationToken token)
            {
                token.ThrowIfCancellationRequested();
                var first = layers[0];
                string created = null;
                try
                {
                    Size pixels;
                    RectangleF bounds;
                    if (Video)
                    {
                        bounds = first.Box;
                        created = Loop(first, folder, token, out pixels);
                    }
                    else
                    {
                        Rectangle area = Area(layers);
                        bounds = area;
                        pixels = area.Size;
                        created = MediaWorkshop.Publish(folder, "承影静态图文", ".png",
                            file => Render(layers, area, file, token), token);
                    }
                    token.ThrowIfCancellationRequested();
                    bool image = Path.GetExtension(created).Equals(".png", StringComparison.OrdinalIgnoreCase);
                    string payload = image ? "{\"file\":" + JsonPart.Quote(created) + "}" :
                        Update(first.Payload, new Dictionary<string, string> { { "file", JsonPart.Quote(created) } });
                    // 只更换像素尺寸和位置，保持画面中原来的覆盖范围。
                    string transform = Update(first.Item["transform"], new Dictionary<string, string> {
                        { "size", "{\"x\":" + pixels.Width + ",\"y\":" + pixels.Height + "}" },
                        { "translateX", Num(bounds.X / first.FactorX) },
                        { "translateY", Num(bounds.Y / first.FactorY) },
                        { "scaleX", Num(bounds.Width / (pixels.Width * first.FactorY)) },
                        { "scaleY", Num(bounds.Height / (pixels.Height * first.FactorY)) }
                    });
                    var changes = new Dictionary<string, string> {
                        { "type", JsonPart.Quote(image ? "image" : "media") },
                        { "payload", payload }, { "transform", transform }
                    };
                    if (!Video && layers.Length > 1) changes["name"] = JsonPart.Quote("合并图文（" + layers.Length + " 层）");
                    string json = Update(first.Item, changes);
                    if (Str(JsonPart.Parse(json)["payload"], "file") != created)
                        throw new InvalidDataException("没有写入正确的副本路径，原素材已保留。");
                    token.ThrowIfCancellationRequested();
                    return json;
                }
                catch
                {
                    if (created != null && File.Exists(created)) File.Delete(created);
                    throw;
                }
            }

            // 只改计划指定的字段。其他成员保留源文本中的数字精度和转义形式。
            string Update(JsonPart obj, Dictionary<string, string> changes)
            {
                var entries = obj.Children.Where(p => !changes.ContainsKey(p.Name))
                    .Select(p => raw.Substring(p.MemberStart, p.End - p.MemberStart));
                return "{" + String.Join(",", entries.Concat(changes.Select(p => JsonPart.Quote(p.Key) + ":" + p.Value))) + "}";
            }
        }

        static string Num(double n) { return n.ToString("R", Culture); }
        static string Str(JsonPart o, string key)
        {
            JsonPart v = o == null ? null : o[key];
            return v != null && v.Kind == '"' ? v.Value : "";
        }
        static double Read(JsonPart v)
        {
            double n;
            if (v == null || v.Kind != '#' || !Double.TryParse(v.Value, NumberStyles.Float, Culture, out n) ||
                Double.IsInfinity(n) || Double.IsNaN(n)) return Double.NaN;
            return n;
        }
        static double N(JsonPart o, string key, double fallback = 0)
        {
            return o == null || o[key] == null ? fallback : Read(o[key]);
        }
        static bool Flag(JsonPart o, string key)
        {
            return o != null && o[key] != null && (o[key].Kind == 't' || Read(o[key]) == 1);
        }
        static bool Any(JsonPart o, params string[] keys)
        {
            if (o == null) return false;
            foreach (string key in keys)
            {
                var v = o[key];
                if (v == null || v.Kind == 'n' || v.Kind == 'f' || v.Value == "" ||
                    Read(v) == 0 || ((v.Kind == '[' || v.Kind == '{') && v.Children.Count == 0)) continue;
                return true;
            }
            return false;
        }
        static bool Pixels(double n) { return n >= 1 && n <= 8192 && n == Math.Floor(n); }
        static bool ValidFile(string path, bool video)
        {
            if (path.Length < 4 || !Char.IsLetter(path[0]) || path[1] != ':' || (path[2] != '\\' && path[2] != '/') ||
                path.IndexOf(':', 2) >= 0 || path.IndexOfAny(Path.GetInvalidPathChars()) >= 0) return false;
            string ext = Path.GetExtension(path).ToLowerInvariant();
            return video ? new[] { ".mov", ".mp4", ".mkv", ".webm", ".avi", ".flv" }.Contains(ext) :
                new[] { ".png", ".jpg", ".jpeg", ".bmp" }.Contains(ext);
        }

        static bool TryColor(string value, out Color color)
        {
            color = Color.Empty;
            int rgb;
            if (value.Length != 7 || value[0] != '#' ||
                !Int32.TryParse(value.Substring(1), NumberStyles.AllowHexSpecifier, Culture, out rgb)) return false;
            color = Color.FromArgb(255, Color.FromArgb(rgb));
            return true;
        }

        static bool PlainText(JsonPart p)
        {
            Color ignored;
            double size = N(p, "fontSize"), align = N(p, "hAlign");
            string content = Str(p, "text");
            if (String.IsNullOrWhiteSpace(content) || content.Length > 4096 ||
                String.IsNullOrWhiteSpace(Str(p, "fontFamily")) || !(size >= 1 && size <= 2048) ||
                !TryColor(Str(p, "color"), out ignored) || !(align == 0 || align == 2 || align == 4)) return false;
            if (Any(p, "vAlign", "shadow", "xSpeed", "ySpeed", "fontSpace", "lineSpace", "textFacePath", "fontTemplate",
                "fontFamilyEffectId", "fontFancy", "effectFontJson", "file", "readFromFile", "animation", "isERPHandle")) return false;
            if (Flag(p, "background") && N(p, "bgOpacity", 255) != 0 &&
                (!(N(p, "bgOpacity", 255) >= 0 && N(p, "bgOpacity", 255) <= 255) ||
                !TryColor(Str(p, "bgColor"), out ignored))) return false;
            if (Flag(p, "outline") && (!(N(p, "outlineSize", 1) >= 0 && N(p, "outlineSize", 1) <= 256) ||
                !TryColor(Str(p, "outlineColor"), out ignored))) return false;
            return true;
        }

        static Layer Resolve(JsonPart item, JsonPart settings)
        {
            if (item == null || item.Kind != '{' || String.IsNullOrEmpty(item.Name)) return null;
            var t = item["transform"];
            var p = item["payload"];
            string type = Str(item, "type");
            if (t == null || t.Kind != '{' || p == null || p.Kind != '{' ||
                (item["visible"] != null && item["visible"].Kind != 't') ||
                Any(item, "lock", "parentID", "bizInfo", "secondSource", "viewIndex", "hotkey", "alwaysTop",
                    "autoProjector", "effectConfigId", "noShowInSdk", "filters", "opacity", "audio") ||
                Any(t, "layout", "flipH", "flipV", "rotateAngle", "alpha", "opacity", "clip") ||
                Any(p, "minigame", "effectConfigId", "mask", "filters", "opacity", "alpha") ||
                Flag(p["filterData"], "enable")) return null;
            var clip = item["clip"];
            if (clip != null && clip.Kind != 'n' &&
                (clip.Kind != '{' || clip.Children.Any(c => Read(c) != 0))) return null;
            if (type == "text") { if (!PlainText(p)) return null; }
            else if (type == "image") { if (!ValidFile(Str(p, "file"), false)) return null; }
            else if (type == "media")
            {
                if (!ValidFile(Str(p, "file"), true) || !Flag(p, "loop") || !SceneInspector.IsMuted(p)) return null;
            }
            else return null;
            if (type != "media" && Any(p, "audio", "audioRender")) return null;
            var size = t["size"];
            double w = N(size, "x"), h = N(size, "y");
            if (!Pixels(w) || !Pixels(h)) return null;
            var resolution = settings == null ? null : settings["resolution"];
            var output = t["output"];
            double cw, ch;
            if (resolution != null)
            {
                if (resolution.Kind != '[' || resolution.Children.Count != 2) return null;
                cw = Read(resolution.Children[0]); ch = Read(resolution.Children[1]);
            }
            else
            {
                cw = N(output, "RIGHT") - N(output, "LEFT");
                ch = N(output, "BOTTOM") - N(output, "TOP");
            }
            if (!Pixels(cw) || !Pixels(ch)) return null;
            double fx = 1, fy = 1;
            if (output != null)
            {
                fx = cw / (N(output, "RIGHT") - N(output, "LEFT"));
                fy = ch / (N(output, "BOTTOM") - N(output, "TOP"));
                if (!(fx > 0 && fx <= 64 && fy > 0 && fy <= 64 && Math.Abs(fx / fy - 1) < 0.02)) return null;
            }
            // 伴侣保存的是预览坐标。横纵位移分别换算，两个缩放倍率均跟随预览高度。
            double left = N(t, "translateX") * fx, top = N(t, "translateY") * fy;
            double width = w * N(t, "scaleX", 1) * fy, height = h * N(t, "scaleY", 1) * fy;
            if (!(width >= 1 && height >= 1 && width <= 8192 && height <= 8192 &&
                left < cw && top < ch && left + width > 0 && top + height > 0)) return null;
            if (type == "media" && (width < 2 || height < 2)) return null;
            return new Layer {
                Item = item, Payload = p, Type = type, File = Str(p, "file"),
                Width = (int)w, Height = (int)h, CanvasW = (int)cw, CanvasH = (int)ch,
                FactorX = fx, FactorY = fy, Box = new RectangleF((float)left, (float)top, (float)width, (float)height)
            };
        }

        internal static IEnumerable<Job> Plan(JsonPart[] order, string text, JsonPart settings)
        {
            // order 从底向上。分组、特殊层及隐藏项由调用方传 null，不能越过它们合图。
            var batch = new List<Layer>();
            for (int i = 0; i <= order.Length; i++)
            {
                Layer next = i == order.Length ? null : Resolve(order[i], settings);
                if (batch.Count > 0 && (next == null || next.Type == "media" || next.CanvasW != batch[0].CanvasW ||
                    next.CanvasH != batch[0].CanvasH || batch.Count >= 64))
                {
                    if ((batch.Count > 1 || batch[0].Type == "text") && Fits(Area(batch))) yield return new Job(batch, text);
                    batch.Clear();
                }
                if (next == null) continue;
                if (next.Type == "media") yield return new Job(new[] { next }, text);
                else batch.Add(next);
            }
        }

        static Rectangle Area(IEnumerable<Layer> layers)
        {
            RectangleF rect = layers.Select(l => l.Box).Aggregate(RectangleF.Union);
            return Rectangle.FromLTRB((int)Math.Floor(rect.Left), (int)Math.Floor(rect.Top),
                (int)Math.Ceiling(rect.Right), (int)Math.Ceiling(rect.Bottom));
        }
        static bool Fits(Rectangle rect)
        {
            return rect.Width <= 8192 && rect.Height <= 8192 && (long)rect.Width * rect.Height <= 33554432;
        }

        static string Loop(Layer layer, string folder, CancellationToken token, out Size pixels)
        {
            using (var input = File.OpenRead(layer.File))
            {
                var source = MediaWorkshop.Probe(layer.File, token);
                if (source.Width != layer.Width || source.Height != layer.Height)
                    throw new InvalidDataException("视频尺寸已经变化，请在伴侣中确认素材后重试。");
                int width = (int)Math.Ceiling(layer.Box.Width), height = (int)Math.Ceiling(layer.Box.Height);
                string path = MediaWorkshop.Optimize(layer.File, folder, width, height, 30, true, true, token);
                try
                {
                    if (Path.GetExtension(path).Equals(".png", StringComparison.OrdinalIgnoreCase))
                    {
                        using (var png = Image.FromFile(path)) pixels = png.Size;
                    }
                    else
                    {
                        var info = MediaWorkshop.Probe(path, token);
                        if (info.AudioCount != 0 || info.Alpha != source.Alpha || info.Fps > 30.01)
                            throw new InvalidDataException("声音、透明度或帧率与预期不符，已保留原视频。");
                        pixels = new Size(info.Width, info.Height);
                    }
                    return path;
                }
                catch { File.Delete(path); throw; }
            }
        }

        static void Render(Layer[] layers, Rectangle area, string file, CancellationToken token)
        {
            using (var result = new Bitmap(area.Width, area.Height, PixelFormat.Format32bppArgb))
            {
                using (var graphics = Graphics.FromImage(result))
                {
                    graphics.Clear(Color.Transparent);
                    graphics.CompositingMode = CompositingMode.SourceOver;
                    graphics.InterpolationMode = InterpolationMode.HighQualityBicubic;
                    graphics.SmoothingMode = SmoothingMode.AntiAlias;
                    graphics.PixelOffsetMode = PixelOffsetMode.Half;
                    foreach (Layer layer in layers)
                    {
                        token.ThrowIfCancellationRequested();
                        var rect = layer.Box;
                        rect.Offset(-area.Left, -area.Top);
                        if (layer.Type == "text") PaintText(graphics, layer, rect);
                        else PaintImage(graphics, layer, rect);
                    }
                }
                token.ThrowIfCancellationRequested();
                using (var output = new FileStream(file, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                    result.Save(output, ImageFormat.Png);
                MediaWorkshop.VerifyPng(file, area.Size, true);
                using (var decoded = new Bitmap(file)) CompareAlpha(result, decoded, token);
            }
        }

        static void CompareAlpha(Bitmap expected, Bitmap actual, CancellationToken token)
        {
            var bounds = new Rectangle(0, 0, expected.Width, expected.Height);
            var a = expected.LockBits(bounds, ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
            try
            {
                var b = actual.LockBits(bounds, ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
                try
                {
                    byte[] original = new byte[bounds.Width * 4], copy = new byte[bounds.Width * 4];
                    bool visible = false;
                    for (int y = 0; y < bounds.Height; y++)
                    {
                        token.ThrowIfCancellationRequested();
                        Marshal.Copy(IntPtr.Add(a.Scan0, y * a.Stride), original, 0, original.Length);
                        Marshal.Copy(IntPtr.Add(b.Scan0, y * b.Stride), copy, 0, copy.Length);
                        for (int i = 3; i < original.Length; i += 4)
                        {
                            if (original[i] != copy[i]) throw new InvalidDataException("合图后透明度有变化，已保留原图层。");
                            visible |= original[i] != 0;
                        }
                    }
                    if (!visible) throw new InvalidDataException("合图后看不到任何内容，已保留原图层。");
                }
                finally { actual.UnlockBits(b); }
            }
            finally { expected.UnlockBits(a); }
        }

        static void PaintImage(Graphics g, Layer layer, RectangleF box)
        {
            using (var stream = File.OpenRead(layer.File))
            {
                if (stream.Length < 8) throw new InvalidDataException("图片文件不完整，已保留原图层。");
                MediaWorkshop.CheckPng(stream);
                Image decoded;
                try { decoded = Image.FromStream(stream, false, true); }
                catch (ArgumentException ex) { throw new InvalidDataException("打不开这张图片，请确认原图可以正常显示。", ex); }
                catch (ExternalException ex) { throw new InvalidDataException("读取图片失败，已保留原图层。", ex); }
                using (var src = decoded)
                {
                    Guid format = src.RawFormat.Guid;
                    if (format != ImageFormat.Png.Guid && format != ImageFormat.Bmp.Guid && format != ImageFormat.Jpeg.Guid)
                        throw new InvalidDataException("图片格式不支持，请使用静态 PNG、JPG 或 BMP。");
                    if (src.Width != layer.Width || src.Height != layer.Height)
                        throw new InvalidDataException("图片尺寸与场景记录不同，请先确认原图。");
                    using (var wrap = new ImageAttributes())
                    {
                        wrap.SetWrapMode(WrapMode.TileFlipXY);
                        var corners = new[] { new PointF(box.Left, box.Top), new PointF(box.Right, box.Top), new PointF(box.Left, box.Bottom) };
                        g.DrawImage(src, corners, new RectangleF(0, 0, src.Width, src.Height), GraphicsUnit.Pixel, wrap);
                    }
                }
            }
        }

        static void PaintText(Graphics g, Layer layer, RectangleF box)
        {
            var p = layer.Payload;
            Color fill, bg, outline;
            TryColor(Str(p, "color"), out fill);
            if (Flag(p, "background") && TryColor(Str(p, "bgColor"), out bg))
                using (var brush = new SolidBrush(Color.FromArgb((int)N(p, "bgOpacity", 255), bg))) g.FillRectangle(brush, box);
            FontStyle style = FontStyle.Regular;
            if (Flag(p, "bold")) style |= FontStyle.Bold;
            if (Flag(p, "italic")) style |= FontStyle.Italic;
            if (Flag(p, "underline")) style |= FontStyle.Underline;
            string face = Str(p, "fontFamily");
            FontFamily family;
            try { family = new FontFamily(face); }
            catch (ArgumentException) { throw new InvalidDataException("电脑里没有找到字体“" + face + "”，已保留原文字。"); }
            using (family)
            using (var format = (StringFormat)StringFormat.GenericTypographic.Clone())
            using (var path = new GraphicsPath())
            {
                if (!family.IsStyleAvailable(style & (FontStyle.Bold | FontStyle.Italic)))
                    throw new InvalidDataException("当前字体不支持所选字形，已保留原文字。");
                double align = N(p, "hAlign");
                format.Alignment = align == 2 ? StringAlignment.Far : align == 4 ? StringAlignment.Center : StringAlignment.Near;
                format.LineAlignment = StringAlignment.Center;
                format.FormatFlags |= StringFormatFlags.NoWrap | StringFormatFlags.NoClip;
                float stroke = Flag(p, "outline") ? (float)N(p, "outlineSize", 1) : 0;
                path.AddString(Str(p, "text"), family, (int)style, (float)N(p, "fontSize"),
                    new RectangleF(0, 0, layer.Width, layer.Height), format);
                if (path.PointCount == 0) throw new InvalidDataException("未能画出文字，已保留原图层。");
                var state = g.Save();
                try
                {
                    g.SetClip(box, CombineMode.Intersect);
                    g.TranslateTransform(box.Left, box.Top);
                    g.ScaleTransform(box.Width / layer.Width, box.Height / layer.Height);
                    if (stroke > 0 && TryColor(Str(p, "outlineColor"), out outline))
                        using (var pen = new Pen(outline, stroke * 2) { LineJoin = LineJoin.Round }) g.DrawPath(pen, path);
                    using (var brush = new SolidBrush(fill)) g.FillPath(brush, path);
                }
                finally { g.Restore(state); }
            }
        }
    }
}

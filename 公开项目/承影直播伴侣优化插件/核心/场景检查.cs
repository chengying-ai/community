using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;

namespace Chengying
{
    public sealed class SceneReport
    {
        public string Summary { get; internal set; }
        public List<SceneFinding> Findings { get; internal set; }
        internal string Input;
        internal byte[] Digest;
        internal SceneReport() { Findings = new List<SceneFinding>(); }
    }

    public sealed class SceneFinding
    {
        public string Label { get; internal set; }
        public bool CanRemove { get; internal set; }
        public bool CanReplace { get; internal set; }
        public string MediaPath { get; internal set; }
        internal SceneReport Report;
        internal string Scene, Id;
        internal SceneFinding() { }
        public override string ToString() { return Label; }
    }

    // 只接受用户选择的 UTF-8 JSON。检查不打开素材、不搜索账户目录、不操作运行中的伴侣。
    // 适配 13.6.2 的 sceneSource，每个画布独立。分组、双屏和未知引用仅展示。
    public static class SceneInspector
    {
        static readonly UTF8Encoding Utf8 = new UTF8Encoding(false, true);

        static string Str(JsonPart obj, string key)
        {
            JsonPart v = obj == null ? null : obj[key];
            return v != null && v.Kind == '"' ? v.Value : "";
        }
        static bool Is(JsonPart obj, string key, char expected)
        {
            return obj != null && obj[key] != null && obj[key].Kind == expected;
        }
        static bool Has(JsonPart obj, string key)
        {
            return obj != null && obj[key] != null && obj[key].Kind != 'n' &&
                obj[key].Kind != 'f' && obj[key].Value != "";
        }
        static void CountUses(JsonPart node, Dictionary<string, int> counts)
        {
            if (node.Name != null) Add(counts, node.Name);
            if (node.Kind == '"') Add(counts, node.Value);
            foreach (var child in node.Children) CountUses(child, counts);
        }
        static void Add(Dictionary<string, int> counts, string id)
        {
            int n;
            counts.TryGetValue(id, out n);
            counts[id] = n + 1;
        }

        static bool SimpleOrder(JsonPart list, JsonPart data)
        {
            if (list == null || list.Kind != '[' || list.Children.Count != data.Children.Count) return false;
            var seen = new HashSet<string>(StringComparer.Ordinal);
            return list.Children.All(i => i.Kind == '"' && seen.Add(i.Value) && data[i.Value] != null);
        }

        static bool HasSecond(JsonPart scene, string key, char kind)
        {
            JsonPart field = scene[key];
            return field != null && (field.Kind != kind || field.Children.Count != 0);
        }

        static bool Local(string path)
        {
            return path.Length > 3 && Char.IsLetter(path[0]) && path[1] == ':' &&
                (path[2] == '\\' || path[2] == '/') && path.IndexOf(':', 2) < 0 &&
                path.IndexOfAny(Path.GetInvalidPathChars()) < 0;
        }

        // 同一采集目标只作提示。仅位置、裁剪、采集参数等也完全相同时才允许在副本去重。
        static string CaptureKey(string type, JsonPart payload)
        {
            if (payload == null) return "";
            if (type == "monitor" && Is(payload, "index", '#')) return type + "|" + payload["index"].Value;
            if (type != "game" && type != "window") return "";
            var target = payload;
            if (type == "game" && payload["windowInfos"] != null)
            {
                JsonPart list = payload["windowInfos"];
                if (list.Kind != '[' || list.Children.Count != 1) return "";
                target = list.Children[0];
            }
            var handle = target["handle"];
            string exe = Str(target, target == payload ? "exe" : "executable");
            string cls = Str(target, target == payload ? "windowClass" : "class");
            if (String.IsNullOrWhiteSpace(exe) || handle == null || (handle.Kind != '#' && handle.Kind != '"')
                || handle.Value.Length == 0 || handle.Value == "0") return "";
            return type + "|" + JsonPart.Quote(exe) + "|" + JsonPart.Quote(cls) + "|" + handle.Value;
        }

        static string Appearance(JsonPart item, string text)
        {
            return String.Join(",", item.Children.Where(p => p.Name != "id" && p.Name != "name")
                .Select(p => text.Substring(p.MemberStart, p.End - p.MemberStart)));
        }

        static void Review(SceneReport report, JsonPart scene, string caption, bool dual, bool second,
            Dictionary<string, int> uses, string text, ref int count)
        {
            JsonPart data = scene[second ? "data2" : "data"];
            if (data == null || data.Kind != '{') return;
            JsonPart group = scene["groupOrder"];
            bool ordered = !dual && !second && SimpleOrder(scene["order"], data)
                && (group == null || (group.Kind == '[' && (group.Children.Count == 0 || SimpleOrder(group, data))));
            int ownUses = group != null && group.Children.Count > 0 ? 3 : 2; // data、order、可选的 groupOrder
            var seen = new Dictionary<string, HashSet<string>>(StringComparer.Ordinal);
            bool visibleLayer = data.Children.Any(n => n.Kind == '{' && !Is(n, "visible", 'f'));
            foreach (var item in data.Children)
            {
                if (item.Kind != '{') continue;
                count++;
                string id = item.Name, type = Str(item, "type"), name = Str(item, "name");
                JsonPart payload = item["payload"];
                bool hidden = Is(item, "visible", 'f');
                bool media = type == "media", image = type == "image";
                var audio = payload == null ? null : payload["audio"];
                var volume = audio == null || audio["setting"] == null ? null : audio["setting"]["volume"];
                bool muted = Is(audio, "mute", 't') || Is(audio, "audioRender", 'f') ||
                    (!HasRenderFlag(audio) && Is(payload, "audioRender", 'f')) ||
                    (volume != null && volume.Kind == '#' && volume.Value == "0");
                bool loop = media && Is(payload, "loop", 't') && muted;
                string file = image || media ? Str(payload, "file") : "";
                string key = CaptureKey(type, payload);
                bool duplicate = false, identical = false;
                if (!hidden && key != "")
                {
                    HashSet<string> layouts;
                    duplicate = seen.TryGetValue(key, out layouts);
                    if (!duplicate) seen[key] = layouts = new HashSet<string>(StringComparer.Ordinal);
                    identical = !layouts.Add(Appearance(item, text));
                }
                if (!hidden && !duplicate && !loop && !image) continue;
                bool referenced = uses[id] != ownUses + (Str(item, "id") == id ? 1 : 0) ||
                    (item["id"] != null && Str(item, "id") != id) ||
                    Has(item, "parentID") || Has(item, "autoProjector") || Has(item, "effectConfigId") ||
                    Has(item, "hotkey") || Has(item, "bizInfo") || Has(payload, "minigame") ||
                    Has(item, "secondSource") || (item["viewIndex"] != null && item["viewIndex"].Value != "0");
                bool locked = Has(item, "lock");
                bool allowed = ordered && !referenced && !locked && id != "" && Is(item, "payload", '{');
                bool visualOnly = image || type == "text" || key != "";
                bool canRemove = allowed && data.Children.Count > 1 && visibleLayer &&
                    ((visualOnly && audio == null && (hidden || identical)) || (hidden && loop));
                bool canReplace = allowed && (image || loop) && Local(file);
                var notes = new List<string>();
                if (hidden) notes.Add("已隐藏");
                if (duplicate) notes.Add(identical ? "相同采集和布局" : "同目标采集，布局或参数有差异");
                if (loop) notes.Add("静音循环视频");
                if (image) notes.Add("图片");
                if (dual) notes.Add("双屏保护");
                else if (!ordered) notes.Add("分组或顺序待核对");
                else if (locked) notes.Add("已锁定");
                else if (referenced) notes.Add("其他引用或特殊素材");
                if (hidden && (type == "camera" || media || audio != null)) notes.Add("核对声音");
                if (!canRemove && !canReplace) notes.Add("仅提示");
                report.Findings.Add(new SceneFinding {
                    Report = report, Scene = scene.Name, Id = id, CanRemove = canRemove,
                    CanReplace = canReplace, MediaPath = file,
                    Label = caption + (second ? " / 副画布" : "") + " · " +
                        (String.IsNullOrWhiteSpace(name) ? id : name) + "　" + String.Join("，", notes)
                });
            }
        }

        static bool HasRenderFlag(JsonPart audio) { return audio != null && audio["audioRender"] != null; }

        static JsonPart Store(JsonPart root)
        {
            JsonPart store = root["sourceStore"] ?? root;
            if (!Is(store, "sceneSource", '{') || (store != root && root["sceneSource"] != null))
                throw new InvalidDataException("未识别场景结构，请选择包含 sceneSource 的伴侣 JSON 副本。");
            return store;
        }

        static FileStream Open(string path)
        {
            if (!String.Equals(Path.GetExtension(path), ".json", StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("请选择 .json 文件。");
            return new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        }

        static string Read(FileStream stream, out bool bom, out byte[] digest)
        {
            if (stream.Length == 0 || stream.Length > 32 * 1024 * 1024)
                throw new InvalidDataException("场景文件为空或超过 32 MB。");
            byte[] bytes = new BinaryReader(stream, Utf8, true).ReadBytes((int)stream.Length);
            using (var hash = SHA256.Create()) digest = hash.ComputeHash(bytes);
            bom = bytes.Length >= 3 && bytes[0] == 0xef && bytes[1] == 0xbb && bytes[2] == 0xbf;
            return Utf8.GetString(bytes, bom ? 3 : 0, bytes.Length - (bom ? 3 : 0));
        }

        public static SceneReport Inspect(string path)
        {
            var report = new SceneReport { Input = Path.GetFullPath(path) };
            bool bom;
            string text;
            using (FileStream input = Open(report.Input)) text = Read(input, out bom, out report.Digest);
            var root = JsonPart.Parse(text);
            var store = Store(root);
            var uses = new Dictionary<string, int>(StringComparer.Ordinal);
            CountUses(root, uses);
            var names = new Dictionary<string, string>(StringComparer.Ordinal);
            if (Is(store, "scenes", '['))
                foreach (var s in store["scenes"].Children)
                    if (Str(s, "name") != "") names[Str(s, "id")] = Str(s, "name");
            int total = 0;
            foreach (var scene in store["sceneSource"].Children)
            {
                string caption;
                if (!names.TryGetValue(scene.Name, out caption)) caption = scene.Name;
                bool dual = HasSecond(scene, "data2", '{') || HasSecond(scene, "order2", '[') ||
                    HasSecond(scene, "groupOrder2", '[') || Has(store, "useDualHorizontal") ||
                    Has(store["settings"], "useDualHorizontal") || Has(root, "useDualHorizontal");
                Review(report, scene, caption, dual, false, uses, text, ref total);
                Review(report, scene, caption, dual, true, uses, text, ref total);
            }
            report.Summary = String.Format("识别 {0} 个素材，列出 {1} 项。仅另存副本，移除前请核对快捷键、声音和其他画布。", total, report.Findings.Count);
            return report;
        }

        // 连续删除时仅移除一侧的逗号。字典和两份顺序表一并更新。
        static void Remove(JsonPart list, HashSet<string> ids, List<JsonPart.Edit> edits)
        {
            if (list == null || list.Children.Count == 0) return;
            var items = list.Children;
            if (ids.Count >= items.Count) throw new InvalidDataException("不能删除场景中的全部素材。");
            int removed = 0;
            for (int i = 0; i < items.Count; )
            {
                int first = i;
                while (i < items.Count && ids.Contains(items[i].Name ?? items[i].Value)) i++;
                if (i == first) { i++; continue; }
                int from = i < items.Count ? items[first].MemberStart : items[first - 1].End;
                int to = i < items.Count ? items[i].MemberStart : items[i - 1].End;
                edits.Add(new JsonPart.Edit(from, to, ""));
                removed += i - first;
            }
            if (removed != ids.Count) throw new InvalidDataException("素材标识与顺序表不匹配。");
        }

        static void ReplaceMedia(JsonPart node, SceneFinding replace, string path, List<JsonPart.Edit> edits)
        {
            if (!replace.CanReplace || !Local(path) || Str(node["payload"], "file") != replace.MediaPath)
                throw new InvalidDataException("无法确认素材，请重新选择本机轻量副本。");
            string full = Path.GetFullPath(path);
            if (String.Equals(full, Path.GetFullPath(replace.MediaPath), StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("请选择不同于原始素材的副本。");
            string ext = Path.GetExtension(full).ToLowerInvariant();
            bool image = Str(node, "type") == "image";
            byte[] prefix = new byte[12];
            using (var stream = new FileStream(full, FileMode.Open, FileAccess.Read, FileShare.Read))
                if (stream.Read(prefix, 0, prefix.Length) != prefix.Length || stream.Length < 32)
                    throw new InvalidDataException("所选素材文件太短。");
            bool valid = image ? ext == ".png" && BitConverter.ToUInt64(prefix, 0) == 0x0A1A0A0D474E5089UL :
                (ext == ".mov" || ext == ".mp4") && Encoding.ASCII.GetString(prefix, 4, 4) == "ftyp";
            if (!valid) throw new InvalidDataException(image ? "图片请使用 PNG 副本。" : "视频请使用 MP4 或 MOV 副本，不可直接改成图片。");
            var file = node["payload"]["file"];
            edits.Add(new JsonPart.Edit(file.Start, file.End, JsonPart.Quote(full)));
        }

        public static string SaveCopy(SceneReport report, string outputPath, IEnumerable<SceneFinding> remove,
            SceneFinding replace, string replacementPath)
        {
            if (report == null) throw new InvalidOperationException("请先检查场景。");
            string dest = Path.GetFullPath(outputPath);
            if (!String.Equals(Path.GetExtension(dest), ".json", StringComparison.OrdinalIgnoreCase)
                || File.Exists(dest) || String.Equals(dest, report.Input, StringComparison.OrdinalIgnoreCase))
                throw new IOException("请指定新的 JSON 文件名，不能覆盖原件或其他文件。");
            var removals = (remove ?? Enumerable.Empty<SceneFinding>()).Distinct().ToList();
            if (removals.Any(i => i == null || i.Report != report || !i.CanRemove) ||
                (replace != null && (replace.Report != report || removals.Contains(replace))))
                throw new InvalidOperationException("所选素材受保护、来自其他报告或存在重复操作。");
            if (removals.Count == 0 && replace == null) throw new InvalidOperationException("请先选择要修改的素材。");
            using (var input = Open(report.Input))
            {
                bool bom;
                byte[] digest;
                string text = Read(input, out bom, out digest);
                if (!digest.SequenceEqual(report.Digest)) throw new IOException("场景文件已变更，请重新检查。");
                JsonPart scenes = Store(JsonPart.Parse(text))["sceneSource"];
                var edits = new List<JsonPart.Edit>();
                foreach (var g in removals.GroupBy(i => i.Scene))
                {
                    var ids = new HashSet<string>(g.Select(i => i.Id), StringComparer.Ordinal);
                    JsonPart scene = scenes[g.Key];
                    foreach (string field in new[] { "data", "order", "groupOrder" }) Remove(scene[field], ids, edits);
                }
                if (replace != null)
                    ReplaceMedia(scenes[replace.Scene]["data"][replace.Id], replace, replacementPath ?? "", edits);
                var result = JsonPart.Apply(text, edits);
                string temp = Path.Combine(Path.GetDirectoryName(dest), "场景副本-" + Guid.NewGuid().ToString("N") + ".tmp");
                bool created = false;
                try
                {
                    using (var file = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                    {
                        created = true;
                        using (var writer = new StreamWriter(file, new UTF8Encoding(bom, true))) writer.Write(result);
                    }
                    File.Move(temp, dest);
                    created = false;
                }
                finally { if (created && File.Exists(temp)) File.Delete(temp); }
            }
            return "已生成离线副本，移除 " + removals.Count + " 项，替换 " + (replace == null ? 0 : 1) + " 项。未改变原场景。";
        }
    }
}

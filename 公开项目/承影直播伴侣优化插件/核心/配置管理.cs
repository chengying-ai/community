using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;

namespace Chengying
{
    public sealed class ConfigChange
    {
        public string Id { get; private set; }
        public string Category { get; private set; }
        public string Title { get; private set; }
        public string Before { get; private set; }
        public string After { get; private set; }
        public bool Recommended { get; private set; }

        internal ConfigChange(string id, string category, string title, string before, string after, bool recommended)
        {
            Id = id;
            Category = category;
            Title = title;
            Before = before;
            After = after;
            Recommended = recommended;
        }
    }

    public sealed class ConfigPlan
    {
        public string FilePath { get; internal set; }
        public string Version { get; internal set; }
        public bool CanWrite { get; internal set; }
        public string Notice { get; internal set; }
        public List<ConfigChange> Changes { get { return Items.ToList(); } }

        internal readonly List<ConfigChange> Items = new List<ConfigChange>();
        internal readonly List<ConfigSource> Files = new List<ConfigSource>();
        internal Func<string> Probe;
        internal Func<bool> Busy;

        internal ConfigPlan() {}
        internal ConfigSource Read(string path)
        {
            var f = new ConfigSource(path);
            Files.Add(f);
            return f;
        }
    }

    internal sealed class ConfigSource
    {
        internal readonly string PathName;
        internal readonly byte[] Bytes;
        internal readonly string Text;
        internal readonly JsonPart Root;
        internal readonly Dictionary<JsonPart, KeyValuePair<string,string>> Edits =
            new Dictionary<JsonPart, KeyValuePair<string,string>>();
        private readonly bool bom;

        internal ConfigSource(string path)
        {
            PathName = System.IO.Path.GetFullPath(path);
            if (!String.Equals(System.IO.Path.GetExtension(PathName), ".json", StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("请选择直播伴侣的 JSON 配置文件。");
            Bytes = MateConfig.Load(PathName);
            bom = Bytes.Length >= 3 && Bytes[0] == 239 && Bytes[1] == 187 && Bytes[2] == 191;
            int start = bom ? 3 : 0;
            Text = new UTF8Encoding(false, true).GetString(Bytes, start, Bytes.Length - start);
            Root = JsonPart.Parse(Text);
            if (Root.Kind != '{') throw new InvalidDataException("配置根节点应为对象。");
        }

        internal void Edit(string id, JsonPart field, string value)
        {
            Edits.Add(field, new KeyValuePair<string,string>(id, value));
        }

        internal byte[] Render(HashSet<string> selected)
        {
            var changes = Edits.Where(p => selected.Contains(p.Value.Key))
                .ToDictionary(p => p.Key, p => p.Value.Value);
            if (changes.Count == 0) return null;
            string result = JsonPart.Replace(Text, changes);
            return new UTF8Encoding(false, true).GetBytes(bom ? "\uFEFF" + result : result);
        }
    }

    // 仅识别经过核对的伴侣构建及已有字段。不探测账号目录，不生成缺失的配置项。
    public static class MateConfig
    {
        internal const string Supported = "13.6.2.638791055";
        private const string AtomName = "live-atom-settings.json";
        private const int Limit = 16 * 1024 * 1024;

        private static bool Equal(string a, string b)
        {
            return String.Equals(a, b, StringComparison.OrdinalIgnoreCase);
        }

        private static JsonPart At(JsonPart p, params string[] keys)
        {
            foreach (string key in keys) p = p == null ? null : p[key];
            return p;
        }

        private static string Value(JsonPart p, char kind)
        {
            return p != null && p.Kind == kind ? p.Value : null;
        }

        private static string VersionOf(string launcher)
        {
            try
            {
                if (!Equal(Path.GetFileName(launcher), "直播伴侣 Launcher.exe") || !File.Exists(launcher)) return "";
                string dir = Path.GetDirectoryName(Path.GetFullPath(launcher));
                var index = new ConfigSource(Path.Combine(dir, "launcher_config.json")).Root;
                string build = Value(index["cur_path"], '"');
                if (build == null || build.Length > 40 || build.Any(c => !Char.IsDigit(c) && c != '.')) return "";
                if (build != Supported) return build;
                var main = FileVersionInfo.GetVersionInfo(Path.Combine(dir, build, "直播伴侣.exe"));
                var package = new ConfigSource(Path.Combine(dir, build, "resources", "app", "package.json")).Root;
                if (main.ProductName == "直播伴侣" && main.FileVersion == "13.6.2"
                    && Value(package["name"], '"') == "webcast_mate"
                    && Value(package["version"], '"') + "." + Value(package["buildId"], '"') == Supported)
                    return build;
            }
            catch (Exception) { return ""; }
            return "";
        }

        private static bool IsBusy()
        {
            foreach (string name in new[] { "直播伴侣", "直播伴侣 Launcher", "MediaSDK_Server" })
            {
                Process[] processes = Process.GetProcessesByName(name);
                foreach (var p in processes) p.Dispose();
                if (processes.Length > 0) return true;
            }
            return false;
        }

        internal static byte[] Load(string path, int limit = Limit)
        {
            if ((File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0)
                throw new IOException("不接受链接文件。");
            using (var f = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read))
            using (var r = new BinaryReader(f))
            {
                if (f.Length < 1 || f.Length > limit) throw new InvalidDataException("文件为空或过大，已停止。");
                return r.ReadBytes((int)f.Length);
            }
        }

        private static void Option(ConfigPlan plan, ConfigSource f, JsonPart obj, string key,
            string group, string title, bool recommended)
        {
            if (Value(At(obj, key), 't') == null) return;
            plan.Items.Add(new ConfigChange(key, group, title, "已开启", "关闭", recommended));
            f.Edit(key, obj[key], "false");
        }

        public static ConfigPlan Scan(string filePath, string launcherPath, string settingsPath = null)
        {
            return Inspect(filePath, settingsPath, () => VersionOf(launcherPath), IsBusy);
        }

        internal static ConfigPlan Inspect(string filePath, string settingsPath, Func<string> probe, Func<bool> busy)
        {
            var p = new ConfigPlan { Probe = probe, Busy = busy, Version = probe(), Notice = "" };
            var f = p.Read(filePath);
            p.FilePath = f.PathName;
            var lab = f.Root["mateLabStore"];
            Option(p, f, lab, "enableAISummary", "直播辅助", "AI 直播总结", false);
            Option(p, f, lab, "enableAiComment", "直播辅助", "AI 回复建议", false);
            Option(p, f, lab, "enableVoiceTrigger", "直播辅助", "语音触发", false);
            Option(p, f, lab, "gameHighlightEnabled", "直播辅助", "游戏高光识别", false);
            Option(p, f, lab, "gameHighlightBacktrackingEnabled", "直播辅助", "游戏高光回溯", false);
            var gifts = At(f.Root, "messageStyleStore", "newMessageSetting");
            Option(p, f, gifts, "showGiftEffect", "主播端", "礼物总动效", true);
            Option(p, f, gifts, "showNormalGiftEffect", "主播端", "普通礼物动效", false);
            Option(p, f, gifts, "showFaceGiftEffect", "主播端", "人脸礼物动效", false);
            Option(p, f, gifts, "showFlyMicGiftEffect", "主播端", "连麦礼物动效", false);
            if (f.Root["sourceStore"] != null) Games(p, f, settingsPath);
            if (Equal(Path.GetFileName(f.PathName), "settings.json")) EncodingOptions(p, f);

            string blocked = p.Version != Supported ? "无法核验受支持的伴侣版本 " + Supported + "，仅供查看。"
                : p.Busy() ? "请完全退出伴侣后重新扫描。"
                : p.Files.Any(x => Locked(x.PathName)) ? "伴侣配置存在锁，请稍后重新扫描。" : "";
            p.CanWrite = blocked == "" && p.Items.Count > 0;
            if (p.Items.Count == 0 && p.Notice == "") p.Notice = "没有可优化的已启用项，未识别的字段保持不变。";
            if (p.CanWrite && p.Notice == "") p.Notice = "仅关闭勾选的功能。应用时自动备份，下次启动伴侣后生效。";
            p.Notice = blocked + p.Notice;
            return p;
        }

        private static void Games(ConfigPlan p, ConfigSource f, string settingsPath)
        {
            var source = f.Root["sourceStore"];
            var current = Value(source["currentScene"], '"');
            var scene = At(source, "sceneSource", current);
            var data = At(scene, "data");
            if (String.IsNullOrEmpty(current) || data == null || data.Kind != '{'
                || Value(source["sceneChanging"], 't') != null || Value(source["isChangingOrientation"], 't') != null)
            {
                p.Notice = "无法确认当前场景，保留游戏采集。";
                return;
            }
            if (String.IsNullOrEmpty(settingsPath) || !Equal(Path.GetFileName(settingsPath), "settings.json"))
            {
                p.Notice = "请同时选择同一账号的 storage\\settings.json，以确认直播帧率。";
                return;
            }
            var settings = p.Read(settingsPath).Root;
            string fps = Value(settings["fps"], '#');
            if (fps != "30" && fps != "60")
            {
                p.Notice = "未确认直播使用 30 或 60 帧，保留游戏采集。";
                return;
            }
            int i = 0;
            foreach (JsonPart item in data.Children)
            {
                if (Value(item["type"], '"') != "game" || Value(item["visible"], 'f') != null) continue;
                var payload = item["payload"];
                var flag = At(payload, "fpsLimit");
                var rate = At(payload, "fps");
                string old = Value(rate, '#');
                if (flag == null || (flag.Kind != 't' && flag.Kind != 'f') || (old != "30" && old != "60")
                    || flag.Kind == 't' && old == fps || Value(payload["minigame"], 't') != null) continue;
                string id = "capture." + (++i);
                string name = Value(item["name"], '"') ?? "游戏源 " + i;
                p.Items.Add(new ConfigChange(id, "当前场景", name + " · 采集上限",
                    flag.Kind == 't' ? old + " 帧" : "未限制", fps + " 帧", flag.Kind == 'f'));
                if (flag.Kind == 'f') f.Edit(id, flag, "true");
                if (old != fps) f.Edit(id, rate, fps);
            }
            if (i > 0) p.Notice = "同步当前主画布游戏源的采集上限。修改直播帧率后请重新扫描。";
        }

        private static string Encoder(JsonPart settings)
        {
            return Value(settings[settings["encoderCore"] == null ? "videoEnc" : "newVideoEnc"], '"');
        }

        private static bool SameResolution(JsonPart a, JsonPart b)
        {
            if (a == null || b == null || a.Kind != '[' || b.Kind != '[' ||
                a.Children.Count != 2 || b.Children.Count != 2) return false;
            int width, height;
            return Int32.TryParse(Value(a.Children[0], '#'), out width)
                && Int32.TryParse(Value(a.Children[1], '#'), out height)
                && width > height && height > 0
                && Value(b.Children[0], '#') == a.Children[0].Value
                && Value(b.Children[1], '#') == a.Children[1].Value;
        }

        // 新版将主画布的编码项同时保存在两份配置中。关联画布、竖屏、配置分歧均不猜测。
        private static void EncodingOptions(ConfigPlan p, ConfigSource f)
        {
            var s = f.Root;
            string name = Encoder(s);
            p.Notice = "仅支持横屏单路 NVENC 主画面，需核对同目录 live-atom-settings.json。";
            if (name != "H264_NVENC_EX" && name != "HEVC_NVENC_EX") return;
            if (Value(s["isVertical"], 'f') == null || Value(s["useDualHorizontal"], 'f') == null
                || !SameResolution(s["resolution"], s["resolution"])) return;
            var path = Path.Combine(Path.GetDirectoryName(p.FilePath), AtomName);
            if (!File.Exists(path)) return;
            var g = p.Read(path);
            var video = g.Root["VIDEO"];
            var other = At(video, "0", "videoCoderSetting");
            if (g.Root.Children.Count == 0)
            {
                var atoms = s["liveAtoms"];
                if (atoms == null || atoms.Kind != '[' || atoms.Children.Count != 0) return;
            }
            else if (video == null || video.Kind != '{' || video.Children.Count != 1 || other == null
                || Encoder(other) != name || !SameResolution(s["resolution"], other["resolution"])
                || Value(s["fps"], '#') == null || Value(s["fps"], '#') != Value(other["fps"], '#')
                || Value(s["bitrate"], '#') == null || Value(s["bitrate"], '#') != Value(other["bitrate"], '#'))
                return;
            string[] keys = { "lookAhead", "psychoVisualTuning" };
            foreach (string key in keys)
            {
                if (s[key] == null || (s[key].Kind != 't' && s[key].Kind != 'f')
                    || other != null && (other[key] == null || other[key].Kind != s[key].Kind)) return;
            }
            foreach (string key in keys)
            {
                if (s[key].Kind != 't') continue;
                Option(p, f, s, key, "NVENC", key == "lookAhead" ? "前向考虑" : "心理视觉优化", false);
                if (other != null) g.Edit(key, other[key], "false");
            }
            p.Notice = p.Items.Count == 0 ? "两项 NVENC 附加处理均已关闭。" :
                "关闭这些选项可能影响快速运动画面的清晰度。保留码率、分辨率和直播帧率。";
        }

        private static bool Locked(string path)
        {
            string alternate = Path.ChangeExtension(path, ".lock");
            return File.Exists(path + ".lock") || Directory.Exists(path + ".lock") ||
                File.Exists(alternate) || Directory.Exists(alternate);
        }

        private static void Check(Func<string> probe, Func<bool> busy)
        {
            if (probe() != Supported) throw new InvalidOperationException("伴侣版本不匹配，未写入。");
            if (busy()) throw new InvalidOperationException("请先完全退出直播伴侣。");
        }

        private static void Unchanged(string path, byte[] before)
        {
            if (Locked(path) || !Load(path).SequenceEqual(before))
                throw new IOException("配置已变化或正在使用，已停止以保留当前内容。");
        }

        private sealed class Swap
        {
            internal string FilePath;
            internal byte[] Before, After;
        }

        public static string Apply(ConfigPlan plan, IEnumerable<string> ids)
        {
            if (plan == null || !plan.CanWrite) throw new InvalidOperationException("当前扫描结果为只读。");
            var selected = new HashSet<string>(ids, StringComparer.Ordinal);
            if (selected.Count == 0 || !selected.IsSubsetOf(plan.Items.Select(i => i.Id)))
                throw new InvalidOperationException("请选择本次扫描列出的优化项。");
            Action guard = () =>
            {
                Check(plan.Probe, plan.Busy);
                // 游戏帧率参照及旧版的空编码配置也参与校验，即使它们本身无需写入。
                foreach (var f in plan.Files)
                    if (f.Edits.Count == 0) Unchanged(f.PathName, f.Bytes);
            };
            guard();
            var swaps = new List<Swap>();
            foreach (var f in plan.Files)
            {
                Unchanged(f.PathName, f.Bytes);
                byte[] after = f.Render(selected);
                if (after == null) continue;
                if (after.Length > Limit) throw new IOException("配置文件过大，已停止。");
                swaps.Add(new Swap { FilePath = f.PathName, Before = f.Bytes, After = after });
            }
            if (swaps.Count == 0) throw new InvalidOperationException("选定项没有产生有效变更。");
            string backup = Backup(swaps);
            Commit(swaps, guard, backup);
            return backup;
        }

        // 备份含未改动的原文件及优化后内容的摘要。DPAPI 限当前 Windows 用户读取。
        private static byte[] Digest(byte[] bytes)
        {
            using (var hash = SHA256.Create()) return hash.ComputeHash(bytes);
        }

        private static string Backup(List<Swap> swaps)
        {
            string folder = Path.Combine(Path.GetDirectoryName(swaps[0].FilePath), "承影备份");
            Directory.CreateDirectory(folder);
            if ((File.GetAttributes(folder) & FileAttributes.ReparsePoint) != 0)
                throw new IOException("备份目录不能是链接。");
            string path = Path.Combine(folder, "伴侣配置_" + DateTime.Now.ToString("yyyyMMdd_HHmmss_fff")
                + "_" + Guid.NewGuid().ToString("N").Substring(0, 8) + ".cybak");
            using (var ms = new MemoryStream())
            using (var w = new BinaryWriter(ms))
            {
                w.Write("承影配置备份1");
                w.Write(Supported);
                w.Write(swaps.Count);
                foreach (var s in swaps)
                {
                    w.Write(s.FilePath);
                    w.Write(Digest(s.After));
                    w.Write(s.Before.Length);
                    w.Write(s.Before);
                }
                w.Flush();
                var bytes = ProtectedData.Protect(ms.ToArray(), null, DataProtectionScope.CurrentUser);
                Publish(path, bytes, null);
                if (!Load(path, 3 * Limit).SequenceEqual(bytes)) throw new IOException("备份核验未通过。");
            }
            return path;
        }

        public static void Restore(string backupPath, string launcherPath)
        {
            Recover(backupPath, () => VersionOf(launcherPath), IsBusy);
        }

        internal static void Recover(string path, Func<string> probe, Func<bool> busy)
        {
            Action guard = () => Check(probe, busy);
            guard();
            byte[] bytes;
            try { bytes = ProtectedData.Unprotect(Load(path, 3 * Limit), null, DataProtectionScope.CurrentUser); }
            catch (CryptographicException) { throw new InvalidDataException("备份损坏或并非由当前 Windows 用户创建。"); }
            var swaps = new List<Swap>();
            using (var r = new BinaryReader(new MemoryStream(bytes)))
            {
                if (r.ReadString() != "承影配置备份1" || r.ReadString() != Supported)
                    throw new InvalidDataException("备份格式或版本不匹配。");
                int count = r.ReadInt32();
                if (count < 1 || count > 2) throw new InvalidDataException("备份文件数量异常。");
                for (int i = 0; i < count; i++)
                {
                    string target = Path.GetFullPath(r.ReadString());
                    var folder = Path.Combine(Path.GetDirectoryName(target), "承影备份");
                    if (!Equal(Path.GetDirectoryName(Path.GetFullPath(path)), folder)
                        || !Equal(Path.GetExtension(target), ".json")) throw new IOException("请从配置旁的原备份目录还原。");
                    byte[] expected = r.ReadBytes(32);
                    int n = r.ReadInt32();
                    if (n < 1 || n > Limit) throw new InvalidDataException("备份内容长度异常。");
                    var original = r.ReadBytes(n);
                    if (original.Length != n) throw new InvalidDataException("备份不完整。");
                    byte[] current = Load(target);
                    if (current.SequenceEqual(original)) continue;
                    if (!Digest(current).SequenceEqual(expected)) throw new IOException("优化后配置已变化，未覆盖后续修改。");
                    swaps.Add(new Swap { FilePath = target, Before = current, After = original });
                }
                if (r.BaseStream.Position != r.BaseStream.Length) throw new InvalidDataException("无法校验备份。");
            }
            Commit(swaps, guard, path);
        }

        private static void Publish(string path, byte[] data, Action beforeReplace)
        {
            string tmp = Path.Combine(Path.GetDirectoryName(path), "承影暂存_" + Guid.NewGuid().ToString("N") + ".tmp");
            bool owned = false;
            try
            {
                using (var f = new FileStream(tmp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                {
                    owned = true;
                    f.Write(data, 0, data.Length);
                    f.Flush(true);
                }
                if (beforeReplace == null) File.Move(tmp, path);
                else
                {
                    beforeReplace();
                    File.Replace(tmp, path, null);
                }
                owned = false;
            }
            finally { if (owned) File.Delete(tmp); }
        }

        // NTFS 只能逐文件原子替换。全量预检后执行，失败时逆序恢复已更新的文件。
        private static void Commit(List<Swap> swaps, Action guard, string backup)
        {
            int committed = 0;
            try
            {
                foreach (var s in swaps) Unchanged(s.FilePath, s.Before);
                foreach (var s in swaps)
                {
                    Publish(s.FilePath, s.After, () => { guard(); Unchanged(s.FilePath, s.Before); });
                    committed++;
                    Unchanged(s.FilePath, s.After);
                }
            }
            catch (Exception e)
            {
                bool undone = true;
                for (int i = committed - 1; i >= 0; i--)
                {
                    var s = swaps[i];
                    try
                    {
                        Publish(s.FilePath, s.Before, () => { guard(); Unchanged(s.FilePath, s.After); });
                        Unchanged(s.FilePath, s.Before);
                    }
                    catch (Exception) { undone = false; }
                }
                throw new IOException((undone ? "操作未完成，原有配置已保留。" : "未能完整回退，请检查备份。")
                    + e.Message + " 备份位置为 " + backup, e);
            }
        }
    }
}

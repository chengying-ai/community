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
        // 不列出仅供核对的关联配置，例如游戏采集所参照的 settings.json。
        public string[] WritablePaths
        {
            get { return CanWrite ? Files.Where(f => f.Edits.Count > 0).Select(f => f.PathName).ToArray() : new string[0]; }
        }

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
        private const string LabName = "mateLabStore.json";
        private const string GiftName = "messageStyleStore.json";
        private const string SourceName = "sourceStore.json";
        private const string SettingsName = "settings.json";
        private const string AtomName = "live-atom-settings.json";
        private const int Limit = 16 * 1024 * 1024;
        private const int BackupLimit = 64 * 1024 * 1024;
        private static readonly string[] StoreFiles = { LabName, GiftName, SourceName, "effectConfigStore.json",
            "groupLiveStore.json", "guildBattleStore.json", "interactPluginsStore.json" };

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
            var field = At(obj, key);
            if (field == null) return;
            if (field.Kind == 'f' && plan.Items.Count == 0) plan.Notice = "已识别的开关均已关闭，无需应用。";
            if (field.Kind != 't') return;
            plan.Notice = "";
            plan.Items.Add(new ConfigChange(key, group, title, "已开启", "关闭", recommended));
            f.Edit(key, field, "false");
        }

        public static ConfigPlan Scan(string filePath, string launcherPath, string settingsPath = null)
        {
            return Inspect(filePath, settingsPath, () => VersionOf(launcherPath), IsBusy);
        }

        internal static ConfigPlan NewPlan(string launcher)
        {
            return NewPlan(() => VersionOf(launcher), IsBusy);
        }

        internal static ConfigPlan NewPlan(Func<string> probe, Func<bool> busy)
        {
            return new ConfigPlan { Probe = probe, Busy = busy, Version = probe(), Notice = "" };
        }

        internal static void FinishPlan(ConfigPlan p)
        {
            if (p.Files.Count > 0 && String.IsNullOrEmpty(p.FilePath)) p.FilePath = p.Files[0].PathName;
            string blocked = ReadOnlyReason(p);
            p.CanWrite = blocked == "" && p.Items.Count > 0;
            p.Notice = blocked + p.Notice;
        }

        internal static string ReadOnlyReason(ConfigPlan p)
        {
            return p.Version != Supported ? "无法核验受支持的伴侣版本 " + Supported + "，仅供查看。"
                : p.Busy() ? "请完全退出伴侣后重新扫描。"
                : p.Files.Any(x => Locked(x.PathName)) ? "伴侣配置存在锁，请稍后重新扫描。" : "";
        }

        private static bool KnownFile(string name)
        {
            return Equal(name, LabName) || Equal(name, GiftName) || Equal(name, SourceName) || Equal(name, SettingsName);
        }

        // 名称和结构必须同时匹配。避免将场景导出文件、其他应用的 settings.json
        // 或拼接了多份设置的 JSON 误当作可写的直播伴侣配置。
        private static void VerifyStore(ConfigSource file)
        {
            string name = Path.GetFileName(file.PathName);
            var root = file.Root;
            var expected = Equal(name, LabName) ? "mateLabStore" : Equal(name, GiftName) ? "messageStyleStore" :
                Equal(name, SourceName) ? "sourceStore" : null;
            var stores = new[] { "mateLabStore", "messageStyleStore", "sourceStore" };
            if (stores.Any(key => key != expected && root[key] != null)
                || expected != null && (root[expected] == null || root[expected].Kind != '{'))
                throw new InvalidDataException(name + " 与配置内容不匹配，请选择对应的原始配置文件。");
            if (expected == null && (root["fps"] == null || root["resolution"] == null ||
                root["resolution"].Kind != '[' || root["videoEnc"] == null && root["newVideoEnc"] == null))
                throw new InvalidDataException("没有识别到伴侣的视频设置，请选择 storage 中的 settings.json。");
        }

        internal static ConfigPlan Inspect(string filePath, string settingsPath, Func<string> probe, Func<bool> busy)
        {
            string name = Path.GetFileName(filePath);
            if (!KnownFile(name))
                throw new InvalidDataException("请选择 mateLabStore.json、messageStyleStore.json、sourceStore.json 或 settings.json。");
            var p = NewPlan(probe, busy);
            var f = p.Read(filePath);
            p.FilePath = f.PathName;
            VerifyStore(f);
            if (Equal(name, LabName))
            {
                var lab = f.Root["mateLabStore"];
                Option(p, f, lab, "enableAISummary", "直播辅助", "AI 直播总结", false);
                Option(p, f, lab, "enableAiComment", "直播辅助", "AI 回复建议", false);
                Option(p, f, lab, "enableVoiceTrigger", "直播辅助", "语音触发", false);
                Option(p, f, lab, "gameHighlightEnabled", "直播辅助", "游戏高光识别", false);
                Option(p, f, lab, "gameHighlightBacktrackingEnabled", "直播辅助", "游戏高光回溯", false);
            }
            else if (Equal(name, GiftName))
            {
                var gifts = At(f.Root, "messageStyleStore", "newMessageSetting");
                Option(p, f, gifts, "showGiftEffect", "主播端", "礼物总动效", true);
                Option(p, f, gifts, "showNormalGiftEffect", "主播端", "普通礼物动效", false);
                Option(p, f, gifts, "showFaceGiftEffect", "主播端", "人脸礼物动效", false);
                Option(p, f, gifts, "showFlyMicGiftEffect", "主播端", "连麦礼物动效", false);
            }
            else if (Equal(name, SourceName)) Games(p, f, settingsPath);
            else EncodingOptions(p, f);

            if (p.Items.Count == 0 && p.Notice == "") p.Notice = "未识别到本版支持的开关，原配置保持不变。";
            FinishPlan(p);
            if (p.CanWrite && p.Notice == "") p.Notice = "仅关闭勾选的功能。应用时自动备份，下次启动伴侣后生效。";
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
            var store = new DirectoryInfo(Path.GetDirectoryName(f.PathName));
            if (String.IsNullOrEmpty(settingsPath) || !Equal(store.Name, "WBStore") || store.Parent == null
                || !Equal(Path.GetFullPath(settingsPath), Path.Combine(store.Parent.FullName, "storage", SettingsName)))
            {
                p.Notice = "请使用同一目录下的 WBStore\\sourceStore.json 和 storage\\settings.json，避免误用其他账号的帧率。";
                return;
            }
            var file = p.Read(settingsPath);
            VerifyStore(file);
            var settings = file.Root;
            string fps = Value(settings["fps"], '#');
            if (fps != "30" && fps != "60")
            {
                p.Notice = "未确认直播使用 30 或 60 帧，保留游戏采集。";
                return;
            }
            int i = 0;
            foreach (JsonPart item in data.Children)
            {
                if (Value(item["type"], '"') != "game" || item["visible"] != null && item["visible"].Kind != 't'
                    || item["lock"] != null && item["lock"].Kind != 'f'
                    || item["id"] != null && Value(item["id"], '"') != item.Name
                    || item["viewIndex"] != null && Value(item["viewIndex"], '#') != "0") continue;
                var payload = item["payload"];
                var flag = At(payload, "fpsLimit");
                var rate = At(payload, "fps");
                var mini = At(payload, "minigame");
                string old = Value(rate, '#');
                if (flag == null || (flag.Kind != 't' && flag.Kind != 'f') || (old != "30" && old != "60")
                    || flag.Kind == 't' && old == fps || mini != null && mini.Kind != 'f' && mini.Kind != 'n') continue;
                string id = "capture." + (++i);
                string name = Value(item["name"], '"') ?? "游戏源 " + i;
                p.Items.Add(new ConfigChange(id, "当前场景", name + " · 采集上限",
                    flag.Kind == 't' ? old + " 帧" : "未限制", fps + " 帧", flag.Kind == 'f'));
                if (flag.Kind == 'f') f.Edit(id, flag, "true");
                if (old != fps) f.Edit(id, rate, fps);
            }
            p.Notice = i > 0 ? "同步当前主画布游戏源的采集上限。修改直播帧率后请重新扫描。"
                : "当前主画布没有需要同步的可见游戏源。已跟随、已锁定和无法确认的素材均不改动。";
        }

        internal static string Encoder(JsonPart settings)
        {
            return Value(settings[settings["encoderCore"] == null ? "videoEnc" : "newVideoEnc"], '"');
        }

        internal static bool SameResolution(JsonPart a, JsonPart b)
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
            p.Notice = "当前编码器不属于受支持的 NVENC 类型，保留原值。";
            if (name != "H264_NVENC_EX" && name != "HEVC_NVENC_EX") return;
            p.Notice = "未确认使用横屏单路画面，保留编码设置。";
            if (Value(s["isVertical"], 'f') == null || Value(s["useDualHorizontal"], 'f') == null
                || !SameResolution(s["resolution"], s["resolution"])) return;
            var path = Path.Combine(Path.GetDirectoryName(p.FilePath), AtomName);
            if (!File.Exists(path)) { p.Notice = "同目录缺少 " + AtomName + "，无法确认主画面编码。"; return; }
            p.Notice = "主画面参数与编码配置不一致，或缺少已适配的字段。两份文件均未修改。";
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

        // 只允许同一账号目录下的明确组合。画质的主设置、主画布必须相邻，
        // 只有跟随采集的 sourceStore.json 可位于同级 WBStore。
        private static string BatchFolder(IList<string> paths)
        {
            if (paths.Count < 1 || paths.Count > StoreFiles.Length)
                throw new InvalidDataException("配置文件数量不符合支持范围。");
            var first = Path.GetDirectoryName(paths[0]);
            var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            bool quality = Equal(Path.GetFileName(paths[0]), SettingsName);
            foreach (string path in paths)
            {
                string name = Path.GetFileName(path);
                string dir = Path.GetDirectoryName(path);
                bool allowed = false;
                if (quality)
                {
                    if (Equal(name, SettingsName) || Equal(name, AtomName)) allowed = Equal(dir, first);
                    else if (Equal(name, SourceName) && Equal(Path.GetFileName(first), "storage"))
                    {
                        var parent = Directory.GetParent(first);
                        allowed = parent != null && Equal(dir, Path.Combine(parent.FullName, "WBStore"));
                    }
                }
                else allowed = Equal(dir, first) && StoreFiles.Contains(name, StringComparer.OrdinalIgnoreCase);
                if (!allowed || !names.Add(name) || !Equal(Path.GetFullPath(path), path))
                    throw new InvalidDataException("配置组合或目录不匹配，请使用同一账号的配置。");
            }
            return Path.Combine(first, "承影备份");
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
            string backup = Backup(swaps,selected);
            Commit(swaps, guard, backup);
            return backup;
        }

        // 备份含未改动的原文件及优化后内容的摘要。DPAPI 限当前 Windows 用户读取。
        private static byte[] Digest(byte[] bytes)
        {
            using (var hash = SHA256.Create()) return hash.ComputeHash(bytes);
        }

        internal const string SceneGroup="场景素材", QualityGroup="直播画质", FeatureGroup="伴侣功能";
        private static readonly object BackupClock = new object();
        private static long latestBackupTicks;

        private static long NextBackupTicks()
        {
            lock (BackupClock)
            {
                latestBackupTicks=Math.Max(DateTime.UtcNow.Ticks,latestBackupTicks+1);
                return latestBackupTicks;
            }
        }

        private static string GroupFor(string[] paths, string marker)
        {
            // 同一份 sourceStore 也会记录中控台贴纸、小游戏显隐。旧备份缺少操作来源，
            // 单凭这个文件名无法确定归属，继续允许用户从单份入口手动还原。
            if (Equal(Path.GetFileName(paths[0]), SettingsName)) return QualityGroup;
            if (paths.Any(p => !Equal(Path.GetFileName(p), SourceName))) return FeatureGroup;
            return marker==SceneGroup || marker==FeatureGroup ? marker : "";
        }

        private static string Backup(List<Swap> swaps, HashSet<string> selected)
        {
            string folder = BatchFolder(swaps.Select(s => s.FilePath).ToArray());
            if (swaps.Sum(s => (long)s.Before.Length) > BackupLimit - 1024 * 1024)
                throw new IOException("这次变更的文件合计过大，请分次应用。");
            Directory.CreateDirectory(folder);
            if ((File.GetAttributes(folder) & FileAttributes.ReparsePoint) != 0)
                throw new IOException("备份目录不能是链接。");
            string path = Path.Combine(folder, "伴侣配置_" + DateTime.Now.ToString("yyyyMMdd_HHmmss_fff")
                + "_" + Guid.NewGuid().ToString("N").Substring(0, 8) + ".cybak");
            using (var ms = new MemoryStream())
            using (var w = new BinaryWriter(ms))
            {
                string marker = selected.All(id => id=="scene" || id.StartsWith("capture.",StringComparison.Ordinal))
                    ? SceneGroup : selected.All(id => id=="console" || id=="mini") ? FeatureGroup : "";
                w.Write("承影配置备份2");
                w.Write(Supported);
                w.Write(NextBackupTicks());
                w.Write(GroupFor(swaps.Select(s=>s.FilePath).ToArray(),marker));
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
                if (!Load(path, BackupLimit).SequenceEqual(bytes)) throw new IOException("备份核验未通过。");
            }
            return path;
        }

        public static void Restore(string backupPath, string launcherPath)
        {
            Recover(backupPath, () => VersionOf(launcherPath), IsBusy);
        }

        // 供确认框展示本次真正会写入的目标。执行还原时重新核对文件，不能沿用预检快照。
        public static string[] RestorePaths(string backupPath, string launcherPath)
        {
            return PreviewRestore(backupPath, () => VersionOf(launcherPath), IsBusy);
        }

        internal static string[] PreviewRestore(string path, Func<string> probe, Func<bool> busy)
        {
            Check(probe, busy);
            return ReadBackup(path).Select(s => s.FilePath).ToArray();
        }

        internal static void Recover(string path, Func<string> probe, Func<bool> busy)
        {
            Action guard = () => Check(probe, busy);
            guard();
            Commit(ReadBackup(path), guard, path);
        }

        internal sealed class BackupEntry
        {
            internal string PathName, Category;
            internal DateTime Created;
            internal byte[] Fingerprint;
            internal readonly List<BackupField> Fields = new List<BackupField>();
        }

        internal sealed class BackupField
        {
            internal string Target;
            internal byte[] FromHash, ToHash, Original;
        }

        internal sealed class BackupList
        {
            internal readonly List<BackupEntry> Entries = new List<BackupEntry>();
            internal int Unclassified, Conflicts;
        }

        // 清单不长期缓存任何还原正文，只保留校验所需的摘要。
        private static BackupEntry Decode(string path, bool keepText)
        {
            path = Path.GetFullPath(path);
            if (!Equal(Path.GetExtension(path), ".cybak") ||
                (File.GetAttributes(Path.GetDirectoryName(path)) & FileAttributes.ReparsePoint) != 0)
                throw new InvalidDataException("请从配置旁的原备份目录选择 .cybak 文件。");
            byte[] bytes, packed=Load(path,BackupLimit);
            try { bytes = ProtectedData.Unprotect(packed, null, DataProtectionScope.CurrentUser); }
            catch (CryptographicException) { throw new InvalidDataException("备份损坏或并非由当前 Windows 用户创建。"); }
            var info=new BackupEntry { PathName=path, Fingerprint=Digest(packed) };
            using (var r = new BinaryReader(new MemoryStream(bytes)))
            {
                string format=r.ReadString();
                bool old=format=="承影配置备份1";
                if ((!old && format!="承影配置备份2") || r.ReadString() != Supported)
                    throw new InvalidDataException("备份格式或版本不匹配。");
                info.Created=old ? File.GetLastWriteTimeUtc(path) : new DateTime(r.ReadInt64(),DateTimeKind.Utc);
                string marker=old ? "" : r.ReadString();
                int count = r.ReadInt32();
                if (count < 1 || count > StoreFiles.Length) throw new InvalidDataException("备份文件数量异常。");
                var paths = new List<string>();
                for (int i = 0; i < count; i++)
                {
                    string stored = r.ReadString();
                    string target = Path.GetFullPath(stored);
                    paths.Add(stored);
                    if (!Equal(Path.GetDirectoryName(path), BatchFolder(paths)))
                        throw new IOException("请从配置旁的原备份目录还原。");
                    byte[] expected = r.ReadBytes(32);
                    int n = r.ReadInt32();
                    if (n < 1 || n > Limit) throw new InvalidDataException("备份内容长度异常。");
                    var original = r.ReadBytes(n);
                    if (original.Length != n) throw new InvalidDataException("备份不完整。");
                    info.Fields.Add(new BackupField { Target=target, FromHash=Digest(original), ToHash=expected,
                        Original=keepText ? original : null });
                }
                if (r.BaseStream.Position != r.BaseStream.Length) throw new InvalidDataException("无法校验备份。");
                info.Category=GroupFor(paths.ToArray(),marker);
                if (!old && info.Category!=marker) throw new InvalidDataException("备份来源与文件组合不符。");
            }
            return info;
        }

        private static List<Swap> ReadBackup(string path, byte[] expectedFingerprint=null)
        {
            var entry=Decode(path,true);
            if (expectedFingerprint!=null && !entry.Fingerprint.SequenceEqual(expectedFingerprint))
                throw new IOException("备份已被替换，请重新检查清单。");
            var swaps=new List<Swap>();
            foreach (var field in entry.Fields)
            {
                if (Locked(field.Target)) throw new IOException("配置正在使用，请稍后还原。");
                byte[] current=Load(field.Target);
                if (current.SequenceEqual(field.Original)) continue;
                if (!Digest(current).SequenceEqual(field.ToHash)) throw new IOException("优化后配置已变化，未覆盖后续修改。");
                swaps.Add(new Swap { FilePath=field.Target, Before=current, After=field.Original });
            }
            if (swaps.Count == 0) throw new InvalidOperationException("配置已与备份一致，无需再次还原。");
            return swaps;
        }

        private static IEnumerable<BackupEntry> NewestFirst(IEnumerable<BackupEntry> entries)
        {
            return entries.OrderByDescending(e=>e.Created).ThenByDescending(e=>e.PathName,StringComparer.OrdinalIgnoreCase);
        }

        // 按时间逆序在内存中试退，前一次优化的结果必须与上一次退回的原文衔接。
        // 例如调整画质时同步了采集上限，单独撤销更早的场景调整就必须先处理这一步。
        private static bool Rewind(BackupEntry entry, Dictionary<string,byte[]> state)
        {
            bool change=false;
            foreach (var f in entry.Fields)
            {
                if (state.ContainsKey(f.Target)) continue;
                if (Locked(f.Target)) throw new IOException("配置正在使用，请完全退出伴侣后刷新。");
                state[f.Target]=Digest(Load(f.Target));
            }
            foreach (var f in entry.Fields)
            {
                var current=state[f.Target];
                if (current.SequenceEqual(f.FromHash)) continue;
                if (!current.SequenceEqual(f.ToHash))
                    throw new IOException(Path.GetFileName(f.Target)+" 已变化。若几个类别改过同一文件，请同时选择相关类别。");
                change=true;
            }
            if (change) foreach (var f in entry.Fields) state[f.Target]=f.FromHash;
            return change;
        }

        // 整组还原后，较新的记录可能不再匹配当前文件。只有更早的记录能逐段
        // 对上原文摘要时才视为已还原，避免每次打开页面都将它们误报成冲突。
        private static bool AlreadyReverted(BackupEntry entry, Dictionary<string,byte[]> state, IList<BackupEntry> history, int index)
        {
            foreach (var f in entry.Fields)
            {
                byte[] current;
                if (!state.TryGetValue(f.Target,out current) || current.SequenceEqual(f.ToHash)) return false;
                byte[] past=f.FromHash;
                for (int i=index+1; i<history.Count && !current.SequenceEqual(past); i++)
                {
                    var earlier=history[i].Fields.FirstOrDefault(item=>Equal(item.Target,f.Target));
                    if (earlier!=null && past.SequenceEqual(earlier.ToHash)) past=earlier.FromHash;
                }
                if (!current.SequenceEqual(past)) return false;
            }
            return true;
        }

        internal static BackupList DiscoverBackups(string accountRoot)
        {
            string root=Path.GetFullPath(accountRoot);
            var list=new BackupList();
            var records=new List<BackupEntry>();
            if (root.StartsWith(@"\\") || (File.GetAttributes(root)&FileAttributes.ReparsePoint)!=0)
                throw new IOException("请从本机的原备份目录手动选择。");
            foreach (string sub in new[]{"WBStore","storage"})
            {
                string parent=Path.Combine(root,sub), folder=Path.Combine(parent,"承影备份");
                if (!Directory.Exists(parent) || !Directory.Exists(folder)) continue;
                if (((File.GetAttributes(parent)|File.GetAttributes(folder))&FileAttributes.ReparsePoint)!=0)
                    throw new IOException("备份目录是链接，未自动读取。");
                foreach (string file in Directory.EnumerateFiles(folder,"伴侣配置_*.cybak",SearchOption.TopDirectoryOnly))
                {
                    try
                    {
                        var entry=Decode(file,false);
                        if (entry.Category=="" || (entry.Category==QualityGroup)!=(sub=="storage") ||
                            entry.Fields.Any(f=>!Equal(Path.GetDirectoryName(f.Target),Path.Combine(root,"WBStore")) &&
                                !Equal(Path.GetDirectoryName(f.Target),Path.Combine(root,"storage"))))
                        { list.Unclassified++; continue; }
                        records.Add(entry);
                    }
                    catch (Exception e)
                    {
                        if (!(e is IOException || e is InvalidDataException || e is UnauthorizedAccessException ||
                            e is FormatException || e is ArgumentException)) throw;
                        list.Unclassified++;
                    }
                }
            }
            var state=new Dictionary<string,byte[]>(StringComparer.OrdinalIgnoreCase);
            var stopped=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var ordered=NewestFirst(records).ToList();
            for(int index=0;index<ordered.Count;index++)
            {
                var entry=ordered[index];
                try
                {
                    if (!entry.Fields.Any(f=>stopped.Contains(f.Target)))
                    {
                        if (Rewind(entry,state)) list.Entries.Add(entry);
                        continue;
                    }
                }
                catch (IOException) { if(AlreadyReverted(entry,state,ordered,index))continue; }
                catch (InvalidDataException) {}
                catch (UnauthorizedAccessException) {}
                foreach (var f in entry.Fields) stopped.Add(f.Target);
                list.Conflicts++;
            }
            return list;
        }

        internal static string[] RestoreGroups(IEnumerable<BackupEntry> selection, string launcher, bool apply)
        {
            return RestoreGroups(selection,()=>VersionOf(launcher),IsBusy,apply);
        }

        internal static string[] RestoreGroups(IEnumerable<BackupEntry> selection, Func<string> probe, Func<bool> busy, bool apply)
        {
            Action guard=()=>Check(probe,busy);
            guard();
            var entries=NewestFirst(selection).ToList();
            if (entries.Count==0) throw new InvalidOperationException("请先选择要还原的类别。");
            string root=null;
            var state=new Dictionary<string,byte[]>(StringComparer.OrdinalIgnoreCase);
            foreach (var selected in entries)
            {
                var actual=Decode(selected.PathName,false);
                string account=new FileInfo(actual.PathName).Directory.Parent.Parent.FullName;
                if (root==null) root=account;
                if (!Equal(root,account) || actual.Category=="" || actual.Category!=selected.Category ||
                    !actual.Fingerprint.SequenceEqual(selected.Fingerprint))
                    throw new IOException("备份目录或内容已变化，已停止。请重新检查。");
                if (!Rewind(actual,state)) throw new IOException("当前配置已与备份一致，请刷新清单。");
            }
            if (apply)
            {
                int done=0;
                foreach (var entry in entries)
                {
                    try
                    {
                        guard();
                        Commit(ReadBackup(entry.PathName,entry.Fingerprint),guard,entry.PathName);
                        done++;
                    }
                    catch (Exception ex)
                    {
                        throw new IOException("还原在「"+entry.Category+"」停止，已完成 "+done+" 次。"+ex.Message,ex);
                    }
                }
            }
            return state.Keys.ToArray();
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
                    Publish(s.FilePath, s.After, () =>
                    {
                        guard();
                        for (int i = 0; i < committed; i++) Unchanged(swaps[i].FilePath, swaps[i].After);
                        Unchanged(s.FilePath, s.Before);
                    });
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

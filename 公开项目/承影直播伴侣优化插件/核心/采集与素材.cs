using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;

namespace Chengying
{
    // 每次识别绑定一个账号、一份场景快照。生成副本和真正写配置分开，
    // 文件没变、版本吻合且伴侣已经退出时才提交，最终仅替换一个 JSON。
    internal sealed class CapturePlan
    {
        internal const int Clean = 0, Rate = 1, Silence = 2, Static = 3, Video = 4, Others = 5;
        internal static readonly string[] Titles = {
            "隐藏素材和重复采集", "游戏采集帧率", "静音视频音轨", "静态图文", "循环视频", "其他场景的隐藏素材"
        };
        internal readonly int[] Count = new int[6];
        internal readonly List<string> Skipped = new List<string>();
        private readonly Dictionary<string, Tuple<long, DateTime>> sourceFiles =
            new Dictionary<string, Tuple<long, DateTime>>(StringComparer.OrdinalIgnoreCase);
        internal string SceneName, Fps = "", Notice = "", ToolError = "";
        internal ConfigPlan Config;
        internal string SourcePath { get { return Config.FilePath; } }
        private ConfigSource document;
        private JsonPart scenes, current;
        private readonly List<SceneFinding> removable = new List<SceneFinding>();
        private readonly List<SceneArt.Job> art = new List<SceneArt.Job>();
        private readonly Dictionary<JsonPart, string> game = new Dictionary<JsonPart, string>();
        private readonly List<JsonPart> silent = new List<JsonPart>();
        private bool hasHotkeys;
        private string hotkeyPath;

        private static bool Yes(JsonPart obj, string key)
        {
            return obj != null && obj[key] != null && obj[key].Kind == 't';
        }

        internal static CapturePlan Read(string source, string launcher)
        {
            return Read(source, MateConfig.NewPlan(launcher));
        }

        internal static CapturePlan Read(string source, ConfigPlan guards)
        {
            var plan = new CapturePlan();
            plan.Scan(source, guards);
            return plan;
        }

        private void Scan(string path, ConfigPlan guards)
        {
            string file = Path.GetFullPath(path);
            var folder = new DirectoryInfo(Path.GetDirectoryName(file));
            if (!String.Equals(Path.GetFileName(file), "sourceStore.json", StringComparison.OrdinalIgnoreCase)
                || !String.Equals(folder.Name, "WBStore", StringComparison.OrdinalIgnoreCase) || folder.Parent == null
                || file.StartsWith(@"\\") || file.IndexOf(':', 2) != -1)
                throw new InvalidDataException("请选择直播伴侣 WBStore 目录中的 sourceStore.json。");
            string settingsPath = Path.Combine(folder.Parent.FullName, "storage", "settings.json");
            // 复用配置页的游戏采集规则。这里只预览，最终对同一份原文一次性合并改动。
            Config = MateConfig.Inspect(file, File.Exists(settingsPath) ? settingsPath : null, guards.Probe, guards.Busy);
            document = Config.Files[0];
            JsonPart store = document.Root["sourceStore"];
            scenes = store["sceneSource"];
            if (store["currentScene"] == null || store["currentScene"].Kind != '"' ||
                scenes == null || scenes.Kind != '{' || Yes(store, "sceneChanging") || Yes(store, "isChangingOrientation"))
                throw new InvalidDataException("请先在伴侣中选好场景，等切换完成后再识别。");
            current = scenes[store["currentScene"].Value];
            if (current == null || current["data"] == null || current["data"].Kind != '{')
                throw new InvalidDataException("当前场景没有可识别的素材。请先在伴侣中保存场景。");
            SceneName = current.Name;
            if (store["scenes"] != null)
                foreach (var info in store["scenes"].Children)
                    if (info["id"] != null && info["id"].Value == current.Name && info["name"] != null
                        && info["name"].Kind == '"' && !String.IsNullOrWhiteSpace(info["name"].Value)) SceneName = info["name"].Value;
            var settingsFile = Config.Files.FirstOrDefault(f => String.Equals(f.PathName, settingsPath, StringComparison.OrdinalIgnoreCase));
            var settings = settingsFile == null ? null : settingsFile.Root;
            if (settings != null && settings["fps"] != null) Fps = settings["fps"].Value;
            hotkeyPath = Path.Combine(folder.FullName, "hotkeyStore.json");
            hasHotkeys = File.Exists(hotkeyPath);
            var hotkeys = hasHotkeys ? Config.Read(hotkeyPath).Root : null;
            var editable = new HashSet<JsonPart>();
            var report = new SceneReport();
            SceneInspector.Analyze(document.Root, document.Text, report, editable, hotkeys, Yes(settings, "useDualHorizontal"));
            foreach (var entry in report.Findings.Where(f => f.CanRemove))
            {
                bool here = entry.Scene == current.Name;
                JsonPart node = scenes[entry.Scene]["data"][entry.Id];
                if (!here && (node["visible"] == null || node["visible"].Kind != 'f')) continue;
                removable.Add(entry);
                Count[here ? Clean : Others]++;
            }
            var order = new List<JsonPart>();
            if (current["order"] != null && current["order"].Kind == '[')
                foreach (var id in current["order"].Children)
                {
                    var item = current["data"][id.Value];
                    if (item == null || !editable.Contains(item) || item["visible"] != null && !Yes(item, "visible"))
                    {
                        order.Add(null);
                        continue;
                    }
                    var payload = item["payload"];
                    bool done = payload["file"] != null && payload["file"].Kind == '"' &&
                        payload["file"].Value.Replace('/', '\\').StartsWith(Path.Combine(folder.FullName, "承影素材副本") + "\\",
                            StringComparison.OrdinalIgnoreCase);
                    order.Add(done ? null : item);
                    if (item["type"] == null) continue;
                    if (item["type"].Value == "game")
                    {
                        foreach (var field in payload.Children)
                            if (document.Edits.ContainsKey(field)) game.Add(field, document.Edits[field].Value);
                        if (payload.Children.Any(game.ContainsKey)) Count[Rate]++;
                    }
                    if (item["type"].Value == "media" && CanSkipAudio(payload))
                    {
                        silent.Add(item);
                        Count[Silence]++;
                    }
                }
            if (order.Any(i => i != null))
            {
                var tools = MediaWorkshop.CheckTools();
                foreach (var job in SceneArt.Plan(order.ToArray(), document.Text, settings))
                {
                    if (job.Video && tools.Length > 0) { ToolError = tools; continue; }
                    art.Add(job);
                    Count[job.Video ? Video : Static] += job.Ids.Length;
                }
            }
            document.Edits.Clear();
            Config.Items.Clear();
            if (Count.Any(c => c > 0))
                Config.Items.Add(new ConfigChange("scene", "采集与素材", SceneName, "当前场景", "所选调整", false));
            Config.Notice = "";
            MateConfig.FinishPlan(Config);
            Notice = Config.Version == MateConfig.Supported && Config.Busy()
                ? "可以先选择，伴侣完全退出后保存。" : Config.Notice;
            if (settings == null) Notice += "未找到同一账号的开播设置，保留帧率，跳过尺寸不明的素材。";
            if (Count.Sum() == 0 && Notice.Length == 0) Notice = "没有需要调整的项目。已跳过关联、锁定、分组和双屏素材。";
        }

        private static bool CanSkipAudio(JsonPart payload)
        {
            if (!SceneInspector.IsMuted(payload)) return false;
            var audio = payload["audio"];
            return Yes(payload, "audioRender") || Yes(audio, "audioRender");
        }

        private static void SilenceTrack(JsonPart item, List<JsonPart.Edit> changes)
        {
            var payload = item["payload"];
            foreach (var part in new[] { payload, payload["audio"] })
                if (Yes(part, "audioRender"))
                {
                    var field = part["audioRender"];
                    changes.Add(new JsonPart.Edit(field.Start, field.End, "false"));
                }
        }

        private void CheckInput()
        {
            if (Config.Probe() != MateConfig.Supported || Config.Busy())
                throw new InvalidOperationException("请确认伴侣版本并完全退出伴侣后重新识别。");
            if (hasHotkeys != File.Exists(hotkeyPath) || Config.Files.Any(f => !MateConfig.Load(f.PathName).SequenceEqual(f.Bytes)))
                throw new IOException("场景或关联设置已变化，请重新识别。");
        }

        // 只允许向全新的专用目录输出。还原时保留副本，避免删除已被其他场景引用的文件。
        private string NewFolder()
        {
            string parent = Path.Combine(Path.GetDirectoryName(SourcePath), "承影素材副本");
            Directory.CreateDirectory(parent);
            if ((File.GetAttributes(parent) & FileAttributes.ReparsePoint) != 0)
                throw new IOException("素材副本目录不能是链接。");
            string folder = Path.Combine(parent, "场景-" + Guid.NewGuid().ToString("N"));
            return Directory.CreateDirectory(folder).FullName;
        }

        // 只有主播确认选择后才读取原素材的文件信息。等待伴侣退出期间不持有句柄。
        internal void RememberSources(bool[] requested)
        {
            sourceFiles.Clear();
            foreach (var job in art.Where(j => requested[j.Video ? Video : Static]))
            foreach (string id in job.Ids)
            {
                JsonPart f = current["data"][id]["payload"]["file"];
                if (f == null || f.Kind != '"' || String.IsNullOrEmpty(f.Value)) continue;
                var file = new FileInfo(f.Value);
                if (file.Exists) sourceFiles[f.Value] = Tuple.Create(file.Length, file.LastWriteTimeUtc);
            }
        }

        private void VerifySources(SceneArt.Job job)
        {
            foreach (string id in job.Ids)
            {
                JsonPart f = current["data"][id]["payload"]["file"];
                if (f == null || f.Kind != '"' || String.IsNullOrEmpty(f.Value)) continue;
                var file = new FileInfo(f.Value);
                Tuple<long,DateTime> stamp;
                if (!file.Exists || !sourceFiles.TryGetValue(f.Value, out stamp) ||
                    file.Length != stamp.Item1 || file.LastWriteTimeUtc != stamp.Item2)
                    throw new InvalidDataException("原素材已移走或修改。");
            }
        }

        internal string Apply(bool[] requested, CancellationToken token, Action<string> progress)
        {
            Config.Notice = "";
            MateConfig.FinishPlan(Config);
            if (!Config.CanWrite) throw new InvalidOperationException(Config.Notice);
            if (requested == null || requested.Length != Count.Length ||
                !requested.Where((value, i) => value && Count[i] != 0).Any())
                throw new InvalidOperationException("请先选择可用的调整项。");
            token.ThrowIfCancellationRequested();
            CheckInput();
            var removals = removable.Where(f => requested[f.Scene == current.Name ? Clean : Others])
                .GroupBy(f => f.Scene).ToDictionary(g => g.Key, g => new HashSet<string>(g.Select(f => f.Id)));
            if (!removals.ContainsKey(current.Name)) removals.Add(current.Name, new HashSet<string>());
            var drop = removals[current.Name];
            var converted = new HashSet<string>();
            var edits = new List<JsonPart.Edit>();
            var outputs = new List<string>();
            var made = new List<SceneArt.Job>();
            Skipped.Clear();
            string folder = null;
            bool committing = false;
            try
            {
                foreach (var job in art.Where(j => requested[j.Video ? Video : Static]))
                {
                    token.ThrowIfCancellationRequested();
                    if (folder == null) folder = NewFolder();
                    JsonPart first = current["data"][job.Ids[0]];
                    if (job.Ids.Any(id => converted.Contains(id) || drop.Contains(id)))
                        throw new InvalidDataException("多个操作涉及同一素材，请重新识别。");
                    if (progress != null) progress("正在制作副本　" + job.Name);
                    string changed;
                    try
                    {
                        VerifySources(job);
                        changed = job.Build(folder, token);
                    }
                    catch (InvalidDataException ex) { Skipped.Add(job.Name + "　" + ex.Message); continue; }
                    catch (FileNotFoundException ex) { Skipped.Add(job.Name + "　" + ex.Message); continue; }
                    made.Add(job);
                    converted.UnionWith(job.Ids);
                    var part = JsonPart.Parse(changed);
                    if (part["payload"] == null || part["payload"]["file"] == null)
                        throw new InvalidDataException("没有生成可用的素材路径。");
                    string output = Path.GetFullPath(part["payload"]["file"].Value);
                    if (!String.Equals(Path.GetDirectoryName(output), folder, StringComparison.OrdinalIgnoreCase) || !File.Exists(output))
                        throw new IOException("素材副本位置异常。");
                    outputs.Add(output);
                    if (part["id"] != null && part["id"].Value != first.Name)
                        throw new InvalidDataException("转换后素材标识不一致。");
                    if (requested[Silence] && silent.Contains(first) && part["type"] != null && part["type"].Value == "media")
                    {
                        var audioChanges = new List<JsonPart.Edit>();
                        SilenceTrack(part, audioChanges);
                        changed = JsonPart.Apply(changed, audioChanges);
                    }
                    edits.Add(new JsonPart.Edit(first.Start, first.End, changed));
                    foreach (string id in job.Ids.Skip(1)) drop.Add(id);
                }
                if (requested[Rate])
                    foreach (var item in current["data"].Children.Where(i => i["payload"] != null && !drop.Contains(i.Name)))
                        foreach (var field in item["payload"].Children.Where(game.ContainsKey))
                            edits.Add(new JsonPart.Edit(field.Start, field.End, game[field]));
                if (requested[Silence])
                    foreach (var item in silent.Where(i => !converted.Contains(i.Name))) SilenceTrack(item, edits);
                foreach (var row in removals.Where(k => k.Value.Count != 0))
                    foreach (string field in new[] { "data", "order", "groupOrder" })
                        SceneInspector.Remove(scenes[row.Key][field], row.Value, edits);
                if (edits.Count == 0) throw new InvalidOperationException(Skipped.Count == 0 ? "所选素材不需要调整。" :
                    "未能转换，保留原场景。" + Skipped[0]);
                string changedText = JsonPart.Apply(document.Text, edits);
                document.Edits.Clear();
                document.Edit("scene", document.Root, changedText.Trim());
                CheckInput();
                foreach (var job in made) VerifySources(job);
                if (outputs.Any(file => !File.Exists(file))) throw new IOException("副本已被移走，请重新识别。");
                if (folder != null && outputs.Count == 0) { Directory.Delete(folder, false); folder = null; }
                token.ThrowIfCancellationRequested();
                if (progress != null) progress("正在备份并保存场景。");
                committing = true;
                return MateConfig.Apply(Config, new[] { "scene" });
            }
            catch
            {
                // 配置提交中异常时保留文件，避免引用失效。提交前取消则只清理已交接的本次产物。
                if (!committing && folder != null)
                {
                    foreach (string file in outputs) try { File.Delete(file); } catch (IOException) { }
                    try { Directory.Delete(folder, false); } catch (IOException) { }
                }
                throw;
            }
        }
    }
}

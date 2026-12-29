using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace Chengying
{
    // 读取当前用户同一个 WBStore 下的功能开关。只有用户选择的开关才参与提交。
    // 特效通过当前场景素材的 effectConfigId 查找，同一份配置只编辑一次。
    internal sealed class MateFeatures
    {
        internal static readonly string[] Sections = {
            "直播辅助", "礼物动效", "美颜美妆", "滤镜特效", "贴纸与游戏"
        };
        static readonly string[] Stores = {
            "mateLabStore", "messageStyleStore", "guildBattleStore",
            "groupLiveStore", "sourceStore", "effectConfigStore"
        };
        internal sealed class Binding
        {
            internal ConfigSource File;
            internal JsonPart Node;
            internal bool Before;
            internal bool AddVisible;
            internal bool PreventEnable;
        }
        internal sealed class Flag
        {
            internal readonly int Section;
            internal readonly string Key, Title, Help;
            internal readonly List<Binding> Targets = new List<Binding>();
            internal bool? Choice;
            internal Flag(int section, string key, string title, string help)
            {
                Section = section; Key = key; Title = title; Help = help;
            }
            internal bool Available { get { return Targets.Count > 0; } }
            internal int On { get { return Targets.Count(t => t.Before); } }
            internal bool? Original
            {
                get
                {
                    int n = On;
                    return !Available || n != 0 && n != Targets.Count ? (bool?)null : n > 0;
                }
            }
            internal bool? Value { get { return Choice ?? Original; } }
            internal string Caption(bool on)
            {
                return Section == 4 ? (on ? "显示" : "隐藏") : (on ? "开启" : "关闭");
            }
            internal string BeforeText
            {
                get { return Original.HasValue ? Caption(Original.Value) : On + "/" + Targets.Count + " 项已开"; }
            }
        }

        internal readonly Flag[] Flags = {
            new Flag(0, "enableAISummary", "AI 直播总结", "下播后生成本场总结。"),
            new Flag(0, "enableAiComment", "AI 回复建议", "根据观众评论推荐回复。"),
            new Flag(0, "enableVoiceTrigger", "语音指令", "用语音控制伴侣，不影响麦克风收音。"),
            new Flag(0, "gameHighlightEnabled", "游戏高光", "自动识别精彩时刻，关闭后保留已有视频。"),
            new Flag(0, "gameHighlightBacktrackingEnabled", "高光回溯", "保留高光触发前的片段。"),
            new Flag(1, "showGiftEffect", "礼物动画", "关闭后照常收礼。"),
            new Flag(1, "showFaceGiftEffect", "人脸礼物", "特效跟随面部移动。"),
            new Flag(1, "showFlyMicGiftEffect", "飞麦礼物", "连麦互动时播放动画。"),
            new Flag(1, "showNormalGiftEffect", "普通礼物", "收到普通礼物时播放动画。"),
            new Flag(2, "effect", "美颜", "启用当前画面的美颜参数。"),
            new Flag(2, "slim", "美体", "启用已设置的身形调整。"),
            new Flag(2, "makeupstyle", "整套妆容", "使用完整妆容。"),
            new Flag(2, "makeupsingle", "局部美妆", "仅使用单独设置的妆容部位。"),
            new Flag(3, "composerfilter", "滤镜", "使用已选滤镜调整色调。"),
            new Flag(3, "default", "特效道具", "显示已选道具。"),
            new Flag(3, "lens-effect", "镜头特效", "应用相机镜头效果。"),
            new Flag(3, "atmosphere", "氛围特效", "应用已选氛围效果。"),
            new Flag(4, "openGuildBattleSticker", "公会战排名", "在直播画面展示公会战排名。"),
            new Flag(4, "openRankSticker", "团播排名", "在直播画面展示团播排名。"),
            new Flag(4, "openCrossRoomRankSticker", "跨房排名", "在直播画面展示跨房排名。"),
            new Flag(4, "console", "中控台贴纸", "只改变当前场景的贴纸可见性。"),
            new Flag(4, "mini", "小游戏画面", "隐藏画面不会结束游戏。")
        };
        internal readonly ConfigPlan Plan;
        internal readonly List<string> Warnings = new List<string>();
        internal bool ReadOnly { get { return Plan == null || Plan.Version != MateConfig.Supported; } }
        internal int Changed { get { return Flags.Count(f => f.Choice.HasValue); } }
        internal Flag this[string key] { get { return Flags.First(f => f.Key == key); } }
        internal MateFeatures(ConfigPlan plan) { Plan = plan; }

        static JsonPart At(JsonPart item, params string[] keys)
        {
            foreach (string key in keys) item = item == null ? null : item[key];
            return item;
        }
        static string Text(JsonPart item)
        {
            return item != null && item.Kind == '"' ? item.Value : null;
        }
        static bool Marker(JsonPart node)
        {
            return node != null && (node.Kind == 't' || node.Kind == '#' && node.Value == "1");
        }
        static bool InTransition(JsonPart field)
        {
            return field != null && field.Kind != 'f';
        }
        static void Bind(Flag flag, ConfigSource file, JsonPart node, bool preventEnable = false)
        {
            if (node == null || node.Kind != 't' && node.Kind != 'f') return;
            flag.Targets.Add(new Binding { File = file, Node = node, Before = node.Kind == 't', PreventEnable = preventEnable });
        }

        internal static MateFeatures Read(string folder, ConfigPlan plan)
        {
            var directory = new DirectoryInfo(folder);
            if (!directory.Exists || !directory.Name.Equals("WBStore", StringComparison.OrdinalIgnoreCase)
                || (directory.Attributes & FileAttributes.ReparsePoint) != 0)
                throw new InvalidDataException("请选择伴侣当前使用的 WBStore 文件夹。");
            var result = new MateFeatures(plan);
            ConfigSource source = null, effects = null;
            foreach (string store in Stores)
            {
                string path = Path.Combine(directory.FullName, store + ".json");
                if (!File.Exists(path)) continue;
                ConfigSource file;
                try { file = plan.Read(path); }
                catch (InvalidDataException) { result.Warnings.Add("已跳过无法识别的 " + store + "。"); continue; }
                var root = file.Root[store];
                if (root == null || root.Kind != '{' || Stores.Any(s => s != store && file.Root[s] != null))
                {
                    result.Warnings.Add("已跳过与文件名不符的 " + store + "。");
                    continue;
                }
                switch (store)
                {
                    case "mateLabStore":
                        foreach (Flag f in result.Flags.Where(x => x.Section == 0)) Bind(f, file, root[f.Key]);
                        break;
                    case "messageStyleStore":
                        foreach (Flag f in result.Flags.Where(x => x.Section == 1))
                            Bind(f, file, At(root, "newMessageSetting", f.Key));
                        break;
                    case "groupLiveStore":
                        Bind(result["openRankSticker"], file, root["openRankSticker"]);
                        break;
                    case "guildBattleStore":
                        Bind(result["openGuildBattleSticker"], file, root["openGuildBattleSticker"]);
                        Bind(result["openCrossRoomRankSticker"], file, root["openCrossRoomRankSticker"]);
                        break;
                    case "sourceStore": source = file; break;
                    case "effectConfigStore": effects = file; break;
                }
            }
            if (source != null) result.ReadScene(source, effects);
            MateConfig.FinishPlan(plan);
            return result;
        }

        void ReadScene(ConfigSource file, ConfigSource effects)
        {
            var store = file.Root["sourceStore"];
            string current = Text(store["currentScene"]);
            var scene = At(store, "sceneSource", current);
            if (String.IsNullOrWhiteSpace(current) || scene == null || scene.Kind != '{' ||
                InTransition(store["sceneChanging"]) || InTransition(store["isChangingOrientation"]))
            {
                Warnings.Add("当前场景未就绪，请等伴侣切换完成。");
                return;
            }
            var keys = new HashSet<string>(StringComparer.Ordinal);
            for (int view = 0; view < 2; view++)
            {
                string suffix = view == 0 ? "" : "2";
                var data = scene["data" + suffix];
                var order = scene["order" + suffix];
                if (data == null || data.Kind != '{') continue;
                HashSet<string> live = null;
                if (order != null)
                {
                    live = new HashSet<string>(StringComparer.Ordinal);
                    if (order.Kind != '[' || !order.Children.All(i => i.Kind == '"' && data[i.Value] != null && live.Add(i.Value)))
                    {
                        Warnings.Add("已跳过素材顺序异常的画布。");
                        continue;
                    }
                }
                foreach (var src in data.Children)
                {
                    if (src.Kind != '{' || String.IsNullOrWhiteSpace(src.Name) || live != null && !live.Contains(src.Name) ||
                        src["id"] != null && Text(src["id"]) != src.Name || src["viewIndex"] != null &&
                        (src["viewIndex"].Kind != '#' || src["viewIndex"].Value != view.ToString())) continue;
                    string effectId = Text(src["effectConfigId"]);
                    if (!String.IsNullOrWhiteSpace(effectId)) keys.Add(effectId);
                    if (src["lock"] != null && src["lock"].Kind != 'f') continue;
                    bool sticker = Marker(At(src, "bizInfo", "centerConsoleSticker")) ||
                                   Marker(At(src, "bizInfo", "centerConsoleStickerV2"));
                    string type = Text(src["type"]);
                    bool game = type == "miniGame" || type == "miniGameSpout" ||
                        (type == "cloudgame" || type == "window" || type == "link" || type == "game") &&
                        Marker(At(src, "payload", "minigame"));
                    if (game == sticker) continue;
                    var flag = this[game ? "mini" : "console"];
                    if (src["visible"] != null) Bind(flag, file, src["visible"]);
                    // 13.6.2 未写 visible 的素材默认显示。只在明确隐藏时补该字段。
                    else flag.Targets.Add(new Binding { File = file, Node = src, Before = true, AddVisible = true });
                }
            }
            if (effects == null) return;
            var configs = At(effects.Root, "effectConfigStore", "configs");
            if (configs == null || configs.Kind != '{') return;
            foreach (string id in keys)
            {
                var config = configs[id];
                if (config == null || config.Kind != '{') continue;
                foreach (Flag f in Flags.Where(x => x.Section == 2 || x.Section == 3))
                {
                    bool conflict = f.Key == "default" &&
                        (Marker(At(config, "interact", "use")) || Marker(At(config, "zongyiyouxi", "use")))
                        || f.Key == "composerfilter" && Marker(At(config, "picofilter", "use"));
                    Bind(f, effects, At(config, f.Key, "use"), conflict);
                }
            }
        }

        internal void Choose(Flag flag, bool? value)
        {
            if (ReadOnly || !flag.Available || !Flags.Contains(flag)) throw new InvalidOperationException("当前开关只可查看。");
            if (value == true && flag.Targets.Any(t => !t.Before && t.PreventEnable))
                throw new InvalidOperationException("已使用互斥效果，请在伴侣内调整。");
            if (value == true && (flag.Key == "makeupstyle" || flag.Key == "makeupsingle"))
            {
                var other = this[flag.Key == "makeupstyle" ? "makeupsingle" : "makeupstyle"];
                if (other.Available && other.Value != false)
                    throw new InvalidOperationException("请先关闭「" + other.Title + "」，再切换妆容。");
            }
            flag.Choice = flag.Original == value ? null : value;
        }
        internal void TurnOff(int section)
        {
            foreach (var f in Flags.Where(f => f.Section == section && f.Available)) Choose(f, false);
        }

        internal ConfigPlan Prepare()
        {
            if (ReadOnly || Changed == 0) throw new InvalidOperationException("没有可提交的改动。");
            if ((this["makeupstyle"].Choice == true && this["makeupsingle"].Available && this["makeupsingle"].Value != false) ||
                (this["makeupsingle"].Choice == true && this["makeupstyle"].Available && this["makeupstyle"].Value != false))
                throw new InvalidOperationException("请在整套妆容和局部美妆中保留一种。");
            // 只守护实际涉及的文件。退出时伴侣可能另存无关设置，不能因此阻止本次保存。
            var prepared = MateConfig.NewPlan(Plan.Probe, Plan.Busy);
            bool checkScene = Flags.Any(f => f.Choice.HasValue && (f.Section == 2 || f.Section == 3));
            foreach (var file in Plan.Files) file.Edits.Clear();
            foreach (var flag in Flags.Where(f => f.Choice.HasValue))
            {
                bool target = flag.Choice.Value;
                foreach (Binding edit in flag.Targets.Where(t => t.Before != target))
                {
                    string value = target ? "true" : "false";
                    if (edit.AddVisible)
                    {
                        var node = edit.Node;
                        value = "{\"visible\":false," + edit.File.Text.Substring(node.Start + 1, node.End - node.Start - 1);
                    }
                    edit.File.Edit(flag.Key, edit.Node, value);
                }
                prepared.Items.Add(new ConfigChange(flag.Key, Sections[flag.Section], flag.Title, flag.BeforeText, flag.Caption(target), false));
            }
            foreach (var file in Plan.Files)
                if (file.Edits.Count != 0 || checkScene && Path.GetFileName(file.PathName) == "sourceStore.json")
                    prepared.Files.Add(file);
            MateConfig.FinishPlan(prepared);
            return prepared;
        }
    }
}

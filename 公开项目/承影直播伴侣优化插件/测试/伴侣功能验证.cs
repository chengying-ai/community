using System;
using System.IO;
using System.Linq;
using System.Text;

namespace Chengying.Tests
{
    public static class FeatureTests
    {
        static void Expect(bool ok, string text)
        {
            if (!ok) throw new Exception("伴侣功能验证失败，" + text);
        }
        static void Reject(Action action, string text)
        {
            try { action(); }
            catch (IOException) { return; }
            catch (InvalidOperationException) { return; }
            catch (InvalidDataException) { return; }
            throw new Exception("应拒绝" + text);
        }
        static string Put(string folder, string name, string value)
        {
            string path = Path.Combine(folder, name + ".json");
            File.WriteAllText(path, "{\"" + name + "\":" + value + "}", new UTF8Encoding(true));
            return path;
        }
        public static void Run(string tempRoot)
        {
            string wb = Directory.CreateDirectory(Path.Combine(tempRoot, "功能验证_" + Guid.NewGuid().ToString("N"), "WBStore")).FullName;
            string build = MateConfig.Supported;
            bool busy = false;
            Func<string> version = () => build;
            Func<bool> running = () => busy;
            Func<MateFeatures> read = () => MateFeatures.Read(wb, MateConfig.NewPlan(version, running));
            var lab = Put(wb,"mateLabStore",@"{""enableAISummary"":true,""enableAiComment"":true,""enableVoiceTrigger"":false,
                ""gameHighlightEnabled"":true,""gameHighlightBacktrackingEnabled"":true,""keep"":9007199254740993}");
            var gifts = Put(wb,"messageStyleStore",@"{""newMessageSetting"":{""showGiftEffect"":true,""showFaceGiftEffect"":true,
                ""showFlyMicGiftEffect"":true,""showNormalGiftEffect"":false}}");
            Put(wb,"groupLiveStore",@"{""openRankSticker"":true}");
            Put(wb,"guildBattleStore",@"{""openGuildBattleSticker"":true,""openCrossRoomRankSticker"":true}");
            var effects = Put(wb,"effectConfigStore",@"{""configs"":{
                ""a"":{""effect"":{""use"":true,""items"":{""保留"":{""use"":true}}},""slim"":{""use"":true},
                ""makeupstyle"":{""use"":true},""makeupsingle"":{""use"":false},""default"":{""use"":true},
                ""lens-effect"":{""use"":true},""atmosphere"":{""use"":true},""composerfilter"":{""use"":true}},
                ""b"":{""effect"":{""use"":false},""default"":{""use"":false},""interact"":{""use"":true}},
                ""unused"":{""effect"":{""use"":true}}}}");
            var source = Put(wb,"sourceStore",@"{""currentScene"":""first"",""sceneChanging"":false,""sceneSource"":{
                ""first"":{""data"":{""cam"":{""type"":""camera"",""effectConfigId"":""a""},
                ""same"":{""type"":""camera"",""effectConfigId"":""a""},
                ""other"":{""type"":""game"",""visible"":true},
                ""locked"":{""type"":""miniGame"",""visible"":true,""lock"":true},
                ""unused"":{""type"":""camera"",""effectConfigId"":""unused""},
                ""mini"":{""type"":""window"",""payload"":{""minigame"":true}},
                ""sticker"":{""type"":""pipe"",""visible"":true,""bizInfo"":{""centerConsoleStickerV2"":1}}},
                ""order"":[""cam"",""same"",""other"",""locked"",""mini"",""sticker""],
                ""data2"":{""cam2"":{""type"":""camera"",""effectConfigId"":""b"",""viewIndex"":1},
                ""mini2"":{""type"":""miniGameSpout"",""visible"":true}}},
                ""second"":{""data"":{""unused"":{""type"":""camera"",""effectConfigId"":""unused""}}}}}");
            var original = Directory.GetFiles(wb, "*.json").ToDictionary(f => f, f => File.ReadAllBytes(f));
            var fset = read();
            Expect(fset.Flags.Length == 22 && fset.Flags.All(f => f.Available), "五个分类未全部识别");
            Expect(fset["effect"].Targets.Count == 2 && !fset["effect"].Original.HasValue, "未正确处理共享或混合效果");
            Expect(fset["mini"].Targets.Count == 2, "小游戏识别或锁定保护有误");
            Reject(() => fset.Choose(fset["makeupsingle"], true), "同时启用互斥妆容");
            Reject(() => fset.Choose(fset["default"], true), "互斥互动道具");
            for (int i=0; i<MateFeatures.Sections.Length; i++) fset.TurnOff(i);
            fset.Choose(fset["makeupsingle"], true);
            fset.Choose(fset["enableVoiceTrigger"], true);
            var plan = fset.Prepare();
            Expect(plan.CanWrite && plan.WritablePaths.Length == 6, "未准确列明全部改动文件");
            var ids = plan.Changes.Select(f => f.Id).ToArray();
            busy = true;
            Reject(() => MateConfig.Apply(plan,ids), "开播时应用");
            busy = false;
            var backup = MateConfig.Apply(plan,ids);
            var stored = new ConfigSource(source).Root["sourceStore"]["sceneSource"]["first"];
            Expect(stored["data"]["mini"]["visible"].Kind == 'f' && stored["data2"]["mini2"]["visible"].Kind == 'f'
                && stored["data"]["sticker"]["visible"].Kind == 'f' && stored["data"]["locked"]["visible"].Kind == 't'
                && stored["data"]["other"]["visible"].Kind == 't', "可见性写入错误");
            var saved = new ConfigSource(effects).Root["effectConfigStore"]["configs"];
            Expect(saved["a"]["effect"]["use"].Kind == 'f' && saved["a"]["makeupsingle"]["use"].Kind == 't'
                && saved["a"]["effect"]["items"]["保留"]["use"].Kind == 't' && saved["unused"]["effect"]["use"].Kind == 't',
                "调整了未引用效果或效果参数");
            var updated = read();
            Expect(updated["enableVoiceTrigger"].Original == true && updated["showGiftEffect"].Original == false
                && updated["openRankSticker"].Original == false && updated["openCrossRoomRankSticker"].Original == false,
                "跨文件写入不正确");
            Expect(File.ReadAllText(lab).Contains("9007199254740993"), "无关数字丢失");
            MateConfig.Recover(backup,version,running);
            Expect(original.All(pair => File.ReadAllBytes(pair.Key).SequenceEqual(pair.Value)), "还原后原文不一致");
            busy = true;
            var live = read();
            live.Choose(live["enableVoiceTrigger"], true);
            var delayed = live.Prepare();
            Expect(!delayed.CanWrite && delayed.Files.Count == 1, "待保存状态误写入或锁定了不相关配置");
            busy = false;
            delayed.Notice = "";
            MateConfig.FinishPlan(delayed);
            var voiceBackup = MateConfig.Apply(delayed, new[] { "enableVoiceTrigger" });
            Expect(read()["enableVoiceTrigger"].Original == true, "退出后的改动未生效");
            MateConfig.Recover(voiceBackup, version, running);
            Expect(File.ReadAllBytes(lab).SequenceEqual(original[lab]), "单项还原丢失原始内容");
            var conflict = read();
            conflict.Choose(conflict["effect"],false);
            var draft = conflict.Prepare();
            File.AppendAllText(source," ");
            Reject(() => MateConfig.Apply(draft,new[] {"effect"}), "扫描后场景已变化");
            Expect(File.ReadAllBytes(effects).SequenceEqual(original[effects]), "冲突导致部分写入");
            File.WriteAllText(source,File.ReadAllText(source).Replace("\"sceneChanging\":false","\"sceneChanging\":true"));
            File.WriteAllText(gifts,"{\"messageStyleStore\":{\"newMessageSetting\":{\"showGiftEffect\":1}}}");
            var unstable = read();
            Expect(!unstable["showGiftEffect"].Available && !unstable["effect"].Available &&
                !unstable["mini"].Available && unstable["openRankSticker"].Available, "异常类型或切换中场景未隔离");
            build = "未适配版本";
            var unsupported = read();
            Reject(() => unsupported.TurnOff(0), "未适配版本写入");
        }
    }
}
